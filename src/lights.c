// Yuna: the String lights picture. See lights.h.
//
// Shapes are filled with an anti-aliased scanline filler: each pixel row is cut in four, every quarter adds the exact
// horizontal cover of its spans, and the row is blended once. All coordinates are clipped to the screen before they
// become array indexes, and every input is clamped, so no knob, CV or level reading can draw outside the frame.
#include "lights.h"
#include <math.h>
#include <string.h>

#define W 240
#define H 240
#define BIRDS 4
#define WIRES 5
#define BULBS 8
#define FLAKES 44
#define PI_F 3.14159265f

// ── small maths ──
static inline float clampf(float x, float lo, float hi) { return fminf(fmaxf(x, lo), hi); }   // NaN -> lo
static inline float mixf(float a, float b, float f) { return a + (b - a) * f; }
static float s_sin[257];                       // one turn
static float s_arc[241];                       // half a turn across the screen: 0 at both edges, 1 in the middle
static float sin_t(uint32_t turn) {            // turn: 2^32 = one full turn, so phases wrap without a jump
  const uint32_t i = turn >> 24;
  return mixf(s_sin[i], s_sin[i + 1], (float)((turn >> 8) & 0xFFFFu) * (1.0f / 65536.0f));
}
static uint32_t turns(float rad) { return (uint32_t)(int32_t)(clampf(rad * (0.5f / PI_F), -0.49f, 0.49f) * 4294967296.0f); }   // -pi..pi
static float sin_r(float rad) { return sin_t(turns(rad)); }
static float cos_r(float rad) { return sin_t(turns(rad) + 0x40000000u); }

// ── the frame ──
typedef struct { uint8_t r, g, b; } rgb_t;
#define RGB(h) ((rgb_t){(uint8_t)((h) >> 16), (uint8_t)((h) >> 8), (uint8_t)(h)})
static const uint8_t kBayer[4][4] = {{0, 8, 2, 10}, {12, 4, 14, 6}, {3, 11, 1, 9}, {15, 7, 13, 5}};
static uint8_t* s_fb;
static void (*s_poll)(void);

typedef uint16_t __attribute__((may_alias)) px_t;             // one pixel, bytes swapped (wire order)
typedef struct { uint32_t wide; uint16_t solid; } ink_t;      // a colour with its three parts spread out, and ready to store
#define SPREAD 0x07E0F81Fu                                    // green | red | blue, each with 5 spare bits above it
static inline uint32_t spread(uint32_t v) { return (v | v << 16) & SPREAD; }
static ink_t ink_of(rgb_t c) {
  const uint32_t v = (uint32_t)((c.r * 31 + 127) / 255 << 11 | (c.g * 63 + 127) / 255 << 5 | (c.b * 31 + 127) / 255);
  return (ink_t){spread(v), __builtin_bswap16((uint16_t)v)};
}
static inline void blend(px_t* q, const ink_t* k, uint32_t a) {   // a = 0..32 of the ink over one pixel, rounded
  uint32_t v = spread(__builtin_bswap16(*q));
  v = ((v * (32u - a) + k->wide * a + (16u << 21 | 16u << 11 | 16u)) >> 5) & SPREAD;
  *q = __builtin_bswap16((uint16_t)(v | v >> 16));
}

// ── the filler: one row of cover, 0..256 a pixel, kept as differences so that a span costs the same however long ──
#define SUB 4                                  // sub-rows a pixel row
static int16_t s_dif[W + 2];                   // all zero between rows
static int s_x0, s_x1;                         // the part of it in use
static void row_begin(void) { s_x0 = W; s_x1 = -1; }
static void row_span(float a, float b) {       // adds [a, b) on one sub-row
  a = clampf(a, 0.f, (float)W); b = clampf(b, 0.f, (float)W);
  const int A = (int)(a * 64.0f), B = (int)(b * 64.0f);                             // 1/64 pixel
  if (B <= A) return;
  const int i0 = A >> 6, i1 = (B - 1) >> 6, fa = A & 63, fb = B - (i1 << 6);        // 0 <= i0 <= i1 <= W - 1
  if (i0 < s_x0) s_x0 = i0;
  if (i1 > s_x1) s_x1 = i1;
  s_dif[i0] = (int16_t)(s_dif[i0] + 64 - fa); s_dif[i0 + 1] = (int16_t)(s_dif[i0 + 1] + fa);
  s_dif[i1] = (int16_t)(s_dif[i1] - 64 + fb); s_dif[i1 + 1] = (int16_t)(s_dif[i1 + 1] - fb);
}
static void row_end(int y, const ink_t* k) {
  if (s_x1 < s_x0) return;
  px_t* q = (px_t*)(void*)s_fb + y * W + s_x0;
  int c = 0;
  for (int i = s_x0; i <= s_x1; i++, q++) {
    c += s_dif[i]; s_dif[i] = 0;
    if (c >= 252) *q = k->solid; else if (c > 3) blend(q, k, (uint32_t)(c + 4) >> 3);
  }
  s_dif[s_x1 + 1] = 0;
}
static bool rows(float top, float bot, int* y0, int* y1) {   // the pixel rows a shape touches; false = off screen
  *y0 = (int)clampf(top, 0.f, (float)H); *y1 = (int)clampf(bot + 1.0f, 0.f, (float)H);
  return *y1 > *y0;
}

#define MAXPT 40
typedef struct { float x, y; } pt_t;
static void fill_poly(const pt_t* p, int n, rgb_t c) {        // even-odd
  if (n < 3 || n > MAXPT) return;
  float top = p[0].y, bot = p[0].y;
  for (int i = 1; i < n; i++) { if (p[i].y < top) top = p[i].y; if (p[i].y > bot) bot = p[i].y; }
  int y0, y1; if (!rows(top, bot, &y0, &y1)) return;
  const ink_t ink = ink_of(c);
  float slope[MAXPT];                          // of the edge that ends at point i
  for (int i = 0, j = n - 1; i < n; j = i++) { const float h = p[j].y - p[i].y; slope[i] = fabsf(h) > 1e-6f ? (p[j].x - p[i].x) / h : 0.f; }
  for (int y = y0; y < y1; y++) {
    row_begin();
    for (int s = 0; s < SUB; s++) {
      const float yy = (float)y + ((float)s + 0.5f) / SUB;
      float x[MAXPT]; int k = 0;
      for (int i = 0, j = n - 1; i < n; j = i++) {
        if ((p[i].y > yy) == (p[j].y > yy)) continue;
        const float v = p[i].x + (yy - p[i].y) * slope[i];
        int m = k++; while (m > 0 && x[m - 1] > v) { x[m] = x[m - 1]; m--; }
        x[m] = v;
      }
      for (int i = 0; i + 1 < k; i += 2) row_span(x[i], x[i + 1]);
    }
    row_end(y, &ink);
  }
}
static void fill_oval(float cx, float cy, float rx, float ry, float sn, float cs, rgb_t c) {   // sn, cs: its tilt
  if (!(rx > 0.05f) || !(ry > 0.05f)) return;
  const float ix = 1.0f / (rx * rx), iy = 1.0f / (ry * ry);
  const float A = cs * cs * ix + sn * sn * iy, B = sn * cs * (ix - iy), C = sn * sn * ix + cs * cs * iy;
  const float h = sqrtf(rx * rx * sn * sn + ry * ry * cs * cs), ia = 1.0f / A;
  int y0, y1; if (!rows(cy - h, cy + h, &y0, &y1)) return;
  const ink_t ink = ink_of(c);
  for (int y = y0; y < y1; y++) {
    row_begin();
    for (int s = 0; s < SUB; s++) {
      const float d = (float)y + ((float)s + 0.5f) / SUB - cy, q = B * B * d * d - A * (C * d * d - 1.0f);
      if (!(q > 0.f)) continue;
      const float r = sqrtf(q) * ia, m = cx - B * d * ia;
      row_span(m - r, m + r);
    }
    row_end(y, &ink);
  }
}
static void fill_dot(float cx, float cy, float r, rgb_t c) { fill_oval(cx, cy, r, r, 0.f, 1.f, c); }
static void line(pt_t a, pt_t b, float w, rgb_t c) {
  const float dx = b.x - a.x, dy = b.y - a.y, l = sqrtf(dx * dx + dy * dy);
  if (!(l > 0.01f)) return;
  const float nx = -dy / l * w * 0.5f, ny = dx / l * w * 0.5f;
  const pt_t q[4] = {{a.x + nx, a.y + ny}, {b.x + nx, b.y + ny}, {b.x - nx, b.y - ny}, {a.x - nx, a.y - ny}};
  fill_poly(q, 4, c);
}
static void stroke(const pt_t* p, int n, float w, bool round, rgb_t c) {
  for (int i = 0; i + 1 < n; i++) line(p[i], p[i + 1], w, c);
  for (int i = round ? 0 : 1; i < (round ? n : n - 1); i++) fill_dot(p[i].x, p[i].y, w * 0.5f, c);
}
static int quad(pt_t* out, pt_t a, pt_t k, pt_t b, int n) {   // n points of a quadratic curve, both ends included
  for (int i = 0; i < n; i++) {
    const float t = (float)i / (float)(n - 1), u = 1.0f - t;
    out[i] = (pt_t){u * u * a.x + 2.f * u * t * k.x + t * t * b.x, u * u * a.y + 2.f * u * t * k.y + t * t * b.y};
  }
  return n;
}

// a soft round glow: strongest in the middle, nothing at radius r (at most 20). a = 0..1 in the middle
static void glow(float cx, float cy, float r, rgb_t c, float a) {
  int y0, y1;
  if (!rows(cy - r, cy + r, &y0, &y1)) return;
  const ink_t ink = ink_of(c);
  const float top = clampf(a, 0.f, 1.f) * 32.0f, ir = 1.0f / (r * r);
  uint8_t fall[64];                            // how strong it is at (distance / r)^2 = 0 .. 1
  for (int i = 0; i < 64; i++) { const float f = 1.0f - ((float)i + .5f) * (1.0f / 64.0f); fall[i] = (uint8_t)(top * f * f + .5f); }
  for (int y = y0; y < y1; y++) {
    const float dy = (float)y + 0.5f - cy, w2 = r * r - dy * dy;
    if (!(w2 > 0.f)) continue;
    const float w = sqrtf(w2);
    const int x0 = (int)clampf(cx - w, 0.f, (float)W), x1 = (int)clampf(cx + w, 0.f, (float)W);
    // (distance / r)^2 in 1/65536, stepped along the row
    const float dx = (float)x0 + 0.5f - cx;
    int d = (int)((dx * dx + dy * dy) * ir * 65536.f), step = (int)((2.f * dx + 1.f) * ir * 65536.f);
    const int step2 = (int)(2.f * ir * 65536.f);
    px_t* q = (px_t*)(void*)s_fb + y * W + x0;
    for (int x = x0; x < x1; x++, q++) {
      if ((unsigned)d < 65536u) blend(q, &ink, fall[d >> 10]);
      d += step; step += step2;
    }
  }
}

// ── the moving parts ──
typedef struct { float s, l; } voice_t;                       // chord note above the root (semitones), how present 0..1
typedef struct { float y, from, to, k; int wire; } perch_t;   // hopping from wire to wire
static struct {
  bool ok;                                                    // tables and flakes are set up
  float v, m, l, on;                                          // vowel 0..4, pitch (MIDI note), loudness 0..1, new-note flash
  float raw_m;                                                // pitch before smoothing
  voice_t h[BIRDS];
  perch_t p[BIRDS];
  int note; const int8_t* chord; uint32_t onsets; bool first;
  uint32_t ph34, ph9, ph40, ph7, ph1;                         // phases: 34, 9, 40, 7 and 1 radians a second
  struct { float x, y, r; } f[FLAKES];
} S;

static const struct { char name[5]; int8_t st[3]; } kChords[] = {   // voice.cpp kChord / kChordName, to the semitone
  {"OCT", {0, 12, 12}}, {"5", {7, 7, 12}}, {"sus4", {5, 7, 12}}, {"m", {3, 7, 12}}, {"m7", {3, 7, 10}}, {"m9", {3, 10, 14}},
  {"m11", {3, 10, 17}}, {"69", {2, 9, 16}}, {"M9", {4, 11, 14}}, {"M7", {4, 7, 11}}, {"M", {4, 7, 12}},
};
static const int8_t* chord_of(const char* s) {                // NULL = one voice
  if (s) for (unsigned i = 0; i < sizeof kChords / sizeof kChords[0]; i++) if (!strncmp(s, kChords[i].name, sizeof kChords[i].name)) return kChords[i].st;
  return NULL;
}

float li_vowel_from_knob(float k, bool cv) {
  k = clampf(k, 0.f, 1.f);
  if (cv) return clampf(k / 0.92f, 0.f, 1.f) * 4.0f;
  return k < 0.60f ? k / 0.60f * 4.0f : 0.f;
}

// Which wire: one per octave, C to B, the outer wires taking whatever is beyond them. The line between two wires is
// half way between B and C, and a bird must be a quarter of a semitone past it, so a CV a few cents off never makes it flutter.
static int wire_for(float m, int cur) {
  const float o = (m - 23.5f) * (1.0f / 12.0f);
  if (cur >= 0 && o > (float)cur - 0.02f && o < (float)cur + 1.02f) return cur;
  return (int)clampf(o, 0.f, (float)(WIRES - 1));
}
static float wire_y(int i, float x) {
  return 200.f - (float)i * 34.f + s_arc[(int)clampf(x + .5f, 0.f, (float)W)] * 12.f;
}
static float bird_x(int i) { return 38.f + (float)i * 55.f; }

static void setup(void) {
  for (int i = 0; i <= 256; i++) s_sin[i] = sinf((float)i * (2.0f * PI_F / 256.0f));
  for (int i = 0; i <= W; i++) s_arc[i] = sinf((float)i * (PI_F / (float)W));
  for (int i = 0; i < FLAKES; i++) { S.f[i].x = (float)(i * 71 % W); S.f[i].y = (float)(i * 53 % H); S.f[i].r = 1.0f + (float)(i % 3) * 0.6f; }
  S.ok = true;
}
void li_reset(void) {
  memset(&S, 0, sizeof S);
  setup();
  S.m = S.raw_m = 60.f; S.note = 60; S.first = true;
  S.h[0].l = 1.0f;
  for (int i = 0; i < BIRDS; i++) { S.p[i].wire = -1; S.p[i].k = 1.0f; }
}

void li_step(const li_input_t* in, uint32_t ms) {
  if (!S.ok) li_reset();
  if (ms > 100u) ms = 100u;
  // 2^32 / 2 pi / 1000 = 683565.3 a millisecond for one radian a second
  S.ph34 += ms * 23241220u; S.ph9 += ms * 6152088u; S.ph40 += ms * 27342612u; S.ph7 += ms * 4784957u; S.ph1 += ms * 683565u;

  const float hz = clampf(in->pitch_hz, 20.f, 8000.f);
  S.raw_m = 69.f + 12.f * log2f(hz * (1.0f / 440.f));
  const int8_t* ch = chord_of(in->chord);
  // her level sits at 0.03 to 0.13 depending on the voice; the root lifts the soft voices, so every one of them opens
  // its beak and lights the bulbs, and silence still reads as silence
  const float lt = clampf((sqrtf(clampf(in->level, 0.f, 1.f) * 9.0f) - 0.05f) * (1.0f / 0.95f), 0.f, 1.f);
  // a new note: a gate or clock note, another chord, or the pitch reaching another semitone
  const bool moved = fabsf(S.raw_m - (float)S.note) > 0.6f;
  if (moved) S.note = (int)floorf(S.raw_m + 0.5f);
  if (!S.first && (moved || ch != S.chord || in->onsets != S.onsets)) S.on = 1.0f;
  if (S.first) S.m = S.raw_m;
  S.chord = ch; S.onsets = in->onsets; S.first = false;

  S.v += (clampf(in->vowel, 0.f, 4.f) - S.v) * 0.22f;
  S.m += (S.raw_m - S.m) * 0.35f;
  S.l += (lt - S.l) * 0.28f;
  S.on *= 0.84f;
  for (int i = 1; i < BIRDS; i++) {
    if (ch) S.h[i].s += ((float)ch[i - 1] - S.h[i].s) * 0.4f;
    S.h[i].l += ((ch ? 1.0f : 0.f) - S.h[i].l) * 0.12f;
  }
  for (int i = 0; i < BIRDS; i++) {                           // the target note decides the wire, so a bird hops once
    perch_t* p = &S.p[i];
    const float m = S.raw_m + (i && ch ? (float)ch[i - 1] : i ? S.h[i].s : 0.f);
    const int w = wire_for(m, p->wire);
    if (p->wire < 0) { p->y = p->from = p->to = wire_y(w, bird_x(i)); p->k = 1.0f; }
    else if (w != p->wire) { p->from = p->y; p->to = wire_y(w, bird_x(i)); p->k = 0.f; }
    p->wire = w;
    p->k = p->k + 0.14f > 1.0f ? 1.0f : p->k + 0.14f;
    p->y = p->k < 1.0f ? mixf(p->from, p->to, p->k) - sin_r(p->k * PI_F) * 18.f : p->to;   // a hop goes up and over
  }
  for (int i = 0; i < FLAKES; i++) {
    float x = S.f[i].x + sin_t(S.ph1 + (uint32_t)i * 683565276u) * 0.4f, y = S.f[i].y + (0.4f + S.l * 0.8f) * S.f[i].r;
    if (y > (float)H) { y -= (float)H + 3.0f; x += 77.f; }     // keeps what it fell past the edge: flakes never bunch up
    if (x >= (float)W) x -= (float)W;
    if (x < 0.f) x += (float)W;
    S.f[i].x = x; S.f[i].y = y;
  }
}
int li_wire_of(int i) { return S.p[i].wire; }
float li_bird_shown(int i) { return S.h[i].l; }
float li_bird_y(int i) { return S.p[i].y; }
float li_flake_y(int i) { return i >= 0 && i < FLAKES ? S.f[i].y : NAN; }

// ── colours that follow the vowel ──
static float vow(const float t[5]) { const int i = S.v >= 3.0f ? 3 : (int)S.v; return mixf(t[i], t[i + 1], S.v - (float)i); }
static rgb_t mix_rgb(rgb_t a, rgb_t b, float f) {
  return (rgb_t){(uint8_t)(mixf(a.r, b.r, f) + 0.5f), (uint8_t)(mixf(a.g, b.g, f) + 0.5f), (uint8_t)(mixf(a.b, b.b, f) + 0.5f)};
}
static rgb_t vow_rgb(const uint32_t t[5]) { const int i = S.v >= 3.0f ? 3 : (int)S.v; return mix_rgb(RGB(t[i]), RGB(t[i + 1]), S.v - (float)i); }

// ── a bird, drawn in its own coordinates (feet at 0,0) through a move, a turn and a scale ──
typedef struct { float a, b, e, f, z; } xf_t;                 // x' = a x - b y + e, y' = b x + a y + f; z = scale
static xf_t xf_move(xf_t t, float x, float y) { t.e += t.a * x - t.b * y; t.f += t.b * x + t.a * y; return t; }
static xf_t xf_turn(xf_t t, float r) {
  const float s = sin_r(r), c = cos_r(r), a = t.a * c - t.b * s, b = t.b * c + t.a * s;
  t.a = a; t.b = b; return t;
}
static pt_t at(const xf_t* t, float x, float y) { return (pt_t){t->a * x - t->b * y + t->e, t->b * x + t->a * y + t->f}; }
static void x_oval(const xf_t* t, float x, float y, float rx, float ry, float r, rgb_t c) {
  const xf_t u = xf_turn(*t, r); const pt_t p = at(t, x, y);
  fill_oval(p.x, p.y, rx * t->z, ry * t->z, u.b / t->z, u.a / t->z, c);
}
static void x_poly(const xf_t* t, const float* xy, int n, rgb_t c) {
  pt_t p[8];
  if (n > 8) return;
  for (int i = 0; i < n; i++) p[i] = at(t, xy[2 * i], xy[2 * i + 1]);
  fill_poly(p, n, c);
}
typedef struct { uint32_t body, belly, wing, scarf; } bird_t;
static const bird_t kBird[BIRDS] = {
  {0xe2573b, 0xffe9cf, 0x9c2f22, 0x4aa38c}, {0x4d8fd0, 0xe6f2f8, 0x2c639c, 0xf0b93f},
  {0xf0b93f, 0xfff1c4, 0xb27d12, 0xd8436a}, {0xf1ece4, 0xffffff, 0xb9b2c6, 0xd8492f}};
static void draw_bird(const bird_t* k, float x, float y, float z, float m, bool flying) {
  static const float open[5] = {1.f, .7f, .32f, .8f, .4f}, wide[5] = {1.f, 1.12f, 1.3f, .85f, .7f};
  const float op = vow(open) * clampf(S.l * 1.6f, 0.f, 1.f), wd = vow(wide), high = clampf((m - 24.f) / 60.f, 0.f, 1.f);
  const rgb_t body = RGB(k->body), belly = RGB(k->belly), wing = RGB(k->wing), ink = RGB(0x1d1626), leg = RGB(0x0f1030);
  const xf_t t = {z, 0.f, x, y, z};
  line(at(&t, -3, -6), at(&t, -3, 1), 2.f * z, leg); line(at(&t, 4, -6), at(&t, 4, 1), 2.f * z, leg);
  static const float tail[8] = {-10, -17, -31, -4, -26, 2, -5, -7};
  x_poly(&t, tail, 4, wing);
  x_oval(&t, 0, -18, 17, 15.f * (1.f + S.l * .06f), -.3f, body);
  x_oval(&t, 6, -14, 11, 10, -.3f, belly);
  // head: tips back on high notes
  const xf_t hd = xf_turn(xf_move(t, 9, -32), .1f - high * .55f * clampf(S.l * 2.f, 0.f, 1.f));
  x_oval(&hd, 0, 0, 12, 12, 0, body); x_oval(&hd, 5, 4, 6, 5, 0, belly);
  const xf_t bk = xf_move(hd, 10, 1);
  const float bz = 10.5f, half = op * .6f;                    // the beak: two halves, each turned by `half`
  if (op > .08f) {
    const float c = cos_r(half), s = sin_r(half);
    const float mouth[8] = {0, -bz * .3f, bz * wd * .75f * c, -bz * wd * .6f * s, bz * wd * .7f * c, bz * wd * .6f * s, 0, bz * .3f};
    x_poly(&bk, mouth, 4, RGB(0x7c1f2e));
  }
  for (int d = -1; d <= 1; d += 2) {
    const xf_t b = xf_turn(bk, (float)d * half);
    const float jaw[6] = {-bz * .12f, (float)d * bz * .42f, bz * wd * (d < 0 ? 1.12f : .95f), (float)d * bz * .02f, -bz * .12f, -(float)d * bz * .1f};
    x_poly(&b, jaw, 3, d < 0 ? RGB(0xffbf3a) : RGB(0xe8932a));
  }
  if (S.l > .06f) { x_oval(&hd, 3.5f, -3, 3, 3, 0, ink); x_oval(&hd, 4.4f, -4.05f, 1.02f, 1.02f, 0, RGB(0xffffff)); }
  else {                                                      // quiet: eyes closed
    pt_t e[6];
    for (int i = 0; i < 6; i++) { const float r = .3f + (float)i * .5f; e[i] = at(&hd, 3.5f + 3.f * cos_r(r), -3.9f + 3.f * sin_r(r)); }
    stroke(e, 6, 1.4f * z, false, ink);
  }
  pt_t sc[6];
  const rgb_t scarf = RGB(k->scarf);
  quad(sc, at(&t, -4, -27), at(&t, 5, -19), at(&t, 15, -25), 6);
  stroke(sc, 6, 5.f * z, true, scarf);
  const pt_t end[2] = {at(&t, -3, -26), at(&t, -12.f - S.l * 5.f, -21.f + sin_t(S.ph7) * 3.f * S.l)};
  stroke(end, 2, 5.f * z, true, scarf);
  const xf_t wg = xf_turn(xf_move(t, -4, -21), .35f + (flying ? sin_t(S.ph40) * .9f : 0.f));
  x_oval(&wg, -6, 2, 13, 7, .25f, wing);
}

// ── the picture ──
void li_background(uint8_t* bg) {
  if (!S.ok) li_reset();
  s_fb = bg;
  const rgb_t a = RGB(0x1c1f4a), b = RGB(0x574a86);
  for (int y = 0; y < H; y++) {
    const float f = ((float)y + .5f) / (float)H;
    const int r = (int)(mixf(a.r, b.r, f) * (31 * 16 / 255.f)), g = (int)(mixf(a.g, b.g, f) * (63 * 16 / 255.f)), bl = (int)(mixf(a.b, b.b, f) * (31 * 16 / 255.f));
    for (int x = 0; x < W; x++) {                             // dithered: 16-bit colour alone shows bands in a dark sky
      const int d = kBayer[y & 3][x & 3];
      ((px_t*)(void*)bg)[y * W + x] = __builtin_bswap16((uint16_t)(((r + d) >> 4) << 11 | ((g + d) >> 4) << 5 | ((bl + d) >> 4)));
    }
  }
  static const pt_t hill[2][5] = {{{0, 216}, {60, 196}, {130, 214}, {190, 226}, {240, 206}}, {{0, 230}, {90, 214}, {160, 229}, {210, 236}, {240, 226}}};
  for (int i = 0; i < 2; i++) {
    pt_t p[MAXPT];
    int n = quad(p, hill[i][0], hill[i][1], hill[i][2], 18);
    n += quad(p + n, hill[i][2], hill[i][3], hill[i][4], 18);
    p[n++] = (pt_t){W, H}; p[n++] = (pt_t){0, H};
    fill_poly(p, n, i ? RGB(0xe9ecfb) : RGB(0x8f8fc4));
  }
  static const float tree[3][3] = {{24, 222, 1}, {48, 226, .7f}, {214, 224, 1.1f}};
  for (int i = 0; i < 3; i++) for (int j = 0; j < 3; j++) {
    const float x = tree[i][0], y = tree[i][1], k = tree[i][2], jf = (float)j;
    const pt_t p[3] = {{x - 14 * k + jf * 3 * k, y - jf * 10 * k}, {x, y - (18 + jf * 10) * k}, {x + 14 * k - jf * 3 * k, y - jf * 10 * k}};
    fill_poly(p, 3, j % 2 ? RGB(0x27406b) : RGB(0x213560));
  }
}

static float shake(int x, bool on) {           // a wire that is being sung on hums
  if (!on) return 0.f;
  return sin_t((uint32_t)x * 85445660u + S.ph34) * s_arc[x] * (S.l * 1.5f + S.on * 2.f);   // sin(x / 8 + 34 t)
}
static void poll(void) { if (s_poll) s_poll(); }
static void copy_frame(uint8_t* to, const uint8_t* from) {    // (the small C library's memcpy goes a byte at a time)
  typedef struct { uint32_t w[8]; } __attribute__((may_alias)) block_t;
  block_t* a = (block_t*)(void*)to; const block_t* b = (const block_t*)(const void*)from;
  for (unsigned i = 0; i < LI_FRAME_BYTES / sizeof(block_t); i += 4) { a[i] = b[i]; a[i + 1] = b[i + 1]; a[i + 2] = b[i + 2]; a[i + 3] = b[i + 3]; }
}

void li_draw(uint8_t* fb, const uint8_t* bg, void (*p)(void)) {
  if (!S.ok) li_reset();
  static const uint32_t c1[5] = {0xff6b4a, 0xff8fab, 0x5ee0c8, 0xc79bff, 0x6fa8ff}, c2[5] = {0xffd166, 0xffe3a3, 0xe6fff2, 0xffd1e8, 0xcfe3ff};
  s_fb = fb; s_poll = p;
  copy_frame(fb, bg);
  poll();
  bool lit[WIRES] = {false};
  for (int i = 0; i < BIRDS; i++) if (S.h[i].l > .3f) lit[S.p[i].wire < 0 ? 0 : S.p[i].wire] = true;
  const rgb_t ca = vow_rgb(c1), cb = vow_rgb(c2), dark = RGB(0x0f1030), glass = RGB(0x2b2d5e);
  const ink_t wire = ink_of(dark);
  for (int i = 0; i < WIRES; i++) {
    for (int x = 0; x < W; x++) {                             // the wire, 2 px thick, straight into each column
      const float y = clampf(wire_y(i, (float)x) + shake(x, lit[i]) - 1.0f, 0.f, H - 3.f);
      const int y0 = (int)y; const uint32_t f = (uint32_t)((y - (float)y0) * 32.f);
      px_t* q = (px_t*)(void*)fb + y0 * W + x;
      blend(q, &wire, 32u - f); q[W] = wire.solid; blend(q + W * 2, &wire, f);
    }
    poll();
    for (int j = 0; j < BULBS; j++) {
      const int x = 14 + j * 30 + (i % 2) * 8;
      const float y = wire_y(i, (float)x) + 7.f + shake(x, lit[i]);
      const rgb_t c = j % 2 ? ca : cb;
      const float b = lit[i] ? clampf(.25f + S.l * (.75f + .25f * sin_t(S.ph9 + (uint32_t)j * 1367130551u)) + S.on * .3f, 0.f, 1.f) : .16f;
      if (lit[i]) glow((float)x, y, 17.f, c, .5f * b);
      for (int r = 0, y0 = (int)clampf(y - 6.5f, 0.f, H - 4.f); r < 4; r++) {   // its cap, 3 px wide
        px_t* q = (px_t*)(void*)fb + (y0 + r) * W + x;                          // (14 <= x <= 232)
        blend(q - 2, &wire, 16); q[-1] = q[0] = wire.solid; blend(q + 1, &wire, 16);
      }
      fill_oval((float)x, y, 3.6f, 4.8f, 0.f, 1.f, mix_rgb(glass, c, mixf(.35f, 1.f, b)));
    }
    poll();
  }
  for (int i = 0; i < FLAKES; i++) fill_dot(S.f[i].x, S.f[i].y, S.f[i].r * .8f, RGB(0xffffff));
  poll();
  for (int i = 0; i < BIRDS; i++) {
    const float l = S.h[i].l, away = 1.0f - l, m = S.m + (i ? S.h[i].s : 0.f);
    if (l < .02f) continue;
    const perch_t* q = &S.p[i];
    draw_bird(&kBird[i], bird_x(i) + away * 180.f, q->y - away * 110.f, mixf(1.22f, .92f, clampf((m - 24.f) / 60.f, 0.f, 1.f)), m, q->k < 1.0f || away > .05f);
    poll();
  }
}

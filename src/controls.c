// Controls: the four knobs (each summed with its CV jack in hardware), V/OCT, GATE and CLOCK go to the voice; the SHH
// button and the menu it opens when held (menu.c), with its glide / vibrato edit; the CHAT/PERF lever decides whether she sings.
#include "app.h"

bool boot_hold = false;               // SHH was held at power-on: the button is ignored until it is released
float g_knob[5];                      // knob + CV readings 0..1, for the knob labels

// ── controls: ADC + jacks -> voice. Called from the main loop AND from inside lcd_flush (via usb_poll),
//    so a screen redraw never freezes the knobs. ──
// glide mode = the menu is open: hold SHH 2 s (light blinks) -> PITCH sets the glide, or tap through its steps.
//   PITCH is frozen while in glide mode and after it, until the knob is turned back past its old spot (pickup).
//   A knob with its CV jack patched stays live instead: knob and CV are summed, so it cannot be used to edit.
//   A cable going in or out moves the reading like a hand would: the edit ignores it, and starts again from there.
menu_t menu;
#define GLIDE_MOVE        0.02f     // knob must move this far from where it was before glide follows it
bool  glide_mode = false;
static bool  glide_moved = false;
float glide_x = 0.5f;        // 0..1 knob scale; noon = default 60 ms
static float glide_ref = 0.f;       // PITCH reading when glide mode started
bool  pitch_hold = false;    // PITCH frozen (glide mode, then pickup)
static float pitch_held = 0.f;
static float pitch_raw = 0.f;       // last mapped PITCH reading (0..1)
float glide_ms_from_x(float x) { return x < 0.04f ? 0.f : 240.f * x * x; }   // 0 -> off (2 ms floor), noon 60, full 240
// vibrato: in the same mode, VOICE sets her vibrato depth (VOICE is frozen meanwhile, then picks up like PITCH).
float vib_x = 0.5f;          // 0..1 knob scale; noon = the default 12 cents
static float vib_ref = 0.f;
static bool  vib_moved = false;
static bool  voice_hold = false;    // VOICE frozen (vibrato edit, then pickup)
static float voice_held = 0.f;
static float voice_raw = 0.f;
int   edit_last = 0;         // 0 = glide, 1 = vibrato: what the light and the screen show
float vib_cents_from_x(float x) { return x < 0.04f ? 0.f : 48.f * x * x; }   // 0 -> off, noon 12, full 48 cents

void glide_set(float x) { glide_x = x; edit_last = 0; voice_set_glide(glide_ms_from_x(x)); }
void vibrato_set(float x) { vib_x = x; edit_last = 1; voice_set_vibrato(vib_cents_from_x(x)); }
// a tap in the menu: the next step (both go with the square of x), and the knob is out until it moves again
static float next_step(float x) {
  static const float step[5] = {.25f, .3536f, .5f, .7071f, 1.f};   // 1/16, 1/8, 1/4 (the default), 1/2, all of the range
  for (int i = 0; i < 5; i++) if (step[i] > x + .005f) return step[i];
  return 0.f;
}
void glide_step(void) { glide_set(next_step(glide_x)); glide_moved = false; glide_ref = pitch_raw; }
void vib_step(void) { vibrato_set(next_step(vib_x)); vib_moved = false; vib_ref = voice_raw; }

#define KNOB_LO 0.02f
#define KNOB_HI 0.98f
// Rack power. On USB power alone the digital side runs (updates, the card as a drive), but the analog section is off:
// its op-amps run on the rack's +-12 V. Then every knob channel sits a few counts above zero whatever the knob says and
// V/OCT floats high. With rack power a knob turned fully left reads exactly 0, and an unpatched V/OCT reads ~2,600.
// The board has no sense line for +-12 V, so this pattern is the test: all four knob channels in NOPWR_KNOB_LO..HI
// and V/OCT above NOPWR_VOCT for 1.5 s. One reading outside clears it at once.
#define NOPWR_KNOB_LO   8u
#define NOPWR_KNOB_HI 800u
#define NOPWR_VOCT   3800u
#define NOPWR_MS     1500u
static bool nopwr = false;
static uint32_t nopwr_since = 0;
static void rack_power_track(uint32_t now) {
  bool look = st.adc[4] > NOPWR_VOCT;
  for (int i = 0; i < 4 && look; i++) look = st.adc[i] >= NOPWR_KNOB_LO && st.adc[i] <= NOPWR_KNOB_HI;
  if (!look) { nopwr = false; nopwr_since = 0; return; }
  if (!nopwr_since) nopwr_since = now | 1u;
  else if (now - nopwr_since >= NOPWR_MS) nopwr = true;
}
bool rack_power_missing(void) { return nopwr; }

#define CABLE_MS 100u                 // a reading has settled this long after its cable went in or out
typedef struct {
  uint32_t bit; float* x; void (*set)(float);     // the CV jack; the setting its knob edits
  bool* hold; float* held; bool* moved; float* ref;
  bool was, settling; uint32_t t;
  float x_new, x_old; uint32_t x_t;               // the setting now to 100 ms ago, and 100 to 200 ms ago
} cable_t;
static cable_t cab_pitch = {JACK_PITCH_CV, &glide_x, glide_set, &pitch_hold, &pitch_held, &glide_moved, &glide_ref};
static cable_t cab_voice = {JACK_VOICE_CV, &vib_x, vibrato_set, &voice_hold, &voice_held, &vib_moved, &vib_ref};
static void cable_track(cable_t* c, float k, uint32_t now) {
  const bool in = (st.jacks & c->bit) != 0;
  if (in != c->was) {
    // the plug's tip can touch before the jack's switch opens: what the reading did to the setting until now is undone
    if (glide_mode && *c->moved && *c->x != c->x_old) c->set(c->x_old);
    c->was = in; c->t = now; c->settling = true;
    if (in) *c->hold = false;                                    // in: the CV is live at once
  }
  if (now - c->x_t >= CABLE_MS) { c->x_t = now; c->x_old = c->x_new; c->x_new = *c->x; }
  if (!c->settling) return;
  *c->moved = false; *c->ref = k; c->x_old = c->x_new = *c->x;
  if (now - c->t < CABLE_MS) return;
  c->settling = false;
  if (glide_mode && !in && !*c->hold) { *c->hold = true; *c->held = k; }   // out: the knob edits again
}

static uint32_t t_ctl;
void controls_poll(void) {
  uint32_t now = HAL_GetTick();
  if (now == t_ctl) return;                       // at most once per ms
  t_ctl = now;
  adc_poll();
  inputs_poll();
  float k[5];
  // the 9 mm knob pots only change output over ~240 of their 300 degrees (Nov 2 bench), and some pots never
  // quite reach 0 / full scale (residual resistance). Map the four knob channels (knob + attenuverted CV) from
  // KNOB_LO..KNOB_HI to 0..1 so both ends of every range - first/last voice, chord OFF, VOWEL RAW, PITCH extremes -
  // are always reached. V/OCT (channel 4) stays exact.
  for (int i = 0; i < 5; i++) {
    float x = st.adc[i] * (1.0f / 65535.0f);
    if (i < 4) { x = (x - KNOB_LO) * (1.0f / (KNOB_HI - KNOB_LO)); if (x < 0.f) x = 0.f; if (x > 1.f) x = 1.f; }
    k[i] = x;
  }
  rack_power_track(now);
  // glide mode and PITCH pickup
  for (int i = 0; i < 5; i++) g_knob[i] = k[i];
  const float prev_raw = pitch_raw;
  pitch_raw = k[1];
  cable_track(&cab_pitch, k[1], now);
  if (glide_mode) {
    if (!(st.jacks & JACK_PITCH_CV)) {
      if (!glide_moved && fabsf(k[1] - glide_ref) > GLIDE_MOVE) glide_moved = true;
      if (glide_moved && fabsf(k[1] - glide_x) > 0.004f) { glide_set(k[1]); menu_point(&menu, option_row(OPT_GLIDE), now); }
    }
  } else if (pitch_hold) {
    if (fabsf(k[1] - pitch_held) < 0.015f ||                        // knob is back at the frozen pitch,
        (prev_raw - pitch_held) * (k[1] - pitch_held) < 0.f)         // or swept past it between two reads
      pitch_hold = false;                                            // -> hand PITCH back
  }
  if (pitch_hold) k[1] = pitch_held;
  const float prev_vraw = voice_raw;   // VOICE sets vibrato in the same mode
  voice_raw = k[2];
  cable_track(&cab_voice, k[2], now);
  if (glide_mode) {
    if (!(st.jacks & JACK_VOICE_CV)) {
      if (!vib_moved && fabsf(k[2] - vib_ref) > GLIDE_MOVE) vib_moved = true;
      if (vib_moved && fabsf(k[2] - vib_x) > 0.004f) { vibrato_set(k[2]); menu_point(&menu, option_row(OPT_VIB), now); }
    }
  } else if (voice_hold) {
    if (fabsf(k[2] - voice_held) < 0.015f || (prev_vraw - voice_held) * (k[2] - voice_held) < 0.f) voice_hold = false;
  }
  if (voice_hold) k[2] = voice_held;
  voice_set_controls(k, st.jacks);
}
void usb_poll(void) { tud_task(); controls_poll(); }

// ── panel state ──
bool shushed = false;                      // SHH latch: comes up OFF
bool lcd_dirty_mode = true;
int menu_screen = -1;                      // a screen mode chosen in the menu, waiting for the main loop

void panel_logic(void) {
  // SHH: a tap toggles the latch on RELEASE. Held 2 s -> the menu (no toggle), where taps and holds work the menu only.
  const uint32_t now = HAL_GetTick();
  const bool was_down = menu.down;
  menu_ev_t e = ME_NONE;
  if (boot_hold) menu_swallow(&menu, st.shh, now);               // the power-on hold picks the screen mode
  else e = menu_button(&menu, &menu_def, st.shh, now, msc_owner() == MSC_YUNA, scr_mode);
  if (menu.open && menu.down && !was_down) {                     // a press: the knobs are out until one is really turned again
    glide_moved = vib_moved = false; glide_ref = pitch_raw; vib_ref = voice_raw;
  }
  if (e == ME_MUTE) { shushed = !shushed; lcd_dirty_mode = true; }
  else if (e == ME_OPEN) {
    glide_moved = vib_moved = false; edit_last = 0;
    glide_ref = pitch_raw; vib_ref = voice_raw;
    if (!pitch_hold && !(st.jacks & JACK_PITCH_CV)) { pitch_hold = true; pitch_held = pitch_raw; }
    if (!voice_hold && !(st.jacks & JACK_VOICE_CV)) { voice_hold = true; voice_held = voice_raw; }
  }
  else if (e == ME_STEP) option_step(menu.item);
  else if (e == ME_SCREEN) menu_screen = menu.row;               // the main loop changes the screen (menu_step)
  glide_mode = menu.open;
  bool led = shushed;
  if (glide_mode) {                                // blink: slow at none, faster with more (whichever was turned last)
    const uint32_t half = 450u - (uint32_t)(380.f * (edit_last ? vib_x : glide_x));
    led = ((now / half) & 1u) != 0;
  }
  HAL_GPIO_WritePin(SHH_LED_PORT, SHH_LED_PIN, led ? GPIO_PIN_SET : GPIO_PIN_RESET);
  const bool perf = st.chatperf;                  // lever to GND = PERF (confirmed on board 1, Oct 31)
  const bool sing_only = scr_mode >= SCR_DISPLAY || (card_checked && !face.ok && msc_owner() != MSC_HOST);   // no face, no lines: she sings (not while the card is lent to a computer)
  voice_set_mode((perf || sing_only) && !shushed);
  reel_set_audible(!perf && !shushed && !sing_only);   // CHAT: the reel's own lines are heard; PERF: she sings instead
}

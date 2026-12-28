// Babble: a made-up language, spoken or sung. Speech by rule in the style of D. H. Klatt, "Software for a cascade/parallel
// formant synthesizer" (1980); own code, with formant targets close to the values published there.
//   Speaker  turns one syllable into short segments (closure, burst, breath, vowel ...) and glides the mouth between them
//   Babble   invents the syllables: 14 fixed words, put together into phrases with stress, pauses and a tune. The same
//            words sound different in each of six dialects, and between two dialects a word belongs to one or the other.
// It only decides where the mouth is, once a millisecond; voice.cpp makes the sound. No HAL, no strings, no allocation and
// no unbounded loop (it runs in the audio interrupt), so tests/babble_test.cpp compiles it on the host.
#pragma once
#include <stdint.h>
#include <stddef.h>
#include <math.h>

namespace babble {

// ---- sounds. The order matters: the ranges are used below ----
enum : uint8_t { NONE = 0,
    IY, IH, EY, EH, AE, AA, AO, OW, UW, UH, AH, AX, ER, AY, AW, OY,      // vowels: bee bit bay bet bat bah law go too book but a(bout) bird by cow boy
    L, R, W, Y, M, N, NG, RR, HH,                                         // RR = rolled R, HH = h
    B, D, G, P, T, K, V, DH, Z, F, TH, S, SH, JH, CH, NSOUND };           // DH = th(is), TH = th(in), JH = j
static inline bool IsStop(int p){ return p >= B && p <= K; }
static inline bool Voiceless(int p){ return (p >= P && p <= K) || (p >= F && p <= SH) || p == CH || p == HH; }

struct Vowel { float a[3], b[3], bw[3], ms; };                            // formants at the start and the end (Hz), bandwidths, length when stressed
static const Vowel kVow[OY + 1] = { {},
    {{300,2100,2960},{285,2180,3000},{55,110,220},170}, {{400,1850,2570},{430,1750,2580},{55,100,140},130},    // IY IH
    {{480,1780,2520},{330,2080,2650},{65,100,180},190}, {{550,1720,2500},{590,1620,2510},{60,90,180},145},     // EY EH
    {{640,1700,2430},{660,1560,2450},{70,120,240},210}, {{710,1180,2600},{710,1200,2600},{100,80,160},200},    // AE AA
    {{590,920,2570},{600,960,2590},{85,90,110},210},    {{540,1050,2300},{400,820,2280},{75,75,100},200},      // AO OW
    {{340,1300,2280},{315,1050,2230},{60,90,130},175},  {{450,1100,2350},{470,1150,2370},{70,95,110},130},     // UW UH
    {{620,1220,2550},{610,1220,2550},{75,75,140},135},  {{500,1450,2500},{500,1450,2500},{75,95,150},75},      // AH AX
    {{470,1280,1580},{440,1310,1600},{85,75,110},180},  {{680,1180,2550},{380,1950,2560},{85,80,180},230},     // ER AY
    {{690,1260,2550},{410,900,2350},{80,75,130},240},   {{550,930,2400},{350,1880,2480},{75,70,150},240} };    // AW OY
// the same vowels on the AH EH EE OH OO scale of the VOWEL knob (0..4), for the String lights beaks
static const float kLook[OY + 1] = { 0, 2,1.7f,1.3f,1,.6f,0,3,3,4,3.7f,0,.5f,3.4f,.3f,.2f,3 };

struct Hiss { float f1, bw1, a1, f2, bw2, a2; };                          // two bands of noise (Hz, Hz, level)
enum { FR_S = 0, FR_SH, FR_F, FR_TH, FR_T, FR_K, FR_P, FR_N };
static const Hiss kHiss[FR_N] = {
    {5200,1100,.55f,7300,1800,1.0f}, {2650,480,.85f,4600,1300,.55f}, {1500,1800,.10f,7000,4000,.42f}, {1700,1500,.06f,6200,4000,.30f},
    {3700,1000,.6f,5600,1900,1.0f},  {0,420,1.1f,4100,1400,.30f} /* f1 follows the vowel */, {900,900,.8f,2600,2500,.22f} };

struct Mouth {                                                            // what voice.cpp hears about, every millisecond
    float F[3] = {500,1500,2500}, B[3] = {80,100,150}, nose = 270;        // formants, bandwidths, nasal zero (270 = nose closed)
    float av = 0, ah = 0, af = 0;                                         // voice, breath, hiss
    int   fr = FR_S; float kf = 1800;                                     // which hiss, and where K and G sit
};
struct Syllable { uint8_t on[2], nu, co[2]; bool stress; };               // up to two sounds, a vowel, up to two sounds

// ============================================================================
//  SPEAKER: one syllable
// ============================================================================
struct Speaker {
    struct Seg { float F[3], B[3], nose, av, ah, af; int fr; float ms, tr; bool hold; };   // ms long, reached after tr ms
    static const int kMax = 28;
    Seg q[kMax]; int n = 0, i = 0, vowEnd = 0, codaAt = 0; float t = 0, vt = 0, vowF2 = 1500;
    Mouth c, from; bool idle = true, rel = false;
    float speed = 1, hum = 1, stopLen = 1, burst = 1, decay = 0;          // set for each syllable, from the dialect

    static Seg Base(const float* F, const float* Bw, float av, float ms, float tr){
        Seg s; for(int k=0;k<3;k++){ s.F[k] = F[k]; s.B[k] = Bw[k]; }
        s.nose = 270; s.av = av; s.ah = 0; s.af = 0; s.fr = -1; s.ms = ms; s.tr = tr; s.hold = false; return s; }
    void Add(const Seg& s){ if(n < kMax) q[n++] = s; }
    // where the formants point while the mouth is closed for p, given the vowel v beside it (locus equations)
    static void Locus(int p, const float* v, float* o){
        float l1 = 250, l2 = 1700, k2 = .45f, l3 = 2650, k3 = .3f;
        switch(p){
            case B: case P: case M: case F: case V: l2 = 850; k2 = .72f; l3 = 2150; k3 = .4f; break;
            case G: case K: case NG: l2 = 2300; k2 = .72f; l3 = 2300; k3 = .35f; break;
            case SH: case CH: case JH: l2 = 1950; k2 = .25f; l3 = 2700; break;
            case TH: case DH:        l2 = 1350; k2 = .4f; l3 = 2550; break;
            case S: case Z:          l2 = 1600; k2 = .35f; break;
            case L:          l1 = 340; l2 = 1050; k2 = .2f; l3 = 2850; k3 = .1f; break;
            case R: case RR: l1 = 330; l2 = 1100; k2 = .15f; l3 = 1450; k3 = 0; break;
            case W:          l1 = 290; l2 = 640; k2 = .05f; l3 = 2150; k3 = .1f; break;
            case Y:          l1 = 270; l2 = 2150; k2 = .05f; l3 = 3000; k3 = .05f; break;
            case HH: o[0] = v[0]; o[1] = v[1]; o[2] = v[2]; return; }
        o[0] = l1; o[1] = l2 + (v[1] - l2)*k2; o[2] = l3 + (v[2] - l3)*k3; }
    // one consonant beside vowel v; prev and next are the sounds around it in the same cluster
    void Cons(int p, const float* v, bool coda, int prev, int next){
        static const float wide[3] = {120,150,220}, son[3] = {60,110,180}, nas[3] = {70,260,300};
        float o[3]; Locus(p, v, o);
        if(p >= L && p <= Y){                                             // L R W Y
            Seg s = Base(o, son, coda ? .62f : .58f, p == W || p == Y ? 50 : (p == L ? 62*hum : 62), coda ? 50 : 28);
            if(p == L && coda){ s.F[1] = 880; s.F[0] = 420; s.ms = 75*hum; }
            if(prev && Voiceless(prev)) s.ms *= .7f;
            Add(s); return; }
        if(p == M || p == N || p == NG){ o[0] = 270; Seg s = Base(o, nas, .62f, (coda ? 85 : 62)*hum, 18); s.nose = p == M ? 900 : (p == N ? 1500 : 2400); Add(s); return; }
        if(p == RR){ static const float a[3] = {330,1300,1900}, b[3] = {450,1350,1950};     // three taps of the tongue
            for(int k=0;k<3;k++){ Add(Base(a, son, .12f, 17, 7)); Add(Base(b, son, .72f, 22, 7)); } return; }
        if(p == HH){ Seg s = Base(v, wide, 0.f, 65, 30); s.ah = .55f; Add(s); return; }
        const float vb = .13f*burst + .05f;                               // the hum behind a closed mouth
        if(IsStop(p)){                                                    // silence, burst, puff of breath
            const bool vl = Voiceless(p); const int fr = (p == B || p == P) ? FR_P : ((p == D || p == T) ? FR_T : FR_K);
            Seg s = Base(o, son, vl ? 0.f : vb, (vl ? 68 : 55)*stopLen, vl ? 10 : 14); s.F[0] = vl ? 300 : 200; if(!vl){ s.B[1] = 300; s.B[2] = 400; } Add(s);
            Seg b = Base(o, wide, vl ? 0.f : .35f, vl ? 12 : 7, 1); b.af = (vl ? .85f : .36f)*(coda ? .45f : 1.f)*burst*(p == P || p == B ? 1.1f : 1.f); b.fr = fr; Add(b);
            if(vl && prev != S){
                float a[3], nx[3]; const float w = coda ? 0.f : .45f;
                if(next >= L && next <= Y) Locus(next, v, nx); else for(int k=0;k<3;k++) nx[k] = v[k];
                for(int k=0;k<3;k++) a[k] = o[k] + (nx[k] - o[k])*w;
                a[0] = 430; Seg h = Base(a, wide, 0.f, coda ? 22 : (p == K ? 45 : (p == P ? 34 : 40)), 25); h.ah = coda ? .12f : .42f; h.af = p == P ? 0.f : .10f*burst; h.fr = fr; Add(h); }
            return; }
        if(p == CH || p == JH){ const bool vl = p == CH; Seg s = Base(o, son, vl ? 0.f : vb, (vl ? 52 : 42)*stopLen, 12); s.F[0] = 220; Add(s);
            Seg f = Base(o, wide, vl ? 0.f : .25f, vl ? 72 : 48, 4); f.af = vl ? .62f : .42f; f.fr = FR_SH; Add(f); return; }
        const bool vl = Voiceless(p); const int fr = (p == S || p == Z) ? FR_S : (p == SH ? FR_SH : ((p == F || p == V) ? FR_F : FR_TH));   // the hisses
        Seg s = Base(o, wide, vl ? 0.f : (p == DH || p == V ? .42f : .32f), vl ? (p == S || p == SH ? (coda ? 115 : 100) : 85) : (p == DH ? 45 : 62), vl ? 16 : 20);
        if(next && IsStop(next)) s.ms *= .75f;
        s.af = (vl ? .60f : .24f)*(p == DH ? .5f : 1.f); s.fr = fr; if(!vl) s.F[0] = 270;
        Add(s); }
    // sung: the vowel holds until Release(). Spoken: it lasts vms. next = the first sound of the syllable after this one
    void Start(const Syllable& y, bool sing, float vms, int next, float lvl, bool last){
        const Vowel& v = kVow[y.nu]; n = i = 0; t = vt = 0; from = c; idle = rel = false; speed = 1; vowF2 = v.a[1];
        if(y.on[0]){ Cons(y.on[0], v.a, false, 0, y.on[1]); if(y.on[1]) Cons(y.on[1], v.a, false, y.on[0], 0); }
        const int lastOn = y.on[1] ? y.on[1] : y.on[0];
        float tr = lastOn ? ((lastOn >= L && lastOn <= Y) ? 75 : (lastOn == HH ? 25 : 50)) : 40;
        if(lastOn == W || lastOn == Y || lastOn == R) tr = 90;
        const float d = sing ? 1e9f : vms; tr = fminf(tr, d*.55f);
        const bool diph = fabsf(v.b[1] - v.a[1]) > 250 || fabsf(v.b[0] - v.a[0]) > 120;      // a vowel that moves, like OY
        const float d1 = diph ? (sing ? 130.f : d*.45f) : d;
        Seg a = Base(v.a, v.bw, lvl, d1, tr); if(!diph) a.hold = sing; Add(a); vowEnd = n;
        if(diph){ Seg b = Base(v.b, v.bw, lvl*.92f, sing ? 1e9f : d - d1, sing ? 110 : (d - d1)*.8f); b.hold = sing; Add(b); }
        codaAt = n;
        const int nx = y.co[0] ? y.co[0] : (last ? 0 : next);             // the vowel already leans toward what follows
        if(nx && nx != HH){ float o[3]; Locus(nx, v.b, o); for(int k=0;k<3;k++) o[k] = v.b[k] + (o[k] - v.b[k])*.75f; Add(Base(o, v.bw, lvl*.85f, Voiceless(nx) ? 30 : 38, 38)); }
        if(y.co[0]){ Cons(y.co[0], v.b, true, 0, y.co[1]); if(y.co[1]) Cons(y.co[1], v.b, true, y.co[0], 0); }
        if(sing || last){ Seg e = q[n-1]; e.av = e.ah = e.af = 0; e.fr = -1; e.ms = e.tr = sing ? 120 : 90; e.hold = false; Add(e); } }
    // fast notes: the opening consonants take at most room ms, so that the vowel is heard before the next note comes
    void Fit(float room){
        const int v = vowEnd - 1; float w = 0; for(int k=0;k<v;k++) w += q[k].ms;
        if(w <= room) return;
        const float r = room/w; for(int k=0;k<v;k++){ q[k].ms *= r; q[k].tr *= r; }
        q[v].tr = fmaxf(q[v].tr*r, 25.f); }
    void Reset(){ n = i = vowEnd = codaAt = 0; t = vt = 0; c = from = Mouth(); idle = true; rel = false; }
    void Release(){ rel = true; }
    bool InCoda() const { return !idle && i >= codaAt && i < n - 1; }
    void Tick(float dt){                                                  // every control step, dt in ms
        if(idle) return;
        t += dt*speed;
        while(i < n){ const Seg& s = q[i]; float ms = s.ms;
            if(s.hold) ms = rel ? fmaxf(fminf(t, 1e8f), 60.f) : 1e9f;     // until the note ends, but 60 ms however short it is
            if(t < ms) break;
            t -= ms; if(t > 50) t = 0; from = c; i++; }
        if(i >= n){ idle = true; c.av = c.ah = c.af = 0; return; }
        const Seg& s = q[i]; float u = s.tr <= 0 ? 1.f : t/s.tr; u = u > 1 ? 1 : u; const float su = u*u*(3 - 2*u);
        for(int k=0;k<3;k++){ c.F[k] = from.F[k] + (s.F[k] - from.F[k])*su; c.B[k] = from.B[k] + (s.B[k] - from.B[k])*u; }
        c.nose = s.nose > 300 ? s.nose : (from.nose > 300 && u < 1.f ? from.nose + (270 - from.nose)*u : 270);
        float ua = t/fminf(s.tr, (s.av < c.av || s.af > 0 || s.av < .2f) ? 14.f : 26.f);                 // loudness moves faster than the tongue
        if(s.tr > 85 && s.av == 0) ua = u;
        ua = ua > 1 ? 1 : ua;
        c.av = from.av + (s.av - from.av)*ua; c.ah = from.ah + (s.ah - from.ah)*ua;
        if(s.fr >= 0) c.fr = s.fr;
        const float uf = fminf(1.f, t/(s.ms < 15 ? 1.f : (s.fr == FR_S || s.fr == FR_SH ? 28.f : 12.f))); c.af = from.af + (s.af - from.af)*uf;
        if(i >= vowEnd - 1 && i < codaAt) vt += dt; else if(i < vowEnd - 1) vt = 0;
        if(decay > 0.f && vt > 40.f && i < codaAt) c.av *= 1.f - decay*(1.f - expf(-(vt - 40.f)/110.f));                       // Bouncy: a note dips instead of holding
        c.kf = fmaxf(1250.f, fminf(3000.f, vowF2*1.12f)); }
};

// ============================================================================
//  THE LANGUAGE: dialects, words, phrases
// ============================================================================
struct Pair { uint8_t p[2]; };                                            // one sound or two
struct Sounds { const Pair* on; const uint8_t *nu, *un; const Pair* co; uint8_t nOn, nNu, nUn, nCo; };   // openings, stressed and weak vowels, endings
struct Style {                                                            // blended between two dialects
    float coda;                                                           // how often a word ends in a consonant
    float mouth, breath, speed, hum, stopLen, burst;                      // size of the mouth, whisper, tempo, length of hums, stops: length and hardness
    float split, splitT;                                                  // over .3: a long note gets a second syllable, after this many s
    float orn, ornT;                                                      // chirp at the start of a note, semitones and s
    float soft, tune, ask, redup, decay; };                               // level of weak syllables, size of the speech tune, share of questions, of doubled syllables, dip
enum { LULLABY = 0, BRIGHT, STORYTELLER, ROLLING, HUSHED, BOUNCY, NDIALECT };
static const char* const kDialectName[NDIALECT] = {"Lullaby", "Bright", "Storyteller", "Rolling", "Hushed", "Bouncy"};

static const Pair    kOn0[] = {{{M}},{{M}},{{L}},{{L}},{{W}},{{N}},{{V}},{{NONE}},{{Y}},{{B}}}, kCo0[] = {{{M}},{{N}},{{L}},{{NG}},{{M}}};
static const uint8_t kNu0[] = {OW,UW,AO,AA,OW,UW,AH}, kUn0[] = {AX,UW,OW,AH};
static const Pair    kOn1[] = {{{L}},{{N}},{{Y}},{{T}},{{P}},{{CH}},{{N}},{{L}},{{V}},{{K}},{{NONE}}}, kCo1[] = {{{N}},{{N}},{{L}},{{S}}};
static const uint8_t kNu1[] = {IY,EY,EH,AA,IY,EY}, kUn1[] = {IY,IH,EH,AA};
static const Pair    kOn2[] = {{{D}},{{B}},{{M}},{{S}},{{T}},{{W}},{{L}},{{F}},{{G}},{{K}},{{DH}},{{HH}},{{P}},{{N}},{{V}},{{JH}},{{S,T}},{{B,R}},{{T,R}},{{P,L}},{{F,L}},{{G,R}},{{K,L}},{{S,P}},{{TH,R}},{{SH}}};
static const Pair    kCo2[] = {{{N}},{{T}},{{D}},{{L}},{{S}},{{Z}},{{M}},{{K}},{{NG}},{{V}},{{N,D}},{{S,T}},{{L,D}},{{N,T}},{{R}},{{R,D}},{{SH}}};
static const uint8_t kNu2[] = {IH,EH,AE,AH,EY,OW,IY,AY,AO,ER,UW,AW,AA,UH}, kUn2[] = {AX,IH,AX,ER,IY};
static const Pair    kOn3[] = {{{RR}},{{RR}},{{D}},{{V}},{{B}},{{G}},{{Z}},{{RR}},{{M}},{{T,R}},{{K}}}, kCo3[] = {{{R}},{{N}},{{S}},{{L}},{{RR}},{{SH}}};
static const uint8_t kNu3[] = {AA,EH,OW,AA,UW,OY}, kUn3[] = {AA,EH,OW,AX};
static const Pair    kOn4[] = {{{S}},{{SH}},{{F}},{{HH}},{{TH}},{{S}},{{SH}},{{W}},{{L}},{{S,L}},{{SH,W}}}, kCo4[] = {{{SH}},{{S}},{{F}},{{TH}},{{S}}};
static const uint8_t kNu4[] = {IH,UW,IY,AH,EH,UW}, kUn4[] = {IH,AX,UW};
static const Pair    kOn5[] = {{{B}},{{D}},{{G}},{{B,W}},{{D}},{{JH}},{{B}},{{G,W}},{{B,L}},{{Y}}}, kCo5[] = {{{N}},{{L}},{{B}},{{NG}}};
static const uint8_t kNu5[] = {AA,AE,AY,AH,EH,AA,OY}, kUn5[] = {AH,EH,IH,AA};
#define BAB_SOUNDS(i) {kOn##i, kNu##i, kUn##i, kCo##i, sizeof kOn##i/sizeof kOn##i[0], sizeof kNu##i, sizeof kUn##i, sizeof kCo##i/sizeof kCo##i[0]}
static const Sounds kSounds[NDIALECT] = {BAB_SOUNDS(0), BAB_SOUNDS(1), BAB_SOUNDS(2), BAB_SOUNDS(3), BAB_SOUNDS(4), BAB_SOUNDS(5)};
#undef BAB_SOUNDS
static const Style kStyle[NDIALECT] = {
    //coda mouth  brth  speed  hum  stopL burst split splT  orn   ornT  soft  tune  ask   redup decay
    {.45f, .90f, .16f,  .70f, 1.6f, 1.1f, .35f, 0,    .3f, -1.6f, .08f, .80f, .7f,  .10f, .10f, 0},
    {.12f, 1.16f, 0,   1.22f, .8f,  .75f, .6f,  .75f, .22f, 2.0f, .03f, .85f, 1.7f, .80f, .10f, 0},
    {.55f, 1.0f, .02f, 1.0f,  1.0f, 1.0f, .85f, 0,    .3f,  0,    .04f, .72f, 1.2f, .30f, 0,    0},
    {.40f, .97f, 0,    1.05f, 1.0f, .9f,  .7f,  0,    .3f,  0,    .04f, .65f, 1.25f,.25f, 0,    0},
    {.45f, 1.06f, .70f, .85f, 1.0f, 1.0f, .45f, 0,    .3f,  0,    .04f, .78f, .5f,  .20f, 0,    0},
    {.22f, 1.03f, 0,   1.15f, .75f, .60f, .16f, .55f, .24f, 4.0f, .035f,.85f, 1.6f, .45f, .33f, .62f} };

struct Babble {
    static const int kWords = 14, kPhrase = 20;
    static const uint32_t kClkMin = 80, kClkGone = 4000;                  // ms: a faster clock is sung on every 2nd, 3rd ... pulse; a slower one has stopped
    enum Mode { FREE, GATE, CLOCK };
    struct Part { float on, nu, co, hasCo, red, rr, dl; };                // one syllable of a word as numbers 0..1: every dialect reads its own sounds from them
    struct Word { int n, stress; Part s[4]; };
    Word lex[kWords]; Style D = kStyle[STORYTELLER]; Speaker sp;
    uint32_t rng = 1, since = 0, low = 0;                                 // ms since the syllable began; ms the gate has been low
    float chance = 1, rest = 1;                                           // how much she babbles: share of the words sung on notes, and pauses when she talks
    Syllable ph[kPhrase], cur = {}; bool phW[kPhrase], plain = false;     // the phrase; which syllables begin a word
    uint8_t plainNu = AA;
    int nph = 0, iph = 0, lastW = -1, A = 0; float fr = 0;                // A, fr: between dialects A and A + 1
    bool question = false, need = true, pend = false, wasFree = false; float pause = 0, phAt = 0; // phAt: where VOWEL was when the phrase was made up
    float semi = 0, semiE = 0, semiT = 0, vlen = 200;                     // the tune, in semitones around her note
    uint32_t clkT = kClkGone, clkP = kClkGone;                            // ms since the last clock pulse that was sung, and between the two before
    uint32_t noteT = kClkGone, gap[8]; int iGap = 0;                      // ms since the last note, and between the ones before: how fast she is played
    Mode lastMode = FREE;
    int said = 0;                                                         // syllables since she last paused, talking by herself

    float U(){ rng ^= rng << 13; rng ^= rng >> 17; rng ^= rng << 5; return (rng >> 8)/16777216.f; }
    static int Pick(float r, int n){ const int k = (int)(r*n); return k >= n ? n - 1 : k; }
    void Init(uint32_t seed){                                             // invents the words
        rng = seed*2654435761u | 1u; for(int i=0;i<8;i++) U();
        static const int len[kWords] = {1,2,1,2,2,3,1,2,3,2,2,4,1,3};
        for(int w=0;w<kWords;w++){ Word& b = lex[w]; b.n = len[w]; b.stress = b.n == 1 ? ((w == 0 || w == 2) ? -1 : 0) : (b.n == 2 ? (U() < .75f ? 0 : 1) : b.n - 2);
            for(int i=0;i<b.n;i++){ Part& s = b.s[i];                     // neighbours must differ, or it stutters
                int g = 0; do s.on = U(); while(i && fabsf(s.on - b.s[i-1].on) < .12f && ++g < 32);
                g = 0;     do s.nu = U(); while(i && fabsf(s.nu - b.s[i-1].nu) < .18f && ++g < 32);
                s.co = U(); s.hasCo = U(); s.red = U(); s.rr = U(); s.dl = .2f + .6f*U(); } } }
    void Reset(){                                                         // silent, at the start of a new phrase; the words stay
        sp.Reset(); need = true; plain = pend = wasFree = false; pause = 0; since = low = 0; semi = semiE = semiT = 0; clkT = clkP = kClkGone; said = 0; lastMode = FREE; Forget(); }
    void Forget(){ noteT = kClkGone; for(uint32_t& g : gap) g = kClkGone; }                    // how fast she was played
    float Quick() const { uint32_t m = kClkGone; for(uint32_t g : gap) if(g < m) m = g; return (float)m; }     // the shortest lately: a short note can come again
    // VOWEL 0..1 -> a place in the row of dialects, 0..5. Storyteller sits at 12 o'clock.
    static float Place(float k){ const float p = k < .5f ? k*4.f : 2.f + (k - .5f)*6.f; return p < 0.f ? 0.f : (p > NDIALECT - 1 ? (float)(NDIALECT - 1) : p); }
    static int Nearest(float k){ return (int)(Place(k) + .5f); }
    void Knob(float k){                                                   // the middle half between two dialects is a mix of both
        const float p = Place(k); A = p >= NDIALECT - 1 ? NDIALECT - 2 : (int)p; const float f = p - A; fr = f < .25f ? 0.f : (f > .75f ? 1.f : (f - .25f)*2);
        const float *x = &kStyle[A].coda, *y = &kStyle[A+1].coda; float* o = &D.coda;
        for(size_t i=0;i<sizeof(Style)/sizeof(float);i++) o[i] = x[i] + (y[i] - x[i])*fr; }
    void NewPhrase(){
        nph = 0; const int nw = 2 + (int)(U()*2.99f);
        for(int i=0;i<nw;i++){
            int w = 0, g = 0; do w = (int)(kWords*powf(U(), 1.3f)); while((w == lastW || w >= kWords) && ++g < 16);      // the first words come up most
            if(w >= kWords) w = 0;
            lastW = w; const Word& b = lex[w];
            for(int j=0;j<b.n && nph<kPhrase;j++){
                const Part& r = b.s[j]; const Sounds& d = kSounds[r.dl < fr ? A + 1 : A]; Syllable& y = ph[nph]; phW[nph] = j == 0; y.stress = j == b.stress;
                if(j && r.rr < D.redup){ y = ph[nph-1]; y.co[0] = y.co[1] = NONE; y.stress = false; nph++; continue; }                          // said again: "bwah-bwah"
                const Pair& on = d.on[Pick(r.on, d.nOn)]; y.on[0] = on.p[0]; y.on[1] = on.p[1]; if(j && !y.on[0]) y.on[0] = L;
                y.nu = y.stress || r.red < .25f ? d.nu[Pick(r.nu, d.nNu)] : d.un[Pick(r.nu, d.nUn)];
                y.co[0] = y.co[1] = NONE; const bool wend = j == b.n - 1;
                if(r.hasCo < D.coda*(wend ? 1.25f : .45f)){ const Pair& co = d.co[Pick(r.co, d.nCo)]; y.co[0] = co.p[0]; y.co[1] = wend ? co.p[1] : (uint8_t)NONE;
                    if(y.co[0] == NG && !(y.nu == IH || y.nu == AH || y.nu == AO || y.nu == AA)) y.co[0] = N; }
                nph++; } }
        iph = 0; question = U() < D.ask; }
    void Next(float knob, bool sing){                                     // the next syllable
        Knob(knob);
        const float at = Place(knob);
        if(need || (phW[iph] && fabsf(at - phAt) > .6f)){ NewPhrase(); need = false; phAt = at; }                      // another dialect: from the next word on
        cur = ph[iph]; const bool last = iph == nph - 1, wend = last || phW[iph+1], stressed = cur.stress;
        if(phW[iph]){ plain = sing && chance < 1.f && U() >= chance; plainNu = cur.nu; }
        if(plain && sing){ cur.on[0] = cur.on[1] = cur.co[0] = cur.co[1] = NONE; cur.nu = plainNu; }                 // babbling less: this word is only its vowel
        sp.hum = D.hum; sp.stopLen = D.stopLen; sp.burst = D.burst; sp.decay = D.decay;
        const int nx = cur.co[0] ? cur.co[0] : (last || plain ? (int)NONE : ph[iph+1].on[0]);
        float v = kVow[cur.nu].ms*(stressed || cur.nu == AX ? 1.f : .68f);
        if(cur.co[0] && Voiceless(cur.co[0])) v *= .78f; else if(!cur.co[0] && wend) v *= 1.1f;
        if(last) v *= 1.45f;
        vlen = fmaxf(v/D.speed, 45.f);
        const float p = nph > 1 ? (float)iph/(nph - 1) : 1;               // the tune falls through the phrase, and lifts on stress
        semi = (1.8f - 3.6f*p + (stressed ? 2.4f*(1.f - .45f*p) : 0.f))*D.tune; semiE = semi - .5f;
        if(last){ if(question){ semi -= .5f; semiE = semi + 5.f*D.tune; } else semiE = semi - 3.2f*D.tune; }
        sp.Start(cur, sing, vlen, nx, stressed ? 1.f : D.soft, last || (sing && wend));
        if(!sing){ sp.speed = fminf(1.35f, fmaxf(.75f, D.speed)); for(int k=sp.vowEnd-1;k<sp.codaAt;k++) sp.q[k].ms *= sp.speed; }
        else if((float)noteT < Quick()){ const float g = Quick(); sp.Fit(fmaxf(8.f, fmaxf(.4f*g, 1.2f*g - 100.f) - (float)noteT)); }                // (noteT: this one may have had to wait)
        since = 0; iph++; pause = 0; pend = false; said++;
        if(last){ need = true; pause = (300.f + 320.f*U())/D.speed; } }
    // once a millisecond. FREE: nothing is patched, she talks by herself. GATE: rise = a new note, gate = it is held.
    // CLOCK: rise = a pulse; its note is held for most of the time to the next one, so there is room for a word's ending
    void Step(float knob, Mode mode, bool rise, bool gate){
        since++;
        if(mode == CLOCK){
            if(clkT < kClkGone) clkT++;
            if(rise && clkT < kClkMin) rise = false;
            if(rise){ clkP = clkT; clkT = 0; }
            gate = clkT < (clkP < kClkGone ? clkP*4/5 : kClkGone); }
        else clkT = clkP = kClkGone;
        const bool free = mode == FREE;
        if(free){
            if(!wasFree){ sp.Release(); pend = false; low = 0; }          // a cable came out: let go of the note
            if(sp.idle){
                if(!need && said >= 10 && phW[iph] && fabsf(Place(knob) - phAt) > .6f){ need = true; pause = 400.f/D.speed; }   // VOWEL always moving: she still takes a breath
                if(need && pause > 0 && since > 5) pause -= 1.f/rest; else { if(need) said = 0; Next(knob, false); } } }
        else {
            if(mode != lastMode) Forget();                                // another cable: measure the speed afresh
            if(noteT < kClkGone) noteT++;
            if(rise){ gap[iGap] = noteT; iGap = (iGap + 1) & 7; noteT = 0;
                if(sp.InCoda() && Quick() >= 250.f){ pend = true; sp.speed = 2.f; } else Next(knob, true); }                       // finish the last word's ending first, quickly
            if(pend && (sp.idle || sp.i >= sp.n - 1))Next(knob, true);
            if(!gate && !pend) sp.Release();
            low = gate ? 0 : low + 1; if(low == (mode == CLOCK ? (uint32_t)kClkGone : 450u)) need = true;                      // a rest ends the phrase
            if(gate && !pend && !plain && D.split > .3f && since >= (uint32_t)(D.splitT*1000) && ((float)noteT >= Quick() || noteT + 60.f < Quick()) && !need && !phW[iph]) Next(knob, true); }
        wasFree = free; lastMode = mode;
        sp.Tick(1.f);
        const float u = vlen > 0 ? fminf(1.f, since/(vlen + 80.f)) : 1; semiT = semi + (semiE - semi)*u; }
};

}  // namespace babble

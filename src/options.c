// What the SHH menu offers. To add a setting: a line in kOpt, and for a new list of choices its names and the call that
// applies it. The first choice is always the maker's behaviour, and a setting nobody has touched is never sent to the
// voice, so an empty settings log gives the original sound.
#include "app.h"

typedef struct {
  menu_item_t item;
  uint8_t slot;                                  // its place in the settings log (app.h), so the list can be reordered
  const char* hint; uint32_t cable;              // a line on its page, shown while none of these jacks has a cable
  const char* const* name; uint8_t n;            // a list of choices ...
  void (*apply)(int choice);
  void (*text)(char* b);                         // ... or a value of its own: in words (20 bytes),
  void (*step)(void);                            // the next one,
  uint8_t (*get)(void); void (*set)(uint8_t c);  // and as a byte 1..254 for the log, there and back
} option_t;

static void vib_put(uint8_t c) { vibrato_set(menu_decode(c)); }
static uint8_t vib_get(void) { return menu_code(vib_x); }
static void glide_put(uint8_t c) { glide_set(menu_decode(c)); }
static uint8_t glide_get(void) { return menu_code(glide_x); }

static const char* const kRate[]  = {"By voice", "3 Hz", "4 Hz", "5 Hz", "6 Hz", "7 Hz"};
static const char* const kStyle[] = {"Connected", "Always"};
static const char* const kTail[]  = {"Normal", "2x longer", "4x longer", "Half"};
static const char* const kClock[] = {"Arpeggio", "Together"};
static const char* const kPower[] = {"Singing", "Muted"};
static const char* const kBabble[] = {"Off", "A lot", "Some", "A little"};
static void babble_apply(int i) { voice_set_babble(i); }
static void rate_apply(int i)  { voice_set_vibrato_rate(i ? 2.0f + (float)i : 0.0f); }
static void style_apply(int i) { voice_set_glide_always(i == 1); }
static void tail_apply(int i)  { static const float k[4] = {1.0f, 2.0f, 4.0f, 0.5f}; voice_set_tail(k[i & 3]); }
static void clock_apply(int i) { voice_set_clock_chord(i == 1); }
static void power_apply(int i) { (void)i; }     // read once, in options_load

#define CHOICE(a, f) .name = a, .n = sizeof a / sizeof a[0], .apply = f
static const option_t kOpt[] = {
  {{"Screen",        MK_SCREEN}, OPT_NONE},
  {{"Babble",        MK_VALUE}, OPT_BABBLE,      "VOWEL picks dialect", 0,             CHOICE(kBabble, babble_apply)},
  {{"Vibrato",       MK_VALUE}, OPT_VIB,         "or turn VOICE",      JACK_VOICE_CV, .text = vib_text, .step = vib_step, .get = vib_get, .set = vib_put},
  {{"Vibrato speed", MK_VALUE}, OPT_VIB_RATE,    0, 0,                                CHOICE(kRate, rate_apply)},
  {{"Glide",         MK_VALUE}, OPT_GLIDE,       "or turn PITCH",      JACK_PITCH_CV, .text = glide_text, .step = glide_step, .get = glide_get, .set = glide_put},
  {{"Glide style",   MK_VALUE}, OPT_GLIDE_STYLE, "needs a GATE cable",  JACK_GATE,    CHOICE(kStyle, style_apply)},
  {{"Note tail",     MK_VALUE}, OPT_TAIL,        "needs a GATE cable",  JACK_GATE,    CHOICE(kTail, tail_apply)},
  {{"Clocked chord", MK_VALUE}, OPT_CLK_CHORD,   "needs a CLOCK cable", JACK_CLOCK,   CHOICE(kClock, clock_apply)},
  {{"Power-on",      MK_VALUE}, OPT_POWER_ON,    0, 0,                                CHOICE(kPower, power_apply)},
  {{"Exit",          MK_EXIT}, OPT_NONE},
};
#define NOPT ((int)(sizeof kOpt / sizeof kOpt[0]))
_Static_assert(OPT_N <= SET_NPREFS, "the settings log holds SET_NPREFS options");
_Static_assert(sizeof kOpt / sizeof kOpt[0] <= MENU_MAX, "more items than the menu draws");
static menu_item_t s_item[NOPT];
const menu_def_t menu_def = {s_item, NOPT, kScrName, SCR_N};
static uint8_t s_choice[SET_NPREFS];             // the lists' current choices, by slot
static uint8_t s_saved[SET_NPREFS];              // as in the log, by slot: 0 = never touched
static uint8_t s_was[SET_NPREFS];                // the values when they were last loaded or saved

static uint8_t code(const option_t* o) { return o->get ? o->get() : (uint8_t)(s_choice[o->slot] + 1); }
int option_row(int slot) { for (int i = 0; i < NOPT; i++) if (kOpt[i].slot == slot) return i; return 0; }
void option_step(int row) {
  const option_t* o = &kOpt[row];
  if (o->step) o->step();
  else if (o->n) { s_choice[o->slot] = (uint8_t)((s_choice[o->slot] + 1) % o->n); o->apply(s_choice[o->slot]); }
}
void menu_show(uint8_t* fb) {
  const option_t* o = &kOpt[menu.page == MP_VALUE ? menu.item : menu.page == MP_LIST ? menu.row : 0];
  char b[20];
  if (o->text) o->text(b);
  else snprintf(b, sizeof b, "%s", o->n ? o->name[s_choice[o->slot]] : o->item.kind == MK_SCREEN ? kScrName[scr_mode] : "Close");
  menu_draw(fb, &menu, &menu_def, b, (st.jacks & o->cable) ? 0 : o->hint);
}
void options_load(void) {                        // after voice_init, before the first panel_logic
  settings_prefs(s_saved);
  for (int i = 0; i < NOPT; i++) {
    const option_t* o = &kOpt[i]; const uint8_t c = s_saved[o->slot];
    s_item[i] = o->item;
    if (o->slot == OPT_NONE) continue;
    if (o->set) { if (c >= 1 && c <= 254) o->set(c); }
    else if (c >= 1 && c <= o->n) { s_choice[o->slot] = (uint8_t)(c - 1); o->apply(c - 1); }
    s_was[o->slot] = code(o);
  }
  if (s_choice[OPT_POWER_ON] == 1) shushed = true;
}
void options_save(void) {                        // when the menu closes: one record, and only if something changed
  uint8_t v[SET_NPREFS], now[SET_NPREFS] = {0}; bool changed = false;
  memcpy(v, s_saved, sizeof v);
  for (int i = 0; i < NOPT; i++) {
    const uint8_t k = kOpt[i].slot;
    if (k == OPT_NONE) continue;
    now[k] = code(&kOpt[i]);
    if (now[k] != s_was[k]) { v[k] = now[k]; changed = true; }
  }
  if (!changed || !settings_save_prefs(v)) return;               // (not written: tried again when the menu next closes)
  memcpy(s_saved, v, sizeof v); memcpy(s_was, now, sizeof now);
}

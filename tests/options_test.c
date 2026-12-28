// The menu's settings (src/options.c unchanged): the first choice of each is the original behaviour and is not sent to the
// voice unasked, every choice reaches the right setting, survives a save, and a bad byte in the log means "never touched".
#include "build/options/app.h"
#include <math.h>
static unsigned long n_checks, n_fail;
#define CHECK(c) do { n_checks++; if (!(c)) { n_fail++; if (n_fail < 20) printf("FAIL line %d: %s\n", __LINE__, #c); } } while (0)
__typeof__(st) st; menu_t menu; bool shushed; uint8_t scr_mode = SCR_LIGHTS;
const char* const kScrName[SCR_N] = {"a", "b", "c", "d", "e", "f"};
float vib_x, glide_x;
static float rate, tail; static bool always, whole, flash_ok = true;
static int calls, saves, babble; static uint8_t flash[SET_NPREFS];
void vibrato_set(float x) { vib_x = x; calls++; }
void glide_set(float x) { glide_x = x; calls++; }
void vib_step(void) { vibrato_set(vib_x < 1.f ? 1.f : 0.f); }
void glide_step(void) { glide_set(glide_x < 1.f ? 1.f : 0.f); }
void vib_text(char* b) { strcpy(b, "v"); }
void glide_text(char* b) { strcpy(b, "g"); }
void voice_set_vibrato_rate(float hz) { rate = hz; calls++; }
void voice_set_glide_always(bool on) { always = on; calls++; }
void voice_set_tail(float mul) { tail = mul; calls++; }
void voice_set_clock_chord(bool w) { whole = w; calls++; }
void voice_set_babble(int a) { babble = a; calls++; }
void settings_prefs(uint8_t v[SET_NPREFS]) { memcpy(v, flash, sizeof flash); }
bool settings_save_prefs(const uint8_t v[SET_NPREFS]) { saves++; if (flash_ok) memcpy(flash, v, sizeof flash); return flash_ok; }
extern void options_forget(void);
static void power_on(void) { vib_x = glide_x = .5f; rate = 0; tail = 1; babble = 0; always = whole = shushed = false; calls = saves = 0; options_forget(); options_load(); }
static void step(int slot) { const int r = option_row(slot); CHECK(menu_def.item[r].kind == MK_VALUE); option_step(r); }

int main(void) {
  power_on(); CHECK(calls == 0 && !shushed); options_save(); CHECK(saves == 0);        // untouched: nothing sent, nothing saved
  CHECK(menu_def.item[0].kind == MK_SCREEN && menu_def.item[menu_def.n - 1].kind == MK_EXIT && menu_def.n == OPT_N - 1 + 2);
  for (int s = 1; s < OPT_N; s++) for (int t = 1; t < s; t++) CHECK(option_row(s) != option_row(t) && option_row(s) > 0);
  // every choice, in order, round to the first
  static const float R[6] = {3, 4, 5, 6, 7, 0}, L[4] = {2, 4, .5f, 1};
  for (int i = 0; i < 6; i++) { step(OPT_VIB_RATE); CHECK(rate == R[i]); }
  for (int i = 0; i < 4; i++) { step(OPT_TAIL); CHECK(tail == L[i]); }
  step(OPT_GLIDE_STYLE); CHECK(always); step(OPT_GLIDE_STYLE); CHECK(!always);
  step(OPT_CLK_CHORD); CHECK(whole); step(OPT_CLK_CHORD); CHECK(!whole);
  for (int i = 1; i <= 4; i++) { step(OPT_BABBLE); CHECK(babble == (i & 3)); }
  step(OPT_POWER_ON); CHECK(!shushed); step(OPT_POWER_ON);                             // only at the next power-on
  step(OPT_VIB); CHECK(vib_x == 1.f); step(OPT_GLIDE); CHECK(glide_x == 1.f);
  // one save for all of it; a failed one is tried again at the next close
  power_on(); step(OPT_BABBLE); step(OPT_BABBLE); step(OPT_VIB_RATE); step(OPT_TAIL); step(OPT_TAIL); step(OPT_GLIDE_STYLE); step(OPT_CLK_CHORD); step(OPT_POWER_ON); step(OPT_VIB); step(OPT_GLIDE);
  flash_ok = false; options_save(); flash_ok = true; CHECK(saves == 1); options_save(); CHECK(saves == 2); options_save(); CHECK(saves == 2);
  power_on(); CHECK(babble == 2 && rate == 3 && tail == 4 && always && whole && shushed && vib_x == 1.f && glide_x == 1.f); options_save(); CHECK(saves == 0);
  // back to the first choice is a choice too, and is kept
  step(OPT_POWER_ON); step(OPT_CLK_CHORD); options_save(); power_on(); CHECK(!shushed && !whole && always);
  // any byte in the log: in range or ignored
  for (int b = 0; b < 256; b++) {
    memset(flash, b, sizeof flash); power_on();
    CHECK(babble >= 0 && babble <= 3 && rate >= 0 && rate <= 7 && tail >= .5f && tail <= 4 && vib_x >= 0 && vib_x <= 1 && glide_x >= 0 && glide_x <= 1);
    if (b == 0 || b == 255) CHECK(calls == 0 && vib_x == .5f);
    options_save(); CHECK(saves == 0);
    static uint8_t fb[240 * 240 * 2];
    for (int i = 0; i < menu_def.n; i++) { menu.page = MP_LIST; menu.row = (uint8_t)i; menu_show(fb); if (menu_def.item[i].kind == MK_VALUE) { menu.page = MP_VALUE; menu.item = (uint8_t)i; st.jacks = (uint8_t)b; menu_show(fb); } }
  }
  printf("options_test: %lu checks, %lu failed\n", n_checks, n_fail);
  return n_fail != 0;
}

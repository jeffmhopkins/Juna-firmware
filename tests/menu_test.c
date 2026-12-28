// The SHH button and its menu (src/menu.c, compiled unchanged): taps, holds, bounce, timeouts, every page, and random
// presses. The frame has guard bytes on both sides.
#include "menu.h"
#include "ytext.h"
#include <stdio.h>
#include <stdlib.h>
#include <string.h>
static unsigned long n_checks, n_fail;
#define CHECK(c) do { n_checks++; if (!(c)) { n_fail++; if (n_fail < 20) printf("FAIL line %d: %s\n", __LINE__, #c); } } while (0)

static const menu_item_t it[9] = {{"Screen", MK_SCREEN}, {"Vibrato", MK_VALUE}, {"Vibrato speed", MK_VALUE}, {"Glide", MK_VALUE},
  {"Glide style", MK_VALUE}, {"Note tail", MK_VALUE}, {"Clocked chord", MK_VALUE}, {"Power-on", MK_VALUE}, {"Exit", MK_EXIT}};
static const char* const scr[6] = {"Juna", "Juna + subtitles", "Display", "Scope", "Screen off", "String lights"};
static const menu_def_t D = {it, 9, scr, 6};
static menu_t M;
static uint32_t T;
static uint8_t cur = 5;
static bool can = true;
static int n_ev[8];
static void ms(bool down, uint32_t t) { while (t--) { T++; const menu_ev_t e = menu_button(&M, &D, down, T, can, cur); n_ev[e]++; if (e == ME_SCREEN) cur = M.row; } }
static void clr(void) { memset(n_ev, 0, sizeof n_ev); }
static int evs(void) { int n = 0; for (int i = 1; i < 8; i++) n += n_ev[i]; return n; }
static void tap(void) { ms(true, 120); ms(false, 120); }
static void hold(uint32_t t) { ms(true, t); ms(false, 120); }

#define FB (240 * 240 * 2)
static uint8_t mem[4096 + FB + 4096];
static uint8_t* const fb = mem + 4096;
static void draw(const char* val, const char* hint) {
  menu_draw(fb, &M, &D, val, hint);
  int bad = 0; for (int i = 0; i < 4096; i++) bad += mem[i] != 0xA5 || mem[4096 + FB + i] != 0xA5;
  CHECK(!bad);
}

int main(void) {
  memset(mem, 0xA5, sizeof mem);
  for (int start = 0; start < 2; start++) {              // from power-on, and across the wrap of the millisecond counter
    memset(&M, 0, sizeof M); T = start ? 0xFFFFFFFFu - 3000u : 100; cur = 5; can = true;
    clr(); tap(); CHECK(n_ev[ME_MUTE] == 1 && evs() == 1 && !M.open);
    clr(); hold(1900); CHECK(n_ev[ME_MUTE] == 1 && evs() == 1 && !M.open);          // not long enough: still a tap
    clr(); ms(true, 2100); CHECK(n_ev[ME_OPEN] == 1 && M.open && M.row == 0 && M.page == MP_LIST);
    ms(true, 5000); CHECK(evs() == 1 && M.page == MP_LIST);                         // held on: nothing is picked by the same press
    ms(false, 100); CHECK(evs() == 1 && M.open);                                    // letting go neither mutes nor moves
    for (int i = 1; i <= 9; i++) { tap(); CHECK(M.row == i % 9); }                  // once round the list
    clr(); hold(800); CHECK(M.page == MP_SCREEN && M.row == cur && !evs());         // the modes, from the one she is in
    tap(); tap(); CHECK(M.row == 1); hold(800); CHECK(n_ev[ME_SCREEN] == 1 && cur == 1 && !M.open);
    clr(); tap(); CHECK(n_ev[ME_MUTE] == 1);                                        // closed: a tap mutes again
    for (int k = 1; k < 8; k++) {
      clr(); hold(2100); for (int i = 0; i < k; i++) tap();
      hold(800); CHECK(M.page == MP_VALUE && M.item == k && n_ev[ME_STEP] == 0);
      tap(); tap(); CHECK(n_ev[ME_STEP] == 2);
      ms(true, 3000); ms(false, 100); CHECK(M.page == MP_LIST && M.row == k && M.open);   // one hold, one step back
      while (M.row != 8) tap();
      clr(); hold(800); CHECK(n_ev[ME_CLOSE] == 1 && evs() == 1 && !M.open);
    }
    clr(); hold(2100); ms(false, 9500); tap(); ms(false, 9500); CHECK(M.open);      // a press counts as a touch
    menu_point(&M, 3, T); CHECK(M.row == 3 && M.page == MP_LIST); ms(false, 9900); CHECK(M.open);   // so does a knob
    ms(false, 200); CHECK(!M.open && n_ev[ME_CLOSE] == 1 && n_ev[ME_MUTE] == 0);
    clr(); tap(); CHECK(!evs()); tap(); CHECK(n_ev[ME_MUTE] == 1);                  // a tap just too late for the menu does not mute
    hold(2100); clr(); ms(true, 100); menu_close(&M); ms(false, 200); CHECK(!evs() && !M.open);   // closed from outside, mid-press
    hold(2100); ms(false, 10200); CHECK(!M.open); clr(); hold(2100); CHECK(M.open && n_ev[ME_MUTE] == 0); menu_close(&M);
    ms(false, 600); hold(2100); ms(false, 10700); clr(); tap(); CHECK(n_ev[ME_MUTE] == 1);
    can = false; clr(); hold(6000); CHECK(!M.open && !evs()); tap(); CHECK(n_ev[ME_MUTE] == 1); can = true;   // a computer has the screen
    clr(); for (int i = 0; i < 20; i++) { T++; menu_ev_t e = menu_button(&M, &D, i & 1, T, can, cur); n_ev[e]++; } ms(true, 60); ms(false, 60); CHECK(n_ev[ME_MUTE] == 1);   // bounce: one tap
    clr(); for (int i = 0; i < 4000; i++) { T++; menu_swallow(&M, true, T); } ms(false, 100); ms(false, 100); CHECK(!evs() && !M.open);   // the power-on hold
    ms(true, 100); ms(false, 100); CHECK(n_ev[ME_MUTE] == 1);
  }
  // a knob while its own page is open stays there; from another page it goes to the list
  hold(2100); tap(); hold(800); CHECK(M.page == MP_VALUE && M.item == 1); menu_point(&M, 1, T); CHECK(M.page == MP_VALUE);
  menu_point(&M, 3, T); CHECK(M.page == MP_LIST && M.row == 3); hold(800); CHECK(M.item == 3);
  menu_close(&M);
  // random presses, every state drawn: always a valid row and page
  for (int i = 0; i < 30000; i++) {
    ms(rand() & 1, 1 + rand() % (rand() % 8 ? 300 : 3000)); if (rand() % 50 == 0) menu_point(&M, rand() & 1 ? 1 : 3, T);
    CHECK(M.row < (M.page == MP_SCREEN ? 6 : 9) && M.item < 9 && M.page <= MP_VALUE && (M.open || M.page == MP_LIST));
    CHECK(M.page != MP_VALUE || it[M.item].kind == MK_VALUE);
    if (M.open && i % 8 == 0) draw(i & 16 ? "Juna + subtitles" : "48 cents", i & 32 ? "needs a CLOCK cable" : NULL);
  }
  for (int r = 0; r < 6; r++) { menu_page(fb, "SCREEN", scr[r], scr, 6, r); menu_hint(fb, 214, "hold SHH at boot"); }
  // settings to a byte and back: the default and both ends are exact enough to read the same
  for (int c = 1; c <= 254; c++) CHECK(menu_code(menu_decode((uint8_t)c)) == c);
  CHECK(menu_code(0.f) == 1 && menu_code(1.f) == 254 && menu_decode(1) == 0.f && menu_decode(254) == 1.f && menu_code(-3.f) == 1 && menu_code(9.f) == 254);
  printf("menu_test: %lu checks, %lu failed\n", n_checks, n_fail);
  return n_fail != 0;
}

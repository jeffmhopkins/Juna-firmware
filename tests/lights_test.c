// The String lights picture (src/lights.c, compiled unchanged): every chord, vowel, pitch and level, hostile inputs, and
// the rules for which wire a bird sits on. Runs with ASan/UBSan, and the frame has guard bytes on both sides.
#include "lights.h"
#include <math.h>
#include <stdio.h>
#include <stdlib.h>
#include <string.h>
static unsigned long n_checks, n_fail;
#define CHECK(c) do { n_checks++; if (!(c)) { n_fail++; if (n_fail < 20) printf("FAIL line %d: %s\n", __LINE__, #c); } } while (0)

#define GUARD 4096
static uint8_t mem[GUARD + LI_FRAME_BYTES + GUARD], bg[GUARD + LI_FRAME_BYTES + GUARD], bg0[LI_FRAME_BYTES];
static uint8_t* const fb = mem + GUARD;
static void guards(void) {
  int bad = 0;
  for (int i = 0; i < GUARD; i++) bad += mem[i] != 0xA5 || mem[GUARD + LI_FRAME_BYTES + i] != 0xA5 || bg[i] != 0xA5 || bg[GUARD + LI_FRAME_BYTES + i] != 0xA5;
  CHECK(!bad); CHECK(!memcmp(bg + GUARD, bg0, sizeof bg0));      // drawing never touches the background either
}
static int n_poll; static void poll(void) { n_poll++; }
static float hz(float m) { return 440.f * powf(2.f, (m - 69.f) / 12.f); }
static void run(float m, const char* ch, float v, float l, uint32_t on, int frames, int draw_every) {
  const li_input_t in = {hz(m), ch, v, l, on};
  for (int i = 0; i < frames; i++) { li_step(&in, 33); if (draw_every && i % draw_every == 0) li_draw(fb, bg + GUARD, poll); }
}
// the chord table as voice.cpp has it (copied out of it by the Makefile)
#include "build/chords.h"

int main(void) {
  memset(mem, 0xA5, sizeof mem); memset(bg, 0xA5, sizeof bg);
  li_background(bg + GUARD); memcpy(bg0, bg + GUARD, sizeof bg0);

  static uint8_t a[LI_FRAME_BYTES];
  li_reset(); run(55, "M9", 1.5f, .2f, 1, 50, 0); li_draw(fb, bg + GUARD, NULL); memcpy(a, fb, sizeof a);
  // every chord x vowel x pitch x level
  for (int c = 0; c < 12; c++) for (int v = 0; v < 5; v++) for (int m = 24; m <= 96; m += 6) for (int l = 0; l < 3; l++) run((float)m, kChordName[c], (float)v, l * .15f, (uint32_t)m, 3, 1);
  guards(); CHECK(n_poll > 1000);

  // each chord puts the right number of birds on the right wires, from every root
  for (int c = 0; c < 12; c++) for (int m = 24; m <= 96; m++) {
    li_reset(); run((float)m, kChordName[c], 0, .2f, 0, 60, 0);
    for (int b = 0; b < 4; b++) {
      const float st = b ? kChord[c][b - 1] : 0.f;
      const int here = st < 90.f;
      CHECK(here ? li_bird_shown(b) > .99f : li_bird_shown(b) < .01f);
      if (!here) continue;
      int w = (m + (int)lroundf(st) - 24) / 12; if (w > 4) w = 4;
      CHECK(li_wire_of(b) == w);
    }
  }
  // a note on the edge between two wires, 20 cents of jitter: no fluttering. A clean step still moves the bird.
  for (int o = 1; o < 5; o++) {
    li_reset(); run((float)(24 + 12 * o), "solo", 0, .2f, 0, 5, 0);
    for (int i = 0; i < 500; i++) { run((float)(24 + 12 * o) + (rand() % 41 - 20) * .01f, "solo", 0, .2f, 0, 1, 0); CHECK(li_wire_of(0) == o); }
    run((float)(23 + 12 * o) + .2f, "solo", 0, .2f, 0, 1, 0); CHECK(li_wire_of(0) == o - 1);
    for (int i = 0; i < 500; i++) { run((float)(23 + 12 * o) + (rand() % 41 - 20) * .01f, "solo", 0, .2f, 0, 1, 0); CHECK(li_wire_of(0) == o - 1); }
    run((float)(24 + 12 * o) - .15f, "solo", 0, .2f, 0, 1, 0); CHECK(li_wire_of(0) == o);
  }
  // the VOWEL knob, split as in voice.cpp
  CHECK(li_vowel_from_knob(0.f, false) == 0.f && fabsf(li_vowel_from_knob(.3f, false) - 2.f) < .01f && li_vowel_from_knob(.599f, false) > 3.95f);
  CHECK(li_vowel_from_knob(.7f, false) == 0.f && li_vowel_from_knob(1.f, false) == 0.f);
  CHECK(fabsf(li_vowel_from_knob(.46f, true) - 2.f) < .01f && li_vowel_from_knob(1.f, true) == 4.f && li_vowel_from_knob(NAN, true) == 0.f);

  // nothing a broken reading could hold may crash or draw outside the frame
  static const float odd[] = {NAN, INFINITY, -INFINITY, 0.f, -1.f, 1e-38f, -1e30f, 1e30f, 19.f, 32.7f, 2093.f};
  static const char* const oc[] = {NULL, "", "solo", "m", "sus4", "a very long name that is no chord", "M7"};
  const int no = sizeof odd / sizeof odd[0], nc = sizeof oc / sizeof oc[0];
  for (int i = 0; i < 3000; i++) {
    const li_input_t in = {odd[rand() % no], oc[rand() % nc], odd[rand() % no], odd[rand() % no], (uint32_t)rand()};
    li_step(&in, rand() % 5 ? 33u : (uint32_t)rand());
    li_draw(fb, bg + GUARD, i & 1 ? poll : NULL);
    if (rand() % 200 == 0) li_reset();
  }
  guards();
  // it recovers from them, and stays healthy over a long stretch (the phases wrap, the snow keeps falling)
  run(60, "m7", 2, .2f, 0, 60, 0); CHECK(li_wire_of(0) == 3 && li_bird_shown(3) > .99f);
  for (int i = 0; i < 400000; i++) { run(40.f + (float)(i / 997 % 50), kChordName[i / 401 % 12], (float)(i % 401) / 100.f, (float)(i % 90) / 300.f, (uint32_t)(i / 15), 1, 0); if (i % 200 == 0) li_draw(fb, bg + GUARD, poll); }
  guards();
  // hours of uneven singing: the snow stays spread out instead of bunching into rows
  li_reset();
  { float l = .05f; for (int i = 0; i < 1000000; i++) { l += (float)(rand() % 201 - 100) * 1e-4f; l = l < 0.f ? 0.f : l > .13f ? .13f : l; run(60, "solo", 0, l, 0, 1, 0); } }
  int n = 0, same = 0;
  for (; !isnan(li_flake_y(n)); n++) { CHECK(li_flake_y(n) >= -3.1f && li_flake_y(n) <= 240.f); for (int j = 0; j < n; j++) same += fabsf(li_flake_y(j) - li_flake_y(n)) < .01f; }
  CHECK(n > 20 && same < 5);
  // however fast the octaves come, a bird flies instead of jumping, and it lands on its wire
  for (int every = 1; every < 12; every++) {
    li_reset(); run(60, "solo", 0, .1f, 0, 20, 0);
    const float home = li_bird_y(0); float was = home;
    for (int i = 0; i < 200; i++) { run(i / every % 2 ? 60.f : 72.f, "solo", 0, .1f, 0, 1, 0); CHECK(fabsf(li_bird_y(0) - was) < 16.f); was = li_bird_y(0); }
    run(60, "solo", 0, .1f, 0, 20, 0); CHECK(fabsf(li_bird_y(0) - home) < .001f);
  }
  // same start, same inputs: same picture, and nothing drawn since the first one has left a trace in the filler
  li_reset(); run(55, "M9", 1.5f, .2f, 1, 50, 0); li_draw(fb, bg + GUARD, NULL); CHECK(!memcmp(a, fb, sizeof a));
  printf("lights_test: %lu checks, %lu failed\n", n_checks, n_fail);
  return n_fail != 0;
}

// Babble (src/babble.h, compiled unchanged): every dialect and amount, on gates, on a clock and by herself. The mouth stays
// in range whatever is played, every note gets its syllable, notes end, and no cable change leaves her stuck.
#include "babble.h"
#include <stdio.h>
#include <stdlib.h>
using namespace babble;
static unsigned long n_checks, n_fail;
#define CHECK(c) do { n_checks++; if (!(c)) { n_fail++; if (n_fail < 20) printf("FAIL line %d: %s\n", __LINE__, #c); } } while (0)
static Babble b;
static int max_seg;
static bool in(float x, float lo, float hi) { return x >= lo && x <= hi; }         // (false for NaN)
static void ms(float knob, Babble::Mode m, bool rise, bool gate) {
  b.Step(knob, m, rise, gate);
  const Mouth& c = b.sp.c;
  bool ok = c.fr >= 0 && c.fr < FR_N && in(c.av, 0, 1.01f) && in(c.ah, 0, 1) && in(c.af, 0, 1) && in(c.nose, 269, 2401) && in(c.kf, 1250, 3000) && in(b.semiT, -20, 20);
  for (int k = 0; k < 3; k++) ok = ok && in(c.F[k], 190, 3500) && in(c.B[k], 40, 500);
  CHECK(ok && b.iph <= b.nph && b.nph <= Babble::kPhrase && b.sp.n <= Speaker::kMax && b.sp.i <= b.sp.n);
  if (b.sp.n > max_seg) max_seg = b.sp.n;
}
static void start(int amount = 1) { b.Init(39); b.Reset(); b.chance = amount == 1 ? 1.f : .3f; b.rest = amount == 1 ? 1.f : 8.f; }
static float loud(void) { const Mouth& c = b.sp.c; return c.av + c.ah + c.af; }

int main(void) {
  // the knob: six dialects in order, Storyteller in the middle, no gap and no step back
  CHECK(Babble::Nearest(0) == LULLABY && Babble::Nearest(.25f) == BRIGHT && Babble::Nearest(.5f) == STORYTELLER && Babble::Nearest(1) == BOUNCY && Babble::Nearest(-1) == LULLABY && Babble::Nearest(2) == BOUNCY);
  for (float k = .46f; k < .54f; k += .005f) { b.Knob(k); CHECK((b.A == STORYTELLER && b.fr == 0) || (b.A == BRIGHT && b.fr == 1)); }
  for (int i = 1; i <= 1000; i++) CHECK(Babble::Place(i / 1000.f) > Babble::Place((i - 1) / 1000.f) && Babble::Place(i / 1000.f) - Babble::Place((i - 1) / 1000.f) < .01f);
  // the language: 14 words that are the same every time
  start(); Babble::Word w0[Babble::kWords]; for (int i = 0; i < Babble::kWords; i++) w0[i] = b.lex[i];
  for (int i = 0; i < 5000; i++) ms(.5f, Babble::FREE, false, false);
  start(); for (int w = 0; w < Babble::kWords; w++) { CHECK(b.lex[w].n >= 1 && b.lex[w].n <= 4); for (int j = 0; j < b.lex[w].n; j++) CHECK(b.lex[w].s[j].on == w0[w].s[j].on && in(b.lex[w].s[j].nu, 0, 1)); }
  // by herself: she keeps talking, with rests; babbling less means longer rests
  for (int d = 0; d <= 20; d++) {
    int talk[2];
    for (int a = 1; a <= 2; a++) { start(a); int run = 0, longest = 0; talk[a-1] = 0;
      for (int i = 0; i < 60000; i++) { ms(d / 20.f, Babble::FREE, false, false); if (b.sp.idle) { if (++run > longest) longest = run; } else { run = 0; talk[a-1]++; } }
      CHECK(longest < (a == 1 ? 1000 : 7200) && longest > 250); }
    CHECK(talk[0] > 40000 && talk[1] < talk[0]); }
  // on gates: a new syllable for every note, and silence after it
  for (int d = 0; d <= 20; d++) for (int a = 1; a <= 2; a++) for (int per = 100; per <= 1000; per += 300) {
    start(a); int late = 0;
    for (int k = 0; k < 60; k++) {
      int began = -1; for (int i = 0; i < per; i++) { ms(d / 20.f, Babble::GATE, i == 0, i < per * 7 / 10); if (began < 0 && b.since == 0 && !b.pend) began = i; }
      late += began < 0 || began > 130; }
    CHECK(late == 0);
    for (int i = 0; i < 700; i++) ms(d / 20.f, Babble::GATE, false, false);
    CHECK(b.sp.idle && loud() == 0);
    ms(d / 20.f, Babble::GATE, true, false); for (int i = 0; i < 900; i++) ms(d / 20.f, Babble::GATE, false, false);   // shorter than a control step
    CHECK(b.sp.idle); }
  // short gates and triggers: the vowel is always heard, for 30 ms or more
  for (int d = 0; d <= 20; d++) for (int g = 1; g <= 120; g += 17) {
    start(); int none = 0;
    for (int k = 0; k < 60; k++) { int v = 0; for (int i = 0; i < 700; i++) { ms(d / 20.f, Babble::GATE, i == 0, i < g); v += !b.sp.idle && b.sp.i >= b.sp.vowEnd - 1 && b.sp.i < b.sp.codaAt && b.sp.c.av > .3f; } none += v < 30; }
    CHECK(none == 0); }
  // fast lines, short and long gates, and fast clocks: every note still has its vowel (the first two set the speed)
  for (int d = 0; d <= 20; d++) for (int per = 80; per <= 500; per += 20) for (int g = 0; g <= 9; g += 3) {
    start(); int none = 0;
    for (int k = 0; k < 120; k++) { int v = 0; for (int i = 0; i < per; i++) { ms(d / 20.f, g ? Babble::GATE : Babble::CLOCK, i == 0, i < per * g / 10); v += !b.sp.idle && b.sp.i >= b.sp.vowEnd - 1 && b.sp.i < b.sp.codaAt && b.sp.c.av > .25f; } none += k > 1 && v < 20; }
    if (none) printf("  dialect %.2f, %d ms a note, gate %d0%%: %d of 120 without a vowel\n", d / 20.f, per, g, none);
    CHECK(none == 0); }
  // uneven rhythms: the short notes too, from the second time round
  static const int R[8][5] = {{188,188,125}, {500,500,125}, {300,300,100}, {240,240,120,240,360}, {265,265,176}, {250,125}, {90,600}, {1000,1000,1000,1000,80}};
  for (int d = 0; d <= 20; d++) for (int r = 0; r < 8; r++) for (int g = 0; g <= 95; g += 19) {
    start(); int none = 0, len = 0; while (len < 5 && R[r][len]) len++;
    for (int k = 0; k < 30 * len; k++) { int v = 0; const int per = R[r][k % len]; for (int i = 0; i < per; i++) { ms(d / 20.f, g ? Babble::GATE : Babble::CLOCK, i == 0, i < per * g / 100); v += !b.sp.idle && b.sp.i >= b.sp.vowEnd - 1 && b.sp.i < b.sp.codaAt && b.sp.c.av > .25f; } none += k > len && v < 20; }
    if (none) printf("  dialect %.2f, rhythm %d, gate %d%%: %d without a vowel\n", d / 20.f, r, g, none);
    CHECK(none == 0); }
  // babbling less: the notes that are only a vowel are as loud as the others in every dialect
  for (int d = 0; d <= 20; d++) { start(2); float sum[2] = {0, 0}; int num[2] = {0, 0};
    for (int k = 0; k < 400; k++) { float top = 0; for (int i = 0; i < 500; i++) { ms(d / 20.f, Babble::GATE, i == 0, i < 400); if (i < 200) top = fmaxf(top, b.sp.c.av); } sum[b.plain] += top; num[b.plain]++; }
    CHECK(num[0] > 40 && num[1] > 40 && sum[1] / num[1] > .85f * sum[0] / num[0]); }
  // a cable pulled right after a note and put back later: the speed is measured afresh
  start(); for (int i = 0; i < 1000; i++) ms(.5f, Babble::GATE, i % 100 == 0, i % 100 < 50);
  for (int i = 0; i < 5000; i++) ms(.5f, Babble::FREE, false, false);
  ms(.5f, Babble::GATE, true, true); CHECK(b.Quick() >= Babble::kClkGone);
  for (int i = 0; i < 1000; i++) ms(.5f, Babble::GATE, i % 500 == 0, i % 500 < 435);
  for (int i = 0; i < 1000; i++) { ms(.5f, Babble::CLOCK, i % 500 == 0, false); CHECK(i < 1 || b.Quick() >= 499); }
  // one long gate after steady notes, in Bright and Bouncy: its extra syllables have their whole consonants
  for (int d = 0; d < 2; d++) for (int per = 100; per <= 500; per += 50) { float len[2] = {0, 0}; int num[2] = {0, 0};
    for (int k = 0; k < 200; k++) { start(); b.rng = 5 + k * 7919; for (int i = 0; i < 9 * per; i++) ms(d ? 1.f : .25f, Babble::GATE, i % per == 0, i % per < per * 7 / 10);
      for (int i = 0; i < 1500; i++) { ms(d ? 1.f : .25f, Babble::GATE, i == 0, true); const int late = i >= per; if (b.since == 0 && (late || i == 0) && b.sp.vowEnd > 1) { num[late]++; for (int j = 0; j < b.sp.vowEnd - 1; j++) len[late] += b.sp.q[j].ms; } } }
    CHECK(num[0] > 30 && num[1] > 30 && len[1] / num[1] > 45 && len[1] / num[1] > .7f * len[0] / num[0]); }
  // VOWEL moving all the time while she talks by herself: she still pauses
  for (int hz = 1; hz <= 20; hz++) {
    start(); int run = 0, longest = 0, quiet = 0;
    for (int i = 0; i < 60000; i++) { ms(.5f + .5f * sinf(i * .0006283f * hz), Babble::FREE, false, false); quiet = b.sp.idle ? quiet + 1 : 0; run = quiet > 100 ? 0 : run + 1; if (run > longest) longest = run; }
    CHECK(longest < 8000); }
  // the knob turned in the middle of a phrase: the new dialect's sounds within a word (a rolled R is only in Rolling)
  for (int k = 0; k < 200; k++) { start(); b.rng = 77 + k; int n = 0; for (int i = 0; i < 1500 + 40 * k; i++) ms(1, Babble::GATE, i % 300 == 0, i % 300 < 200);
    for (int i = 0; i < 3000 && b.phAt != Babble::Place(.667f); i++) { ms(.667f, Babble::GATE, i % 300 == 0, i % 300 < 200); n += i % 300 == 0; } CHECK(n <= 8); }
  // on a clock: a syllable each pulse, words get their endings, never faster than she can talk, and it ends when the clock does
  for (int d = 0; d <= 20; d++) { static const int P[6] = {5, 21, 100, 250, 600, 3000};
    for (int p = 0; p < 6; p++) { start(); int syl = 0, coda = 0; const int T = P[p] * 40 < 12000 ? 12000 : P[p] * 40;
      for (int i = 0; i < T; i++) { ms(d / 20.f, Babble::CLOCK, i % P[p] == 0, false); if (b.clkT == 0) syl++; coda += b.sp.InCoda(); }
      const int want = T / P[p] < T / 80 ? T / P[p] : T / 80; CHECK(syl <= want + 1 && syl >= want * 3 / 4);
      if (P[p] >= 250) CHECK(coda > 0);
      for (int i = 0; i < 4600; i++) ms(d / 20.f, Babble::CLOCK, false, false);
      CHECK(b.sp.idle && loud() == 0); } }
  // cables: from any state to any other she carries on
  start(); srand(4);
  for (int k = 0; k < 4000; k++) {
    const Babble::Mode m = (Babble::Mode)(rand() % 3); const float v = rand() % 3 ? (rand() % 1001) / 1000.f : b.D.mouth; const int len = 1 + rand() % 900;
    b.chance = rand() % 2 ? 1.f : .3f; bool g = rand() & 1;
    for (int i = 0; i < len; i++) { const bool r = rand() % 120 == 0; if (r) g = true; else if (rand() % 90 == 0) g = false; ms(v, m, r, g); }
    if (k % 8 == 0) { b.rest = 1; int said = 0; for (int i = 0; i < 3000; i++) { ms(v, Babble::FREE, false, false); said += b.since == 0; } CHECK(said >= 2); } }   // never a note that hangs
  CHECK(max_seg < Speaker::kMax);                        // nothing was left out for want of room
  // a poor random state cannot hang her
  start(); for (int i = 0; i < 3000; i++) { b.rng = 0; ms(i % 1001 / 1000.f, Babble::FREE, false, false); }
  printf("babble_test: %lu checks, %lu failed (longest syllable: %d of %d segments)\n", n_checks, n_fail, max_seg, Speaker::kMax);
  return n_fail != 0;
}

// Yuna: the String lights picture. Birds in scarves sit on five wires hung with bulbs, on a snowy evening.
//   VOWEL   how wide the beaks open, and the colour of the bulbs
//   PITCH   which wire each bird sits on, one wire per octave (C to B); higher birds are a little smaller
//   CHORD   up to three more birds fly in, one per chord note, and light their own wires
//   level   the bulbs brighten and the snow falls faster; when it is quiet the birds close their eyes
// Pure drawing and animation: no HAL in here, so tests/lights_test.c compiles this file unchanged on the host.
#pragma once
#include <stdint.h>
#include <stdbool.h>

#define LI_FRAME_BYTES 115200u                 // 240 x 240 RGB565, wire (big-endian) order

typedef struct {
  float pitch_hz;                              // the note she sings
  const char* chord;                           // chord name as voice_get_status() gives it ("solo", "m7", ...)
  float vowel;                                 // 0..4 = AH EH EE OH OO, morphing in between
  float level;                                 // output level (voice_status_t.level)
  uint32_t onsets;                             // counts up on each gate / clock note
} li_input_t;

// VOWEL knob reading (0..1) -> 0..4, the same split voice.cpp makes: with no cable in VOWEL the left 60 % is the
// vowel morph and the rest (syllables, RAW) shows AH; with a cable the first 92 % is the morph.
float li_vowel_from_knob(float k, bool cv_patched);

// The still part of the picture (sky, hills, trees), drawn once into a buffer of its own.
// Every buffer is LI_FRAME_BYTES long and 4-byte aligned.
void li_background(uint8_t* bg);
// Moves everything on by ms (one frame) and draws the picture into fb. poll (may be NULL) is called every few
// hundred microseconds of work, so the knobs stay live while it draws.
void li_step(const li_input_t* in, uint32_t ms);
void li_draw(uint8_t* fb, const uint8_t* bg, void (*poll)(void));
void li_reset(void);                           // back to the start: one bird, no chord, dark bulbs

// for the tests
int  li_wire_of(int bird);                     // 0 (lowest) .. 4
float li_bird_shown(int bird);                 // 0 = away .. 1 = sitting
float li_bird_y(int bird);                     // where its feet are drawn
float li_flake_y(int flake);                   // NAN past the last one

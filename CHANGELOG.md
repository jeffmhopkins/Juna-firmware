# Yuna firmware changes

## Juna (Dec 28 2026), an unofficial build on top of 1.0.0
- New screen mode **String lights**: birds on five wires hung with bulbs on a snowy evening. VOWEL opens the beaks and
  colours the bulbs, PITCH picks the wire (one per octave), CHORD brings up to three more birds, and the bulbs follow
  her level. Like Display and Scope it only sings, no spoken lines. A module
  with no saved settings starts in it; otherwise the saved mode is kept.
- New **menu** on the SHH button: hold it 2 s. Tap for the next item, hold to pick; it closes on Exit, when
  a screen is picked, or after 10 s untouched. A short tap outside the menu still mutes. It works on every screen (from Screen off it lights up) and with
  PITCH CV patched, but not while a computer has her card. The power-on hold still steps the screen mode.
  - Screen; Vibrato and Glide (tap through steps, or turn VOICE / PITCH as before); Vibrato speed; Glide style
    (Connected, or Always: also after a gap in GATE); Note tail (the fall after a gate); Clocked chord (Arpeggio, or
    Together); Power-on (Singing or Muted).
  - The defaults are the 1.0.0 behaviour (vibrato 12 cents, glide 60 ms, the first choice of the others). Changes are kept across power-off, saved when the menu closes.
- New **Babble** mode, in the menu, off by default: she speaks a made-up language. VOWEL (knob or CV) picks the dialect:
  Lullaby, Bright, Storyteller (12 o'clock), Rolling, Hushed, Bouncy.
  - GATE: each gate sings a syllable, held as long as the gate (in Bright and Bouncy a long one often gets more syllables). Notes under a quarter
    of a second make the consonants shorter for the next eight notes, so that vowels are still heard; only the first short note may miss its vowel. CLOCK without GATE: a syllable each pulse, at most one every
    80 ms (a slow clock can get more syllables too, as with gates); after the last pulse she finishes the note (held 4 s at most). Neither: she talks at her own pace, and her pitch moves like speech.
  - A lot: every note. Some / A little: about half / a fifth of the words, plain vowels between; by herself, longer rests.
  - PITCH, CHORD, VOICE, glide and vibrato work as before. Note tail, CHOP's hits and the VOWEL knob's own syllables and RAW
    do not apply. The birds' beaks and the bulbs follow the vowel she is saying, and Display shows the dialect.
  - Speech by rule after D. H. Klatt (1980), own code (`src/babble.h`). Babble has its own compiled copy of the audio
    loop. While it is off the synth sounds the same as before: every sample equal, except rounding in the MA syllable (below -115 dB).
- The face modes are called Juna on the screen. File names on the card, the band bus, USB and updates still say Yuna.
- The version number stays 1.0.0, so an official YUNA.UPD with a higher version still installs over it.

## 1.0.0 (Dec 19 2026), first shipping release
- Same code as 0.9.6, released after the 1.0 tests passed on two units: card updates (install, already current,
  crash rollback, USB-C install from either bank, power cut during an update), the two-module band bus, V/OCT
  tuning (within 1 cent per octave on both units) and a 12-hour PERF soak with no restarts and no new audio dropouts.

## 0.9.6 (Dec 18 2026), release candidate for 1.0
- Built with the production update key (BD59F8EA). From this version, card and USB-drive updates must be signed by
  Living Music Machines. Installing over USB-C (DFU) stays open to anyone.
- On USB power alone (no rack power) her face shows "No rack power / USB: updates only": the knobs, CV and OUT need
  the rack's +-12 V.
- The USB drive screen says how to give her card back ("Eject the drive to give her card back").
- Band bus fixed: the data-phase bit timing was out of the chip's range (TSEG1 39, limit 32), so every frame failed
  its own bit check and the controller went bus-off, with or without a cable. Now 2 Mbit/s data (prescaler 2,
  1+19+5 tq), with compile-time range checks on every timing value. First two-module bus test passed Dec 18.
- Serial `i` also prints the bus controller's last error (arbitration and data phase).
- V/OCT scale corrected to the rev 4.x hardware: 10.0 octaves across the ADC (was 11.5, which would need RV5 at the
  very end of its travel). Untrimmed units now land within a few cents per octave; RV5 trims each one exactly
  (clockwise widens the octaves, about 12 to 16 cents per octave per turn).
- Code reorganised for the open-source release: the application is split by job (see `src/app.h`), version-history
  comments moved here. Behaviour unchanged otherwise.

## 0.9.5 (Dec 15 2026)
- PERF: each gate flashes the screen magenta (side glow plus a light wash, 260 ms).
- PERF: dance speed follows CLOCK more strongly: (tempo / 120 BPM) squared, 0.60x to 1.50x.

## 0.9.4 (Dec 13 2026)
- Line files can't shift subtitles: line numbers are fixed by file, and a LINE file copied in many pieces still loads
  (768 pieces allowed).
- A bad line file shows a yellow notice on screen for 15 s after the card is read.

## 0.9.3 (Dec 13 2026)
- PERF follows CLOCK: dance speed follows the tempo, and cuts between dance segments land on beats.
- PERF shows GATE: a magenta flash on each new gate.

## 0.9.0 (Dec 5 2026)
- Firmware updates from the card (YUNA.UPD, signed), with automatic rollback if a new version fails to start.
- USB drive mode: with USB-C on a computer, her card appears as a disk.
- The band bus: modules on the side ports find each other and never talk over each other; line packs that play only
  when given band mates are present.

## 0.8.x (Nov 2026)
- Screen modes: Yuna, Yuna + subtitles, settings display, scope, off (hold SHH at power-on).
- Glide (hold SHH, turn PITCH) and vibrato (hold SHH, turn VOICE), saved.
- Articulation and syllables on GATE and CLOCK; the 16-voice bank; harmony chords (Plaits chord set).
- Startle on a knock, the sleep ladder (yawn 30 min, drowsy 35, asleep 40), glances when a cable goes in.

## 0.7.x and earlier (Oct 2026)
- The face from clips on the card, spoken lines with their sound, CHAT / PERF / SHH.

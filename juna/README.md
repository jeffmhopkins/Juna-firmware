# Juna

An unofficial build of Living Music Machines' Yuna firmware 1.0.0, with a **String lights** screen and a **menu** on the
SHH button. It is not made or supported by Living Music Machines. What changed: `../CHANGELOG.md`.

- `juna.bin`: the firmware, built from this repository with Arm GNU Toolchain 13.2.1. A build of your own should differ
  only in the date and time stamped inside; another compiler version gives a different file.
- `flash-and-restore.md`: how to back up, install and go back. Read it before installing.
- `yuna-1.0.0-rebuilt-from-source.bin`: the maker's unmodified 1.0.0 source, compiled the same way. Not the maker's own file.
- `SHA256SUMS.txt`: checksums of the two firmware files (`sha256sum -c SHA256SUMS.txt`).
- `simulator/`: runs the real firmware file on a software model of the board.
- `THIRD_PARTY_LICENSES.txt`: license texts of the libraries inside the two firmware files (see also
  `../THIRD_PARTY_NOTICES.md` and `../LICENSE`).

## Simulator
It covers the screen, knobs, jacks, SHH button, sound, card reading and the settings in flash. It does not cover USB or
true timing. The face clips it uses are plain colours with a moving bar, not the maker's videos.

Needs gcc, `arm-none-eabi-nm`, ffmpeg and Python 3 with `unicorn`, `numpy` and `pillow`. After `make` in the repository,
in `simulator/` with bash (it writes large files there; the 55 s demo takes several minutes):

```
. ./lib.sh
bsim                                          # builds yunasim
syms $ELF syms.txt                            # must come from the same build as the .bin
python3 mkcard.py                             # card.img
python3 demo.py                               # demo.txt, the knob and button script
touch blank.img                               # empty settings flash
run demo ../../build/yuna_voice.bin syms.txt 55 card.img blank.img; cat demo.log
python3 vid2.py demo.mp4
```

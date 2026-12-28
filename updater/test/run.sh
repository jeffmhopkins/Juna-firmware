#!/bin/sh
# The updater's engine against a model of the chip's loader, and its settings against the firmware's own settings.c.
# Needs mono (mcs) and gcc. FW: a checkout of the firmware with the SHH menu (default: this repository).
set -e
cd "$(dirname "$0")"; FW=${FW:-../..}; mkdir -p ../build
sed 's/(uint32_t)&r)/(uintptr_t)\&r)/' $FW/src/settings.c > ../build/settings.c
gcc -O1 -g -fsanitize=address,undefined -I$FW/tests/mock -I$FW/src -Wno-int-to-pointer-cast settings_check.c ../build/settings.c $FW/src/ytext.c $FW/src/fontaa.c $FW/src/font8x16.c -lm -o ../build/settings_check
cd ..
R=; for f in juna juna-babble yuna-1.0.0-rebuilt; do R="$R -resource:firmware/$f.bin,$f.bin"; done
for f in lights display scope; do R="$R -resource:art/$f.png,$f.png"; done
mcs -langversion:5 -warnaserror -out:build/UnitTest.exe -main:UnitTest -r:System.Windows.Forms -r:System.Drawing $R src/*.cs test/UnitTest.cs
mono build/UnitTest.exe build/work build/settings_check

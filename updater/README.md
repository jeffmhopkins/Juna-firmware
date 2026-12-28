# Juna Updater

A Windows program that backs up, updates and restores a Yuna module over USB-C. Everything is in one file,
`JunaUpdater.exe`; there is nothing to install. It needs 64-bit Windows 10 or 11 and does not use the internet. (Windows on ARM is untested.)

## Use it
1. Switch the case off, take Yuna out far enough to reach the back, and connect her USB-C port to the computer. The cable must
   carry data.
2. Start `JunaUpdater.exe`. Windows does not know this program, so it may say "Windows protected your PC": choose **More info**,
   then **Run anyway**. If Smart App Control blocks it, there is no such choice; use the
   [manual steps](https://github.com/jeffmhopkins/juna-firmware/blob/main/juna/flash-and-restore.md) (there once pull request 1 is merged).
3. Click **Update**. The first time, Windows asks for permission to set up its own USB driver: choose **Yes**. If another program had set up a driver for this chip (DfuSe, Zadig), this replaces it if needed.

She normally switches to update mode by herself. If she does not, the program says when to hold the BOOT button on her back.

- **Update** saves the firmware that is on Yuna, installs Juna, compares every byte and restarts her.
- **Restore** puts a backup back, or the maker's 1.0.0 rebuilt from source, or any firmware file.
- **Back up only** changes nothing on Yuna.
- **Start-up settings** changes what the SHH menu sets, as she starts with it, with a picture and an explanation of every
  choice. It needs Juna on her.

Backups are in `Documents\Juna`, with a second copy in `%LOCALAPPDATA%\Juna\backups`. They are never overwritten. They hold the
firmware, not the microSD card, so copy the card yourself. A `YUNA.UPD` file on the card is renamed, because it could replace
the new firmware. `Documents\Juna\updater-log.txt` says what the program did.

## How it stays safe
- It reads the old firmware twice and saves it before it erases anything. If the readings differ, it stops.
- It only writes to a device that has Yuna's memory layout and firmware on it (or an unfinished install).
- The word she starts from is written last, after the rest has been checked. An interrupted install is recognised, never saved as a backup, and finished by clicking
  Update again. The chip's update mode is in ROM and cannot be overwritten.
- It never sends mass erase, read unprotect or option bytes, and never writes the second flash bank.

Licenses of the program and of the firmware inside it: `LICENSES.txt`.

## Build and test
`./build.sh` makes `JunaUpdater.exe` on Linux. `firmware/` holds what it installs: `juna.bin` (pull request 1),
`juna-babble.bin` (pull request 2) and the maker's source compiled unchanged.

- `test/run.sh`: the engine against a strict model of the chip's loader, with interruptions and bad reads and writes; settings
  against the firmware's own `settings.c`. It needs a checkout with the SHH menu: `FW=<folder> test/run.sh`.
- `test/e2e.py`: the program itself on Windows, clicked through, against `test/fake_yuna.py`, a simulated Yuna on a USB port in
  software. GitHub runs it after every change here.

The window is drawn by the program itself (`src/Art.cs`), and `src/Explained.cs` has the words and pictures for the settings.
The screens in `art/` come from the real `juna.bin` in the simulator (`juna/simulator`, pull request 1). Her face is on her card
and not in this program, so the two face modes show a simple drawing instead.

Neither replaces a real module: the chip's own loader and its timing have not been tested.

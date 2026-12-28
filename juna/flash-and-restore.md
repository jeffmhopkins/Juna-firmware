# Installing Juna on your Yuna module, and going back

You need a USB-C cable that carries data, a computer, and ideally a microSD card reader. Allow about 15 minutes, plus the time to copy the card. Without a card reader that copy can take several hours, because Yuna's own USB connection is slow. These steps follow the maker's own guide at https://livingmusicmachines.com/firmware, with a backup added first.

## The files

| File | What it is |
|---|---|
| `juna.bin` | Juna, your firmware (delete any older `juna.bin` from your computer first; in this one the SHH menu lists Babble): the maker's 1.0.0 source plus the String lights screen, the SHH menu and Babble mode. It replaces the earlier `yuna-string-lights.bin`. |
| `my-yuna-backup.bin` | You make this in step 2. It is an exact copy of the firmware on your module today, and your first choice for going back. |
| Official file | On the maker's release page: https://github.com/wjuseck/yuna-firmware/releases/latest. Download the `.bin` before you start. |
| `yuna-1.0.0-rebuilt-from-source.bin` | Last resort: the maker's unmodified 1.0.0 source, compiled by Claude. It is not the maker's own file. |

`SHA256SUMS.txt` is optional. It lets you confirm that the two firmware files downloaded intact.

## 1. Get ready

1. Turn the case off. Unscrew Yuna and lift her out far enough to reach the back. Leave the power cable connected, and rest her where no metal touches the board.
2. Take the microSD card out of the back and copy everything on it to your computer. If it has a file called `YUNA.UPD`, delete that file from the card. Eject the card and push it fully back into Yuna.
   - No card reader? Leave the card in. With the case off, plug Yuna into the computer by USB-C without holding any button, and the card appears as a drive. If she shows an "Updating" screen first, let it finish and restart, then carry on. Copy everything and let it finish, however slow it is. Then delete `YUNA.UPD` if it is there, eject the drive, and unplug the cable.
3. Plug the USB-C cable into the computer only.
4. Hold the small **BOOT** button on the back, between the microSD slot and the USB-C port. Keep holding it while you plug the cable into Yuna, then let go. The screen shows no picture. That is normal.

**If an install is ever interrupted,** unplug the cable from Yuna and repeat item 4. Do not make a second backup.

- Mac or Linux: run the same install command again (when going back, the one with `my-yuna-backup.bin`). In a new Terminal window, do the `cd` step first.
- Windows: do steps 2, 4 and 5 of the Windows list, choosing the same file you were installing. Skip step 3.

Update mode is built into the chip and cannot be overwritten, so you can always try again.

## 2. Back up, then install

Make the backup once, before the first install, and never overwrite it. Keep a second copy somewhere safe. If you already installed `yuna-string-lights.bin` or an earlier `juna.bin`, keep the backup you made before that and do not make a new one. If the backup itself gets cut short and you have not installed anything yet, delete the incomplete file and make it again.

To see a file's exact size, click it and press Cmd-I on a Mac. On Windows, right-click it, choose Properties, and read **Size**, not Size on disk.

### Mac or Linux

Install the tool once:

- **Mac:** `brew install dfu-util`. If Terminal says `command not found: brew`, install Homebrew from https://brew.sh first. The maker's guide has help if it still is not found.
- **Linux:** install `dfu-util` from your package manager. You may need `sudo` in front of the commands below.

Open Terminal, type `cd` and a space, drag the folder with the downloaded files onto the window, and press Return. Then run these one at a time.

Check that Yuna is found. Look for a line with `0483:df11`:

    dfu-util -l

**Backup.** Save what is on her now:

    dfu-util -a 0 -s 0x08000000:917504 -U my-yuna-backup.bin

Check that the backup file is exactly 917,504 bytes. If this first backup fails or the size is wrong, do not install. Nothing has been changed.

**Install** Juna:

    dfu-util -a 0 -s 0x08000000:leave -D juna.bin

Wait for `File downloaded successfully`. A warning about an invalid or missing DFU suffix, and an `Error during download get_status` line at the very end, are both harmless.

If a command cannot find her, unplug the cable, repeat item 4 of part 1, and try again. If that fails, try another cable, because some only charge.

### Windows

1. Install STM32CubeProgrammer from ST's website. ST asks for an email address first. It includes the USB driver.
2. Set the connection type to **USB**, press refresh until `USB1` appears, and press **Connect**. If it does not appear, unplug the cable, repeat item 4 of part 1, and try again. If that fails, try another cable.
3. In the memory view, set Address to `0x08000000` and Size to `0xE0000`, press **Read**, then use **Save As** (in the menu beside Read) to save it as `my-yuna-backup.bin`. Check that it is exactly 917,504 bytes. If this first backup is wrong, do not install. Nothing has been changed.
4. Open **Erasing & Programming**. Choose `juna.bin`, set Start address to `0x08000000`, tick **Verify programming** and **Run after programming**, and press **Start Programming**. Do not use Full chip erase.
5. When it says the download is complete, press **Disconnect**. A lost-connection message at this point is normal, because she has restarted.

## 3. First start

She restarts by herself. If no screen mode was ever saved on her, she starts in String lights. If one was (a past update from the card also saves one), she keeps it, so the face may show. You may also see a no-power notice or USB DRIVE, and a drive may appear on your computer. The screen stays dark if her last mode was Screen off. All of these are normal.

1. Eject the drive if one appeared, then unplug USB. Screw her back in with the case still off.
2. To be sure the face never shows, hold **SHH** and turn the case on. A list of screens appears. Keep holding. It moves one step every 1.5 seconds. Let go on **String lights**, the last of the six. If you miss it, keep holding and it comes round again.

She remembers the choice from then on. You can also change it later in the menu.

## The SHH menu

Hold **SHH** for 2 seconds while she is running. Then:

- **Tap** moves to the next item, or changes the value on an item's own page.
- **Hold** (a bit under a second) picks an item, and leaves its page when you are done.
- It closes on **Exit**, when you pick a screen, or after 10 seconds untouched. Changes are saved when it closes, so do not switch off before that.
- A short tap outside the menu still mutes her and brings her back.

| Item | Choices | Good to know |
|---|---|---|
| Screen | The six screens | Juna and Juna + subtitles are the face |
| Babble | **Off**, A lot, Some, A little | She sings and talks in a made-up language. See below |
| Vibrato | Off, 3, 6, **12**, 24 or 48 cents | Or turn VOICE while the menu is open |
| Vibrato speed | **By voice**, 3 to 7 Hz | Does nothing if Vibrato is off |
| Glide | Off, 15, 30, **60**, 120 or 240 ms | Or turn PITCH while the menu is open |
| Glide style | **Connected**, Always | Needs a GATE cable. Always also slides into notes that follow a gap |
| Note tail | **Normal**, 2x, 4x, Half | Needs a GATE cable. How long a note fades after the gate |
| Clocked chord | **Arpeggio**, Together | Needs a CLOCK cable, and CHORD not at off |
| Power-on | **Singing**, Muted | Tap SHH to unmute |
| Exit | | |

Bold is the original behavior, and what you get until you change it. PITCH and VOICE are held still while the menu is open, unless a cable is in that knob's own CV jack. With a cable there, the knob keeps playing as usual and cannot set glide or vibrato, so tap through the steps instead. If you turned one there, she picks the knob up again once you turn it back past where it was.

The menu does not open while a computer has her card.

### Babble

With Babble on, the **VOWEL** knob or its CV jack picks the dialect. From left to right: Lullaby, Bright, Storyteller (12 o'clock), Rolling, Hushed, Bouncy. A new dialect takes over from the next word or so, and the Display screen shows its name at once.

- **GATE patched:** each gate sings a syllable for as long as the gate lasts. In Bright and Bouncy a long gate often goes on with one or more extra syllables, about every quarter of a second.
- **Only CLOCK patched:** each pulse sings a syllable, and slow pulses in Bright and Bouncy often get extra ones too. Very fast clocks skip pulses, at most one syllable every 80 ms. When the clock stops she finishes the note and goes quiet, within about 4 seconds at most.
- **Neither patched:** she talks by herself, and PITCH sets where her voice sits.

*A lot* puts a syllable on every note. *Some* and *A little* leave more notes as plain vowels, or longer rests when she talks by herself (up to about 10 seconds with *A little*). Note tail has no effect while Babble is on. The setting is kept, so with Babble on she starts talking at power-on unless Power-on is set to Muted, a GATE or CLOCK cable is in, or a face screen has the lever at chat.

## 4. What to check

Do this at low volume first.

- The birds open their beaks when she sings and close their eyes when she is quiet.
- All four knobs feel as quick as before, and the sound has no clicks.
- A short tap on SHH mutes her, and holding it 2 seconds opens the menu.
- After turning the case off and on, she comes back in String lights.
- Turn Babble on, at A lot. Listen for clicks or dropouts in every dialect while the birds are on screen, with CHORD up and VOICE at a few places. This has only run in a simulator, so it is the first real test of its speed. If anything stutters, set Babble back to Off: she then sounds the same as without Babble.

## Going back

Repeat part 1. You can skip copying the card if you still have your copy, but do check it for `YUNA.UPD` and delete that file. Then install the backup you made. Do not make a new backup.

**Mac or Linux:** open Terminal, type `cd` and a space, drag in the folder that holds the backup, and press Return. Then run:

    dfu-util -a 0 -s 0x08000000:leave -D my-yuna-backup.bin

**Windows:** do steps 2, 4 and 5 of the Windows list, choosing `my-yuna-backup.bin` in step 4. Skip step 3.

If you have no backup, use the official `.bin` the same way. If you have neither, use `yuna-1.0.0-rebuilt-from-source.bin`.

When it finishes, eject the drive if one appeared, unplug USB, screw her back in with the case still off, and turn the case on.

A saved String lights choice and the menu's settings are harmless to the original firmware. It starts in the normal Yuna screen and ignores the rest.

If you only want the face back and not the old firmware, pick **Juna** under Screen in the menu.

## Good to know

- Juna reports itself as version 1.0.0, so a newer official `YUNA.UPD` on the card will install over it and remove String lights, the menu and Babble. The official 1.0.0 will not install from the card. It needs the USB-C steps above.
- The maker's one-year warranty excludes modifications. Ask them before you install if that matters to you.

# Hardware tests

**Status: open.** Version 1.0.0 has run with a Pixel 9 Pro XL on 25 December 2026, and was interrupted about every 30 seconds. Version
1.0.1 repairs that, and has not run with a Pixel yet. Everything that can be tested without one has been tested
with Android 17 emulators; [Validation](VALIDATION.md) has the results. What only a phone, a cable and a pair of eyes can show is
listed here.

You need the phone, its cable, a laptop with Windows 10 or 11, and about half an hour. Nothing here can damage the phone or delete
anything on it.

## Part 1: the guided test

PixelDesktopBridge has a test that goes through every acceptance criterion with you. It measures what can be measured, and asks you
only for what no program can see. It takes about five minutes.

1. Install PixelDesktopBridge and connect the phone as described in the [user guide](USER_GUIDE.md).
2. Open *Diagnostics* and click *Start the test*. Follow what it says. Use the keyboard and the trackpad of the laptop.
3. Click *Save the result*. The file contains the results and how they came about. It has no serial number in it.

| | Criterion | Measured | Asked |
|---|---|---|---|
| A | A Pixel 9 Pro XL connects over USB-C | model, Android version, kind and speed of the connection | |
| B | Android's own Desktop Mode appears on the computer | Android's window manager treats the display as a desktop | Do you see it? |
| C | Apps run in floating windows | two apps are floating, one has changed its place | You drag it |
| D | The laptop's keyboard and trackpad control it | the word you type has arrived | Were they the built-in ones? |
| E | The phone's screen can be switched off completely | Android reports it as off | Is it black? |
| F | The desktop keeps running while the screen is off | for a minute: screen off, phone awake, desktop open | Did it react? |
| G | The phone's screen can be switched on again | Android reports it as on | Is it on, does it react to touch? |
| H | Pulling the cable ends everything safely | the session notices, the desktop opens again, the screen is on at the end | Did the screen come on by itself? |
| I | No root, no unlocked bootloader | user of the commands, verified boot, bootloader | |
| J | Installed and started without complicated steps | | Was it? |

A step that could not be done is *not tested*. It never counts as passed.

## Part 2: what the guided test leaves out

Please note for each whether it behaved as described.

**The phone's screen**

1. Switch it off and touch it. *Nothing happens on the phone.*
2. Switch it off and press the power button once. *The screen comes on and stays on; the desktop stays open.*
3. Switch it off, wait ten minutes, change the light in the room, let a notification arrive. *It stays dark, or is dark again within
   two seconds.*
4. Switch it off and let an alarm ring or somebody call. *You hear it, and can answer on the desktop.*

**The power button, without changing any setting**

* Press it briefly while the desktop is open. *The phone's screen goes off, the taskbar stays, and the next press switches it on.*
* Close the desktop and press it again. *The phone goes to sleep and is locked, as always.*

**Apps of other makers**

* Open three that you use, among them one that is upright on the phone and a game. *Each can be moved, resized and closed. One that
  opens in fullscreen gets a window within a few seconds.* Please note the names of those that do not.

**Ends of a session**

5. End PixelDesktopBridge with the Task Manager while the phone's screen is off. *The phone's screen comes on within half a minute.*
6. Close the lid of the laptop, open it again after a minute. *The phone was normal in between; the desktop opens again.*
7. Pull the cable with two windows open, plug it in again within two minutes. *The same windows are back.*
8. Switch off *USB debugging* while the phone's screen is off. *The power button brings the screen back.*

**Input**

9. Scroll with two fingers, right-click, `Ctrl`+click, drag a file between two apps.
10. Type `@`, `€`, `{}`, `ß` and accents. *They are right after the keyboard layout has been chosen on the phone.*
11. Start with a locked phone and choose *Unlock from here*. *The PIN can be entered on the laptop, in a window that stays black.*

**Picture and sound**

12. Look at the page *Desktop*. *It names the graphics card as the decoder, and while
    something moves about 60 pictures per second, or 120 with a fast monitor.* Please note the number: nobody knows it yet.
13. Try every resolution, and *Match the window* in fullscreen. *Text is sharp, the pointer is exactly where you see it.*
14. Play a video in a browser. *Picture and sound come from the laptop and are in sync.*
    Connect headphones to the phone while it plays. *The sound moves to them, and back to the laptop when they are gone.*
    Then call somebody while the video plays, by phone and with a messenger. *The call stays on the phone, the video goes on playing on the
    laptop.* Again with headphones that the call does not use. *The video is in the headphones.*
    Choose a picture on the page *Wallpaper*. *Only the desktop shows it. The phone's home screen and lock screen stay as they are.*
15. Work for half an hour. *The phone gets warm at most, and its battery does not lose charge.*

**Carry on where you stopped**

Version 1.1.0 counts as finished only when these have been done with a real Pixel. Please note for every step what was different from before.

* **A** Open four apps on the desktop, among them a browser with two tabs and one app of another maker.
* **B** Move and resize them. **C** Minimize one. **D** Maximize another. **E** Choose a picture on the page *Wallpaper*. Take a photo.
* **F** Click *Stop desktop*. **G** Pull the cable, wait a minute. **H** Connect it again. *The start page offers "Resume previous session" and names the number of apps.*
* **I** Click it. **J** Compare with the photo. *The same windows at the same places, one minimized, one maximized, the same wallpaper. The browser has its tabs.*
* **K** Stop the desktop, restart Windows, open PixelDesktopBridge and resume. *As in J.*
* **L** Stop the desktop, restart the phone, unlock it and resume. *As in J. Apps may have lost what they had not saved.*
* Pull the cable in the middle of resuming, connect it again and resume. *Nothing is missing.*
* Click *Start new session*, close the empty desktop at once. *The saved one is still offered.*

**Preparation**

16. When the phone was connected for the first time, did PixelDesktopBridge ask to prepare it? *It may or may not: this tells
    whether this Pixel has floating windows switched on from the start.*

## Send the results

Open an [issue](https://github.com/mkstvefx/PixelDesktopBridge/issues) with the saved file, your notes for part 2 and, if something
went wrong, the report from *Diagnostics*, *Save report*. The page is public. The files name your phone's model and Android version,
but not its serial number.

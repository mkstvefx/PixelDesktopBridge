# Changelog

## 1.1.0

The desktop comes back as you left it. Tested with Android 17 emulators, and **not yet confirmed with a real Pixel**. This feature counts as finished only
after the [tests with a real phone](docs/HARDWARE_TESTS.md).

**New**

- **Resume previous session.** The phone remembers which apps were open, where their windows were and how large, which were minimized, maximized or in fullscreen, their
  order, the wallpaper, the resolution and the scale. Stop the desktop, pull the cable, restart Windows or the phone: one click brings it back, also on another
  computer. It is saved by itself after every change.
- **Start new session** opens an empty desktop. The saved one stays until something is open on the new one.
- PixelDesktopBridge says which apps came back with the state they had saved, which had to be opened anew, and which are missing. What an app shows
  again is up to the app; see the [user guide](docs/USER_GUIDE.md#carry-on-where-you-stopped).
- *Diagnostics* can delete the saved desktop from the phone. It contains names of apps and places of windows, never their contents, and other apps cannot read it.

**Repaired**

- **Windows could be open but invisible, or the desktop's own wallpaper could disappear.** To show the wallpaper, 1.0.2 took over a layer that Android's system UI
  uses as well. In the emulator this went wrong now and then after a restart of the phone. The wallpaper now has a place that nothing else uses.
- **Switching the full screen on and off quickly, twice in a row, could leave the desktop at the wrong size.** The repair for this worked only the first time.

## 1.0.2

Repairs what the owner found with a real Pixel 9 Pro XL, and adds a wallpaper of its own and smart sound. Tested with Android 17
emulators, and **not yet confirmed with a real Pixel**. To update from 1.0.1, click *Update now*. From 1.0.0, download `PixelDesktopBridge-1.0.2-x64-setup.exe` and open it;
settings are kept.

**Repaired**

- **Apps that could not be moved, resized or closed.** Some apps open in fullscreen, without a title bar. They now get a normal window
  after a few seconds. *Put apps into windows* on the page *Desktop* does it at any time.
- **The desktop froze or lost its taskbar when the phone was switched off with its power button.** Now the button switches only
  the phone's screen off while a desktop is open, and the desktop stays as it is. **It then does not lock the phone** until the desktop
  is closed. If you want that, switch *The phone's power button turns only its screen off* off in the settings.
- **Switching the phone's screen on or off sometimes did nothing**, if PixelDesktopBridge was just asking the phone about its state. An
  answer from before the switch no longer counts.
- **The desktop could keep the wrong size** when its window was made larger and right after that smaller again, or the other way
  round, for example with fullscreen. Now it follows a few seconds later.
- **An empty desktop without a taskbar** is opened once more. Before, Android's launcher was started again, which seldom helps on
  Android 17.2 when no app is open.
- **Checking the phone again** sometimes did nothing, if PixelDesktopBridge was just asking it. Now it asks once more.
- **"Restart the phone once" right after that restart.** A phone that is still busy with starting is now asked again.

**New**

- **A wallpaper of its own for the desktop.** The new page *Wallpaper* shows the pictures on your phone. The one you click becomes the
  wallpaper of the desktop, and only of the desktop: the phone keeps its own for home screen and lock screen, and changing either one never
  changes the other. The choice is kept on the computer, and can be reset there.
- **Smart sound.** Headphones or a speaker connected to the phone come first, and the computer plays the sound only when nothing is
  connected. During a call, the call stays where the phone has it, and videos and music play on the computer, or on the phone's
  headphones if the call does not use them. The desktop stays open when this changes. *Smart sound* in the settings switches it off.
- **For every Pixel with Google's Desktop Mode.** Neither the model nor the number of the Android version decides any more, but what the
  phone says about itself: Desktop Mode, second displays, floating windows, screen, keyboard. *Diagnostics* shows each answer and
  the reason if something is missing. A phone without Desktop Mode never gets a copy of its screen instead. What has been tried is on
  the new page [Compatibility](docs/COMPATIBILITY.md). Only the Pixel 9 Pro XL has been so far.

**Smoother**

- **Up to 120 pictures per second**, if your monitor shows more than 75. Before, 60 was the limit.
- Android draws the desktop at the pace of the phone's own screen. During a session that pace is now kept up, also while the screen is off.
- PixelDesktopBridge asks the phone less often what is on the desktop.

## 1.0.1

Repairs what the first test with a real Pixel 9 Pro XL has shown. **If you have 1.0.0, please install this version:** download
`PixelDesktopBridge-1.0.1-x64-setup.exe` and open it. Settings are kept. It is not signed, so Windows may ask first: *More info*,
*Run anyway*. From this version on, updates need two clicks.

These repairs are tested automatically with Android 17 emulators, and **not yet confirmed with a real Pixel**.

**Repaired**

- **The desktop was interrupted again and again, about every 30 seconds.** On computers that decode the video with the graphics card,
  PixelDesktopBridge did not notice that the picture had arrived, and closed a desktop that worked. For the same reason the buttons
  on the page *Desktop* could not be used: fullscreen, and the phone's screen.
- **In a small window** Android squeezed apps and windows. Now everything on the desktop gets smaller together with the window, and as
  large as before when the window grows.
- After an interruption, the application says what the reason was.

**New**

- **Updates:** PixelDesktopBridge says when there is a new version. *Update now* downloads it, checks it, installs it and opens it.
  *Later* asks again the next time. This can be switched off in the settings.
- **Maximizing the desktop fills the whole screen**, without the taskbar of Windows. `F11` brings the window back. This can be switched
  off as well.
- The setting *Trackpad and mouse* now says what it does: with *The phone's own pointer* you see Android's pointer, which turns into an
  arrow at the edges of windows. It stays in the desktop until you press the right `Ctrl` key.

**Known**

- With the Windows pointer, which is the default, there is no arrow at the edges of Android's windows. They can be resized there all the
  same.

## 1.0.0

The first official release. It is tested automatically with Android 17 emulators on Windows, and **not yet with a real Pixel**. The
[hardware test](docs/HARDWARE_TESTS.md) that is built in shows in five minutes whether everything works with yours.

**To install**, download `PixelDesktopBridge-1.0.0-x64-setup.exe` and open it. It is not signed, so Windows may ask first: *More
info*, *Run anyway*. The [user guide](docs/USER_GUIDE.md) says how to connect the phone.

**Works, tested with Android 17 emulators**

- Android's own Desktop Mode in a window on Windows, over the connection that a USB cable makes
- Apps in floating windows: moving, resizing, maximising, closing; a taskbar that comes back by itself if Android loses it
- Keyboard and mouse or trackpad, including right-click, scrolling, and clicks with `Ctrl` and `Shift`
- The phone's screen off and on again, while the desktop keeps running
- The phone restores itself when a desktop ends, for whatever reason
- The desktop opens again after an interruption, with the same windows
- Clipboard in both directions
- Desktop that follows its window, or a fixed resolution up to 3840 × 2160; scale from 75 to 300 %
- Unlocking the phone from the computer
- One click to prepare phones that need the developer option *Enable freeform windows*
- Diagnostics with log and report, and a guided hardware test
- Installer without administrator rights, uninstaller

**Built in, but not fully tested yet, because it needs a real phone or a computer with sound and a graphics card**

- Sound on the computer (tested with an emulator on Linux, not on Windows)
- Decoding the video with the graphics card
- Several phones at a time (choosing one is tested with simulated phones)

**Not included**

- Gestures with more than two fingers, touch input from the computer
- Pictures and files in the clipboard (files can be dropped onto the desktop instead)
- Wireless connections, on purpose

**Planned**

- A signed installer
- Automatic updates, if wanted
- A version for Windows on ARM

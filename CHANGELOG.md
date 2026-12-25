# Changelog

## 1.0.0

The first official release. It is tested automatically with Android 17 emulators on Windows, and **not yet with a real Pixel**. The
[hardware test](docs/HARDWARE_TESTS.md) that is built in shows in five minutes whether everything works with yours.

**To install**, download `PixelDesktopBridge-1.0.0-x64-setup.exe` and open it. It is not signed, so Windows may ask first: *More info*,
*Run anyway*. The [user guide](docs/USER_GUIDE.md) says how to connect the phone.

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

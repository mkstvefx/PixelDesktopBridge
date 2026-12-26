# Troubleshooting

The page *Diagnostics* shows what PixelDesktopBridge knows about your phone, and its log. *Save report* writes both to a text file
that you can attach to an [issue](https://github.com/mkstvefx/PixelDesktopBridge/issues). It contains no serial number, no names
of files and no names of your apps.

## The phone is not found

**“Connect your Pixel”, although it is connected.** Windows does not see the phone.

- Use another cable. Many cables only charge. A cable is fine if the phone shows up in Windows Explorer when you choose *File
  transfer* in the phone's USB notification.
- Use another USB port, without a hub or a docking station in between.

**“Switch on USB debugging”.** Windows sees the phone, but it does not accept commands.

- Is *USB debugging* switched on in *Developer options*? Some companies forbid it on work phones.
- Unplug the phone and connect it again.
- If it is switched on and nothing helps, Windows may use a wrong driver. Pixels tell Windows by themselves to use its own driver
  for USB debugging, but an older driver from another program can get in the way. Open Windows' *Device Manager*, look for an entry
  with *ADB* or *Android*, and choose *Uninstall device*, with *Attempt to remove the driver*. Then connect the phone again.
  Google's [USB driver](https://developer.android.com/studio/run/win-usb) is the last resort.

**“Allow this computer on your phone”.** Unlock the phone; the question only appears then. If it does not come, unplug the phone
and connect it again. If it still does not come, choose *Revoke USB debugging authorizations* in *Developer options* and connect it
once more.

**“Phones cannot be reached”.** ADB, which talks to the phone, does not start or does not answer. A security program may block
`adb.exe` in the folder of PixelDesktopBridge, or another program may use its port, 5037.

**The phone appears and disappears.** Nearly always the cable or the port.

## The desktop does not open

**“Desktop Mode is not possible”.** The text says why. Google has to have built Desktop Mode into the phone's Android, and before
Android 17 it may work only with a monitor. If the phone offers a system update, install it. [Compatibility](COMPATIBILITY.md) has the details.

**“Android did not turn the display into a desktop”.** Android has created the display, but no desktop on it.

- Restart the phone, then try again.
- Is the phone managed by a company, or does it use a third-party launcher as its only one? Try the launcher that came with it.
- Please send a report. It says what Android has answered.

**It waits for the phone to be unlocked.** Android opens no desktop on a locked phone. Unlock it once.

**Windows have no title bars.** The phone has not been prepared, or the developer option *Enable freeform windows* has been
switched off since. Restart the phone and connect it; PixelDesktopBridge will ask to prepare it if that is necessary.

**The taskbar is missing.** Android's launcher sometimes takes it away while the phone is busy, for example right after a restart.
Wait 20 seconds: PixelDesktopBridge notices it and opens an empty desktop once more. If apps are open it starts the launcher again, and
your windows stay. If that does not help, the page *Desktop* offers *Open again*.

**The taskbar disappears when I switch the phone off with its power button.** Install 1.0.2
or newer. There the button switches only the phone's screen off while a desktop is open. If the taskbar still disappears, check that
*The phone's power button turns only its screen off* is on in the settings. With 1.0.1, use *Turn phone screen off* or `Ctrl+Shift+F9`.

**An app fills the desktop and cannot be moved.** Some apps open in fullscreen. PixelDesktopBridge gives them a window after a few
seconds, once for each app. If one is in fullscreen later, click *Put apps into windows* on the page *Desktop*.

**“The desktop window closed because of an error”.** Choose the video format *H.264* and switch *Decode video with the graphics
card* off. If the desktop opens then, switch it on again to see which of the two it was.

## Picture and sound

**The picture stutters.** Choose 60 or 30 *Pictures per second*, a lower video quality or a smaller resolution. Connect the phone directly
to the computer. If the phone is hot, let it cool down; it slows itself down on purpose.

**Everything is too small or too large.** Change *Scale*. It works at once. In a small window things are smaller than chosen. Make the
window larger, or maximize it.

**The desktop closes and opens again about every 30 seconds.** Version 1.0.0 does that on computers with a graphics card. Install the
newest version.

**The taskbar of Windows is visible in fullscreen.** Press `F11`, or switch *Maximizing fills the whole screen* on in the settings.

**There are three buttons (◀ ● ■) in the taskbar.** They are Android's, and appear if the phone uses *3-button navigation*. On the
phone: *Settings*, *System*, *Navigation mode*, *Gesture navigation*.

**An app stays black.** It protects its content from being recorded. Android enforces that, and PixelDesktopBridge does not get
around it.

**Everything is black, and the dashboard says that the phone is asleep.** Somebody has pressed the phone's power button, or
right `Ctrl`+`P`. Click *Wake phone* on the page *Desktop*.

**The sound is very quiet.** Turn the phone's volume up with right `Ctrl`+`↑` in the window of the desktop. Android has a volume
of its own for sound that goes to the computer, and remembers it.

**No sound on the computer.** Headphones or a speaker connected to the phone, also by Bluetooth, play it instead. Disconnect them
if you want it on the computer. Otherwise look at *Play the phone's sound* in the settings and at Windows' volume mixer, where the sound belongs to *scrcpy*.
If Windows has no working sound output, the phone plays the sound itself, and the page *Desktop* says so. Connect headphones or
switch the output on, then open the desktop again.

## Keyboard and trackpad

**Wrong characters.** The phone uses its own keyboard layout. Open the desktop, then *Settings*, *Keyboard layout*, *Choose on the
phone*.

**Android shows its on-screen keyboard.** Switch *Show Android's on-screen keyboard as well* off.

**A shortcut does nothing.** Another program may use it. The settings say so next to the shortcut. The Windows key and `Alt+Tab`
always stay with Windows.

**The right `Ctrl` key does not reach the phone.** It belongs to the window. Choose another key under *Key for the desktop window*.

**Typing and clicking stop after a while.** Click into the window once: only the window in front gets what you type.

## The phone's screen

**It does not switch off.** The phone has refused, and PixelDesktopBridge says so instead of pretending. Please send a report.

**It comes on again after a moment.** Android lights it whenever the brightness changes. PixelDesktopBridge switches it off again
within two seconds. If somebody presses the power button of the phone, it stays on.

**It stays dark after the desktop was closed.** Press the power button of the phone, once or twice. This can happen only if USB
debugging was switched off while the desktop was open: then nothing is left on the phone that could switch the screen on. The next
time you connect the phone, PixelDesktopBridge repairs the rest, such as the time after which the screen goes dark by itself.

**The phone's power button does nothing.** With *The phone's power button turns only its screen off*, this can remain if the phone was
restarted or USB debugging was switched off while the desktop was open. Start PixelDesktopBridge and connect the phone; the button is
repaired within a few seconds. If the screen is dark as well, hold the button until the phone restarts.

**The screen never goes dark by itself any more.** The phone was restarted in the middle of a session. Start PixelDesktopBridge and
connect the phone; the setting is repaired within a few seconds. By hand: *Settings*, *Display*, *Screen timeout*.

## Other programs that use ADB

Android Studio and similar programs share the connection with PixelDesktopBridge. If such a program replaces the ADB server because
it has another version, the desktop is interrupted and opens again.

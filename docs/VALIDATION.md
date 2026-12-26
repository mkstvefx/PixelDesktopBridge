# Validation

What is proven, by which test, and what is not. "Emulator" means Google's own system images of Android 17, in the first release (API
37.0) and in the quarterly release that Pixels received in December 2026 (API 37.2). They contain Android's Desktop Mode, window
manager and display service. What they lack is a phone's hardware, and whatever Google adds for Pixels alone.

A first test with a real Pixel 9 Pro XL (Android 17, API 37.2) took place on 25 December 2026, with version 1.0.0. It showed what no
emulator could: the test computers have no graphics card, scrcpy words one message differently if there is one, and the application
closed a working desktop because of that. The owner then reported that apps of other makers could not be moved, that the taskbar
disappears with the phone's power button, and that the picture is not smooth; 1.0.2 is the answer. **No result of a real Pixel with 1.0.1
or 1.0.2 has been recorded.** Every criterion
below therefore stays open, however good its results are. [Hardware tests](HARDWARE_TESTS.md) describes what is left to do.

## Acceptance criteria

| | Criterion | Installed application on Windows, with an emulator | With a Pixel 9 Pro XL |
|---|---|---|---|
| A | The phone connects over USB-C | cannot be tested without a cable | **open** |
| B | Android's own Desktop Mode appears | passed: Android's window manager treats the display as a desktop, with desk and taskbar | **open** |
| C | Apps run in floating windows | passed: two apps, one dragged by its title bar | **open** |
| D | The laptop's keyboard and trackpad control it | works with input that Windows gets from a program | **open** |
| E | The phone's screen can be switched off completely | passed: Android and its display hardware layer report it as off | **open** |
| F | The desktop keeps running while it is off | passed: 60 seconds, a window was moved in the dark | **open** |
| G | It can be switched on again | passed | **open** |
| H | Losing the connection ends everything safely | passed: the screen came on by itself, the desktop opened again | **open** |
| I | No root, no unlocked bootloader | commands run as `shell`; an emulator has no bootloader to look at | **open** |
| J | Installed and started without complicated steps | passed: installer, *Prepare phone*, *Start desktop* | **open** |

The results come from the application's own hardware test, which a script goes through like a person, with real clicks and keys.
[In the last run](https://github.com/mkstvefx/PixelDesktopBridge/actions/runs/51872976806), with version 1.0.2, the job *End to end* passed completely
with Android 17.0 and with 17.2.
An [earlier run](https://github.com/mkstvefx/PixelDesktopBridge/actions/runs/51867615294) failed once: the desktop kept the size of the full screen after its
window had quickly gone back to its former one. The application now notices that and tells the phone the size again.
[Since then](https://github.com/mkstvefx/PixelDesktopBridge/actions/runs/51879456071) *End to end* brings that situation about. With Android 17.0 and with 17.2 the application had to
tell the phone again, and the desktop then had the size of its window.
Sometimes the taskbar is missing on a new desktop. In [a trial](https://github.com/mkstvefx/PixelDesktopBridge/actions/runs/51851830580) that opened 318 desktops one after the other, that happened
three times. Each time Android's launcher, which draws the taskbar, had not created it, and the launcher had crashed several times shortly before. The
application notices, opens an empty desktop once more or starts the launcher again, and in all three cases the taskbar was there afterwards.
Where the test asks what a person sees, the script answers with what Android reports.

## Test matrix

| | | Automated test | Result | Needs hardware |
|---|---|---|---|---|
| 1 | Installation of the application | *Installer*, also on an older Windows: install, update, uninstall, also after a crash | passed | Windows 10 and 11 on a laptop |
| 2 | First connection | *End to end*: preparation with restart | passed | USB driver, cable |
| 3 | Recognition of the phone | *Tests* with recorded answers, *End to end*, *Older Android* | passed | model, USB speed |
| 4 | Authorization | *Tests* with a simulated phone | passed | the question on the phone |
| 5 | Start of a session | *End to end* | passed | yes |
| 6 | Rendering of the desktop | *End to end*, pictures in the log | passed | graphics card |
| 7 | Several windows | *End to end*, *desktop* | passed | yes |
| 8 | Keyboard | *End to end*, *input* | passed | built-in keyboard, layouts |
| 9 | Trackpad | *End to end*, *input*, *edit*: move, drag, right-click, scroll, with `Ctrl` and `Shift` | passed | built-in trackpad |
| 10 | Clipboard | *edit*, both directions | passed | yes |
| 11 | Change of resolution | *End to end*, *flex*, *sizes* | passed | large sizes, 4K |
| 12 | Screen off | *End to end*, *panel* | passed | **the real screen** |
| 13 | Session with the screen off | *End to end*, *panel*, *power* | passed | long runs, heat |
| 14 | Screen on again | *End to end*, *panel*, *power* | passed | **the real screen** |
| 15 | Disconnection | *End to end*, *keep*: the connection is cut without a goodbye | passed | **pulling the cable** |
| 16 | Reconnection | *End to end*, *keep*: the same windows are back | passed | yes |
| 17 | Recovery after a crash | *End to end*: the application is killed while the phone's screen is off; *panel*, *killed*, guardian test | passed: screen, settings and desktop were as before within a second | yes |
| 18 | Orderly end | *End to end*: nothing is left on the phone or the computer | passed | yes |
| 19 | Saved desktop | *End to end*: windows, places, order, minimized and maximized windows and wallpaper come back after the application was closed, on a computer that knows nothing, and after the phone was restarted; *workspace* | passed, also in [five restarts in a row](https://github.com/mkstvefx/PixelDesktopBridge/actions/runs/51943205622) on each release | **all of it**, steps A to L |

*Tests*, *Installer*, *Older Android* and *End to end* are jobs of the workflow [Build](../.github/workflows/build.yml), the others of
[Android 17 validation](../.github/workflows/android17-validation.yml), which runs with both releases of Android 17:
[last complete run](https://github.com/mkstvefx/PixelDesktopBridge/actions/runs/51950003378).

The jobs of *Build* judge: they fail if something is not as expected. The scenarios of the validation only record what Android
reports. That such a job is green means that it came to its end. The results above were read from the logs.

## The question that decided everything

*Can Android 17's Desktop Mode run on a Windows computer over ADB, without root, while the phone's own screen is switched off?*

Yes, on the emulator. Android lets the `shell` user, which every ADB connection has, create a display of its own. With the right
flags Android 17 treats it like a monitor that was plugged in, and starts its desktop on it. The phone's own screen can be switched
off independently of it, by a command of Android's display service.

## What was found out

Read in Android's source, then measured. The words in brackets are the scenarios of
[probe-desktop-mode.sh](../tests/android/probe-desktop-mode.sh) that show it.

**The desktop**

- Android makes a virtual display a desktop if it has system decorations, may switch its content mode, and floating windows are
  supported. scrcpy 5.2 creates such a display with `--vd-desktop-mode`. The display then has the windowing mode `freeform` and a
  *desk*, the object that Android's window shell keeps a desktop's windows in. *(desktop)*
- Windows can be dragged, resized, maximised, restored and closed with the pointer, to the pixel: a drag by −180, +150 moved a
  window by exactly that. *(desktop)*
- Title bars exist only if floating windows are supported when the phone starts. A phone either declares that as a feature, or has
  the developer option *Enable freeform windows*, which takes a restart. This is why some phones have to be prepared. *(device,
  flags)*
- The desktop can follow the size of its window at any time. *(flex)*
- If the density stays the same in a small window, there is no room for Android's windows and taskbar. With the patch for scrcpy, the
  density goes down with the size: 900 × 500 pixels have 133 dpi instead of 200, the windows keep their place, and everything is as
  large as before when the window grows again. *(small)*
- Clicks and drags hit their target if the phone's encoder rounds the size of the picture. *(aligned)*
- Android makes a desktop of every size that the settings offer, up to 3840 × 2160. If the picture is scaled, the pointer still hits:
  a window that was dragged by 60 pixels on the computer moved by exactly 120 on a desktop twice as wide. The emulator's video
  encoder refuses 3840 × 2160, and scrcpy then sends the picture in 1920 × 1080. *(sizes)*
- The taskbar belongs to Android's launcher, which sometimes takes it away again while it is busy: for a moment it is told that the
  new display has no navigation bar. In the first release of Android 17 that happened in 8 of 39 attempts right after a start of the
  launcher or the phone, and another display had a taskbar each time. With 17.2 it happened in none of 39. *(taskbar)*
- 220 desktops, one after the other on ten emulators, all had the window of a taskbar. Whether it can be seen was not checked there.
  *(churn)*
- Whether it can be seen, measured in the picture: on [52 desktops](https://github.com/mkstvefx/PixelDesktopBridge/actions/runs/51841187469) in a row, and on
  [96 more](https://github.com/mkstvefx/PixelDesktopBridge/actions/runs/51843759433) of which each was opened after everything on the computer had been
  ended at once, as in a crash, with the phone's screen off. It was there every time, with 17.0 and with 17.2. *(seen, seen_app)*
- If the launcher is started again under an open desktop, its taskbar is back after 2 to 5 seconds, 24 of 24 times, and the windows stay
  where they are. *(relaunch)* That holds with an app open. On an **empty** desktop it came back 33 of 33 times with 17.0, but only
  [3 of 19 times](https://github.com/mkstvefx/PixelDesktopBridge/actions/runs/51841187469) with 17.2, and neither the pointer, nor the home screen, nor opening an app brought it back.
  If a taskbar is missing for 12 seconds, the application therefore opens an empty desktop once more, and starts the launcher again if
  apps are open. *(seen)*
- Virtual displays run at 60 Hz unless they ask for more, and then only as fast as the phone's own screen. A display that asked for 120
  got 60 pictures per second. With the rate of the phone's screen set to 120 it got 120, with the panel on and off
  ([measured](https://github.com/mkstvefx/PixelDesktopBridge/actions/runs/51820908434) with an app that counts its chances to draw; how fast a phone really draws is another matter). *(pace)*
- Apps from other makers, built for Android 14 and 17, can be moved, resized and closed, even if they ask for an upright or a sideways
  screen. An app that opens in fullscreen has no title bar and can do none of that. If Android's window shell is asked to put it on the
  desk, it gets a window like all others. The application does so once for each app. *(foreign)*

**The phone's screen**

- `cmd display power-off 0` switches the screen off while Android stays awake. It is off down to the lowest layer Android can ask
  (`powerMode=Off`), and the desktop goes on. *(panel)*
- Android switches it on again with the next change of brightness, for example by the light sensor or when it dims the screen. The
  guardian prevents both during that time, and switches the screen off again if it comes on nevertheless. *(panel)*
- The power button always wins. In the first release of Android 17 it also puts the desktop to sleep, because both displays share a
  power group; since the second quarterly release they do not. *(power)*
- When the computer vanishes, the guardian restores screen and settings within five seconds. *(panel)*
- One gap remains: if somebody switches *USB debugging* off while the screen is off, Android ends the guardian as well. The screen
  then stays off until the power button has been pressed twice. The next connection repairs the settings. *(killed)*
- While the phone is asleep or locked, Android's launcher hides the taskbar on every display. If Android is told to ignore short presses
  of the power button and the guardian reads them instead, the phone stays awake, the panel goes off and on, and the taskbar stays.
  Afterwards the button works as before. *(button)*
- Switched off that way, the desktop keeps running: an app that draws all the time went on, also after more than a minute, the picture on
  the computer followed, and another app could be opened. Asleep, as with 1.0.1, the picture turned black and stood still with 17.0. With
  17.2 it went on without a taskbar.
  [Run](https://github.com/mkstvefx/PixelDesktopBridge/actions/runs/51852696903) *(dark)*

**Input**

- A keyboard that is created with UHID is a USB keyboard for Android, with every key and its own layout. *(input)*
- scrcpy's mouse is announced to Android as a touch screen as long as a button is pressed. Text could not be selected with it, and
  `Ctrl` and `Shift` had no effect on clicks. Two of the [patches](../packaging/scrcpy) change that. *(edit)*

**Sound**

- A tone of 1000 Hz that the phone plays arrives on the computer, with both settings that ask for it. With *Phone*, nothing arrives.
  Recorded on Linux, with the same arguments that the application gives to scrcpy. *(sound)*
- With *Computer*, it would be very quiet at first: Android keeps a volume of its own for this output, which starts at 5 of 15.
  PixelDesktopBridge therefore sets it to its maximum, unless it has been set before. The very first tone then arrives at full
  strength, and the volume of the phone's speaker stays as it was. *(sound)*
- **Headphones first:** a wired headset that is connected during a session, or was before, takes the sound over within a second. The computer gets
  silence. When it is gone, the computer plays again, without a new session. The emulator pretends to have the headset. *(sound)*
- **During a call** of 400 Hz while a video plays 1000 Hz, the computer records the video only, whether the call is on the earpiece, the
  loudspeaker or the headset. A call that begins in the middle of a video changes nothing for longer than a moment. Before the repair Android moved the video to
  the call's device in every case. If the call would follow the video to the headphones, because the phone has one output for both, the computer plays the video
  instead and the call returns. The call is one like those of messengers; a call through the phone network has not been tested. *(sound)*

**Wallpaper**

- The desktop shows its own picture and the phone keeps its own, also after either of the two is changed. What Android knows about its
  wallpaper is the same before and after. When the program ends, nothing of it is left. Unit tests make sure that no code asks Android to
  set a wallpaper. *(wallpaper)*
- It lies behind the windows with all four versions tested (API 36, 36.1, 37.0 and 37.2), and stays when Android's system UI is ended and starts again. Before the repair the
  helper took over an area of the screen that the system UI manages. Android then sometimes left every window invisible, and lost the picture when the system UI
  restarted. *(wallpaper, End to end)*

**The emulator itself**

- For minutes after a restart, an emulator starts its apps, with a load of 20 on 4 cores, and apps do not answer. Tests that began then
  failed with and without the latest change (2 of 4 without it, 0 of 4 with it). They now wait until the load is below 3.

**Interruptions**

- Apps that are open when the connection breaks move to the phone's own screen and stay open. Android's window shell can put them
  back on the next desktop. *(keep)*
- On a busy phone Android is not reliable at this. It can skip a request to move an app without a word, and it can put an app that
  starts next to the desk instead of onto it, behind the wallpaper where nobody sees it. The application therefore checks every
  move, repeats it, and moves such windows onto the desktop. Found by the *End to end* job, because its computers are slow.
- On a locked phone Android starts no desktop. It can be unlocked from the computer. If it is locked later, the open windows stay
  visible on the computer. *(lock)*

## Other ways that were considered

| Way | Why not |
|---|---|
| Plugging the phone into the laptop's USB-C port like into a monitor | The ports of laptops send pictures, they do not receive any. It would take a capture card, and another way for keyboard and mouse. |
| Android's developer option *Simulate secondary displays* | It draws the second display in a window on the phone's own screen. *(overlay)* |
| Mirroring the phone's screen | It shows the phone's screen, not the desktop, and the owner of this project ruled it out. |
| An own app on the phone | Apps may not create displays that Android trusts with a desktop, and may not switch the screen off. |
| An own program for transferring picture and input | scrcpy does this well, is maintained, and measures up to everything needed here. Five small patches were enough. |
| scrcpy's own way to switch the screen off | It goes past Android's display service, so that neither Android nor the application knows whether the screen is off, and nothing keeps it off. |
| Keyboard and mouse as USB accessories (AOA) | On Windows they cannot share the cable with ADB. |

## What an emulator cannot show

Whether this Pixel's screen goes dark and wakes up as Android says, whether a touch on the dark screen is ignored, what the USB
cable and Windows' driver do, how fast the phone's video encoder and the computer's graphics card are, sound, heat and battery.
Nothing in this list has been tested.

## Performance

How fast the desktop is cannot be measured without a phone: a rented computer without a graphics card draws both the phone and the
window, a few pictures per second. What PixelDesktopBridge itself needs on Windows can. From the job *End to end* of
[this run](https://github.com/mkstvefx/PixelDesktopBridge/actions/runs/51704295414), with Android 17.2 and 17.0:

| | 17.2 | 17.0 |
|---|---|---|
| Private memory without a desktop | 134 MB | 130 MB |
| Private memory with a desktop | 139 MB | 131 MB |
| Processor without a desktop, share of one core | 0.1 % | 0.1 % |
| Processor with a desktop, share of one core | 0.8 % | 0.4 % |
| Until the desktop is open, on these slow computers | 6 to 8 s | 10 to 19 s |
| Private memory after 2 and after 6 desktops | 142, 148 MB | 138, 146 MB |
| Handles after 2 and after 6 desktops | 1384, 1385 | 1366, 1350 |

The memory grew by 6 and 8 MB over four desktops. The test accepts up to 40 MB; whether it keeps growing in much longer use has not
been tested. scrcpy, which decodes the picture, is a process of its own and is not included.

The picture needs 20 Mbit/s for 1920 × 1080 with the normal quality, and never more than 120. USB 2 carries 480.

## Compatibility

- **Older Windows:** installing, updating, every page and uninstalling pass on Windows Server 2022, build 20348, which stands between
  Windows 10 and 11. Windows 10 itself has not been tested. *(Installer on an older Windows)*
- **Older Android:** with the first Android 16 the application says that there is no Desktop Mode, offers no button to start, and changes
  nothing on the phone. With its second quarterly update (API 36.1) it says after the start that this Android has the desktop only for
  monitors, and shows nothing in its place. *(Older Android)*

## Repeat it

Both workflows can be started by hand under *Actions*. A single scenario runs on a Linux computer with KVM like this:

```bash
tests/android/boot-emulator.sh "system-images;android-37.2;google_apis;x86_64"
```

```bash
SCRCPY_DIR=path/to/scrcpy-5.2 tests/android/probe-desktop-mode.sh panel
```

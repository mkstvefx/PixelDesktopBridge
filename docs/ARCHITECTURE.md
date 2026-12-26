# Architecture

## The idea

PixelDesktopBridge contains no desktop of its own. It asks Android for one:

1. A small program on the phone creates an additional display. It may do so because ADB, the debugging interface that the
   owner of the phone has switched on and allowed, runs with the permissions Google gives to developers.
2. The display is marked as one that may become a desktop, the way Android marks an external monitor. Android's own window
   manager then puts its Desktop Mode on it: wallpaper, taskbar, windows with title bars, window switching.
3. The phone encodes this display as video and sends it through the USB cable. The computer shows it and sends keyboard and
   pointer events back.

Apps run on the phone, windows are managed by Android, and the computer is a monitor with a keyboard and a trackpad. The
phone's own screen is a different display. It can be switched off without the desktop noticing.

## Parts

```mermaid
flowchart LR
  subgraph PC["Windows computer"]
    App["PixelDesktopBridge.App<br/>windows and pages (WinUI 3)"] --> Presentation["Presentation<br/>what is shown and said"]
    Presentation --> Core["Core<br/>phones, sessions, settings, log"]
    Core -- starts --> Client["scrcpy.exe<br/>desktop window, video, input"]
    Core -- "127.0.0.1" --> Server["adb server"]
    Client -- "127.0.0.1" --> Server
  end
  Server == "USB cable" ==> Daemon
  subgraph Phone["Pixel with Desktop Mode"]
    Daemon["adbd"] --> Guardian["guardian.sh<br/>changes and restores the phone"]
    Daemon --> Helper["scrcpy server, modified<br/>display, video encoder, input"]
    Helper --> Android["Android's window manager<br/>desktop, taskbar, app windows"]
  end
```

| Part | What it does | Where |
|---|---|---|
| Core | Finds phones, checks them, runs sessions, keeps settings and the log. Has no user interface and runs on Linux too, which is how most of it is tested. | `src/PixelDesktopBridge.Core` |
| Presentation | View models: turns states into sentences, facts and buttons. Knows no Windows types either. | `src/PixelDesktopBridge.Presentation` |
| App | The WinUI 3 shell: pages, dialogs, hotkeys, monitors. Contains no logic worth testing apart from Windows itself. | `src/PixelDesktopBridge.App` |
| Guardian | A shell script that Core starts on the phone. The only part that changes the phone, and the one that restores it. | `src/PixelDesktopBridge.Core/Session/guardian.sh` |
| scrcpy 5.2 | Open source, by Genymobile. The Windows program is the official release, checked against its published SHA-256. | downloaded by `packaging/get-programs.ps1` |
| scrcpy server | The part of scrcpy that runs on the phone, built from the source of the same release with six small patches. | `packaging/scrcpy` |
| Wallpaper and gallery | Two small programs for the phone: one shows the desktop's own wallpaper, the other reads pictures. | `packaging/scrcpy/additions` |
| adb 37.0.4 | Google's, as contained in the release of scrcpy. | |

Nothing is installed on the phone. The scrcpy server and the guardian are gone when the session ends.

## A session

`DesktopSession` goes through these phases. Each one can end in *Stopping* because the person wants it, or in *Reconnecting*
because the connection broke.

| Phase | What happens | Ends when |
|---|---|---|
| Preparing | Waits for the phone, starts the guardian, changes the settings in the table below, wakes the phone. | everything is acknowledged |
| Waiting for unlock | Only if the phone is locked: Android creates no desktop then. The person unlocks it by hand or in a small window on the computer. | the lock screen is gone |
| Starting | Starts scrcpy, which creates the display. Then asks Android's window manager until it lists the display as a desktop with floating windows. A display that only shows a picture does not count. After an interruption the apps that were open are moved back. If a saved desktop was asked for, it is built up again. | the first picture is there |
| Running | Looks at the phone every five seconds: display, windows, panel, lock. Saves the desktop on the phone if it has changed. | the window is closed, or the connection is gone |
| Reconnecting | The phone has already restored itself. Waits up to two minutes for it, then starts again from the top. | the phone is back |
| Stopping | Saves the desktop once more and waits until the phone confirms it. Closes the window, then the guardian restores the phone and confirms it. | the phone says `restored` |

Three failures in a row, each within 20 seconds of the start, end the session with an explanation.

## The guardian

Whatever is changed on the phone has to be undone even if the computer crashes, sleeps or loses the cable. A computer that is
gone cannot do that, so the phone does it by itself. `guardian.sh` runs on the phone for as long as the session. It accepts a
handful of commands and the setting names below, writes the original value of a setting to a file before the first change, and
restores everything when

- the session ends,
- the connection closes, which adbd notices at once when the cable is pulled,
- nothing has been heard from the computer for 20 seconds.

If the guardian itself is stopped, because the phone restarts or USB debugging is switched off in the middle of a session, the
file remains. Core finds it as soon as the phone is connected again and repairs the rest.

| Changed on the phone | During a session | Why |
|---|---|---|
| `global stay_on_while_plugged_in` | `7` | The phone must not fall asleep. |
| `secure mirror_built_in_display` | `0` | Otherwise Android may copy the phone's screen to the new display instead of opening a desktop. |
| `secure show_ime_with_hard_keyboard` | `0`, or `1` if wanted | No on-screen keyboard, because there is a real one. |
| `system screen_off_timeout` | longest, only while the panel is off | A screen that dims before its timeout is switched on by Android. |
| `system screen_brightness_mode` | manual, only while the panel is off | The light sensor would switch the panel on as well. |
| `system min_refresh_rate`, `system peak_refresh_rate` | `60` or `120` | Android draws the desktop at the pace of the phone's own screen, see below. |
| `global power_button_short_press` | `0`, unless the person has switched that off | The power button switches only the panel, see below. |
| Panel of the phone | off on request | `cmd display power-off 0`, see below. |

Outside of sessions there is one more change, and only after the person has agreed: the developer option *Enable freeform
windows*. Phones that do not declare floating windows as a feature need it, together with one restart, for windows with title
bars. It stays switched on until it is undone under *Diagnostics*.

### The phone's screen

`cmd display power-off 0` is a command of Android 15 and later for the shell user. It takes the power from the panel of display
0, while Android goes on believing that the display is in use. The phone therefore does not sleep, does not lock, and the
desktop, a display of its own, is not affected. The command always reports success, so the guardian looks at the state the panel
has really reached.

Android applies its own idea of the panel together with every change of brightness. That is why the guardian rules out the two
usual causes (timeout and light sensor), checks the panel every two seconds and switches it off again if Android has lit it.
If somebody presses the power button of the phone, that person wins: the panel stays on.

**The pace of the desktop.** Android draws every display at the pace of the phone's own screen. If that one runs at 60 pictures per second,
or slows down because nobody touches it, so does the desktop. For the time of a session the guardian therefore sets the lowest and the
highest rate of the phone's screen to what the desktop needs. This works with the panel switched off as well.

**The power button.** A press puts the phone to sleep and locks it, and Android's launcher hides the taskbar on all displays as long as
that lasts. Nothing can prevent that afterwards. So unless the person has switched that off, Android is told to ignore short presses, the guardian
reads them from the button's own input device, which the shell user may do, and Core switches the panel. Nothing else is read from there.

## Decisions

**scrcpy instead of a protocol of our own.** Capturing a display, encoding it with low delay, decoding it on the graphics card
and passing on input is what scrcpy has done reliably for years. What it does not do is look after a phone: recognise and
prepare it, start and restart sessions, switch the panel off against Android's will, restore everything. That is this project.

**The phone says what it can do.** `PhoneDetails` asks Android itself: its entry for Desktop Mode, whether its window manager knows desks, second
displays, floating windows, the command for the screen, virtual keyboards. `DesktopAdapter` picks the way for this generation of
Android from the answers, or none. Neither model names nor a minimum version are built in, so a later Pixel or Android needs no new version of
the application as long as it answers like today's. The list `KnownPhones` only adds what people have reported. Whatever was expected, a
session is open only when Android lists a desk on the display. [Compatibility](COMPATIBILITY.md) has the results.

**Six patches for the part on the phone.** scrcpy passes the left mouse button on as a finger, which suits phone apps. On a
desktop a finger cannot take hold of the edge of a window or select text, and Ctrl+click arrives without the Ctrl. The patches
make the mouse a mouse. The third keeps a small window a desktop: below a height of 600 units Android's windows no longer fit, so the
patch lowers the density together with the size, in one step. The fourth asks Android for a display with more than 60 pictures per
second, but only once the phone's own screen shows as many: Android skips a display that asks for fewer than that screen shows, and its
source suggests that changes could get lost on the way. No test has shown that, so this is a precaution. The fifth decides twice a second who plays the sound. While
headphones or a speaker are connected to the phone it pauses the recording, because Android plays the sound nowhere else as long as it is recorded.
During a call Android would play everything where the call is heard. So for that time an audio policy, Android's own means for this, takes
everything except the call out. It goes to the computer, or, if there are headphones that the call does not use, is played there. Should they
share an output with the call, or be held by it, the computer plays it: moving the call is never an option. The policy ends with the program. The sixth asks Android itself whether
it has displays for a desktop, instead of going by its version. The Windows part needs no change and stays the official one.

**The desktop's wallpaper is a layer, not a wallpaper of Android.** Android has one wallpaper for the home screen, which it also shows on
the desktop, and one for the lock screen. Setting another one through Android would change the phone. So nothing here uses Android's
interface for wallpapers, and a test makes sure of that. Instead, `DesktopWallpaper` runs on the phone during a session and puts a layer with
the picture between Android's wallpaper and the windows of the desktop, on that display only. It gets the place for it from Android's
window manager, which offers it to the shell user (`DisplayAreaOrganizer`). It uses the area that holds nothing but the wallpaper. 1.0.2 used the one around
the wallpaper and all windows, which Android's own window shell also manages: Android then replaced its layer, and windows that were just being moved stayed
behind in the old one, invisible. When the program ends, for whatever reason, Android takes the
layer away. Unless it is killed, the program waits until no window is moving before it ends. The picture is kept on the computer (`WallpaperStore`) and sent each time. A copy lies next to the saved desktop on the phone, a file
that Android does not know as a wallpaper. `Gallery` reads the phone's pictures through Android's
media library and changes nothing. Both classes are part of the file with scrcpy's server, see `packaging/scrcpy/additions`.

**The saved desktop is on the phone, and only there.** `WorkspaceStorage` keeps it in the private folder of Android's shell, one folder for each
workspace. There is one so far, named `default`; more need only a name and a way to choose. A new version is written next to the old one, flushed, compared with its
checksum, and only then renamed. The one before stays as `previous.json`. So at every moment one of the two is complete, whatever is pulled or ends. The format has a
version number, and a file that does not pass every check is not used. Nothing is written while nothing changes.

**Resuming uses Android's own tasks.** `Workspace`, a class on the phone, asks the activity manager to start a window again *from the recent apps*
(`startActivityFromRecents`), at the old place and in the old windowing mode. That is what happens when a person taps on an app there: Android starts the app if necessary and
hands it the state that it had saved. It works after a restart of the phone as well. Only if Android does not know the window any more, or says so and nothing
appears, the app is started anew. The person is told which of the two it was. `WorkspaceRestorer` goes from the lowest window to the topmost, so that the order is right in
the end, and looks after each one whether it is really there. Until it has finished, nothing is saved. Windows that could not be brought back stay in the
file, so a failed attempt never costs anything. Android has no command for minimizing, so that is done with its shortcut, or with a click on the button in the title bar.

**Updates come from GitHub's releases.** `UpdateSource` reads `SHA256SUMS.txt` of the newest release, a file that every release has
anyway. That takes no key, no server and no limit on requests. When the person agrees, the installer is downloaded and compared with
its checksum, the application closes as always, which restores the phone, and starts the installer as its very last step. The
installer opens the new version.

**The desktop has a window of its own.** scrcpy's window could be embedded into the application's window, but windows of
different processes that are nested lose focus, shortcuts and scaling in subtle ways. As a separate window the desktop behaves
like any Windows program: it can be moved to another monitor, snapped, and made fullscreen.

**The desktop follows the window.** By default Android's display always has exactly as many pixels as the window. Nothing is
scaled, so text is sharp and a click lands on the pixel it was aimed at. Fixed resolutions are available and are scaled with
their proportions kept.

**The keyboard is a USB keyboard for Android** (UHID), so that every key, shortcut and layout works. The pointer is injected as
mouse events, so that it can move in and out of the window freely. A captured mouse is available as a setting.

**The ADB server is shared.** Only one ADB server can use the USB connection to a phone. If one is running already, for example
that of Android Studio, it is used and left running. One that PixelDesktopBridge has started is stopped again.

**The state is asked, not assumed.** Several of Android's commands report success although nothing has happened. Every step is
followed by a look at what Android's window, display and power managers report.

## Repository

```
src/PixelDesktopBridge.Core           engine
  Adb/                                ADB protocol, list of phones
  Phone/                              what the phone reports, compatibility checks, one adapter for each generation of Android
  Session/                            session, guardian
  Client/                             scrcpy: command line, messages, window
  Hosting/                            Bridge: everything the application can do, without windows
  Acceptance/                         the guided hardware test
  Settings/  Diagnostics/             settings, log, report
src/PixelDesktopBridge.Presentation   view models
src/PixelDesktopBridge.App            Windows application
tests/PixelDesktopBridge.*.Tests      unit tests; a fake phone answers in Android's own formats
tests/android/                        guardian test, emulator, validation probe
tests/windows/                        installer, interface and end-to-end tests
packaging/                            scrcpy, licenses, installer
.github/workflows/                    build.yml, android17-validation.yml, release.yml
```

## Building

The application needs Windows, the .NET 10 SDK and [Inno Setup](https://jrsoftware.org/isinfo.php). The part for the phone
needs a JDK and the Android SDK and is built on Linux or macOS. GitHub Actions does all of it for every push; the installer is
an artifact of the workflow *Build*.

```bash
packaging/scrcpy/build-server.sh scrcpy-server
```

```powershell
packaging/build.ps1 -Server scrcpy-server
```

The installer is then in `artifacts/release`. `-Architecture arm64` builds it for Windows on Arm.

The workflow *Release* does the same, runs all tests and publishes the installer as a release. The owner starts it by hand.

Core, Presentation and their tests run on every system:

```bash
dotnet test --project tests/PixelDesktopBridge.Core.Tests
```

```bash
dotnet test --project tests/PixelDesktopBridge.Presentation.Tests
```

`tests/android/guardian-test.sh` tests the script for the phone under `mksh`, the shell that Android uses.

For development without a phone, PixelDesktopBridge accepts Android emulators if the environment variable
`PDB_ALLOW_EMULATOR` is `1`.

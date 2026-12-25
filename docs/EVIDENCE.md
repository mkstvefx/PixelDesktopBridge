# Evidence

What was asked for, what exists, and what proves it. **No criterion has been verified completely with a real
Pixel 9 Pro XL yet.** The versions are released by the decision of the owner, not because the definition of done is reached.

A first test with a real Pixel 9 Pro XL (Android 17, API 37.2) took place on 25 December 2026, with version 1.0.0. The phone was
found, the desktop opened and showed apps in windows, and the graphics card decoded the video. But the desktop was interrupted about
every 30 seconds, and could not be used. The cause was found in the log and repaired in 1.0.1. That the repair works with the Pixel is
**open**.

| Word | Meaning |
|---|---|
| **Emulator** | An automated test has passed with Android 17 emulators. That is no proof for a real Pixel. |
| **Automated** | An automated test has passed that needs no phone, or uses a simulated one. |
| **Done** | Can be looked up in this repository. |
| **Owner** | Only the owner can test it, with the Pixel 9 Pro XL and a laptop. **Open.** |
| **Decision** | The owner has to decide. **Open.** |

The runs: [Build](https://github.com/mkstvefx/PixelDesktopBridge/actions/workflows/build.yml?query=branch%3Amain) (unit tests, installer, update, end to end) and [Android 17 validation](https://github.com/mkstvefx/PixelDesktopBridge/actions/workflows/android17-validation.yml?query=branch%3Amain) (scenarios). How they
work is described in [Validation](VALIDATION.md).

## Definition of done

| | Criterion | Without the phone | With the phone |
|---|---|---|---|
| A | Pixel 9 Pro XL connects over USB-C | not testable, an emulator has no cable | **Owner**, open |
| B | The real Android 17 Desktop Mode appears | Emulator: Android lists the display as a desktop, with desk and taskbar | **Owner**, open |
| C | Apps in genuine floating windows | Emulator: Android reports windowing mode `freeform`; moved, resized, maximised, closed with the pointer | **Owner**, open |
| D | Built-in keyboard and trackpad | Emulator, but with input that a script gives to Windows; counts as *not tested* | **Owner**, open |
| E | Phone's display completely off | Emulator: `committedState OFF`, `powerMode=Off`. Whether a real screen goes black is unknown | **Owner**, open |
| F | The desktop goes on meanwhile | Emulator: 60 seconds, a window moved in the dark | **Owner**, open |
| G | Display can be restored | Emulator | **Owner**, open |
| H | Pulling the cable ends the session safely | Emulator: connection cut without a goodbye, the phone restored itself | **Owner**, open |
| I | No root, no unlocked bootloader | Done: every command runs as Android's `shell` user | **Owner**, open: the app checks that the bootloader is locked |
| J | Simple to install and use | Automated: installer, one click to prepare, one to start | **Owner**, open |

## The 18 tests

| | Test | Result | Evidence | Only with the hardware |
|---|---|---|---|---|
| 1 | Installation | pass, automated | *Installer*, *Installer on an older Windows*: install, update, uninstall | Windows 10 and 11 on a laptop |
| 2 | First connection | pass, emulator | *End to end*, part "prepare the phone" | USB driver, cable |
| 3 | Recognition | pass, emulator | *End to end*; *Older Android* is refused with a reason | model and USB speed of the real phone |
| 4 | ADB authorization | pass, simulated phone | `BridgePhoneTests`, `DeviceListParserTests` | the question on the phone |
| 5 | Start of a session | pass, emulator | *End to end* | yes |
| 6 | Rendering of the native desktop | pass, emulator | *End to end*, pictures in the log; *desktop* | yes |
| 7 | Several windows | pass, emulator | *End to end*, *desktop* | yes |
| 8 | Keyboard | pass, emulator | *End to end*, *input* | **built-in keyboard**, layouts |
| 9 | Trackpad | pass, emulator, with pointer events | *End to end*, *input*, *edit* | **built-in trackpad** |
| 10 | Clipboard | pass, emulator | *edit*, both directions | yes |
| 11 | Resolution | pass, emulator | *End to end*, *flex*; *sizes*: all four, with a window dragged to the pixel | full 4K with the phone's video encoder |
| 12 | Phone's display off | pass, emulator | *End to end*, *panel* | **the real screen** |
| 13 | Session with the display off | pass, emulator | *End to end*, *panel*, *power* | **long sessions, heat** |
| 14 | Display on again | pass, emulator | *End to end*, *panel*, *power* | **the real screen** |
| 15 | Disconnection | pass, emulator | *End to end*, *keep* | **pulling the cable** |
| 16 | Reconnection | pass, emulator | *End to end*, *keep*: the same windows are back | **plugging it in again** |
| 17 | Recovery after a crash | pass, emulator | *End to end*: the application is killed while the phone's display is off; *killed*; guardian test | yes |
| 18 | Clean end | pass, emulator | *End to end*: nothing is left on phone and computer | yes |

## The request, section by section

| | Section | State | Evidence | Open |
|---|---|---|---|---|
| 1 | Project identity | Done | this repository; Windows 10 and 11, Android 17, USB-C | – |
| 2 | Authorship and GitHub | Done | all commits by the owner's Git identity, no other contributors, no AI trailers, no secrets in the history | **Decision:** commits are not signed |
| 3 | The actual product | Emulator | Android's own window manager runs the desktop; see "The question that decided everything" in [Validation](VALIDATION.md) | **Owner** |
| 4 | User experience | Emulator, for all nine steps except the cable | *End to end* | **Owner** |
| 5 | Architecture | Done | [Architecture](ARCHITECTURE.md), "Other ways that were considered" in [Validation](VALIDATION.md) | touch gestures with several fingers are not included |
| 6 | Display | Emulator | *desktop*, *flex*, *sizes* | **Owner:** sharpness, speed, 4K |
| 7 | Phone's display | Emulator | *panel*, *power*, *killed*. The configuration is documented under "The guardian" in [Architecture](ARCHITECTURE.md) | **Owner** |
| 8 | Windows application | Automated | every page is opened and photographed in *Installer*; view models in *Tests* | – |
| 9 | Additional features | see below | see below | see below |
| 10 | Security | Done | [Security](SECURITY.md); ports are looked at in *Installer*, limits of the guardian in *Tests* | **Decision:** private reports |
| 11 | Compatibility | partly | checks in the application; *Older Android*, *Installer on an older Windows* | **Owner:** USB driver, graphics card, Windows 10. Other Pixels are untested |
| 12 | Testing | Done | the table above; [Hardware tests](HARDWARE_TESTS.md) are labelled | **Owner** |
| 13 | Installer and distribution | Automated | *Installer*, [release](https://github.com/mkstvefx/PixelDesktopBridge/releases) | **Decision:** signing |
| 14 | Workflow | see below | see below | see below |
| 15 | Engineering rules | Done | no placeholders in `src`, limits are listed below and in [Validation](VALIDATION.md) | – |
| 16 | Definition of done | **not reached** | the first table | **Owner:** A to J |
| 17 | Final deliverables | see below | see below | see below |

## Phases

| | Phase | State |
|---|---|---|
| 1 | Audit | done |
| 2 | Technical validation | done with emulators. The Pixel was not available: **open** |
| 3 | Core engine | done, *Tests* and *End to end*. USB itself: **open** |
| 4 | Windows application | done |
| 5 | Advanced features | done; what is tested how is listed below |
| 6 | Testing | automated tests, security review and what can be measured without a phone: done. Hardware, real speed, compatibility: **open** |
| 7 | Release | installer and documents: done. Versions are released by the decision of the owner, before phase 6 is complete |

## Features

| Feature | | Tested |
|---|---|---|
| Clipboard in both directions, text | implemented | Emulator, *edit* |
| Sound on the computer | implemented | Emulator, *sound*: a tone of 1000 Hz arrives on a Linux computer, and nothing if sound is off. **Not tested on Windows**, whose test computers have no sound output |
| Headphones first, calls stay on the phone | implemented | Emulator, *sound*, with a pretended headset and a call like those of messengers. **Not tested** with real headphones, Bluetooth or a call through the phone network |
| Wallpaper of its own for the desktop | implemented | Emulator, *wallpaper*, *End to end*; unit tests for the separation from the phone's |
| Any Pixel with Desktop Mode | implemented | Emulators with Android 16, 16.1, 17.0 and 17.2; see [Compatibility](COMPATIBILITY.md). **No other real Pixel** |
| Detection of the phone | implemented | Emulator |
| Recovery of the session | implemented | Emulator, *End to end* |
| Several Pixels, one chosen at a time | implemented | only with simulated phones |
| Configurable shortcuts | implemented | default ones: *End to end*; changing them: *Tests* |
| Fullscreen, also by maximizing | implemented | Emulator, *End to end* |
| Windows for apps that open in fullscreen | implemented | Emulator, *foreign*, *End to end*. Which apps of the owner were affected is not known |
| Power button that switches only the screen off | implemented, on by default | Emulator, *button*, *dark*, *End to end* |
| Up to 120 pictures per second | implemented | Emulator, *pace*. **Not measured with a real phone** |
| Desktop in a small window | implemented | Emulator, *small*, *aligned*, *End to end* |
| Video quality, format, pictures per second | implemented | arguments: *Tests*; pictures per second: *End to end* |
| Decoding with the graphics card | implemented | seen working on the owner's computer (Direct3D 11) in the first test with the Pixel. No test computer has a graphics card; *Tests* use the messages from the owner's log |
| Updates | implemented | *Update*: the installed application replaces itself, from a computer that plays GitHub |
| Diagnostics, log, report | implemented | *End to end*, *Installer* |
| Settings that are kept | implemented | *Installer*, also after an update |
| Clean end, recovery after a crash | implemented | *End to end* |
| Files by drag and drop | implemented by scrcpy | **not tested** |
| Unlocking from the computer | implemented | Emulator, *End to end*, *lock* |
| Signed installer, Windows on Arm | **planned** | – |
| Pictures and files in the clipboard, touch gestures, wireless | **not included** | – |

## What is unresolved

| | Why |
|---|---|
| Everything marked **Owner** | needs the Pixel 9 Pro XL, its cable and a laptop |
| Whether the Pixel's real screen goes dark, stays dark and comes back | an emulator has no screen; Google can change it per model |
| Speed, delay, pictures per second, heat, battery | the test computers draw phone and window without a graphics card. Measured is only what the application itself needs, see "Performance" in [Validation](VALIDATION.md) |
| Decoding with the graphics card | none in the test computers, so a fault there shows only on real ones, as in 1.0.0 |
| Whether clicking, scrolling and resizing feel right | the owner found them poor in 1.0.0. With emulators every click, drag and resize hits; how it feels with the Pixel and a trackpad is open |
| Sound on Windows | the test computers have no sound output |
| Video in full 4K | the desktop has 3840 × 2160 pixels and clicks land where they should, but the emulator's video encoder only managed 1920 × 1080. Whether the Pixel's does more is open |
| Why the taskbar is sometimes missing | 3 of 318 desktops in [a trial](https://github.com/mkstvefx/PixelDesktopBridge/actions/runs/51851830580) with emulators. Android's launcher had crashed shortly before and had not created the taskbar. The application noticed and repaired it each time. Why the launcher crashes, and whether it does on a Pixel, is open |
| Letters doubled or swapped while typing | seen on overloaded emulators: Android stops waiting for its on-screen keyboard after 2.5 seconds. Not expected on a phone, but not ruled out |
| Display stays off if somebody switches *USB debugging* off meanwhile | Android ends everything that ADB has started. Pressing the power button twice brings it back |
| Protected content stays black | Android enforces that |
| Whether the picture is smooth with a real Pixel | the owner found that it is not, before 1.0.2. Emulators show that Android now lets the desktop run at 120 pictures per second; whether phone, cable and computer keep up is open |
| With the setting for the power button, the button stays without effect if *USB debugging* is switched off or the phone restarts meanwhile | the next connection repairs it |
| Windows 10 itself | no hosted test computer has it. The older Windows in the tests lies between 10 and 11 |

## Decisions of the owner

1. **License.** There is none. The code is public, but nobody else may reuse it. The licenses of the programs that are included are in
   the installer.
2. **Signing.** Without a certificate in the owner's name, Windows warns about the installer.
3. **Private security reports.** Switched off in the settings of the repository, so [Security](SECURITY.md) has to ask for a public
   issue without details.
4. **Signed commits.** They need a key of the owner.

## Final deliverables

| | | Where |
|---|---|---|
| 1 | Implemented functionality | "Features" above, [Changelog](../CHANGELOG.md) |
| 2 | Repository structure | "Repository" in [Architecture](ARCHITECTURE.md) |
| 3 | Technical architecture | [Architecture](ARCHITECTURE.md) |
| 4 | Completed tests and evidence | this page, [Validation](VALIDATION.md) |
| 5 | Unresolved limitations | "What is unresolved" above |
| 6 | Installation | [README](../README.md#download), [User guide](USER_GUIDE.md#install) |
| 7 | Connecting the Pixel | [User guide](USER_GUIDE.md#connect-the-phone-for-the-first-time) |
| 8 | Starting and stopping | [User guide](USER_GUIDE.md#start-and-stop-the-desktop) |
| 9 | Hardware tests for the owner | [Hardware tests](HARDWARE_TESTS.md) |

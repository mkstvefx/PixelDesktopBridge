# Compatibility

Which phones work, and how anybody knows. PixelDesktopBridge does not go by a list: it asks every phone what it can do, and opens a desktop
only if Android itself turns the display into one. A phone whose Android has no Desktop Mode gets an explanation. **It never gets a copy of its
screen or anything else in place of the desktop.**

| Word | Meaning |
|---|---|
| **Verified compatible** | The whole [hardware test](HARDWARE_TESTS.md) has passed on this phone. |
| **Partially compatible** | The desktop was seen on this phone, but not everything has been confirmed. |
| **Not yet tested** | Nobody has reported a result. |
| **Unsupported** | The phone's Android has no native Desktop Mode. |

**No phone is verified yet.** An emulator proves how a version of Android behaves, never a phone.

## Phones

| Phone | State | What is known |
|---|---|---|
| Pixel 9 Pro XL (`komodo`) | Partially compatible | The owner has used it with Android 17 and version 1.0.0: found over USB, desktop open, apps in windows. It showed faults that the versions since then repair; that is not confirmed yet. |
| Other phones from the Pixel 8 on, with Android 17 or later | Not yet tested | Reported to have Desktop Mode for monitors since March 2026. |
| Pixel 6 and 7, including the *a* models, Fold | Not yet tested | They have Android 17. As far as is known, their Android was built without Desktop Mode. If so, the application says it. |
| Older Pixels | Unsupported | Their last version of Android has no Desktop Mode. |
| Phones of other makers | Not yet tested | Not what this application is made for. The same checks apply. |

Have you tried yours? [Send the result](https://github.com/mkstvefx/PixelDesktopBridge/issues), also if everything works. The page
*Diagnostics* has a guided test that writes the report.

## Versions of Android

Tested with Google's own system images for emulators.

| Android | API | Native Desktop Mode | Display for a computer | Phone's screen off | Keyboard, mouse | Wallpaper and gallery | Result |
|---|---|---|---|---|---|---|---|
| 15 and older | up to 35 | not finished | – | – | – | – | Unsupported, not tested |
| 16 | 36.0 | **none**: Android's own entry says no, and there are no desks | windows without desktop | – | – | – | Unsupported; the application says so |
| 16, second quarterly update | 36.1 | yes | **only monitors** | – | – | – | Unsupported; the application says so and recommends Android 17 |
| 16, third quarterly update (March 2026) | 36.1 | yes, according to press reports | unknown | not tested | not tested | not tested | Not yet tested: there is no image for an emulator |
| 17 | 37.0 | yes | yes | yes | yes | yes | Passed with an emulator |
| 17, second quarterly update | 37.2 | yes | yes | yes | yes | yes | Passed with an emulator, seen on a Pixel 9 Pro XL |
| Later versions | 38 and up | the phone says so | the phone says so | the phone says so | the phone says so | the phone says so | Not yet tested. They are treated like 17 |

**An alternative for Android 16.1 has been looked into.** Its developer option *Simulate secondary displays* does open the real desktop, with
taskbar and windows, and it can be transferred to a computer. The application does not use it: the desktop then also covers a part of the phone's own
screen, its size cannot follow the window, and it has only been seen in an emulator. The phones concerned can install Android 17.

How stable a session is depends on the phone and is only known from emulators: see [Validation](VALIDATION.md).

## What is checked on every phone

As soon as a phone is connected, it is asked for the following. Nothing is changed by that. The page *Diagnostics* shows the answers.

| | Asked for | If it is missing |
|---|---|---|
| Phone | model, code name, version of Android, API level, build | only shown |
| Connection | USB and its speed | refused over a network; a warning if it is slow |
| Desktop Mode | Android's own entry for it, and whether its window manager knows desks | no desktop, with the reason |
| Second displays | whether apps can be opened on them | no desktop, with the reason |
| Floating windows | whether Android draws title bars | the phone is prepared once, after a question |
| Phone's screen | the command that switches only the screen off | the screen stays on |
| Keyboard and mouse | whether the phone accepts a virtual USB keyboard | a warning |
| Pictures | when the page *Wallpaper* is opened | the page says so; the original wallpaper is used |

The last word is Android's: a session counts as open only when Android's window manager lists the display as a desktop with a desk and
floating windows. If it does not, the session ends with an explanation.

## How a new version is supported

- `PhoneDetails` reads the facts, `Compatibility` turns them into the lines above.
- `DesktopAdapter` holds what differs between generations of Android. A later version uses the latest one until something is known to differ.
- `KnownPhones` holds results from real phones. They only change what is said, never what is done.
- scrcpy transfers picture and input, and is exchanged as a whole. See [Architecture](ARCHITECTURE.md).

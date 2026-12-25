# PixelDesktopBridge
A Windows application that brings Google's native Android Desktop Mode to your PC through a USB connection. Features real Android floating windows, laptop keyboard and trackpad integration, independent phone screen control, clipboard synchronization, audio forwarding, and seamless session management. Built specifically for Google Pixel devices. 

> [!IMPORTANT]
> **Version 0.9.0 is a pre-release.** It is tested automatically with Android 17 emulators on Windows, but it **has not run with a
> real Pixel yet**. What is still open is on the page [Hardware tests](docs/HARDWARE_TESTS.md).

![Android 17's desktop in a window on Windows](docs/images/desktop.jpg)

<sub>Android 17's own desktop on Windows, here from an emulator in the automated test.</sub>

## What it does

Android 17 has a desktop of its own, with a taskbar, floating windows and support for keyboard and mouse. A phone usually shows it
on a monitor. PixelDesktopBridge shows it on your Windows computer, over the USB cable. It is not a copy of the phone's screen, and
nothing is simulated: the apps run on the phone, and Android manages their windows.

- **The real desktop:** several apps in windows that you move, resize, maximise and close, in a window of any size or in fullscreen
- **Your keyboard and trackpad**, with the phone treating them as a USB keyboard and a mouse
- **The phone's screen off** while you work, really off and not only dark, and back on with a click, a shortcut or its power button
- **Clipboard** in both directions, the phone's **sound** on the computer, **files** by drag and drop
- **Nothing left behind:** when the desktop closes, the cable is pulled or a program crashes, the phone restores itself
- **After an interruption** the desktop opens again with the same windows

It needs no root, no unlocked bootloader and no app on the phone.

## Get started

You need a Google Pixel with Android 17, Windows 10 (1809) or 11, and a USB cable that carries data.

1. Download the installer from the [releases](https://github.com/mkstvefx/PixelDesktopBridge/releases) and open it.
2. On the phone, switch on *USB debugging*: *Settings*, *About phone*, tap *Build number* seven times; then *System*, *Developer
   options*.
3. Connect the phone, unlock it and allow the computer.
4. Click **Start desktop**.

PixelDesktopBridge guides you through this. The [user guide](docs/USER_GUIDE.md) has the details.

## What to know before

- **Made for the Pixel 9 Pro XL.** Other Pixels with Android 17 may work, but nobody has tried. Phones of other makers and older
  versions of Android are not supported.
- **Some phones have to be prepared once:** one click switches a developer option on and restarts the phone.
- **While the phone's screen is off, the phone is unlocked.** See [Security](docs/SECURITY.md).
- **Protected content stays black**, for example films in streaming apps. Android enforces that.
- Android draws this kind of display at 60 pictures per second at most.

## Documentation

| | |
|---|---|
| [User guide](docs/USER_GUIDE.md) | installing, connecting, everyday use, settings, removing |
| [Troubleshooting](docs/TROUBLESHOOTING.md) | what to do if something does not work |
| [Security](docs/SECURITY.md) | what you allow, how it is protected, what remains |
| [Architecture](docs/ARCHITECTURE.md) | how it works, how to build it |
| [Validation](docs/VALIDATION.md) | what is proven, by which test, and what is not |
| [Hardware tests](docs/HARDWARE_TESTS.md) | what has to be tried with a real phone |
| [Changelog](CHANGELOG.md) | what is new, what is planned |

## Built on

[scrcpy](https://github.com/Genymobile/scrcpy) transfers picture, sound and input, and Android's
[adb](https://developer.android.com/tools/adb) makes the connection. Both come with the installer, together with
[their licenses](packaging/licenses/THIRD-PARTY-NOTICES.txt).

PixelDesktopBridge is not affiliated with Google. Android, Google Pixel and Pixel are trademarks of Google LLC.

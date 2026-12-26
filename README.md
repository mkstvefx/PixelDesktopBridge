# PixelDesktopBridge
A Windows application that brings Google's native Android Desktop Mode to your PC through a USB connection. Features real Android floating windows, laptop keyboard and trackpad integration, independent phone screen control, clipboard synchronization, audio forwarding, and seamless session management. Built specifically for Google Pixel devices. 

> [!NOTE]
> Every version is tested automatically with Android 17 emulators on Windows. A first test with a real Pixel 9 Pro XL has shown faults
> in version 1.0.0. Version 1.0.1 repairs them, which is **not yet confirmed with a real Pixel**. If something does not work with
> yours, please [report it](https://github.com/mkstvefx/PixelDesktopBridge/issues).

![Android 17's desktop in a window on Windows](docs/images/desktop.jpg)

<sub>Android 17's own desktop on Windows, here from an emulator in the automated test.</sub>

## Download

**[Download the newest version for Windows](https://github.com/mkstvefx/PixelDesktopBridge/releases/latest)**: on that page, under
*Assets*, click the file that ends in `-setup.exe`.

You need a Google Pixel whose Android has **Desktop Mode** (Pixel 8 or later with **Android 17**, as far as is known), a computer with **Windows 11 or Windows 10** (version 1809 or later, 64 bit), and a USB
cable that carries data. Everything else is in the installer.

**Install, once**

1. Open the downloaded file. The installer is not signed, so Windows may say that it protected your PC: choose *More info*, then
   *Run anyway*. No administrator is needed.
2. On the phone, open *Settings*, *About phone*, and tap *Build number* seven times. Then switch on *USB debugging* under *System*,
   *Developer options*.
3. Connect the phone with the USB cable, unlock it, and answer its question about USB debugging with *Allow*.
4. If PixelDesktopBridge asks to prepare the phone, agree. It changes one developer option and restarts the phone.

**Every time**

- **Start:** connect the phone, unlock it, click **Start desktop**.
- **Phone's screen off or on:** the button on the page *Desktop*, or `Ctrl+Shift+F9`.
- **Stop:** close the window of the desktop, or press `Ctrl+Shift+F12`. The phone's screen comes back on.
- **Update:** PixelDesktopBridge says when there is a new version. Click **Update now** or **Later**.

The [user guide](docs/USER_GUIDE.md) has the details, [Troubleshooting](docs/TROUBLESHOOTING.md) helps if something does not work.
To remove everything: Windows *Settings*, *Apps*, *Installed apps*, *PixelDesktopBridge*, *Uninstall*.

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

## What to know before

- **For every Pixel that has Google's Desktop Mode.** PixelDesktopBridge asks the phone what it can do instead of going by a list of models.
  Only the Pixel 9 Pro XL has been tried so far, and without Desktop Mode there is an explanation and nothing in its place. The
  [compatibility page](docs/COMPATIBILITY.md) says what is known about other phones and versions of Android.
- **Some phones have to be prepared once:** one click switches a developer option on and restarts the phone.
- **While the phone's screen is off, the phone is unlocked.** See [Security](docs/SECURITY.md).
- **Protected content stays black**, for example films in streaming apps. Android enforces that.
- **Up to 120 pictures per second** if your monitor can show them, otherwise 60. How smooth it is with a real Pixel has not been measured.

## Documentation

| | |
|---|---|
| [User guide](docs/USER_GUIDE.md) | installing, connecting, everyday use, settings, removing |
| [Troubleshooting](docs/TROUBLESHOOTING.md) | what to do if something does not work |
| [Security](docs/SECURITY.md) | what you allow, how it is protected, what remains |
| [Architecture](docs/ARCHITECTURE.md) | how it works, how to build it |
| [Evidence](docs/EVIDENCE.md) | every requirement, its state and its proof, and what is unresolved |
| [Validation](docs/VALIDATION.md) | what is proven, by which test, and what is not |
| [Hardware tests](docs/HARDWARE_TESTS.md) | what has to be tried with a real phone |
| [Changelog](CHANGELOG.md) | what is new, what is planned |

## Built on

[scrcpy](https://github.com/Genymobile/scrcpy) transfers picture, sound and input, and Android's
[adb](https://developer.android.com/tools/adb) makes the connection. Both come with the installer, together with
[their licenses](packaging/licenses/THIRD-PARTY-NOTICES.txt).

PixelDesktopBridge is not affiliated with Google. Android, Google Pixel and Pixel are trademarks of Google LLC.

# User guide

- [What you need](#what-you-need)
- [Install](#install)
- [Connect the phone for the first time](#connect-the-phone-for-the-first-time)
- [Start and stop the desktop](#start-and-stop-the-desktop)
- [Switch the phone's screen off](#switch-the-phones-screen-off)
- [Keyboard, trackpad and shortcuts](#keyboard-trackpad-and-shortcuts)
- [Wallpaper](#wallpaper)
- [Clipboard, sound and files](#clipboard-sound-and-files)
- [Settings](#settings)
- [Update and uninstall](#update-and-uninstall)

Something does not work? See [Troubleshooting](TROUBLESHOOTING.md).

## What you need

- A Google Pixel whose Android has Desktop Mode: a Pixel 8 or later with **Android 17**, as far as is known. PixelDesktopBridge finds out by
  asking the phone, and says so if Desktop Mode is not there. Only the Pixel 9 Pro XL has been tried so far; see
  [Compatibility](COMPATIBILITY.md). The bootloader stays locked, and root is neither needed nor used.
- A computer with **Windows 11**, or Windows 10 version 1809 or later, 64 bit.
- A **USB cable that carries data**. Many cables that come with chargers only carry power. The cable of the phone is fine.
  USB 2 is fast enough.

## Install

1. Download `PixelDesktopBridge-…-x64-setup.exe` from the [releases](https://github.com/mkstvefx/PixelDesktopBridge/releases).
2. Open it. The installer is not signed, so Windows may say that it protected your PC. Choose *More info* and *Run anyway*. If
   you want to be sure that you have the right file, compare its SHA-256 with `SHA256SUMS.txt` of the release.
3. That is all. No administrator is needed, and nothing else has to be installed.

## Connect the phone for the first time

These steps are needed once. PixelDesktopBridge shows them as well, and always says what comes next.

1. **Allow debugging.** On the phone, open *Settings*, *About phone*, and tap *Build number* seven times. Go back, open *System*,
   *Developer options*, and switch on *USB debugging*.
2. **Connect the phone** with the USB cable, unlock it, and answer the question about USB debugging with *Allow*. Tick *Always
   allow from this computer* to be asked only once.
3. **Prepare the phone**, if PixelDesktopBridge asks for it. One click switches on the developer option *Enable freeform
   windows* and restarts the phone. Without it, Android's windows have no title bars. Some phones do not need this step.

Everything after that is: connect, click *Start desktop*.

> USB debugging lets a computer that you have allowed control the phone. Allow only computers you trust, and see
> [Security](SECURITY.md) for what that means.

## Start and stop the desktop

Click **Start desktop**. Android's desktop opens in a window of its own, a few seconds later. Open apps from the taskbar at its
bottom, move and resize them, switch between them: everything works as Android intends, because it is Android.

- The phone has to be **unlocked** once for the desktop to open. If it is locked, unlock it by hand, or click *Unlock from here*
  and enter the PIN in the small window with the phone's lock screen. **That window stays black**, because Android shows a PIN pad
  to nobody but the person in front of the phone. Swipe up with the pointer, type the PIN, and press `Enter`.
- The desktop **follows the size of its window**. In a small window everything on it gets smaller, and larger again when the window
  grows.
- **For fullscreen** maximize the window or press `F11`. `F11` also brings the window back. If you prefer to keep the taskbar of Windows
  next to a maximized window, switch *Maximizing fills the whole screen* off in the settings.
- **To stop**, close the window of the desktop or click *Stop desktop*. Your apps stay open on the phone, and the desktop is saved there.
- **If the cable comes loose**, the phone returns to normal by itself, at once. PixelDesktopBridge waits two minutes. If the
  phone is back by then, the desktop opens again with the same windows.

The phone does not have to be within reach, and it charges while it is connected.

## Carry on where you stopped

The phone remembers your desktop: which apps were open, where their windows were and how large, which were minimized, maximized or in
fullscreen, what lay on top, the wallpaper, the resolution and the scale. It is saved by itself a few seconds after every change. You can
stop, pull the cable, restart Windows or the phone, or connect the phone to another computer that has PixelDesktopBridge.

When there is a saved desktop, the start page says how many apps it has and from when it is:

- **Resume previous session** opens the apps again in their old windows. This takes a few seconds for each app.
- **Start new session** opens an empty desktop. The saved one stays until something is open on the new one.

What to expect:

- **Whether an app shows the same page as before is up to the app.** Android keeps the windows of apps it has ended, and hands them back
  with what the app itself had stored. A browser usually has its tabs, and an editor its document. A game may begin at the start. If
  Android no longer knows a window, the app is opened anew, and PixelDesktopBridge names it. If that happens to two windows of one app,
  the app may open only one.
- **Text that an app had not saved is lost** when the phone restarts or Android ends the app. Nothing can bring it back from outside.
- An app that is no longer installed is named and left out. The rest of the desktop comes back.
- A maximized window comes back maximized. How large it was before is something Android tells nobody, so *restore* gives it the size Android chooses.
- The desktop window opens in the size it had, if the monitor has room for it. With less room, or if you choose another resolution or scale before
  you resume, the windows are fitted to it.
- After a restart of the phone, Android itself sometimes brings windows of an *earlier* desktop along. PixelDesktopBridge minimizes them or moves them to the phone's own screen, and closes none.

*Delete the saved desktop from the phone*, under *Diagnostics*, removes everything of it.

## Switch the phone's screen off

Click *Turn phone screen off*, or press `Ctrl+Shift+F9`. The screen is really off, not only dark: it uses no power and gives off
no light. Android does not take notice of it, so everything goes on: the desktop, your apps, music, downloads.

It comes on again when

- you click *Turn phone screen on* or press the shortcut once more,
- you press the power button of the phone,
- the desktop is closed, or the cable is pulled.

To switch it off at every start, choose *Turn the phone screen off at the start* in the settings.

### With the phone's power button

While a desktop is open, each short press switches the phone's screen off or on, and the desktop stays as it is, with its taskbar.
Holding the button works as always.

**The button does not lock the phone** until the desktop is closed. If you want it to, switch *The phone's power button turns only its
screen off* off in the settings. Android then hides the taskbar of the desktop until the phone is awake and unlocked again.

> This is not the same as putting the phone to sleep or shutting it down. While the screen is off, the phone is awake **and
> unlocked**. Whoever presses its power button can use it. Choose *Lock the phone when the desktop is closed* if you want it to
> be locked afterwards.

## Keyboard, trackpad and shortcuts

Android treats the keyboard of your computer as a USB keyboard. Shortcuts such as `Ctrl+C`, umlauts and accents work as with a
keyboard that is plugged into the phone.

**If the wrong characters appear**, the phone has to be told which layout your keyboard has. Open the desktop, go to *Settings*,
*Keyboard layout*, *Choose on the phone*. The phone remembers it.

The trackpad moves the pointer. Click, right-click, drag, scroll with two fingers, `Ctrl`+click and `Shift`+click do what they do
in any desktop. The pointer moves in and out of the window freely. It is the pointer of Windows, so it does not turn into an arrow
at the edge of an Android window. You can drag the edge all the same.

**If you prefer Android's own pointer**, with those arrows, choose *The phone's own pointer* under *Trackpad and mouse* in the
settings. Click into the desktop to use it. It stays there until you press the right `Ctrl` key.

| Everywhere in Windows while a desktop is open | |
|---|---|
| `Ctrl+Shift+F9` | phone screen off or on |
| `Ctrl+Shift+F10` | show PixelDesktopBridge |
| `Ctrl+Shift+F11` | fullscreen |
| `Ctrl+Shift+F12` | stop desktop |

| In the window of the desktop | |
|---|---|
| `F11` | fullscreen |
| right `Ctrl`+`H` | home |
| right `Ctrl`+`B` | back |
| right `Ctrl`+`S` | app overview |
| right `Ctrl`+`N` | notifications |
| right `Ctrl`+`↑` / `↓` | volume |

The right `Ctrl` key belongs to the window and never reaches the phone. You can choose another key, and other shortcuts, in the
settings. The Windows key and `Alt+Tab` stay with Windows.

## Wallpaper

The desktop has a wallpaper of its own. It has nothing to do with the wallpaper of your phone: you can change either one, and the other
stays as it is.

1. Open the page *Wallpaper* and click *Show pictures*. You see the pictures on your phone, the newest first.
2. Click one. An open desktop shows it at once.

PixelDesktopBridge keeps a copy of the picture on your computer. So it is still there after you have pulled the cable or restarted
anything, and even if you delete the picture on the phone. *Back to the original one* returns to the picture that comes with the application.

The wallpaper fills the desktop; what does not fit is cut off at the edges. Android takes the colours of its menus and buttons from the
wallpaper of the *phone*, on the desktop as well. If the phone does not accept the wallpaper, the desktop shows the one of the phone, and the
page says so.

## Clipboard, sound and files

- **Clipboard:** text that you copy on one side can be pasted on the other, in both directions, while a desktop is open. Android
  shows a short preview when something arrives. Pictures and files are not transferred this way. This can be switched off.
- **Sound:** the phone's sound is played by the computer. If headphones or a speaker are connected to the phone, by Bluetooth or
  USB, they play it instead, until you disconnect them. **During a call**, the call stays on the phone or the headphones you have
  chosen for it. Videos and music play on the phone's headphones if the call does not use them and Android lets both play at the same time, and otherwise on
  the computer. If you
  want everything except calls on the computer at all times, switch *Smart sound* off. You can choose the phone or both instead. With *On both*, apps that do
  not allow recording are heard on the phone only. Right `Ctrl`+`↑` and
  `↓` change the volume: Android has one of its own for sound that goes to the computer, and remembers it.
- **Files:** drop files from Windows onto the window of the desktop. They are in the folder *Download* of the phone afterwards.
  App packages (`.apk`) are installed instead.

Content that Android protects, such as films in streaming apps or some banking apps, may stay black. Android decides that, as it
does for screen recordings.

## Settings

Every change is saved at once. An open desktop follows a new resolution or scale immediately. Other changes that need a new window
wait until you click *Apply now*. Your apps stay open.

| Setting | |
|---|---|
| Resolution | *Match the window* is the sharpest. 1280 × 720, 1920 × 1080, 2560 × 1440 and 3840 × 2160 are scaled to fit, with their proportions kept. |
| Scale | Size of text and buttons on Android's desktop. *Automatic* makes them as large as in Windows. In a small window, or with a low resolution, they are smaller than chosen, so that there is room for a desktop. |
| Pictures per second | *Automatic* chooses 120 if your monitor shows more than 75 per second, otherwise 60. If the picture stutters or the phone gets warm, choose 60 or 30. |
| Video quality, video format | Lower quality helps if the picture stutters or the phone gets warm. H.264 is the fastest. |
| Decode video with the graphics card | Switch it off only if the picture shows errors. |
| Keyboard | *USB keyboard*, or *Text only*, which uses the layout of the computer but lacks some keys. |
| Trackpad and mouse | The pointer of Windows, which moves in and out freely, or the phone's own, which stays in the desktop until you press the right `Ctrl` key. Some games need the phone's own. |
| Play the phone's sound | Computer, both, or phone. |
| Smart sound | Headphones or a speaker connected to the phone come before the computer, unless a call uses them. On from the start. |
| Open the desktop when the phone is connected | PixelDesktopBridge has to be running. |
| Maximizing fills the whole screen | Covers the taskbar of Windows as well. |
| The phone's power button turns only its screen off | While a desktop is open. See [above](#with-the-phones-power-button). |
| Lock the phone when the desktop is closed | Also when the cable is pulled. |
| Look for new versions | Asks GitHub once a day while PixelDesktopBridge is open. |

## Update and uninstall

**Update:** when there is a new version, PixelDesktopBridge says so. *Update now* downloads and installs it and opens the application
again; an open desktop is closed for that. *Later* asks again the next time you start it. Under *Settings*, *About* you can check at any
time, or switch this off. Opening a new installer by hand works as well. Settings are kept.

**Uninstall:** *Settings*, *Apps*, *Installed apps*, *PixelDesktopBridge*. You are asked whether settings and logs are to be
removed as well.

The saved desktop stays on the phone, so that another computer can use it. Click *Delete the saved desktop from the phone* under
*Diagnostics* before you uninstall if you do not want that.

On the phone nothing is installed. Two things that you have switched on remain, and can be switched off in *Developer options*:

- *USB debugging*. Switch it off if you do not use it for anything else. *Revoke USB debugging authorizations* forgets all
  computers.
- *Enable freeform windows*. You can also undo it with a click, under *Diagnostics*, before you uninstall.

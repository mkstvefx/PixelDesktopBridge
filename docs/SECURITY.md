# Security

PixelDesktopBridge controls a phone. This page says what it does with that power, what protects it, and what remains your decision.

Have you found a vulnerability? Please open an [issue](https://github.com/mkstvefx/PixelDesktopBridge/issues) that asks for a private
contact, without any details.

## In short

- Everything runs over the USB cable, between your phone and your computer. There is no server, no account and no telemetry.
- The only connection to the internet is the question whether there is a new version. Nothing is installed before you click *Update
  now*, and the question can be switched off.
- No root, no unlocked bootloader, no app on the phone. Nothing of Android's protection is switched off.
- What it changes on the phone during a session, the phone itself takes back when the session ends, also after a crash or a
  pulled cable.
- Two things stay: the developer option for floating windows, if you agreed to it, and the volume for sound that goes to a computer,
  which is set once. The volume of the phone's speaker is not touched.

## What you allow with USB debugging

*USB debugging* is Android's own way to let a computer control a phone. A computer that you have allowed can see the screen, type,
install apps and read your files, whether or not PixelDesktopBridge is involved. So

- allow only computers that you trust, with a Windows account only you can use,
- switch it off if you do not use it for longer, and revoke computers you have allowed by mistake; both are in *Developer options*.

The phone recognises an allowed computer by a key in your Windows profile (`%USERPROFILE%\.android\adbkey`). Android's ADB creates
it, and every program that uses ADB shares it. PixelDesktopBridge neither reads nor copies it. Whoever has this file and your
unlocked phone on a cable has the access described above. If the computer is lost, revoke the authorizations on the phone.

## How each rule is kept

| Rule | How |
|---|---|
| Credentials are not stored insecurely | There are none except ADB's key, which ADB itself keeps in your profile. PixelDesktopBridge stores no password, PIN or token. A PIN that you enter in the window *Unlock from here* goes straight to the phone. |
| ADB is never reachable from outside | ADB listens on `127.0.0.1` only. PixelDesktopBridge never starts it with `-a`, never uses `adb tcpip`, and switches ADB's search for wireless phones off. Phones that are connected over a network are refused. If another program, such as Android Studio, has started ADB before, that program's options apply. |
| No unnecessary ports | Two, both on `127.0.0.1`: ADB's (5037), and one of 27183 to 27199 for a few seconds, while scrcpy opens a window. No firewall rule is needed. |
| No commands from elsewhere | Commands for the phone are constants with numbers filled in, all in [PhoneShell.cs](../src/PixelDesktopBridge.Core/Phone/PhoneShell.cs) and [guardian.sh](../src/PixelDesktopBridge.Core/Session/guardian.sh). No text from the phone, a file or a setting becomes part of a command. Programs are started with separate arguments, never through a command prompt. |
| Updates come from this project only | The application asks `github.com` for the checksums of the newest release, over HTTPS. The address of the installer is fixed apart from the version, whose form is checked, and a file that does not match its checksum is deleted. The request contains the name of the application and nothing about you, your computer or your phone. See [below](#updates) for what this cannot protect from. |
| What a device says is checked | Answers are parsed strictly, have a size limit and a time limit, and only expected values have an effect. The guardian accepts six commands and eight settings; it ignores everything else. |
| As few permissions as possible | The application runs as a normal user, and so does its installer. On the phone it is Android's `shell` user, which every ADB connection is. |
| Nothing confidential in logs | The phone's serial number and the name of your Windows profile are replaced before a line is written. Names of files, pictures and apps, what you type and what you copy are not logged. Logs stay on your computer, for ten days of use. |
| Sessions end safely | See [the guardian](ARCHITECTURE.md#the-guardian). |
| Android's protection stays on | Protected content stays black. The lock screen has to be opened by you. No permission is granted to any app. |
| No root, no unlocked bootloader | Neither is needed, used or asked for. The hardware test checks that the bootloader is locked. |

## What is on the phone during a session

- scrcpy's server, a file of 100 kB that ADB copies to `/data/local/tmp` and starts. It removes itself when it ends. It is
  [scrcpy 5.2](https://github.com/Genymobile/scrcpy), built from source with six small
  [patches](../packaging/scrcpy) for mouse, modifier keys, small windows, pictures per second, sound and older versions of Android.
- The same file once more under a name with random letters, for the [wallpaper](ARCHITECTURE.md#decisions) of the desktop, and for a moment when you look at the phone's
  pictures or a saved desktop is brought back. It deletes itself as soon as it has started.
- The guardian, a script that is passed to the phone's shell and is not stored. It notes the original settings in
  `/data/local/tmp/pixeldesktopbridge.state`, and deletes the file when they are restored.

## What stays on the phone

The saved desktop, so that you can [carry on where you stopped](USER_GUIDE.md#carry-on-where-you-stopped). It is in the private folder that Android gives to its shell,
`/data/user_de/0/com.android.shell/files/pixeldesktopbridge`. Other apps cannot read it; a computer that you have allowed to use USB debugging can.

- **In it:** the names of the packages that were open, the number Android gave to each window, places, sizes, states and order of the windows, size and scale of the
  desktop, the time, and a copy of the desktop's wallpaper.
- **Not in it:** titles of windows, what the apps show, accounts, passwords, or anything from the storage of an app. PixelDesktopBridge does not read these.
- It is sent nowhere. The log on the computer names packages, but no contents.
- What comes back from the phone is checked before it is used: known version, valid names of packages, sensible numbers, the checksum of the picture. Apps are
  opened through Android's activity manager, with the rights of the shell and nothing more.
- *Diagnostics*, *Delete the saved desktop from the phone* removes the folder.

## What is read from the phone's gallery

Only when you open it on the page *Wallpaper*: the names and sizes of your pictures, and small previews, which are kept in memory. The
picture you choose is copied to your computer, without place, date and other notes that a camera adds. It is in your Windows profile next to the settings.
Nothing is sent anywhere else.

## Updates

An update is as trustworthy as this project's page on GitHub. The checksum comes from the same place as the installer, so it finds
damaged and exchanged files, but not an intruder who publishes a release with the owner's account. Only a signature could do that, and
the installer is not signed yet. Files that a browser downloads are checked by Windows SmartScreen when they are opened. An update is
downloaded by the application itself, so this question does not appear; your virus scanner still checks the file.

## What you should know

- **While the phone's screen is off, the phone is unlocked.** Whoever presses its power button can use it. Choose *Lock the phone
  when the desktop is closed*, and do not leave it unattended.
- **The setting *The phone's power button turns only its screen off* means that the button does not lock the phone** while a desktop is
  open. **It is on from the start**, because Android otherwise hides the taskbar. To lock the phone, close the desktop with *Lock the
  phone when the desktop is closed*, or switch the setting off. The phone gets its button back when the session ends for whatever reason. If the phone restarts or
  USB debugging is switched off in the middle of a session, it gets it back with the next connection.
- **If the phone is locked during a session, windows on the desktop stay visible.** That is how Android treats a second display.
  Close the desktop, or lock the computer.
- **The clipboard is shared** while a desktop is open, and that includes passwords. Switch it off in the settings if you do not want
  that.
- **Dropping an `.apk` file on the desktop installs it,** without Android's question about unknown sources. Android trusts the
  computer that you have allowed.
- **Another program can use the same ADB server.** That is how ADB works: on this computer, every program of any user can talk to
  port 5037.

## How this is checked

Last review: 25 December 2026, version 1.0.1. It was done with what the table names, not by an independent auditor.

| | How | Result |
|---|---|---|
| Open ports | the job *Installer* lists them while the application runs | only `127.0.0.1:5037` |
| Damaged or malicious answers of a phone | unit tests with answers that are cut or damaged in many places | the application goes on |
| Limits of the guardian | tests under the shell that Android uses | unknown commands and settings are ignored |
| Serial number in reports | checked in the job *End to end* | not contained |
| Dependencies with known vulnerabilities | NuGet's audit, for direct and indirect ones; the build fails if it finds one | none |
| Secrets in the repository | search through the whole history for keys and tokens | none |
| Commands for root, network debugging or a weaker Android | search through the source | none |
| Actions of the build | pinned by hash, with read access only. The one that publishes a release may write | as intended |

## Where the programs come from

- scrcpy, its libraries and ADB are taken from the [official release](https://github.com/Genymobile/scrcpy/releases/tag/v5.2). The
  build checks the SHA-256 of the archive and stops if it differs.
- The part that runs on the phone is built from the tag's commit, which is pinned by its hash.
- Releases are built by GitHub Actions from this repository. `SHA256SUMS.txt` of a release has the hash of the installer.
- **The installer is not signed yet**, which is why Windows warns about it. A certificate has to be issued to the owner of this
  repository.

<p align="center">
  <img src="docs/images/hero.png" alt="PinTop. Keep any window on top. The app shows a list of open windows, two of them pinned.">
</p>

<h3 align="center">
  <a href="#download">Download</a> &nbsp;·&nbsp;
  <a href="#how-it-works">How it works</a> &nbsp;·&nbsp;
  <a href="#shortcuts">Shortcuts</a> &nbsp;·&nbsp;
  <a href="#questions">Questions</a>
</h3>

PinTop is a small Windows app that keeps the windows you choose in front of everything else.
Keep a video beside your work, your notes over a meeting, or a chat always in view.

## How it works

<p align="center">
  <img src="docs/images/demo.gif" alt="A video slips behind the browser. After clicking it in PinTop, it stays on top while the browser is used.">
</p>

1. **Open PinTop.** It lists the windows you have open.
2. **Click a window** to pin it. Click it again to unpin it.
3. **Carry on working.** Close PinTop if you like: it stays in the tray and your pins keep working.

## What you get

- 📌 **Pin as many windows as you want**, with one click or a shortcut
- ⏸️ **Pause and resume** all your pins at once
- 🔎 **Search** when you have a lot of windows open
- 🔁 **Remember pinned apps** and pin them again when they reopen (optional)
- 🎨 **Dark and light themes**, or match Windows
- 🔒 **Private:** no account, no ads, no tracking, no internet connection needed

<p align="center">
  <img src="docs/images/themes.png" alt="PinTop in its dark Midnight theme and its light Daylight theme">
</p>

## Download

For 64-bit Windows 10 and 11. Pick one; there is nothing else to install.

| Download | Best for |
|---|---|
| **[Installer](https://github.com/moonk0d3r/PinTop/releases/latest/download/PinTop-Setup.msi)** | Most people. Adds PinTop to the Start menu and can be uninstalled like any app. |
| **[Portable](https://github.com/moonk0d3r/PinTop/releases/latest/download/PinTop-Portable.zip)** | A USB stick, or no installation. Unzip it into its own folder and open `PinTop.exe`. |
| **[Single file](https://github.com/moonk0d3r/PinTop/releases/latest/download/PinTop.exe)** | Just the program. Put it in its own folder and open it. |

> [!NOTE]
> **Windows may say "Windows protected your PC".** PinTop is not code-signed, so Windows does not know who made it.
> If you downloaded it from this page and want to run it, choose **More info**, then **Run anyway**.

> [!TIP]
> Keep the portable and single-file versions in their own folder instead of loose in Downloads, and don't run PinTop as administrator.
> It doesn't need it, and this keeps other files in that folder from interfering with it.

## Shortcuts

| Press | To |
|---|---|
| <kbd>Ctrl</kbd> + <kbd>Alt</kbd> + <kbd>T</kbd> | Pin or unpin the window you are using |
| <kbd>Ctrl</kbd> + <kbd>Alt</kbd> + <kbd>P</kbd> | Open PinTop |
| <kbd>Ctrl</kbd> + <kbd>Alt</kbd> + <kbd>U</kbd> | Unpin everything |

You can change them or turn them off in Preferences.

## Tray and preferences

Right-click the PinTop icon in the tray for quick actions. Everything else is in Preferences.

<p align="center">
  <img src="docs/images/tray.png" height="330" alt="The tray menu: open PinTop, unpin a window, pause pinning, unpin all, preferences and quit">
  <img src="docs/images/preferences.png" height="330" alt="Preferences: theme, motion, launch at startup, remembered apps, notifications and closing to the tray">
</p>

## Questions

<details>
<summary><b>How do I close PinTop completely?</b></summary>
<br>

Right-click its tray icon and choose **Quit PinTop**. All your windows go back to normal.
</details>

<details>
<summary><b>Why does a window in the list have a lock?</b></summary>
<br>

That app runs as administrator, and Windows does not let normal programs change it.
</details>

<details>
<summary><b>Why is something still in front of my pinned window?</b></summary>
<br>

- Exclusive fullscreen games, the lock screen and Windows permission prompts always come first.
- Other apps can put themselves on top too. Between two such windows, the last one you used is in front.
</details>

<details>
<summary><b>What does PinTop save on my computer?</b></summary>
<br>

Your preferences, and an error log if something goes wrong. Nothing is sent anywhere.

If you turn on **Remember pinned applications**, it also saves the program's file name, the type of window and a short code made from the title, never the title itself.

The installer and single-file versions save to `%LOCALAPPDATA%\PinTop`; the portable version saves in its own folder. If you used the installer, uninstalling removes them.
The single-file version also unpacks some Windows components to `%TEMP%\.net\PinTop`.
</details>

<details>
<summary><b>How do I check that my download is genuine?</b></summary>
<br>

Compare its checksum with `SHA256SUMS.txt` on the [release page](https://github.com/moonk0d3r/PinTop/releases/latest):

```powershell
Get-FileHash .\PinTop-Setup.msi
```
</details>

## For developers

PinTop is written in C# with WPF. It reacts to Windows events instead of constantly checking your windows.

<details>
<summary><b>Build it yourself</b></summary>
<br>

You need Windows and the .NET 11 SDK (see `global.json`).

```powershell
.\build.ps1          # makes the exe, portable zip, installer and checksums in artifacts\<version>
.\build.ps1 -Test    # also runs the tests (see below)
.\build.ps1 -CertificateThumbprint <hash>   # also signs them with your code signing certificate
```

You can also open `PinTop.sln` in Visual Studio 2026 and start the `PinTop` project. Build the installer through `build.ps1`, because it packages the published exe.

- Packages come only from nuget.org and must be signed. Its current certificate expires in May 2027; if restoring then fails, update the fingerprint in `nuget.config`.
- After a .NET 10 security update, raise `RuntimeFrameworkVersion` in `Directory.Build.props` and rebuild.
- Tests need a build made with `-p:TestInstance=true`, so they never touch a PinTop you are using. They open windows and press keys on your desktop, so leave the PC alone while they run.
</details>

<details>
<summary><b>Find your way around the code</b></summary>
<br>

| Folder | Contents |
|---|---|
| `src/PinTop.Core` | Finding and pinning windows, shortcuts, settings. No interface. |
| `src/PinTop` | The app: views, themes, tray icon, startup |
| `tests/PinTop.Tests` | Tests against real windows, and the tool that makes the pictures on this page |
| `installer` | The WiX installer |

To make the pictures again (needs `ffmpeg`), build the tests with `-p:TestInstance=true`, then run:

```powershell
PinTop.Tests.exe --screenshots docs\images
```
</details>

<sub>The pictures show PinTop's real interface with made-up example apps. The browser and video player in the animation are drawings.</sub>

<sub>PinTop is free and provided as is, without any warranty.</sub>

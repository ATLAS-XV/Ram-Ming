# Ram-Ming

**Idle apps hog your RAM. Ram them.**

A free, open source RAM guard for Windows 10 and 11, by ATLAS-XV. This is a beta.

[Ελληνικά](README.el.md) · Try the RAM IT button in your browser: [ram-ming.github.io](https://ram-ming.github.io/)

[<img src="pictures/download.png" width="320" alt="Get Ram-Ming with Com-Manding, for Windows 10 and 11, free">](https://github.com/ATLAS-XV/Com-Manding/releases/latest/download/Com-Manding-Setup.exe)

![The Ram-Ming window: all of your RAM as one live map, with a list of apps below it](pictures/main.png)

Ram-Ming watches which apps you are not using. When free RAM gets low, it asks Windows to compress the memory of the idle ones, so there is room for what you are doing now. It runs by itself, hidden next to the clock.

*The pictures show sample apps. Ram-Ming speaks English and Greek: it follows Windows, and you can change it in Settings.*

## What it does

- Shows all of your RAM as one live map: what is in use, what is cooling down, what sits idle and what is free
- Compresses idle apps when RAM gets tight. They stay open, and may need a moment when you return
- Can also close apps that sit forgotten in the background, but only the ones you allow. Until you allow one, it closes nothing by itself
- Lets you decide for each app: may close, compress only, or never touch
- Shows what opens by itself when you sign in to Windows and how much RAM it holds, with a switch for each. It is the switch of Windows itself: nothing is deleted
- Makes room right away when you press RAM IT
- Lists what it did until you quit, with free RAM before and after

![RAM IT hits the idle apps](pictures/ram-it.png)

## What it leaves alone

- The app you are using, and apps that it sees playing sound, downloading or working in the background
- Running games: those of the big launchers, and any other that Windows itself has recognised as a game or that carries the files of one
- Hardware software, and the security, anti-cheat and accessibility apps it knows
- Windows itself. Only its Start menu, search and Settings are compressed while you do not use them, and never closed
- It may compress an app that has an open window, but does not close it

## Before you use it

- Ram-Ming cannot see whether an app has unsaved work. Allow only apps you can do without, and save your work often.
- It does not add memory or make your processor faster. It helps when RAM is short. With plenty of free RAM you will notice little or no difference.
- Compressed memory still takes some space, so free RAM grows by less than the size of the app.
- Other apps and games can have their own rules about programs that act on them. Choose Never touch for those.
- It does nothing until you accept [its terms](src/terms.txt), and nothing by itself until you turn it on.

## Download

1. Download [Com-Manding-Setup.exe](https://github.com/ATLAS-XV/Com-Manding/releases/latest/download/Com-Manding-Setup.exe) and install it. [Com-Manding](https://github.com/ATLAS-XV/Com-Manding) is the launcher for all apps of ATLAS-XV.
2. In its window, press Install next to Ram-Ming. Its own installer opens after the download: choose Install there.
3. Press Open. From then on you find Ram-Ming in the Start menu too.

When a new version is out, Com-Manding shows an Update button.

**Only Ram-Ming, without Com-Manding:** download [Ram-Ming-Setup.exe](https://github.com/ATLAS-XV/Ram-Ming/releases/latest/download/Ram-Ming-Setup.exe), double-click it and choose Install.

You need Windows 11, or Windows 10 version 22H2, on an ordinary 64-bit PC (Intel or AMD). It is installed for you only, in `%LOCALAPPDATA%\Programs\Ram-Ming`, and needs no administrator. Your settings stay when you update.

**To remove it**, open Windows Settings, Apps, Installed apps (Apps & features in Windows 10), and choose Uninstall next to Ram-Ming.

**Windows may warn you** that it does not know the app, because it has no paid signature. Do not just click the warning away. First check the file: [the release of Com-Manding](https://github.com/ATLAS-XV/Com-Manding/releases/latest) shows its SHA-256, and this PowerShell command shows the one of your file. For the files of Ram-Ming, look at [its own release](https://github.com/ATLAS-XV/Ram-Ming/releases/latest).

```powershell
Get-FileHash "$HOME\Downloads\Com-Manding-Setup.exe"
```

If the two differ, delete the file. If they match and you trust this page, choose More info and Run anyway. On a PC with Smart App Control switched on, Windows may block it completely. Please leave that protection on.

**Without installing:** [the release](https://github.com/ATLAS-XV/Ram-Ming/releases/latest) also has a zip. Extract it to a folder of its own, not in Downloads, and double-click `Ram-Ming.exe`. To remove that copy, switch off Start with Windows in its Settings, right-click its icon next to the clock, choose Quit, and delete its folder and `%LOCALAPPDATA%\Ram-Ming`.

## Build it yourself

You need nothing but Windows 10 or 11: the compiler is already part of it. Download this project, and in its folder run:

```powershell
powershell -ExecutionPolicy Bypass -File src\build.ps1
```

`Ram-Ming.exe` appears next to this file. Add `-Setup` for the installer too. To run the tests as well, which close and compress only small fake programs that they start themselves, and install only into a folder of their own:

```powershell
powershell -ExecutionPolicy Bypass -File src\build.ps1 -NoApp -Tests tests-out
.\tests-out\Tests.exe
```

For trying things out, `--demo` shows made-up apps, `--dry` looks at the real ones but touches nothing, `--settings <file>` keeps the settings apart, and `--en` or `--el` chooses the language.

| File | What it holds |
| --- | --- |
| `src/Core.cs` | The rules: what each program is, when it counts as idle, what may be done to it |
| `src/Guard.cs` | Looks, decides, does one thing at a time, and measures what it gained |
| `src/Native.cs` | What is read from Windows |
| `src/Closer.cs` | Compressing and closing |
| `src/App.cs` | Start, the icon next to the clock, settings |
| `src/Shell.cs`, `src/Window.xaml`, `src/Look.cs` | The window |
| `src/Startup.cs` | What opens with Windows, and the switch for it |
| `src/Setup.cs`, `src/Setup.xaml`, `src/Install.cs`, `src/Shortcut.cs` | The installer, which also removes it |
| `src/Update.cs`, `src/Pack.cs` | New versions, and what changes in an installed Windows package |

## Privacy

Ram-Ming makes no connection to the internet and sends nothing to anyone. The full text is in [privacy.txt](src/privacy.txt).

## Help

Found a mistake? Open an [issue](https://github.com/ATLAS-XV/Ram-Ming/issues). Everything there is public, so leave out anything you do not want others to see. For a security problem, see [SECURITY.md](SECURITY.md). This is a hobby project: an answer or a fix is not promised.

## Licence

[MIT](LICENSE), Copyright (c) 2026 ATLAS-XV. You may use, copy, change and share Ram-Ming if the notice stays with it. It comes as is, without warranty.

The licence covers the code, not the name Ram-Ming or its logo. If you publish a changed version, give it a name and an icon of its own: see [TRADEMARKS.md](TRADEMARKS.md).

The code and the picture of the ships were made with the help of AI tools. Ram-Ming is not from Microsoft and not approved by it. Windows is a trademark of Microsoft.

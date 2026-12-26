<div align="center">

<img src="docs/icon.png" width="112" alt="Drive Cleaner's icon: a white drive with sparkles above it on a teal and blue square">

# Drive Cleaner

**Frees up space on your Windows drives, and shows you what is using the rest.**<br>
You see every size before anything goes. No account, no telemetry, no background service.

<picture>
  <source media="(prefers-color-scheme: dark)" srcset="docs/dark-cleanup.png">
  <img src="docs/light-cleanup.png" width="820" alt="The Cleanup page: free space on two drives, then junk and browser caches listed with sizes and tick boxes">
</picture>

</div>

## Download

Get it from the [latest release](https://github.com/abdoOmar01/drive-cleaner/releases/latest). It needs 64-bit Windows 11.

| File | Use it if |
|---|---|
| `DriveCleaner-…-Setup.exe` | You're not sure. Installs for you alone, without administrator rights, and keeps itself up to date |
| `DriveCleaner-…-win-x64.zip` | You'd rather not install anything. Unzip and run |
| `DriveCleaner-…-win-x64-small.zip` | The same, if you already have the [.NET 10 Desktop Runtime](https://dotnet.microsoft.com/download/dotnet/10.0) |

The app isn't code-signed, so Windows SmartScreen may warn you the first time: choose **More info**, then **Run anyway**.

## What it does

**Cleanup** finds files that are safe to remove or easy to recreate. Scanning never deletes anything. You review the list, tick what you want and confirm. Afterwards it shows what was freed, and what was skipped and why.

| Group | What is in it | Ticked at first |
|---|---|---|
| Junk | Temporary files, crash dumps, thumbnail and shader caches | Yes |
| Browsers | Edge, Chrome and Firefox page caches. Never passwords, cookies or history | Yes |
| Developer caches | npm, npx, pip, NuGet, Gradle, and rebuildable folders in your projects such as `node_modules` and `obj` | No |
| Windows | Windows temp files, old logs, update downloads | No |
| Bigger changes | Old Windows components, hibernation file | No |
| Recycle Bin | One entry per drive | No |

**Space explorer** shows any drive as folders sorted by size, plus its 200 largest files. What you remove here goes to the Recycle Bin. Right-click an item to copy its path or show it in File Explorer.

<div align="center">
<picture>
  <source media="(prefers-color-scheme: dark)" srcset="docs/dark-explorer.png">
  <img src="docs/light-explorer.png" width="820" alt="The Space explorer page: folders on drive C sorted by size, each with a bar showing its share">
</picture>
</div>

It works with internal and external hard drives and SSDs, but not USB sticks or network drives.

## How it avoids deleting the wrong thing

- **Fixed list.** Cleanup only touches folders that are built into the app, or project folders with the files needed to recreate them.
- **Keeps your work.** Anything in a temp folder that looks like a project or document stays unless you tick it. So does anything touched in the last 24 hours. It can't recognise everything, so look at **Details** first.
- **Doesn't follow links.** Each item is checked and deleted through the same open handle, so a link can't redirect it somewhere else.
- **Skips files in use,** and skips a whole cache while the program that owns it is open.
- **Protects Windows and installed programs.** The explorer refuses to remove them.
- **Asks for administrator rights only when needed.** The helper that gets them accepts category names, never paths.
- **Keeps a record.** Every run is logged in `%LOCALAPPDATA%\DriveCleaner\logs`. The last 10 are kept.

> [!WARNING]
> Cleanup deletes permanently, not to the Recycle Bin. Every change to the app is tested by cleaning a throwaway Windows machine, but no test covers every PC, so check the list before you confirm.

## Privacy

Drive Cleaner goes online for one thing: installed copies look for a new version on GitHub about once a day. You can turn that off on the **About** page. Settings and logs stay on your PC, in `%LOCALAPPDATA%\DriveCleaner`, and are kept if you uninstall.

## Build and run

You need Windows 11 and the [.NET 10 SDK](https://dotnet.microsoft.com/download/dotnet/10.0).

```powershell
dotnet run --project src/Cleaner.App
```

To make a single small exe, which needs the .NET 10 Desktop Runtime on the PC that runs it:

```powershell
dotnet publish src/Cleaner.App -c Release -o dist
```

To run the tests:

```powershell
dotnet test tests/Cleaner.Tests
```

The tests delete files, but only in folders they create under your temp folder. One also sends its own small folder to the Recycle Bin and restores it. The scripts in `tests/ci` clean for real, so they refuse to run anywhere except on GitHub's machines.

## Code

| Folder | Contents |
|---|---|
| `src/Cleaner.Core` | Scanning, the category list, safety rules and deletion. No interface code |
| `src/Cleaner.App` | The WPF app and the administrator helper |
| `tests/Cleaner.Tests` | xUnit tests |
| `tests/ci` | The real clean and the installer test, for GitHub's machines only |
| `tools/pack.ps1` | Builds the installer and zips |
| `tools/make_icon.py` | Draws the app icon (needs Python and Pillow) |

`CategoryCatalog.cs` lists everything Cleanup can remove, and `PathGuard.cs` decides what is off limits.

**Known limits:** Windows stores some files under several names. The explorer counts each one once, so the split between folders such as `System32` and `WinSxS` can vary a little between scans.

## Licence

[Mozilla Public License 2.0](LICENSE). Components from others are listed in [THIRD-PARTY-NOTICES.md](THIRD-PARTY-NOTICES.md). To report a security problem, see [SECURITY.md](SECURITY.md).

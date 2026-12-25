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

## What it does

**Cleanup** finds files that are safe to remove or easy to recreate. Scanning never deletes anything. You review the list, tick what you want and confirm.

| Group | What is in it | Ticked at first |
|---|---|---|
| Junk | Temporary files, crash dumps, thumbnail and shader caches | Yes |
| Browsers | Edge, Chrome and Firefox page caches. Never passwords, cookies or history | Yes |
| Developer caches | npm, npx, pip, NuGet, Gradle, and rebuildable folders in your projects such as `node_modules` and `obj` | No |
| Windows | Windows temp files, old logs, update downloads | No |
| Bigger changes | Old Windows components, hibernation file | No |
| Recycle Bin | One entry per drive | No |

**Space explorer** shows any drive as folders sorted by size, plus its 200 largest files. What you remove here goes to the Recycle Bin.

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
- **Keeps a record.** Every run is logged in `%LOCALAPPDATA%\CDriveCleaner\logs`.

> [!WARNING]
> Cleanup deletes permanently, not to the Recycle Bin. This is a young project: cleaning project build files and the items that need administrator rights have not been tested on real data yet.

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

The tests delete files, but only in folders they create under your temp folder. One also sends its own small folder to the Recycle Bin and restores it.

## Code

| Folder | Contents |
|---|---|
| `src/Cleaner.Core` | Scanning, the category list, safety rules and deletion. No interface code |
| `src/Cleaner.App` | The WPF app and the administrator helper |
| `tests/Cleaner.Tests` | xUnit tests |
| `tools/make_icon.py` | Draws the app icon (needs Python and Pillow) |

`CategoryCatalog.cs` lists everything Cleanup can remove, and `PathGuard.cs` decides what is off limits.

**Known limits:** Windows stores some files under several names. The explorer counts each one once, so the split between folders such as `System32` and `WinSxS` can vary a little between scans.

<p align="center"><img src="docs/logo-512.png" width="140" alt="SpaceTrail UFO logo"></p>

<h1 align="center">SpaceTrail</h1>
<p align="center"><b>Something keeps abducting your gigabytes. SpaceTrail catches it in the act.</b></p>

Disk analyzers like WizTree show you what's **big**. SpaceTrail shows you what's **new**: what took the space your C: drive lost since last week, yesterday, or the last hour.

## What it does

- **Free space trail.** Logs free space every few minutes and draws it as a timeline.
- **Tripwire snapshots.** When free space drops by more than a set amount (500 MB by default), SpaceTrail scans the drive right away and tells you the biggest suspect.
- **Daily snapshots.** One scan a day, even if nothing trips the wire.
- **What changed.** Compare any two snapshots. See which folders and files grew, labelled in plain English ("Windows Update downloads", "Chrome cache", "Page file").
- **Invisible space.** Tracks the page file, hibernation file, swap file, restore points (shadow copy storage), Recycle Bin, and space no scan can see.
- **WizTree integration (optional).** If [WizTree](https://diskanalyzer.com) is installed, SpaceTrail can use its fast scan, and can open a treemap of *only what grew*. WizTree is not included; it's free for personal use.
- **Runs in the tray** and can start with Windows.

## Download

Grab `SpaceTrail.exe` from the [Releases](../../releases) page. It's a single file with everything included. No install needed.

Windows will show a SmartScreen warning the first time ("Windows protected your PC") because the app isn't code-signed yet. Click **More info > Run anyway**.

SpaceTrail asks for admin rights because it reads system folders and restore point storage.

## How it works

1. Every few minutes, SpaceTrail records the drive's free space.
2. It remembers the highest free space since the last snapshot. If free space falls below that by the tripwire amount, it takes a snapshot.
3. A snapshot records every folder's total size and every file above 1 MB (adjustable).
4. Comparing two snapshots walks down the folders that changed and reports the deepest folders and files that explain the change.
5. Sizes are shown in the same units as File Explorer (1 GB = 1024 MB).

Data lives in `%LocalAppData%\SpaceTrail`: settings, a free-space log, and compressed snapshots (a few MB each). Old snapshots are pruned automatically.

## Build it yourself

You need the [.NET 10 SDK](https://dotnet.microsoft.com/download) on Windows.

```
dotnet publish src/SpaceTrail/SpaceTrail.csproj -c Release -r win-x64 --self-contained true -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -o publish
```

Every push is also built by GitHub Actions. Tagged versions (`v0.1.0`, ...) are attached to a release.

## License

MIT

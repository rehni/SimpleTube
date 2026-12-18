<img src="docs/icon.png" alt="" width="96" align="right">

# SimpleTube

**A lightweight player for YouTube. Not just for kids.**

A click-only YouTube viewer for slow Windows computers. It plays videos in mpv with hardware decoding, has no ads of its own,
no account and no keyboard shortcuts to learn. Portable: everything, including data, stays in one folder. No administrator rights.

- Pages: new, continue, favorites, watched, settings
- Closing only hides the window: the program waits next to the clock and updates itself. It ends by "Exit" in the menu of that icon
- Kids mode: offers videos marked by YouTube as made for kids, and other videos only if their title is for children
- 20 languages, chosen by the language of Windows
- Resolution, codec and decoding chosen by what the graphics card reports it can do

Requires 64-bit Windows 10 or 11 (.NET Framework 4.8 is part of them).

## Two ways to get it

- `SimpleTube-<version>-setup.exe` installs for the current user into `%LOCALAPPDATA%\Programs\SimpleTube`, with icons on the desktop
  and in the Start menu. It can start with Windows and wait next to the clock. It is removed in the Windows settings like any other program.
- `SimpleTube-<version>-portable.zip` is only unpacked. It writes nothing outside its folder.

Both contain the same files and update in the same way.

## Folder structure

```
SimpleTube.exe        launcher and updater, knows nothing about the application
app\<version>\                 the application
    component.json             name, version, what to run, which tools it needs, update repository
    PlayerApp.exe              window, lists, search
    player.lua, input.conf     controls drawn inside mpv
    languages.txt              all texts, searches and words by language
    sources.txt                extra channels and playlists
    launcher.exe               newest launcher
tools\<name>\<version>\        mpv, deno, yt-dlp, each with its own component.json
data\                          settings, history, catalogs, thumbnails; updates never touch it
```

## Updates

Each component has its own version and is updated separately. The GitHub release `updates` contains `update.json` and one zip per component
(replaced with every version; the release of a version has only the installer and the portable zip);
only components with a newer version are downloaded. A new version is stored next to the old one and used at the next start.
The launcher looks for updates 15 seconds after the start (unless it did less than 50 minutes ago) and then every hour while the application runs.
A downloaded update is applied by a restart: while the window is closed and nothing plays, or with the window open after a 30 second countdown
(it can be postponed; never during a video).

The launcher and the application agree only on this:

| | |
|---|---|
| `component.json` | `run` and `args` say what to start |
| `SIMPLETUBE_READY` | file the application creates when its window works |
| `SIMPLETUBE_ROOT` | root folder, user data belongs to `data\` in it |
| exit code 3 | already running, its window is shown |
| `SIMPLETUBE_RESTART` | set by a launcher that starts the application again (hidden) when it ends with this exit code; used to apply a downloaded update |
| argument `--tray` | start hidden with an icon next to the clock |
| `data\updates\status.txt` | optional, written by the launcher: `downloading` or `ready` (shown in the window) |

So the whole program can be replaced by one written in another language. A version that does not report twice in a row is
marked as broken, the previous one is started and data is restored from the backup made before the first start of the new one.
Tools are tried (`test` in `component.json`) before they are used. Tools that no installed version of the application needs are deleted.
The launcher replaces itself when the application brings one with a higher version.

yt-dlp also updates itself once a day, because YouTube changes often.

## Building

```powershell
.\build.ps1 -Package <folder> -Tools <folder with mpv, deno, yt-dlp>    # portable folder
.\build.ps1 -Release <folder> -Tools <folder with mpv, deno, yt-dlp>    # files for a GitHub release
.\tools\publish-release.ps1                                               # build and publish the version from files\component.json on GitHub
```

The compiler is part of Windows. Versions are in `files\component.json` (application) and `src\launcher\Launcher.cs` (launcher).

Version numbers: the second number goes up with new features and changes of the look, the third one only with bug fixes.

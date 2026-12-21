<div align="center">

<img src="docs/icon.png" width="112" height="112" alt="">

# SimpleTube – YouTube Player for Windows

### Simple look. Simple use. Simple setup. Simply runs on a potato.

**No ads. No sign-in needed. No gaming PC needed. Simply YouTube.**

A lightweight player for YouTube that plays smoothly on very old and slow Windows PCs, the kind that sits in a drawer or at grandma's. Made for children, seniors and everyone in between. **Not just for kids and seniors.**

<b>4 modes:</b>&nbsp; <a href="#for-parents"><img src="docs/modes.png" alt="Unrestricted, Kids, Young, Senior" width="387" align="middle"></a><br>
<sub>for children, guarded by a parental lock, and for seniors</sub>

[![Latest release](https://img.shields.io/github/v/release/rehni/SimpleTube?label=release&color=d8152e)](https://github.com/rehni/SimpleTube/releases/latest)
[![Windows 10 | 11](https://img.shields.io/badge/Windows-10%20%7C%2011-d8152e?logo=windows&logoColor=white)](#requirements)
![Languages: 20](https://img.shields.io/badge/languages-20-d8152e)
![No ads](https://img.shields.io/badge/ads-none-d8152e)
![No sign-in](https://img.shields.io/badge/sign--in-not%20needed-d8152e)
![No admin rights](https://img.shields.io/badge/admin%20rights-not%20needed-d8152e)
[![License: GPL-3.0](https://img.shields.io/badge/license-GPL--3.0-d8152e)](LICENSE)

**[⬇ Download](#download)** &nbsp;·&nbsp; **[🎯 Why it exists](#why-it-exists)** &nbsp;·&nbsp; **[✨ Why SimpleTube](#why-it-is-simply-better)** &nbsp;·&nbsp; **[🖼️ Screenshots](#screenshots)** &nbsp;·&nbsp; **[🛡️ For parents](#for-parents)** &nbsp;·&nbsp; **[⚙️ Automatic](#simply-automatic-how-it-picks-the-picture)** &nbsp;·&nbsp; **[❓ FAQ](#faq)** &nbsp;·&nbsp; **[💡 Missing something?](#-missing-something-simply-ask)** &nbsp;·&nbsp; **[🛠️ For developers](#for-developers)**

<img src="docs/screenshots/home-dark.jpg" alt="SimpleTube: a grid of big video pictures, a search box on top and a menu with Home, History and Favorites" width="860">

<sub>Independent open-source software, not affiliated with YouTube or Google.</sub>

</div>

## Simply put

<table>
<tr>
<td width="50%" valign="top">

### 🚫 Simply no ads
No ads before the video, none in the middle of it, no banners. SimpleTube takes the video itself, so YouTube's ads never get in. *(Only what the creator says in the video, like a sponsor message, is part of the video and stays.)*

</td>
<td width="50%" valign="top">

### 🔑 Simply no sign-in needed
No Google account, no password, no e-mail. Install it and the first videos are there. Nothing to set up for a child or a grandparent. Only if YouTube itself asks, you can sign in once.

</td>
</tr>
</table>

### ✨ Simple look. Simple use. Simple setup.

<table>
<tr>
<td width="25%" valign="top">

**👀 Simple look**<br>
Big pictures and big text. No comments, no Shorts, no sidebars, nothing blinking.

</td>
<td width="25%" valign="top">

**🖱️ Simple controls**<br>
Click a picture and it plays. Click to pause, right-click to go back. That is all.

</td>
<td width="25%" valign="top">

**🙂 Simple use**<br>
Three places, named as on YouTube: Home (with a search box at the top when you want it), History (unfinished videos show how far you got and continue there) and Favorites. Nobody gets lost, nothing to learn.

</td>
<td width="25%" valign="top">

**⚙️ Simple setup**<br>
Nothing. Language and picture quality are chosen for you on the first start. For children, a parent picks **Kids** or **Young** right in the installer or in Settings once.

</td>
</tr>
</table>

<table>
<tr>
<td width="33%" valign="top">

### 🥔 Simply runs on a potato
Our test potato is a laptop with a 2-core **Pentium 987** and Intel HD graphics, a machine where YouTube in a browser stutters and freezes. SimpleTube plays there smoothly.

</td>
<td width="33%" valign="top">

### 👆 Simply click and watch
A picture is a video. Click it and it plays, full screen. Click anywhere to pause, right-click to go back. No menus to get lost in, no account, nothing you have to type.

</td>
<td width="33%" valign="top">

### 🧸 Simply safe for children
**Kids** offers only videos YouTube marks as made for kids. **Young** offers what YouTube's restricted mode allows, without baby videos, horror or pranks. A parent can hide any video or a whole channel with one click, and a **parental lock** with a PIN keeps the settings in the parent's hands.

</td>
</tr>
</table>

## Why it exists

Old computers can still play videos smoothly, just not in a web browser anymore.
YouTube sends browsers its newer codecs, VP9 and AV1, and an older graphics card cannot decode them.
The processor has to do it alone, and on a slow computer the video stutters, even at low resolution.
On top of that, browsers turn off the help of graphics cards they no longer support, and every new version can leave out more of them.
A list of such cards would never stay right for long.

SimpleTube does not need one. At every start it asks the driver of the graphics card what the card can decode,
and asks YouTube for the codec and the resolution the card plays smoothly: on old cards that is H.264, which almost every card since about 2008 decodes by itself.
If a video still stutters, it lowers the quality by itself. A daily check makes sure YouTube still offers H.264, so we know in time if that ever changes.

## Why it is simply better

<table>
<tr>
<td width="50%" valign="top">

**⚡ Simply light**<br>
No browser, no web page, no scripts running in the background. The window opens in a moment and the pictures follow right away. Videos play in [mpv](https://mpv.io), one of the most efficient video players there is.

</td>
<td width="50%" valign="top">

**🎞️ Simply the right picture**<br>
SimpleTube asks the graphics card what it can decode in hardware and picks the resolution, codec and frame rate by it: 720p at 30 fps on an old Pentium, up to 4K on a gaming PC. If videos still stutter, it notices and goes a step down by itself. [How it decides](#simply-automatic-how-it-picks-the-picture)

</td>
</tr>
<tr>
<td valign="top">

**👵 Simply easy for seniors and beginners**<br>
Big pictures, big buttons, big text, and you can make everything even bigger with one slider. No keyboard shortcuts to remember, no tiny icons. If someone in the family "is not good with computers", this is for them.

</td>
<td valign="top">

**🧒 Simply made for little hands**<br>
Children find their fairy tales in **Home**, go back to an unfinished one in **History** and keep the best ones in **Favorites**. They do not end up in comments, Shorts or the endless "up next" rabbit hole.

</td>
</tr>
<tr>
<td valign="top">

**🙈 Simply private**<br>
No tracking and no data sent anywhere. What was watched, the favorites and the settings stay on your computer, in one folder.

</td>
<td valign="top">

**🔄 Simply up to date**<br>
New versions are downloaded in the background and used at the next start. With the window open you get a 30-second countdown you can postpone. **A playing video is never interrupted.**

</td>
</tr>
<tr>
<td valign="top">

**🔒 Simply no administrator rights**<br>
Installs only for the current user, changes no system settings, needs no password. Or take the portable version: unpack it anywhere, even on a USB stick. Everything stays in one folder.

</td>
<td valign="top">

**🌍 Simply in your language**<br>
English · Čeština · Slovenčina · Deutsch · Français · Español · Português · Italiano · Polski · Nederlands · Русский · Українська · Türkçe · العربية · हिन्दी · Bahasa Indonesia · Tiếng Việt · 中文 · 日本語 · 한국어. Chosen by the language of Windows.

</td>
</tr>
</table>

## Screenshots

<table>
<tr>
<td width="50%"><img src="docs/screenshots/player.jpg" alt="The player: title at the top, big pause button, progress bar, volume slider"><br><sub><b>The player.</b> Big controls that appear when the mouse moves. Arrows seek and change the volume, <kbd>Space</kbd> pauses, <kbd>M</kbd> mutes.</sub></td>
<td width="50%"><img src="docs/screenshots/home-light.jpg" alt="SimpleTube in the light look"><br><sub><b>Light or dark, in your color.</b> Follows Windows, or choose yourself. Red, orange, green, blue, pink or graphite.</sub></td>
</tr>
<tr>
<td width="50%"><img src="docs/screenshots/settings.jpg" alt="Settings in tabs Restrictions, Look, Playback and Program: who is watching, the search box, the parental lock"><br><sub><b>Settings in four tabs.</b> Restrictions, look (size, language, colors), playback and the program.</sub></td>
<td width="50%" align="center"><img src="docs/screenshots/kids-question.jpg" alt="A question: Unrestricted? Videos that are not meant for children will be offered too."><br><sub><b>Clear questions.</b> Nothing important changes without asking.</sub></td>
</tr>
<tr>
<td width="50%"><img src="docs/screenshots/search.jpg" alt="Search on Home: a box with the words lego build, an earlier search to click again, Back to Home and a grid of found videos"><br><sub><b>Search when you want it.</b> Right on Home: write, click, watch. Earlier searches stay to click again and are suggested while you write.</sub></td>
<td width="50%" valign="top"><br><sub><b>Always up to date.</b> Updates come by themselves. Impatient? <b>Check for a new version</b> in Settings, tab Program.</sub></td>
</tr>
</table>

## For parents

<img src="docs/screenshots/pin.jpg" align="right" width="210" alt="The parental lock: a PIN typed on big number buttons">

- **Four modes**, chosen in Settings under **Who is watching** and shown in the middle of the header (all but Unrestricted):
  - **Unrestricted**: everything, as on YouTube. This is where a new installation starts, unless another mode is chosen in the installer (then the first start opens Settings with the parental lock).
  - **Kids**: only videos that YouTube marks as made for kids, and full-length fairy tales (YouTube rarely marks films, so they come in when YouTube's restricted mode allows them). For the youngest.
  - **Young**: for older children. Science, animals, space, Lego, Minecraft, drawing, sport… Every video must pass YouTube's restricted mode,
    and word lists in 20 languages leave out videos for the smallest (nursery rhymes, Peppa, Thomas…) and horror, violence or pranks.
    Videos in the chosen language come first, English ones too: older children know a bit of English or read subtitles.
  - **Senior**: everything, with topics older people like first: exercise and health, old songs and brass bands, history, nature and travel documentaries,
    cooking, gardening, trains, old films. Search is on, no parental lock is offered.
- **Search**: a box at the top of Home to write what to watch, with earlier searches to click again and suggestions from earlier searches of the same mode (never with blocked words). Always in Unrestricted and Senior; in Young and Kids only when a parent turns it on, and the results pass the same checks (in Kids only videos made for kids, other videos of the same channels, allowed channels and fairy tales).
- **Learns what you like**: what is searched often and recently, and searches with similar words, bring more such videos into Home. Each mode learns on its own.
- **Hide a video or a whole channel** with a right click on its picture. In **For parents** each hidden video or channel can be offered again.
- **For parents**: the history (how many times, how long, where it ended), what was searched in each mode (a search can be deleted), hidden videos and channels, and blocked words: your own ones keep videos out of every mode, the built-in ones of Kids and Young can be turned off one by one.
- **Allow a channel in Kids**: YouTube marks few toy and hobby videos (Lego) as made for kids. Right-click a video of the channel in another mode, and its videos for everyone come to Kids too, without horror or adult words. Taken back the same way in Kids.
- **What comes next**: while the next video loads, the player shows its picture and title large, the videos after it smaller next to it, and a button to stop instead.
- **When a video cannot be played**, the player says why (the video is private or gone, no internet) instead of playing another one.
  When YouTube wants a signed-in user (to confirm you are not a robot, or a video for adults), the window explains it and offers to sign in.
- **YouTube account**, optional, in the menu on the left: sign in once in a small window of Google (the password is typed only there), see who is signed in, sign out from the computer.
  Only a video YouTube gives just to a signed-in user is tried once more with it; videos for adults never in the Kids and Young modes.
- **Report a problem** from Settings > Program: what you write goes to the developer with information about the computer, how the last videos played (dropped frames, errors of the player) and what each mode offers. No account needed, you can see everything before it is sent.
- **For parents** shows what was played, what was watched to the end and how much time was spent.
- **Parental lock**: with a PIN of 4 digits, Settings, For parents and hiding videos are only for those who know it, so a child cannot change the mode or the playback.
  The PIN is typed on big buttons on the screen. After 5 wrong attempts it waits a minute. A forgotten PIN? Delete the file `data\parental-lock.txt` shown in Settings.
- Switching to Unrestricted asks first.
- No comments, no Shorts, no live chat, no links out of the app.

> [!NOTE]
> SimpleTube asks YouTube about every video and also reads the titles. It is a strong filter, not a guarantee: for small children, stay nearby.

## Simply automatic: how it picks the picture

Nothing has to be set. On every start SimpleTube asks the **driver of the graphics card** (Direct3D 11 Video) which codecs it decodes in hardware and up to which resolution. Nothing is guessed from the name of the card.

| Setting | Automatic choice |
|---|---|
| **Resolution** | The lowest one that fills the screen (at least 720p): a 1366×768 laptop gets 720p, a Full HD screen 1080p. Never more than the card decodes. |
| **Codec** | **H.264** up to 1080p, because it is the easiest for any computer. Above 1080p **VP9** or **AV1**, only when the card decodes them (YouTube has H.264 only up to 1080p). |
| **Frame rate** | **60** only with at least 4 processor cores and a card that decodes VP9 or AV1 (about 2016 and newer), otherwise **30**. |
| **Decoding** | The graphics card through Direct3D 11, then DXVA2, and the processor only when both fail. A video never fails because of it. |
| **No answer from the card** | Very old cards, remote desktop, virtual machines: H.264 at 30 fps, 720p with 4 or more cores, 480p with fewer. |

**Simply test it.** The button **Test this computer** (at the end of the installation and in Settings > Playback) plays a test film from YouTube in rising quality, from the driver's estimate up to what the largest screen shows, and keeps the best that plays smoothly with the processor at most 80 % busy.
It takes 1 to 3 minutes behind a calm screen with the logo and the progress; Esc or the right mouse button stops it. Ten neutral films (Big Buck Bunny, Blender open movies) wait in turn when YouTube does not play one.
The result replaces the driver's estimate until another graphics card appears, and then the program asks whether to test again. On battery it first asks to connect the charger.

**It watches itself.** The card tells what it *can* decode, not whether the whole computer keeps up. So the player counts the frames it did not manage to show.
When more than **a tenth of the frames** of a video watched for at least a minute are lost, the automatic values go **one step down** and the window says so:
first 30 frames instead of 60, then a lower resolution (from 1080p down with H.264 again), down to 480p.
Values chosen by hand are never changed; then the window only advises what to choose. **Restore recommended settings** clears what was learned.

Every choice can be changed in **Settings**, tab **Playback**, where each option says what it is good for.
With two screens it also chooses where videos play: on the screen with the window, or always on one. The tab also names the processor, the graphics card with the most it can decode (e.g. *H.264 max 1080p*) and the screens, and next to **Restore recommended settings** what the button will set (e.g. *H.264 · 720p · 30 fps*).

<img src="docs/screenshots/settings-playback.jpg" alt="Playback settings: resolution, codec, frame rate and decoding, each with a short explanation" width="860">

## Download

Simply pick one of two files:

| | File | |
|---|---|---|
| 💿 **Installer** | `SimpleTube-setup.exe` | Small (under 200 KB): downloads the newest version while it installs, or an older one you choose, and asks who is watching. Over an installed SimpleTube it updates it and downloads only what changed. Installs for the current user into `%LOCALAPPDATA%\Programs\SimpleTube`, with icons on the desktop and in the Start menu. Can start with Windows: maximized, minimized or next to the clock. Removed in Windows settings like any other program. |
| 📦 **Portable** | `SimpleTube-<version>-portable.zip` | Just unpack it. Writes nothing outside its folder. |

**[⬇ Download the installer](https://github.com/rehni/SimpleTube/releases/latest/download/SimpleTube-setup.exe)** or **[get the latest release](https://github.com/rehni/SimpleTube/releases/latest)**. Both install the same files and update the same way.
An older version chosen in the installer stays: it does not update itself until **Check for a new version** in Settings offers the newest and you say yes.

> [!TIP]
> The program is not signed, so Windows SmartScreen may say *"Windows protected your PC"*. Click **More info** → **Run anyway**.

### Requirements

- 64-bit **Windows 10 or 11** (.NET Framework 4.8 is part of them)
- Any graphics card that decodes H.264 in hardware (practically all since about 2011)
- An internet connection

## FAQ

<details>
<summary><b>Will it run on my old computer?</b></summary>

Most likely yes. It is developed and tested on a laptop with a Pentium 987 (2 cores, 1.5 GHz) and Intel HD graphics. If a video ever stutters, choose a lower resolution and the H.264 codec in Settings.
</details>

<details>
<summary><b>Windows 7 or 8?</b></summary>

Sorry, no. The programs SimpleTube plays and finds videos with (mpv, yt-dlp and Deno) need Windows 10 or newer, and older versions of them stop working with YouTube within weeks.
The good news: Windows 10 asks for about the same as Windows 7 (a 64-bit processor, 2 GB of memory), so most old computers can run it. Our test potato from 2012 does.
</details>

<details>
<summary><b>Where are the videos from?</b></summary>

From YouTube. SimpleTube looks them up with [yt-dlp](https://github.com/yt-dlp/yt-dlp) and plays them in [mpv](https://mpv.io). It keeps its own list of suitable videos for your language and refreshes it regularly.
</details>

<details>
<summary><b>Do I need a Google account?</b></summary>

No. Videos play without any account, and SimpleTube never asks for an e-mail.
Sometimes YouTube itself asks a computer to confirm it is not a robot, or shows a video only to signed-in adults. Then SimpleTube offers to sign in once in a small window of Google; the password is typed only there.
</details>

<details>
<summary><b>Are there really no ads?</b></summary>

YouTube's own ads (before the video, during it and the banners) do not appear: SimpleTube plays the video itself, without the YouTube page that shows them.
Loading a video can take a moment longer for that reason. A sponsor message spoken by the creator is part of the video, so it stays.
</details>

<details>
<summary><b>Why does closing the window not end the program?</b></summary>

It keeps waiting next to the clock, so it opens instantly next time and can update itself. To end it, right-click the icon next to the clock and choose **Exit**.
</details>

<details>
<summary><b>Can a child change the settings?</b></summary>

Not with the **parental lock** on. Settings, For parents and hiding videos then ask for your PIN of 4 digits. If you forget it, delete the file `parental-lock.txt` in the `data` folder of SimpleTube (Settings shows where it is) and the lock is off.
</details>

<details>
<summary><b>Is it free?</b></summary>

Yes, free and open source under the GPL-3.0 license, with nothing locked.
</details>

## 💡 Missing something? Simply ask.

SimpleTube grows from what its users need. If you miss something, or something is unclear or too hard, please tell us. **No idea is too small**, and you do not need to know anything about computers or programming.

**[💡 Ask for a feature](https://github.com/rehni/SimpleTube/issues/new?template=feature.yml)** &nbsp;·&nbsp; **[🐞 Report a problem](https://github.com/rehni/SimpleTube/issues/new?template=problem.yml)**

- One or two sentences are enough: what you wanted to do and what got in the way.
- Write in English or in your own language, whichever is simpler for you.
- Writing needs a free GitHub account.

We keep SimpleTube simple, so every idea is weighed by one question: does it stay easy for a child and for grandma? Some ideas therefore become an option in Settings instead of a change for everyone.

## Built with

| | |
|---|---|
| **Application** | C# and WPF on .NET Framework 4.8, compiled by the compiler that is part of Windows |
| **Player** | [mpv](https://mpv.io) with hardware decoding (Direct3D 11, DXVA2), controls drawn in Lua |
| **Videos** | [yt-dlp](https://github.com/yt-dlp/yt-dlp) with [Deno](https://deno.com) |
| **Updates** | GitHub releases, each part updated on its own, with automatic return to the previous version |

Thank you to the authors of mpv, yt-dlp and Deno: SimpleTube would not exist without them.

## For developers

<details>
<summary><b>Folder structure</b></summary>

```
SimpleTube.exe                 launcher and updater, knows nothing about the application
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
</details>

<details>
<summary><b>Updates</b></summary>

Each component has its own version and is updated separately. The GitHub release `updates` contains `update.json` and one zip per component
(replaced with every version; the release of a version has only the installer and the portable zip, and the installer downloads from `updates` too);
only components with a newer version are downloaded. A new version is stored next to the old one and used at the next start.
The launcher looks for updates 15 seconds after the start (unless it did less than 50 minutes ago) and then every hour while the application runs.
The button **Check for a new version** in Settings asks for a check at once (the named event `Local\SimpleTubeCheckUpdates`).
A downloaded update is applied by a restart: quietly while the window is closed or minimized and nothing plays (a minimized window comes back minimized), or with the window open after a 30 second countdown
(it can be postponed; never during a video). Until the new window appears, a small window says that SimpleTube is updating.

The launcher and the application agree only on this:

| | |
|---|---|
| `component.json` | `run` and `args` say what to start |
| `SIMPLETUBE_READY` | file the application creates when its window works |
| `SIMPLETUBE_ROOT` | root folder, user data belongs to `data\` in it |
| exit code 3 | already running, its window is shown |
| `SIMPLETUBE_RESTART` | set by a launcher that starts the application again (hidden) when it ends with this exit code; used to apply a downloaded update |
| argument `--tray` | start hidden with an icon next to the clock |
| `data\updates\show-after-restart.txt` | written by the application before the restart with the window open: its text is shown by the launcher until the new application deletes the file |
| `data\updates\status.txt` | optional, written by the launcher: `downloading` or `ready` (shown in the window) |

So the whole program can be replaced by one written in another language. A version that does not report twice in a row is
marked as broken, the previous one is started and data is restored from the backup made before the first start of the new one.
Tools are tried (`test` in `component.json`) before they are used. Tools that no installed version of the application needs are deleted.
The launcher replaces itself when the application brings one with a higher version.

yt-dlp also updates itself once a day, because YouTube changes often.
</details>

<details>
<summary><b>Building</b></summary>

```powershell
.\build.ps1 -Package <folder> -Tools <folder with mpv, deno, yt-dlp>    # portable folder
.\build.ps1 -Release <folder> -Tools <folder with mpv, deno, yt-dlp>    # files for a GitHub release
.\tools\publish-release.ps1                                               # build and publish the version from files\component.json on GitHub
.\tools\readme-shots.ps1                                                  # new pictures for this README
```

The compiler is part of Windows, nothing has to be installed. Versions are in `files\component.json` (application) and `src\launcher\Launcher.cs` (launcher).

Version numbers: the second number goes up with new features and changes of the look, the third one only with bug fixes.
</details>

## License

[GPL-3.0](LICENSE). mpv, yt-dlp and Deno come with their own licenses next to their programs.

<div align="center">
<sub>SimpleTube is an independent project. YouTube is a trademark of Google LLC; this project is not affiliated with, endorsed or sponsored by Google.</sub>
</div>

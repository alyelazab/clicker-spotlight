# Clicker Spotlight

Hold **Mute** on the presentation clicker and the screen dims, except for a circle that follows where you point. Every other button works as normal, and your keyboard's own mute key still mutes.

## Install

Download the file for your computer from **Releases** (right side of this page):

| Computer | File | Then |
|---|---|---|
| Mac (macOS 14 or newer) | `Clicker-Spotlight-Mac.dmg` | Open it, drag the app to Applications, follow `READ ME FIRST` |
| Windows 10 or 11 | `Clicker-Spotlight-Windows.zip` | Right-click, **Extract All**, follow `READ ME FIRST` |

Both computers warn you the first time, because the app isn't signed with a paid developer certificate. The steps for getting past that are in each `READ ME FIRST`.

It works with one clicker model: the 2.4G air mouse whose USB receiver has ID `4037:2804`.

## Change it

- `mac/`: Swift. `mac/build.sh` builds and installs it, `mac/package.sh` makes the download.
- `windows/`: C#. `windows/build.bat` builds it on any Windows 10 or 11 computer, nothing to install.
- Every push builds both and tests them. Pushing a tag such as `v1.1` also publishes a release.

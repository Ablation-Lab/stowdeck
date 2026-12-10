Stowdeck {VERSION}, portable copy
==================================

Stowdeck saves your whole set of Claude Code sessions as a snapshot and reopens them later. This zip holds the whole app in one
file, Stowdeck.exe, with .NET built in: nothing is installed and no administrator rights are needed. You need Windows 10 or 11
(64-bit).

Run it
------
1. Unblock the zip before unzipping it, as Windows marks downloads: right-click the zip > Properties > tick "Unblock" > OK.
   (Or in PowerShell: Unblock-File .\Stowdeck-{VERSION}-portable.zip)
2. Unzip it into a folder you own. If you use Stowdeck's Claude Code plugin or skill, use %LOCALAPPDATA%\Programs\Stowdeck:
   that's where they look for it.
3. Double-click Stowdeck.exe. It isn't code-signed, so Windows SmartScreen may warn the first time: choose "More info", then
   "Run anyway".

Where your data is kept
-----------------------
Settings, your session names, snapshots and logs are in %APPDATA%\Stowdeck, the same folder the installed app uses, so both see
the same snapshots. Nothing is written next to Stowdeck.exe. Only one copy of Stowdeck runs at a time, portable or installed:
starting a second one brings the first to the front.
On first start, .NET unpacks a few of its own files into %TEMP%\.net\Stowdeck.

Start menu and Start with Windows are optional: tick them in Settings (the gear button). They point at this copy, so untick
them before you move or delete it.

Update
------
Close Stowdeck (right-click its tray icon > Exit, or close the window), then replace Stowdeck.exe with the one from the newer
zip. Your data stays where it is.

Remove
------
1. In Settings, untick "Start with Windows" and "Start menu shortcut" if you ticked them.
2. Close Stowdeck, then delete the folder you unzipped it into.
3. Your data stays in %APPDATA%\Stowdeck. Delete that folder too if you don't need it, and %TEMP%\.net\Stowdeck.

More: https://github.com/Ablation-Lab/stowdeck
Licence: MIT, see LICENSE.txt.
Stowdeck is an unofficial community project and isn't made, endorsed or supported by Anthropic.

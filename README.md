# Badge Uploader

A small Windows program for the **Badge** World of Warcraft addon.

Badge can't reach the internet, so the boss kills and Gear Scores it records stay on your PC. Badge Uploader sends them to Badge's receiver, where they become the percentiles and the gear list that every Badge user gets.

## Getting it

Download `Badge-Uploader.exe` from [the latest release](https://github.com/xjctt/badge-uploader/releases/latest).

1. Run it. Windows may say "Windows protected your PC" because the program isn't code-signed: click **More info**, then **Run anyway**.
2. It shows what it sends and asks once. Nothing is sent until you say yes.
3. It finds the game's `_forever_` folder by itself. If it can't, it asks you to pick it.
4. It stays as an icon beside the clock. Right-click it for Send now, What is sent, Open the log, Start with Windows, Pause sending and Quit.

It sends once the game writes Badge's save: when you log out, exit or reload. Badge's **Upload now** button reloads, so the save is written that second.

## What is sent

- **Boss kills your Badge recorded, from the last 20 days:** the boss, the place, the time and the length of the fight. For each player in the group: class, role, spec, gear score, damage, healing and the fight's other totals.
- **Gear Scores your Badge read on level 60 players, from the last 30 days:** the score, the item level and when it was read. Each one is filed under a number made from the player's name and class.

No character names are sent. Character IDs go to the receiver, which turns them into codes before anything is stored. The receiver also keeps a code made from your internet address, so one person can't count as two. A Gear Score goes into the gear list only when two people's Badge read the same one.

## What it touches

- It reads `WTF\Account\*\SavedVariables\Badge.lua` in the game's folder and never writes to the game's folder.
- It keeps its settings, a list of what it has sent, and a log in `%LOCALAPPDATA%\Badge\uploader`.
- **Start with Windows** adds a `Badge Uploader` entry under `HKEY_CURRENT_USER\Software\Microsoft\Windows\CurrentVersion\Run`. Unticking it removes the entry.

To remove it:
1. Untick **Start with Windows**.
2. Quit it from its icon.
3. Delete the program.

If you want, also delete `%LOCALAPPDATA%\Badge\uploader`.

## Building it yourself

`build.cmd` builds `Badge Uploader.exe` from `Uploader.cs` with the C# compiler that comes with Windows (.NET Framework 4). `address.txt` holds the receiver's address.

## License

See `LICENSE.txt`.

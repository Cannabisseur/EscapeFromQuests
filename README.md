# Escape From Quests (EFQ)

A free companion app for Escape from Tarkov that helps you with your tasks and hideout needs. Quests, guides, maps, needed items, stats and the wiki in one window, in the style of the game's own menus.

**[Download the latest version](https://github.com/Cannabisseur/EscapeFromQuests/releases/latest)** for Windows 10 or 11 (64-bit)

- `EFQ-...-setup.exe` installs the app for your Windows user and adds shortcuts.
- `EFQ-...-portable.zip` runs from any folder you unpack it to.

The app is not signed with a paid certificate, so Windows may warn you the first time you start it. This is an early version, built and tested mainly with PvE.

## What it does
- **Quests:** reads your current quests from the game's log files. You can correct anything by hand, or take a screenshot of your Tasks screen to add your progress.
- **Guides:** every step in order, with a small map, the floor, the keys and the items to hand in. Add your own notes, pictures and spots.
- **Main story:** how and where to start each chapter, and where its next step is on the map. You tick off the steps yourself, because the game doesn't log them.
- **Maps:** your objectives, extracts (PMC and Scav), transits, bosses and key doors. Take a screenshot in a raid and the map shows where you are.
- **Items:** what your quests and hideout still need.
- **Stats:** level, survival rate, kills per death, skills and raids per map, with history. Save your profile on tarkov.dev and import the file.
- **Wiki:** the live wiki page beside each guide, with a switch to hide ads.
- **Updates:** the app looks for new versions by itself and asks before it restarts. You can switch that off.

Story start pins and quest tips come from public guide sites and were not all checked in the game. If one is wrong, please [open an issue](https://github.com/Cannabisseur/EscapeFromQuests/issues).

## What it touches, and what it doesn't
It reads log files and screenshots that the game has already saved, and you can switch each of these off. It doesn't read the game's memory or network traffic, doesn't contact the game's servers, and never presses keys for you. Nothing from your logs or screenshots leaves your PC.

Battlestate's licence agreement restricts outside software that retrieves information stored by the game, and doesn't make an exception for tools like this. **Use it at your own risk.**

Your progress is in the `data` folder next to the installed app. Updates keep it. **Uninstalling the app deletes it**, so copy that folder first if you want to keep it.

## Build it yourself
Needs Windows, the .NET 10 SDK, Node.js and the WebView2 runtime.

```powershell
.\build.ps1
```

This builds the app, downloads the game data the tests use (about 15 MB), runs the tests and puts the app in `local\publish`. Paths for your PC can go into `local\env.ps1`; see `env.ps1`. How the parts talk to each other is in [docs/CONTRACT.md](docs/CONTRACT.md).

## Licence
The code is under the [MIT licence](LICENSE). That covers only the code in this repository: game data, item pictures, map drawings and the bundled parts below keep their own terms.

## Credits
- Quest, map and item data: [tarkov.dev](https://tarkov.dev)
- Map drawings: Shebuka, [tarkov-dev-svg-maps](https://github.com/the-hideout/tarkov-dev-svg-maps), CC BY-NC-SA 4.0, loaded at run time
- Wiki pages: [Escape from Tarkov Wiki](https://escapefromtarkov.fandom.com), shown live
- Bundled parts and their licences: `src/TarkovApp.Ui/wwwroot/THIRD-PARTY.txt` and `src/TarkovApp.Data/THIRD-PARTY.txt`

Unofficial fan project. Not affiliated with or endorsed by Battlestate Games. Escape from Tarkov is a trademark of its owner.

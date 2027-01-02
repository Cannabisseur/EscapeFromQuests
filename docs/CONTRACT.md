# Phase 1 contract between the parts

Each part is built separately and joined by the shell.

## Folders and owners

| Folder | Content | Depends on |
|---|---|---|
| `src\TarkovApp.Core` + `tests\TarkovApp.Core.Tests` | log reader, screenshot reader, quest state, raid state, SQLite storage | nothing |
| `src\TarkovApp.Data` + `tests\TarkovApp.Data.Tests` | tarkov.dev download and cache, quest, map and pin models | nothing |
| `src\TarkovApp.Ui\wwwroot` | web interface: plain HTML, CSS and ES modules, no build step, libraries bundled locally | the messages below |
| `src\TarkovApp.App` + `tests\TarkovApp.App.Tests` | answers the messages below by combining Core and Data; no window code | Core, Data |
| `src\TarkovApp.Shell` | WPF window and WebView2, carries the messages | App, Ui |
| `src\TarkovApp.TaskScreens` + tests | reads quest progress from Tasks screenshots (phase 1b) | nothing |

Libraries target `net10.0`, nullable enabled, warnings as errors. Tests use xUnit. Dates in JSON are ISO 8601 with offset. Quest, map and trader ids are tarkov.dev ids.

## Messages between interface and app

Request `{ "id": 1, "method": "quests.list", "params": {} }`, answer `{ "id": 1, "result": ... }` or `{ "id": 1, "error": { "message": "..." } }`. Event `{ "event": "raid.changed", "data": ... }`. In the app they travel through WebView2 `postMessage`. In a plain browser the interface uses mock data from `wwwroot\mock\`.

| Method | Params | Result |
|---|---|---|
| `app.state` | none | `AppState` |
| `settings.set` | `{ key, value }`; keys `mode`, `readLogs`, `readScreenshots` (position from file names), `readTaskScreens` (progress from Tasks screenshots), `gameFolder`, `screenshotFolder` | `AppState` |
| `quests.list` | none | `QuestRow[]` for the current mode |
| `quests.get` | `{ id }` | `QuestDetail` |
| `quests.override` | `{ id, status }`, `status` null removes the manual change | `QuestRow` |
| `objectives.set` | `{ questId, objectiveId, done, count }` | `QuestDetail` |
| `quests.name` | `{ id, name }`, for quests no list has a name for | `QuestRow` |
| `quests.suggestions` | none | `[{ id, name, reason }]`: probably finished, not confirmed |
| `maps.list` | none | `MapRow[]` |
| `maps.get` | `{ map }` normalized name | `MapDetail` |
| `maps.shots` | `{ map }`: the player's screenshots from raids there, newest first, without those of the Tasks screen; empty while positions are off | `{ url, x, y, z, yaw, takenAt }[]` |
| `maps.bring` | `{ map }`: what the open steps there need taken along; ask again on `items.changed` | `MapBring` |

Events: `state.changed` (`AppState`), `quests.changed` (none), `raid.changed` (`Raid` or null), `position.changed` (`Position`).

```
AppState    { mode: "pve"|"regular", readLogs, readScreenshots, readTaskScreens, gameFolder, screenshotFolder,
              dataUpdated, logsReadUntil, raid: Raid|null, warnings: string[] }
Raid        { map, side: "pmc"|"scav"|null, startedAt, online }
Position    { map, x, y, z, yaw, takenAt }                      // world coordinates, yaw in degrees
QuestRow    { id, name, known, group: "story"|"side"|"operational", trader: { id, name, imageUrl },
              type, loyaltyLevel|null, minLevel|null, maps: [{ map, name }],
              status: "active"|"complete"|"failed"|"available"|"locked",
              source: "log"|"manual"|"none", since, objectivesDone, objectivesTotal, pinCount,
              gameProgress: { percent, seenAt }|null }                // from a Tasks screenshot
QuestDetail QuestRow + { description|null, imageUrl|null, wikiUrl|null, objectives: Objective[],
              requirements: [{ kind, text, met: true|false|null, questId|null, counted: [{ id, name, done }] }],
              requiredKeys: Item[], startItems: Item[], rewards: [{ kind, text, item: Item|null }] }
Objective   { id, type, text, optional, done, doneSource: "manual"|"screenshot"|null, count|null, target|null, foundInRaid, maps: string[],
              items: Item[], anyItem: bool, pinIds: string[] }        // anyItem: any one of the items counts
Item        { id, name, shortName, iconUrl, count, foundInRaid }
MapRow      { map, name, drawable, activeObjectives, pinCount }
MapDetail   { map, name, projection: { kind: "svg"|"tiles"|"none", url, rotation, transform, bounds, svgBounds,
              tileSize, minZoom, maxZoom, author, licence },
              floors: [{ id, name, svgLayer|null, tileUrl|null, extents }],
              labels: [{ text, x, z, rotation, size|null, top|null, bottom|null }],   // place names
              pins: Pin[], unplaced: [{ questId, questName, objectiveId, text, type, hint|null, anyMap }] }
Pin         { id, kind: "objective"|"extract"|"transit"|"btr"|"key"|"boss"|"story", x, y, z, top|null, bottom|null,
              outline: [{ x, z }]|null, title, subtitle|null, questId|null, objectiveId|null,
              objectiveType|null, faction|null }                       // objectiveType: the Objective's type
```

```
MapBring    { lines: [{ questId, questName, objectiveId, type, text, count, foundInRaid, questItem, findOn: string[]|null,
                        anyMap, items: Item[] }],                    // one per step; any of several items will do
              owned: { [itemId]: { have, haveFir } } }               // only items with a count
```

`findOn` is for a quest item that is not found yet: the maps it lies on.

`target` is the required amount. An `unplaced` entry that counts on any map has `anyMap: true`.

`available` and `locked` are only claimed when the data supports it; an unlock rule the app cannot check gives a requirement with `met: null`.

## Phase 1b and 2 additions

Tasks screenshots (phase 1b)

| Method | Params | Result |
|---|---|---|
| `taskscreen.pending` | none | `TaskScreenRead[]` waiting for a yes |
| `taskscreen.apply` | `{ id }` | `TaskScreenRead` |
| `taskscreen.discard` | `{ id }`: refuse a pending read, or undo an applied one | none |
| `taskscreen.recent` | none | `TaskScreenRead[]` applied lately, for Undo |
| `taskscreen.existing` | none | `{ count, days }` or null: the one-time offer to read screenshots already there |
| `taskscreen.readExisting` | `{ read: bool }` | `{ count }` |
| `settings.pickFolder` | `{ key }` | path or null |
| `quests.dismissSuggestion` | `{ id }` | suggestions |

Event `taskscreen.read` (`TaskScreenRead`). The very first read waits for the player's yes; later ones apply by themselves and show a short summary that can be undone.

```
TaskScreenRead { id, takenAt, state: "pending"|"applied"|"discarded",
                 rows: [{ questId|null, name, percent|null, objectives: [{ objectiveId|null, text, done }],
                          nameFor: [{ id, trader, since }] }],   // unknown quests this name may belong to
                 skipped: [{ text, reason }] }
```

Needed items (phase 2)

| Method | Params | Result |
|---|---|---|
| `items.needed` | `{ scope: "active"|"all" }`: open quests and the next hideout levels, or everything not finished | `NeededItems` |
| `items.setHave` | `{ id, have, haveFir }` | `NeededItem` |
| `hideout.list` | none | `[{ id, name, imageUrl, level, minLevel, maxLevel }]` |
| `hideout.set` | `{ id, level }` | same list |

`have` leaves out found-in-raid items. The `items.setHave` answer counts everything left, whatever the scope. Not counted: weapon builds, sell and find-only objectives.

Event `items.changed` (none).

```
NeededItems { items: NeededItem[], choices: [{ list, text, count, foundInRaid, items: Item[], source: Source }],
              intoRaid: NeededItem[], keys: NeededItem[], currency: NeededItem[], faction|null }
NeededItem  { item: Item, need, needFir, have, haveFir, sources: Source[] }
Source      { kind: "quest"|"hideout", id, name, count, foundInRaid, notNeededIf }
```

Wiki (phase 2, route B: live pages, nothing saved by the app)

| Method | Params | Result |
|---|---|---|
| `wiki.show` | `{ url, x, y, width, height }`: page and the area of the window it fills, in CSS pixels | none |
| `wiki.move` | `{ x, y, width, height }` | none |
| `wiki.hide` | none | none |
| `wiki.go` | `{ action: "back"|"forward"|"reload" }` | none |

`wiki.show` and `wiki.move` also take an optional `viewport` (width of the page in CSS pixels, so that zoom is allowed for).

Events: `wiki.changed` (`{ url, title, loading, canGoBack, canGoForward, error|null, questIds }`; questIds are the quests the page belongs to), `wiki.refused` (none: a link that leaves the wiki was not opened), `wiki.key` (`{ key }`: a screen shortcut pressed while the page had the keyboard).

The wiki never leads outside the app: every wiki link in the app opens the WIKI screen, links within the wiki open in the same area, and links to any other site are not opened, with a short note. Nothing from the wiki view goes to the normal browser.
QuestDetail gets `unlocks: [{ id, name }]`: quests that need this one.

Extract toggles follow the raid (interface only): when a raid starts as PMC only PMC extracts stay on, as Scav only Scav extracts; the earlier choice comes back after the raid. A change by hand during a raid holds for that raid. Unknown side: no change. Can be switched off.

Updates

| Method | Params | Result |
|---|---|---|
| `update.state` | none | `UpdateState` |
| `update.check` | none | `UpdateState` |
| `update.install` | none: restarts into the downloaded version, refused during a raid | none |

Event `update.changed` (`UpdateState`). Setting `autoUpdate` (bool, on at first), also a field of AppState. `app.about` gives name, version, description, disclaimer and licence texts.

```
UpdateState { version, state: "off"|"idle"|"checking"|"downloading"|"ready"|"failed", newVersion|null, notes|null,
              progress|null, checkedAt|null, message|null }   // "off": a build that was not installed from a package
```

Own guides (branch `guides`)

| Method | Params | Result |
|---|---|---|
| `guide.get` | `{ id }` | `Guide` |
| `guide.setNote` | `{ questId, objectiveId|null, text }`, empty text removes it | `Guide` |
| `guide.addPicture` | `{ questId, objectiveId|null, screenshot|null }`: a recent screenshot by its id, or null for a file picker | `Guide` |
| `guide.removePicture` | `{ id }` | `Guide` |
| `spot.save` | `{ questId, objectiveId, screenshot }` | `Guide` |
| `spot.remove` | `{ id }` | `Guide` |

Events: `guide.changed` (`{ questId }`), `spot.offer` (`{ screenshot, map, x, y, z, takenAt, steps: [{ questId, questName, objectiveId, text, hasSpot }] }`) after a raid screenshot, for open steps on that map; steps without a spot first.

```
Guide     { questId, steps: GuideStep[], bring: Item[], keys: Item[], handIn: Item[], note|null, pictures: Picture[],
            missing: string|null }                                  // missing: what is not known, in plain words
GuideStep { objectiveId, type, text, optional, done, count|null, target|null, foundInRaid, maps: [{ map, name }],
            spots: [{ id|null, map, x, y, z, floor|null, mine }],   // mine: saved by the player, with an id
            bring: Item[], keys: Item[], tips: [{ text, checked }], note|null, pictures: Picture[] }
Picture   { id, url, takenAt|null }                                 // kept in the app's data folder, never uploaded
```

`quests.get` lists its objectives in the order of the guide's steps, so both screens number them alike.

As built: `guide.screenshots` lists the raid screenshots that fit a step; the guide also has `items`, `anyItem`, `keyGroups`, `source`, `given`, `choices` and `tips`; `objectives.set` takes `screen:` ids for steps read from a Tasks screenshot; pictures come from their own host, `pictures.tarkov-companion.example`.

Saved spots are objective pins on the map too; Pin gets `mine: bool`. The WIKI screen gets two tabs per quest, GUIDE (ours, opens first) and WIKI PAGE (the live page).

Quest details (branch `details`): what the data knows beyond the step's text

```
GuideStep + { conditions: [{ kind, text, items: Item[] }],   // weapon, mods, wear, notWear, distance, time, bodyPart, effect, exit, dogTag, durability
              build: { weapon: Item, needs: Item[], needsAnyOf: string[], specs: [{ name, compare, value }] }|null }
Guide     + { fails: string[],            // what makes the quest fail, in plain words
              unlock: string[],           // what opens it besides quests and level: talk to a trader, wait time
              restartable, otherMode: string|null }   // otherMode: taken from another game mode's data, and which
```

Tips come from every file in `src/TarkovApp.App/Guides/tips/`. Mistakes of the data are put right by `src/TarkovApp.Data/corrections.json`, each with its reason and sources.

Main story (branch `story`)

| Method | Params | Result |
|---|---|---|
| `story.list` | none | `Chapter[]` in story order |
| `story.set` | `{ id, status: "open"|"active"|"done" }` | `Chapter[]` |
| `story.setStep` | `{ id, stepId, done }` | `Chapter[]` |

Event `story.changed` (none). Everything is ticked by hand: the logs do not show story progress.

```
Chapter { id, name, status: "open"|"active"|"done", automatic, howToStart, startConfirmed, requires: [{ id, name, met }],
          keys: Item[], starts: [{ id, map, mapName, x, y, z, title, text, approximate }],
          steps: [{ id, text, map|null, done }], wikiUrl|null }
```

Start spots are pins of kind `story` until the chapter is active or done. `approximate` ones say so.
A step has `places: [{ id, map, title, radius, confirmed }]`, empty where none is known. Of an active chapter the first step not ticked is the next one: its places are pins of kind `story` on `maps.get`, with the place's id.
As built: starts also have `radius`, `area`, `confirmed` and may lack x/y/z (area only); steps have `confirmed`; a start's id is its pin's id. Ticking a step makes an open chapter active. `operational.get` gives the daily and weekly completions per trader that the logs have. The maps route takes `?pin=`. `wikiUrl` is null for now.

Wiki ad blocker (branch `wikiads`): setting `blockWikiAds` (bool, on at first), also a field of AppState. No new methods.

Stats (branch `stats`, after guides and story)

| Method | Params | Result |
|---|---|---|
| `stats.get` | none | `Stats`; `current` is null before the first import |
| `stats.import` | `{ path|null }`, null opens a file picker | `{ stats, added }`; refused when the file is another account's or older than what is there |
| `stats.openProfile` | none: opens the player's tarkov.dev page in the normal browser | none |
| `stats.forget` | `{ id }`: removes one imported entry | `Stats` |

Event `stats.changed` (none).

```
Stats    { current: Snapshot|null, history: Snapshot[], raids: [{ map, name, pmc, scav, minutes }], raidsSince|null }
Snapshot { id, takenAt, level, experience, levelProgress, side, prestige, hoursInGame,
           pmc: Side, scav: Side, skills: [{ id, name, level }], achievements: [{ id, name, rarity|null, at }] }
Side     { raids, survived, killed, transits, runs, missing, kills, deaths, pmcKills, longestStreak }
```

`raids` comes from the game logs, everything else from the imported file. As built: `stats.import` also takes `content` (a dropped file) and returns `already` and `ask`; the file does not reliably say PvE or PvP, so the player answers with `stats.confirm` `{ mode, newCharacter }`. Raid rows have `unknown` (side not in the logs). `stats.openProfile` returns `{ direct }`. `level` and `levelProgress` can be null.

Where parts touch: put each feature in its own files (App: one partial class file per feature; Ui: one screen file and one CSS file per feature) and keep edits to shared files to a few lines, because three branches are built at the same time.

## C# entry points

Core (no tarkov.dev knowledge):
- `LogReader.ReadAll(gameFolder, CancellationToken)` and `LogReader.Watch(...)` produce `GameEvent` records (quest message, character reset, mode change, raid start and end, account selection), each with a stable key for removing duplicates.
- `ScreenshotReader.TryParse(fileName, out ScreenshotPosition)` and a folder watcher.
- `QuestStateBuilder` turns events for one mode and account into quest states since the last reset.
- `AppStore` (SQLite) keeps log events and manual changes in separate tables. Deleting and re-reading events never touches manual changes.

Data (no log knowledge):
- `TarkovDataClient` downloads per mode with conditional requests, checks a payload before replacing the last good copy, and works offline.
- `QuestCatalog`, `MapCatalog`, `ItemCatalog` give typed access with names resolved.
- `MapProjection` implements tarkov.dev's formula.
- `PinBuilder` gives pins and unplaced objectives for a set of quest ids and finished objective ids.

## Rules for every part
- Game, log and screenshot folders are read only.
- Never store or log other players' names, ids or messages, session tokens or addresses.
- Dot-source `env.ps1` first. App data goes in `local\appdata` during development.
- Our own code only: no code from TarkovMonitor, TarkovTracker, TarkovPilot or TarkovQuestie. tarkov-dev code is MIT and may be ported with its notice.

Quests the data has too many of, or too few (branches `extra`, `names`)

```
Quest row and Guide + { removed: bool }   // probably no longer in the game
Quest row + { eventOver: bool,     // an event quest whose event is over
              eventEndUnknown: bool, // an event quest whose event may be over: no source gives its end
              oldName: bool,       // the data lacks it; the name is from old-quests.json
              fromGuides: bool }   // the data lacks it; the quest is from added-quests.json
GuideStep + { confirmed }, source "guides"; a requirement added by hand has kind "other"
```

A quest that is removed or of a past event is never available, suggested, pinned or counted in needed items, and stands in a closed group at the end of the lists. When the logs, a screenshot or the player say it is active, it behaves like any other, with a note. For an event that is over, the logs say so only by a start after the list was checked, and a screenshot only when taken after it: an old start message alone leaves the quest `locked` (source `log`). Where no source gives the end (`endUnknown` in added-quests.json), a quest the logs started stays active and says that the event may be over. `corrections.json` may add a requirement to a quest as a whole (`field: "unlock"`).

Quests the data lacks and a player can still have come from `src/TarkovApp.Data/added-quests.json`, in tarkov.dev's own task shape: the game's ids (`efq-...` for a step no source gives one for), our own words, sources, and `confirmed` per step. One is added to the downloaded data while its id is not in it, so it gives way by itself, and it is a quest like any other: steps with counts, pins where a place is about known (the pin says so), needed items, rewards and requirements.

Names of old, removed and event quests come from `src/TarkovApp.Data/old-quests.json`, used only for an id that neither the data nor added-quests.json has: name, trader, and whether it was of an event. Such a quest has no steps but those read from a screenshot, and is not renamed.

"Finish N quests" conditions name their loyalty level (branch `levels`) from `src/TarkovApp.Data/quest-counters.json`: the game's counter id, trader, level, confirmed, sources.

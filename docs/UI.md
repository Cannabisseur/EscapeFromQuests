# UI style: inspired by Tarkov's own menus

The app follows the look of the game's own menus, above all the character's Tasks screen and a trader's Tasks screen, without using any of the game's artwork.

"Inspired by" means the same feel, built from our own parts: do not copy the game's textures, icons, logos or portraits into the project. Draw icons as simple SVG. Trader portraits, quest pictures and item icons are loaded at run time from the links in the tarkov.dev data.

## Colours (sampled from the screenshots)

| Token | Value | Use |
|---|---|---|
| `--bg` | `#030303` | window, bottom bar |
| `--panel` | `#161616` | panels, empty item cells |
| `--row` | `#191917` | list rows |
| `--row-selected` | `#8b8a7f` | selected row, with near-black text |
| `--row-done` | `#0e171d` | finished quest rows |
| `--objective` | `#2a2c2e` | open objective bar |
| `--objective-done` | `#111d24` | finished objective bar, with a light blue glowing tick |
| `--status-active-bg` / `--status-active` | `#271c0e` / `#e78d19` | "active!" cell |
| `--text` | `#c5c4b4` | names, headers (warm grey, never pure white) |
| `--text-body` | `#b6c1c7` | descriptions (cool grey) |
| `--gold` | `#bcb79a` | divider lines, selected trader, focus outline |
| `--tab-active` | `#aaaeaf` | active top tab, dark text |
| `--nav-active` | `#9f9d90` | active bottom bar button, dark text |
| `--badge` | `#8de736` | small notification badges, dark text |
| `--bad` | `#c40000` | failed, not met (use a lighter red for small text) |
| `--good` | `#54c1ff` | requirement met |
| `--progress` / `--progress-track` | `#55595a` / `#060606` | progress bars |
| `--scroll` | `#b6c1c7` | thin scroll bar |

## Shapes and type
- Square corners everywhere. 1 px lines, thin dark gaps between table cells, no shadows or rounded cards.
- Top tabs are flat with a slanted right edge; the active tab is light with dark text.
- A fixed bottom bar holds the main navigation, icon plus capitals, the active button light.
- Tables have a header row and one tall row per quest: trader portrait, type icon, level badge, name, location, status, progress. The selected row expands in place into picture and text, objectives, items and rewards.
- A story chapter's steps are full-width bars with centred text and a tick when done. A side or operational quest's steps are the list under "A quest's steps".
- Items are square bordered tiles, name on the right, small tick mark for found in raid.
- Panel backgrounds have a very faint dark gradient or grain made in CSS.
- Font: a squared technical sans like the game's. Bender only if its licence clearly allows bundling; otherwise an open-licensed look-alike. Bundle it locally and keep the licence file next to it. Navigation and tabs in capitals; sentences in normal case.

## Layout
- Bottom bar: QUESTS, MAPS, ITEMS, WIKI, STATS, and settings at the right. Mode (PvE/PvP) and raid status at the bottom left, where the game shows version and mode.
- Quests top tabs: STORY, SIDE, OPERATIONAL, the same three names the game uses. Search at the right.
- Maps: the map fills the window; a list on the side holds objectives without an exact position.

- Wiki: read inside the app, never in the normal browser. No "open in browser" button and no external-link icon for wiki pages.
- Map names: extracts and places are named on the map. Two toggle buttons, "Extract names" and "Place names", both on at first and remembered.
- Extracts: separate toggles for PMC and Scav extracts, both on at first and remembered. Shared extracts show while either is on. The three kinds look different.
- A click on a quest, a step, a key, a thing to bring or a BTR stop beside the map points at its pins; the same click again lets go and shows the whole map, as "Show all" does.
- The card of a pin, half a second after the pointer rests on it or on its row in the list, has pictures: the player's own of that step, else their nearest raid screenshot that looks at the spot (30 m at most); the place from above, where tarkov.dev has such a picture (not Lighthouse and Streets); and the items the step takes. Pictures of other people's guides are not used.
- At the top of the list beside the map, "Main story: do next" has the next step of each chapter you have (the first one not ticked), those of this map first, with "Done" and a button to the map it is on. Its places are story pins, with a circle of how far off they may be; a step whose spot is not known well says so. Nothing in the logs tells of the story, so chapters are set by hand under Story.
- Above the quests, "Bring to this map" lists what the open steps there need taken along: to plant or stash, to mark places with, to use. One row for an item with its total and the quests it is for; quest items last, with where to find them first. A click shows where it goes. Hidden quests ask for nothing. Folds away (remembered); not shown when there is nothing to bring. Counts come from Items.
- Woods, Lighthouse and Streets show the BTR's stops (data of tarkov.dev), with a filter of their own. After a screenshot the two nearest are named on the map with the distance, and the line at the bottom says how far and which way from where you looked. Where the BTR is at that moment is in no file of the game, and the app says so.
- The list beside the map has an eye for each quest: off hides its pins and folds its objectives away, on every map, until it is on again (remembered). Exits and transits stay. "Show on the map" for a hidden quest shows it until "Show all" in the note. "Hide all" and "Show all" act on the quests of the open map.
- Map pins: each kind of objective has its own pin (go to, pick up, plant, mark, kill, use, other), told apart by icon and shape or colour. Resting the pointer on a pin for half a second, or focusing it, opens a popup that says what it is.

- Name shown to players: "Escape From Quests", short "EFQ".

## A quest's steps
The guide (WIKI) and the quest details (QUESTS) read alike: the same order, numbers and rows (`js/ui/steps.js`, `css/steps.css`).
- One column, top to bottom, never side by side, at most 56rem wide. A step is one calm row: number, tick, type icon, text, and a counter next to it when it wants more than one.
- Finding a thing and handing it over are one block with one number, each half with its own tick and counter. They stay apart when a step between them uses the thing or asks to survive and extract.
- A finished block is one quiet line (ticks, map, text) that opens again.
- Each fact is said once. The map stands at the quest's head; a step names its map only when the quest has several ("Any map" for a step tied to none). "Found in raid" is said once per block, and not at all where the step's own words say it. A thing the text names is a picture in the row; anything else gets one labelled line under it.
- On a wide screen what is needed before and after (before you start, bring, keys, hand in, before this, unlocks, rewards) stands in a column beside the steps, on a narrow one above and below them.
- Notes, pictures and "save my spot" are small icon buttons with a tooltip and a spoken name. What the player added shows with its step.

## Back and Forward
A thin bar at the top, always in the same place (`js/history.js`, `js/ui/history-bar.js`).
- Back, with the name of where it leads ("Back to Items", "Back to Maps: Customs"), Forward, and two earlier places to jump to. Both are greyed out when there is nowhere to go. Alt+Left, Alt+Right and the mouse's side buttons do the same; none of them act while a dialog is open.
- A step is another screen or another thing on it: a quest on the wiki, a map, a story chapter, a link. A change of a filter, a search, a tab, a sort, a floor or an opened row is not one, and neither is a move the app makes by itself (the map following a raid).
- Going back shows the screen as it was left: tab, filters, search, what was selected and open, scroll, keyboard place, and the map's view.
- The wiki page's own Back and Forward are named for what they move through ("In the wiki", "Previous wiki page"). Inside the page itself, Alt+Left and the side buttons are the page's.

## Usability comes first
- Readable at a glance on a second monitor: body text at least 15 px, names at least 17 px, contrast at least 4.5:1.
- Status is never shown by colour alone: use a word or icon too.
- Works from 1100x700 up to 2560x1440. Everything reachable by keyboard, with a visible focus outline.
- Things the app cannot know are said plainly, for example "tick when done: the game does not log this".

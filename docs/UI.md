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
- Objectives are full-width bars with centred icon and text, and a tick when done.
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
- Map pins: each kind of objective has its own pin (go to, pick up, plant, mark, kill, use, other), told apart by icon and shape or colour. Resting the pointer on a pin for half a second, or focusing it, opens a popup that says what it is.

- Name shown to players: "Escape From Quests", short "EFQ".

## Usability comes first
- Readable at a glance on a second monitor: body text at least 15 px, names at least 17 px, contrast at least 4.5:1.
- Status is never shown by colour alone: use a word or icon too.
- Works from 1100x700 up to 2560x1440. Everything reachable by keyboard, with a visible focus outline.
- Things the app cannot know are said plainly, for example "tick when done: the game does not log this".

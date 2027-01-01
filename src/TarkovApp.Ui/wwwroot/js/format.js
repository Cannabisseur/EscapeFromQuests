// Wording and dates. English, like the game's own menus.

const date = new Intl.DateTimeFormat('en-GB', { day: 'numeric', month: 'short', year: 'numeric' });
const dateTime = new Intl.DateTimeFormat('en-GB', { day: 'numeric', month: 'short', hour: '2-digit', minute: '2-digit' });

const day = new Intl.DateTimeFormat('en-GB', { day: 'numeric', month: 'short' });
const clock = new Intl.DateTimeFormat('en-GB', { hour: '2-digit', minute: '2-digit' });

const parse = value => {
  if (!value) return null;
  const parsed = new Date(value);
  return Number.isNaN(parsed.getTime()) ? null : parsed;
};

export const formatDate = value => {
  const parsed = parse(value);
  return parsed ? date.format(parsed) : 'unknown';
};

export const formatDateTime = value => {
  const parsed = parse(value);
  return parsed ? dateTime.format(parsed) : 'never';
};

/** "just now", "3 min ago", "2 h ago", or a date. */
export function ago(value, now = Date.now()) {
  const parsed = parse(value);
  if (!parsed) return 'unknown';
  const seconds = Math.max(0, Math.round((now - parsed.getTime()) / 1000));
  if (seconds < 45) return 'just now';
  if (seconds < 3600) return `${Math.max(1, Math.round(seconds / 60))} min ago`;
  if (seconds < 86400) return `${Math.round(seconds / 3600)} h ago`;
  return formatDate(value);
}

/** When something was seen, short enough for a table cell: the time if today, else the day. */
export function seenShort(value, now = Date.now()) {
  const parsed = parse(value);
  if (!parsed) return 'unknown';
  const sameDay = parsed.toDateString() === new Date(now).toDateString();
  return sameDay ? clock.format(parsed) : day.format(parsed);
}

/** Time since a moment as m:ss or h:mm:ss. */
export function elapsed(value, now = Date.now()) {
  const parsed = parse(value);
  if (!parsed) return '';
  const total = Math.max(0, Math.floor((now - parsed.getTime()) / 1000));
  const hours = Math.floor(total / 3600);
  const minutes = String(Math.floor((total % 3600) / 60)).padStart(hours ? 2 : 1, '0');
  const seconds = String(total % 60).padStart(2, '0');
  return hours ? `${hours}:${minutes}:${seconds}` : `${minutes}:${seconds}`;
}

export const plural = (count, one, many = `${one}s`) => `${count} ${count === 1 ? one : many}`;

export const roman = level => ['', 'I', 'II', 'III', 'IV', 'V'][level] ?? String(level);

/** Status words, as the game shows them ("active!"). */
export const STATUS_WORD = {
  active: 'active!',
  complete: 'completed',
  failed: 'failed',
  available: 'available',
  locked: 'locked',
  notSeen: 'not in your logs', // a quest from player guides that no quest of the logs is yet
};

export const STATUS_ICON = {
  active: 'hourglass',
  complete: 'check',
  failed: 'cross',
  available: 'plus',
  locked: 'lock',
  notSeen: 'question',
};

// Quest and objective types the interface has icons for. The contract does not list the values, so
// anything else gets a plain icon. Quest types are the app's (QuestBuilder.TypeOf), objective types the data's.
const TYPE_ALIASES = {
  elimination: 'elimination', kill: 'elimination', shoot: 'elimination',
  find: 'find', pickup: 'find', findItem: 'find', findQuestItem: 'find',
  visit: 'visit', exploration: 'visit', use: 'use', useItem: 'use', experience: 'skill',
  plant: 'plant', placement: 'plant', discover: 'plant', mark: 'mark', plantItem: 'plant', plantQuestItem: 'plant',
  extract: 'extract', extraction: 'extract', survive: 'extract',
  handover: 'handover', completion: 'handover', giveItem: 'handover', giveQuestItem: 'handover', merchant: 'handover', sellItem: 'handover',
  build: 'build', weaponassembly: 'build', buildWeapon: 'build',
  skill: 'skill', traderLevel: 'skill', traderStanding: 'skill', loyalty: 'skill',
};

const TYPE_NAMES = {
  elimination: 'Elimination', find: 'Find', visit: 'Visit', plant: 'Plant or stash', mark: 'Mark', use: 'Use an item',
  extract: 'Survive and extract', handover: 'Hand over', build: 'Weapon build', skill: 'Skill or level',
  other: 'Task',
};

export const typeKey = type => TYPE_ALIASES[type] ?? TYPE_ALIASES[String(type ?? '').toLowerCase()] ?? 'other';
export const typeName = type => TYPE_NAMES[typeKey(type)];

// Downloads the tarkov.dev files that the mock data and some tests are made from into
// local/tarkov-data, about 15 MB. Files that are there already are kept.
//   node tools/get-data.mjs [folder]
import { existsSync, mkdirSync, renameSync, writeFileSync } from 'node:fs';
import path from 'node:path';
import { fileURLToPath } from 'node:url';

const root = path.join(path.dirname(fileURLToPath(import.meta.url)), '..');
const folder = process.argv[2] ?? path.join(root, 'local', 'tarkov-data');
const api = 'https://json.tarkov.dev';
const files = {
  'tasks_pve.json': `${api}/pve/tasks`,
  'tasks_en_pve.json': `${api}/pve/tasks_en`,
  'maps.json': `${api}/regular/maps`,
  'maps_en.json': `${api}/regular/maps_en`,
  'items_en.json': `${api}/regular/items_en`,
  'traders.json': `${api}/regular/traders`,
  'hideout.json': `${api}/regular/hideout`,
  'mapcfg.json': 'https://raw.githubusercontent.com/the-hideout/tarkov-dev/main/src/data/maps.json',
};

mkdirSync(folder, { recursive: true });
for (const [name, url] of Object.entries(files)) {
  const file = path.join(folder, name);
  if (existsSync(file)) continue;
  const answer = await fetch(url);
  if (!answer.ok) throw new Error(`${url} answered ${answer.status}`);
  const text = await answer.text();
  JSON.parse(text);
  writeFileSync(`${file}.part`, text);
  renameSync(`${file}.part`, file);
  console.log(`${name}: ${(text.length / 1e6).toFixed(1)} MB`);
}

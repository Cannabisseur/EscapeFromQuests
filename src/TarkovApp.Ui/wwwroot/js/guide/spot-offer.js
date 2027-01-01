// After a raid screenshot: a strip above the bottom bar that offers to keep the spot for an open step.
// It takes room of its own, so it never lies over the map, and it does not take the keyboard.
import { recall } from '../app.js';
import { fill, h } from '../dom.js';
import { icon } from '../icons.js';
import { go } from '../router.js';

/** The player's switch in Settings; on until turned off. */
export const OFFER_KEY = 'spot-offer';

const SAVED_FOR = 8000; // ms the word "saved" stays

const short = text => (text.length > 70 ? `${text.slice(0, 69)}…` : text);

/** The option's words: the quest, the step, and whether it has a spot already. */
export const stepLabel = step => `${step.questName}: ${short(step.text)}${step.hasSpot ? ' (has a spot)' : ''}`;

export function createSpotOffer(app) {
  const el = h('div', { class: 'spot-offer', role: 'region', 'aria-label': 'Save my spot', hidden: true });
  let quietRaid = null; // the raid the player said "not this raid" in
  let timer = null;

  const raid = () => app.state.appState?.raid?.startedAt ?? 'none';
  const mapName = map => app.state.mapNames.get(map) ?? map;

  function hide() {
    clearTimeout(timer);
    el.hidden = true;
    fill(el);
  }

  function show(...content) {
    clearTimeout(timer);
    fill(el, content);
    el.hidden = false;
  }

  const close = (label, onclick) => h('button', { type: 'button', class: 'btn small', onclick }, label);

  async function save(offer, step, button) {
    button.disabled = true;
    try {
      const guide = await app.call('spot.save', { questId: step.questId, objectiveId: step.objectiveId, screenshot: offer.screenshot });
      const saved = guide.steps.find(s => s.objectiveId === step.objectiveId)?.spots
        .filter(spot => spot.mine && spot.map === offer.map && Math.abs(spot.x - offer.x) < 1.5 && Math.abs(spot.z - offer.z) < 1.5)[0];
      show(
        icon('check'),
        h('span', { class: 'spot-offer-text', role: 'status' }, `Spot saved: ${step.questName}.`),
        close('Show on map', () => {
          hide();
          const spot = [offer.x, offer.y, offer.z, 'mine'].join(',');
          go('maps', offer.map, { quest: step.questId, objective: step.objectiveId, spot });
        }),
        saved ? close('Undo', () => { app.call('spot.remove', { id: saved.id }).catch(failed); hide(); }) : null,
        close('Close', hide));
      timer = setTimeout(hide, SAVED_FOR);
    } catch (error) {
      button.disabled = false;
      failed(error);
    }
  }

  const failed = error => app.toast(`Not saved: ${error.message}`, { kind: 'error' });

  function offerSpot(offer) {
    if (!recall(OFFER_KEY, true) || !offer.steps.length || raid() === quietRaid) return;
    const select = h('select', { class: 'field spot-offer-step', 'aria-label': 'The step the spot is for' },
      offer.steps.map((step, index) => h('option', { value: String(index) }, stepLabel(step))));
    const button = h('button', {
      type: 'button', class: 'btn small primary', onclick: () => save(offer, offer.steps[select.selectedIndex], button),
    }, 'Save my spot');
    show(
      icon('position'),
      h('span', { class: 'spot-offer-text', role: 'status' }, `Screenshot on ${mapName(offer.map)}. Keep this spot for a step?`),
      select,
      button,
      close('Not this raid', () => { quietRaid = raid(); hide(); }));
  }

  app.on('spot.offer', offerSpot);
  app.on('spot-offer.setting', on => { if (!on) hide(); });

  return { el };
}

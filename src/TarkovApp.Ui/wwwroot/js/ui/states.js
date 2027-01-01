// The loading, empty and error blocks used by every screen.
import { h } from '../dom.js';
import { icon } from '../icons.js';

export function loadingState(text = 'Loading…') {
  return h('div', { class: 'state loading', role: 'status' }, h('div', { class: 'loading-bar' }), h('p', null, text));
}

export function errorState(title, message, onRetry) {
  return h('div', { class: 'state error', role: 'alert' },
    icon('warning'),
    h('h2', null, title),
    h('p', null, message),
    onRetry ? h('div', { class: 'actions' }, h('button', { class: 'btn', type: 'button', onclick: onRetry }, icon('refresh'), 'Try again')) : null);
}

export function emptyState({ iconName = 'info', title, text, actions = [] }) {
  return h('div', { class: 'state empty' },
    icon(iconName),
    h('h2', null, title),
    text ? h('p', null, text) : null,
    actions.length ? h('div', { class: 'actions' }, actions) : null);
}

// Just enough of a DOM for the element builders of wwwroot/js/dom.js to run in Node.
export class Node {
  constructor(tag, text = '') {
    Object.assign(this, { tag, text, children: [], attributes: {}, className: '', dataset: {}, listeners: {} });
    this.style = { setProperty() {} };
  }

  append(...nodes) { this.children.push(...nodes); }
  replaceChildren(...nodes) { this.children = nodes; }
  setAttribute(name, value) { this.attributes[name] = String(value); }
  addEventListener(type, listener) { this.listeners[type] = listener; }
  get textContent() { return this.text + this.children.map(child => child.textContent).join(''); }

  /** This element and everything in it. */
  all() { return [this, ...this.children.flatMap(child => child.all())]; }
}

export function installDom() {
  globalThis.Node = Node;
  globalThis.document = {
    createElement: tag => new Node(tag),
    createElementNS: (_, tag) => new Node(tag),
    createTextNode: text => new Node('#text', String(text)),
  };
}

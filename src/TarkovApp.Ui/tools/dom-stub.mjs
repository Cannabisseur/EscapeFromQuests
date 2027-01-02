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
  set textContent(value) { this.text = ''; this.children = [new Node('#text', String(value))]; }

  get classList() {
    const names = () => this.className.split(' ').filter(Boolean);
    return {
      contains: name => names().includes(name),
      toggle: (name, on = !names().includes(name)) => {
        this.className = [...names().filter(other => other !== name), ...(on ? [name] : [])].join(' ');
      },
    };
  }

  /** This element and everything in it. */
  all() { return [this, ...this.children.flatMap(child => child.all())]; }

  contains(node) { return this.all().includes(node); }
  focus() {}

  /** One compound selector: a tag, classes, [data-x="y"] or [name="y"]; no combinators. */
  matches(selector) {
    const parts = selector.match(/^[a-z][a-z0-9]*|\.[\w-]+|\[[^\]]+\]/gi) ?? [];
    return parts.length > 0 && parts.every(part => {
      if (part.startsWith('.')) return this.className.split(' ').includes(part.slice(1));
      if (!part.startsWith('[')) return this.tag === part;
      const [, name, value] = part.match(/^\[([\w-]+)(?:="([^"]*)")?\]$/) ?? [];
      const key = name?.startsWith('data-') ? name.slice(5) : null;
      const held = key ? this.dataset[key] : this.attributes[name];
      return held !== undefined && (value === undefined || held === value);
    });
  }

  querySelectorAll(selector) { return this.all().slice(1).filter(node => node.matches(selector)); }
  querySelector(selector) { return this.querySelectorAll(selector)[0] ?? null; }
}

export function installDom() {
  globalThis.Node = Node;
  globalThis.document = {
    createElement: tag => new Node(tag),
    createElementNS: (_, tag) => new Node(tag),
    createTextNode: text => new Node('#text', String(text)),
  };
}

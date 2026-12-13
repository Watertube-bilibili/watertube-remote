'use strict';

// Run the production UI event handlers in a local fixture. No browser process,
// desktop keyboard, network, device files or actual screen frames are needed.
const { test } = require('node:test');
const assert = require('node:assert/strict');
const fs = require('node:fs');
const path = require('node:path');
const vm = require('node:vm');
const app = fs.readFileSync(path.join(__dirname, '../public/js/app.js'), 'utf8');
const html = fs.readFileSync(path.join(__dirname, '../public/index.html'), 'utf8');
require('../public/js/native-peer');

async function controller(t, decode = async () => ({ width: 160, height: 90 }), loadAsset) {
  const nodes = new Map();
  const $ = id => nodes.get(id);
  class Node {
    constructor(id = '') {
      this.id = id;
      this.listeners = {};
      this.classList = { toggle() {} };
      this.dataset = {};
      this.children = [];
      this.style = {};
      this.value = '';
      this.attributes = {};
    }
    addEventListener(type, fn) { (this.listeners[type] ??= []).push(fn); }
    fire(type, data) {
      const e = { preventDefault() {}, ...data };
      for (const fn of this.listeners[type] || []) fn(e);
      return this['on' + type]?.(e);
    }
    setAttribute(k, v) { this.attributes[k] = v; }
    getAttribute(k) { return this.attributes[k]; }
    toggleAttribute() {}
    setPointerCapture() {}
    querySelector() { return new Node(); }
    querySelectorAll() { return []; }
    add(item) { this.children.push(item); }
    append(...items) { this.children.push(...items); }
    replaceChildren() { this.children = []; }
    cloneNode() { return new Node(this.id); }
    replaceWith(item) { nodes.set(this.id, item); }
    getContext() { return { drawImage: bitmap => { this.painted = bitmap; } }; }
    getBoundingClientRect() { return { width: 160, height: 90, left: 0, top: 0 }; }
    click() { return this.fire('click'); }
    focus() {
      if (document.activeElement === this) return;
      document.activeElement?.blur();
      document.activeElement = this;
    }
    blur() {
      if (document.activeElement !== this) return;
      document.activeElement = null;
      this.fire('blur');
    }
  }
  for (const [, id] of html.matchAll(/\sid="([^"]+)"/g)) nodes.set(id, new Node(id));
  $('session').hidden = $('keypad').hidden = true;
  $('fps').value = '60';
  const qualities = Array.from(html.matchAll(/data-quality="(\w+)"/g), ([, quality]) =>
    Object.assign(new Node(), { dataset: { quality } }));
  const document = Object.assign(new Node(), {
    documentElement: new Node(), getElementById: $, createElement: () => new Node(),
    querySelector: query => query === '.summary-detail' ? new Node() : null,
    querySelectorAll: query => query === '[data-quality]' ? qualities : []
  });
  let connection, peer;
  class WebSocket {
    static OPEN = 1;
    constructor(url) { connection = this; this.url = url; this.readyState = WebSocket.OPEN; }
    send() {}
    close() { this.readyState = 3; }
    emit(msg) { this.onmessage({ data: JSON.stringify(msg) }); }
  }
  class Peer {
    constructor(callbacks) {
      peer = this;
      this.cb = callbacks;
      this.files = [];
      this.input = [];
      this.viewOnly = callbacks.viewOnly;
    }
    async start() {}
    setStream() { return true; }
    close() { this.approved = false; }
    setViewOnly(on) { this.viewOnly = on; }
    sendInput(packet) { this.input.push(packet); return true; }
    async sendFile(file) { this.files.push(file); }
  }
  const window = Object.assign(new Node(), {
    WaterTubeTouch, WaterTubeNativePeer: Peer, createImageBitmap: decode
  });
  vm.runInNewContext(app, {
    window, document, navigator: { userAgent: 'Android' }, location: { protocol: loadAsset ? 'watertube:' : 'file:' },
    fetch: loadAsset,
    WebSocket, URL, Blob, Option: Node, performance, matchMedia: () => ({ matches: true }),
    setTimeout, clearTimeout, setInterval, clearInterval, createImageBitmap: window.createImageBitmap
  });
  t.after(() => window.fire('pagehide'));
  function hidden(value) { document.hidden = value; document.fire('visibilitychange'); }
  async function connect() {
    $('endpoint').value = 'wss://fixture.invalid/ws';
    $('id').value = '123456789';
    $('control-form').fire('submit');
    if (!peer) connection.emit({ type: 'welcome', authenticated: true, transports: ['rtc-v1'] });
    connection.emit({ type: 'connect-accepted', targetId: '123456789', transport: 'rtc-v1', sessionId: 'a'.repeat(32) });
    Object.assign(peer, { approved: true, canControl: true, allowFiles: true });
    peer.cb.onApproved({ monitors: [] });
    await peer.cb.onFrame(new Uint8Array([0]), 160, 90);
    return peer;
  }
  return { $, hidden, window, connect, peer: await connect(), quality: name => qualities.find(p => p.dataset.quality === name).click() };
}

test('font terms open offline, retry a failed read and omit only the original NUL padding', async t => {
  const terms = fs.readFileSync(path.join(__dirname, '../public/fonts/LICENSE.txt'), 'utf8');
  const requests = [];
  const { $ } = await controller(t, undefined, async url => {
    requests.push(url);
    return { ok: requests.length > 1, text: async () => terms };
  });
  const notice = $('font-notice');
  assert.equal(requests.length, 0);
  notice.open = true;
  await notice.fire('toggle');
  assert.match($('font-license').textContent, /重试/);
  notice.open = false;
  await notice.fire('toggle');
  notice.open = true;
  await notice.fire('toggle');
  assert.equal($('font-license').textContent, terms.replace(/\0+$/, ''));
  assert.match($('font-license').textContent, /HarmonyOS Sans Fonts License Agreement/);
  await notice.fire('toggle');
  assert.deepEqual(requests, ['./fonts/LICENSE.txt', './fonts/LICENSE.txt']);
});

test('file-based controller exposes the adjacent license without fetching a file URL', async t => {
  const { $ } = await controller(t);
  $('font-notice').open = true;
  await $('font-notice').fire('toggle');
  assert.equal($('font-file').hidden, false);
  assert.match(html, /id="font-file" href="\.\/fonts\/LICENSE\.txt"/);
});

test('a release after Meta or IME takeover is delivered exactly once, never to a new session', async t => {
  const { $, peer, connect } = await controller(t);
  const canvas = $('desktop');
  canvas.fire('keydown', { code: 'KeyA' });
  canvas.fire('keyup', { code: 'KeyA', metaKey: true });
  canvas.fire('keydown', { code: 'KeyB' });
  canvas.fire('keyup', { code: 'KeyB', isComposing: true, keyCode: 229 });
  assert.deepEqual(peer.input.map(p => [p.vk, p.action]), [[65, 'down'], [65, 'up'], [66, 'down'], [66, 'up']]);
  canvas.fire('keydown', { code: 'KeyC' });
  $('end').click();
  const next = await connect();
  canvas.fire('keyup', { code: 'KeyC' });
  assert.equal(peer.input.at(-1).type, 'releaseAll');
  assert.equal(next.input.length, 0);
});

test('WebView Unidentified keys release independently in reverse order', async t => {
  const { $, peer } = await controller(t);
  const canvas = $('desktop');
  for (const keyCode of [65, 66]) canvas.fire('keydown', { code: 'Unidentified', keyCode });
  for (const keyCode of [66, 65]) canvas.fire('keyup', { code: 'Unidentified', keyCode });
  assert.deepEqual(peer.input.map(p => [p.vk, p.action]), [[65, 'down'], [66, 'down'], [66, 'up'], [65, 'up']]);
});

test('switching screens twice discards an in-flight image even after returning to the original screen', async t => {
  let decode, calls = 0;
  const bitmap = () => ({ width: 160, height: 90 });
  const { $, peer } = await controller(t, async () => ++calls === 2 ?
    new Promise(resolve => { decode = resolve; }) : bitmap());
  const canvas = $('desktop');
  const initial = canvas.painted;
  const nextFrame = () => peer.cb.onFrame(new Uint8Array([0]), 160, 90);
  const stale = nextFrame();
  for (const value of ['1', '0']) {
    $('monitor').value = value;
    $('options').fire('close');
    assert.equal(canvas.hidden, true);
    assert.equal($('keyboard').disabled, true);
    assert.equal($('frame-note').hidden, false);
    canvas.fire('keydown', { code: 'KeyA' });
  }
  let closed = false;
  decode({ ...bitmap(), close() { closed = true; } });
  await stale;
  assert.equal(closed, true);
  assert.equal(canvas.hidden, true);
  assert.equal(canvas.painted, initial);
  assert.equal(peer.input.some(p => p.type === 'key'), false);
  await nextFrame();
  assert.equal(canvas.hidden, false);
  assert.equal($('keyboard').disabled, false);
  assert.notEqual(canvas.painted, initial);
});

test('mobile IME delivers committed text once and discards stale input while hidden', async t => {
  const { $, peer, hidden } = await controller(t);
  $('keyboard').click();
  const ime = $('ime');
  ime.fire('compositionstart');
  ime.value = 'ni';
  ime.fire('input', { isComposing: true });
  ime.value = '你';
  ime.fire('compositionend');
  ime.fire('input');
  await new Promise(resolve => setTimeout(resolve, 5));
  hidden(true);
  ime.value = 'discard';
  ime.fire('input');
  hidden(false);
  ime.value += '好';
  ime.fire('input');
  assert.deepEqual(peer.input.filter(p => p.type === 'text').map(p => p.text), ['你', '好']);
});

test('blur and hidden release held input and ignore late keyup events', async t => {
  const { $, peer, hidden, window } = await controller(t);
  const canvas = $('desktop');
  for (const code of ['ShiftLeft', 'ShiftRight']) canvas.fire('keydown', { code, keyCode: 16 });
  canvas.fire('keyup', { code: 'ShiftLeft', keyCode: 16 });
  assert.equal(peer.input.at(-1).action, 'down');
  canvas.fire('keyup', { code: 'ShiftRight', keyCode: 16 });
  assert.equal(peer.input.at(-1).action, 'up');
  for (const leave of [() => window.fire('blur'), () => hidden(true)]) {
    canvas.fire('keydown', { code: 'KeyA' });
    leave();
    assert.equal(peer.input.at(-1).type, 'releaseAll');
    hidden(false);
    canvas.fire('keyup', { code: 'KeyA' });
    assert.equal(peer.input.at(-1).type, 'releaseAll');
  }
});

test('picker result arriving before WebView resumes is sent once, never after reconnect', async t => {
  const { $, peer, hidden, connect } = await controller(t);
  const choose = async name => {
    $('file-send').click();
    hidden(true);
    const picker = $('file-picker');
    picker.files = [new File(['test'], name)];
    await picker.fire('change');
  };
  await choose('one.txt');
  assert.equal(peer.files.length, 0);
  hidden(false);
  hidden(false);
  await Promise.resolve();
  assert.deepEqual(peer.files.map(f => f.name), ['one.txt']);
  await choose('stale.txt');
  $('end').click();
  const next = await connect();
  hidden(false);
  assert.equal(next.files.length, 0);
});

test('ending a connection synchronously during a mode switch leaves no active controls', async t => {
  const { $, peer } = await controller(t);
  peer.sendInput = () => { peer.close(); peer.cb.onStatus('failed', 'channel closed'); return false; };
  $('view').click();
  assert.equal($('session').hidden, true);
  assert.equal($('workspace').hidden, false);
});

test('view-only mode invalidates an outstanding picker before control resumes', async t => {
  const { $, peer } = await controller(t);
  $('file-send').click();
  const stale = $('file-picker');
  $('view').click();
  $('view').click();
  $('file-send').click();
  stale.files = [new File(['test'], 'stale.txt')];
  await stale.fire('change');
  assert.equal(peer.files.length, 0);
  const current = $('file-picker');
  current.files = [new File(['test'], 'chosen.txt')];
  await current.fire('change');
  assert.deepEqual(peer.files.map(f => f.name), ['chosen.txt']);
});

test('leaving unlimited quality restores the previous frame rate instead of forcing 144 FPS', async t => {
  const { $, quality } = await controller(t);
  $('fps').value = '30';
  quality('unlimited');
  assert.equal($('fps').value, '144');
  quality('540p');
  assert.equal($('fps').value, '30');
  assert.equal($('fps').disabled, false);
});

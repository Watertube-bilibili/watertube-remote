'use strict';

const { test } = require('node:test');
const assert = require('node:assert/strict');
require('../public/js/native-peer');
require('./controller-ui');

class TestChannel {
  constructor(options) {
    this.readyState = 'connecting';
    this.sent = [];
    Object.assign(this, options);
  }
  open() { this.readyState = 'open'; this.onopen(); }
  send(bytes) { this.sent.push(Buffer.from(bytes)); }
  close() { this.readyState = 'closed'; }
}

globalThis.RTCPeerConnection = class TestPeer {
  constructor(config) {
    this.config = config;
    this.candidates = [];
  }
  createDataChannel(name, options) { return new TestChannel(options); }
  async createOffer() { return { type: 'offer', sdp: 'v=0' }; }
  async setLocalDescription() { this.onicecandidate({ candidate: { candidate: 'candidate:0', sdpMid: '0' } }); }
  async setRemoteDescription(answer) { this.remoteDescription = answer; }
  async addIceCandidate(c) { this.candidates.push(c); }
  async getStats() {
    return new Map([
      ['transport', { type: 'transport', selectedCandidatePairId: 'pair' }],
      ['pair', { localCandidateId: 'a', remoteCandidateId: 'b' }],
      ['a', { candidateType: 'host' }], ['b', { candidateType: 'relay' }]
    ]);
  }
  close() {}
};

const sessionId = 'test-session';
function meta(peer, payload, id = sessionId) {
  const data = Buffer.from(JSON.stringify({ sessionId: id, type: 'native-meta', payload }));
  peer.control.onmessage({ data });
  return peer.metaQueue;
}

async function start(t, options = {}) {
  const peer = new WaterTubeNativePeer({
    sessionId, pin: '123456', onSignal() {},
    iceServers: ['stun:test.local:3478', 'turn:expiry%3Aid:p%2B%3D%2F@test.local:3478'],
    ...options
  });
  t.after(() => peer.close());
  await peer.start();
  return peer;
}

test('flat signaling, negotiated streams, reordered ICE, consent and view-only restrictions', async t => {
  const signals = [];
  const peer = await start(t, { onSignal: msg => signals.push(msg) });
  assert.deepEqual(peer.pc.config.iceServers, [
    { urls: 'stun:test.local:3478' }, { urls: 'turn:test.local:3478', username: 'expiry:id', credential: 'p+=/' }
  ]);
  assert.deepEqual(signals.map(p => p.type), ['offer', 'candidate']);
  await peer.handleSignal({ type: 'candidate', candidate: 'a=candidate:1' });
  assert.equal(peer.pc.candidates.length, 0);
  await peer.handleSignal({ type: 'answer', sdp: 'v=0' });
  assert.deepEqual(peer.pc.candidates, [{ candidate: 'candidate:1', sdpMid: '0' }]);
  assert.ok(peer.control.ordered && peer.control.negotiated && peer.control.id === 0 && peer.frames.id === 1);
  peer.control.open();
  assert.equal(peer.control.sent.length, 0);
  peer.frames.open();
  assert.deepEqual(JSON.parse(peer.control.sent[0]), {
    type: 'native-meta', sessionId, payload: { type: 'pair', pin: '123456' }
  });
  assert.equal(peer.pin, '');
  assert.equal(peer.setStream('native'), false);
  await meta(peer, { type: 'approved', control: true }, 'other-session');
  assert.equal(peer.approved, false);
  await meta(peer, { type: 'approved', control: false });
  peer.setViewOnly(false);
  assert.equal(peer.viewOnly, true);
  assert.equal(peer.sendInput({ type: 'key', vk: 65, action: 'down' }), false);
  assert.equal(peer.setStream('unlimited', 30, 1), true);
  assert.deepEqual(peer.control.sent.slice(1).map(b => JSON.parse(b).payload), [
    { type: 'monitor', monitor: 1 }, { type: 'stream-config', quality: 'unlimited', fps: 144 }
  ]);
  assert.equal(peer.route, 'relay');
});

test('consented input uses active monitor and releaseAll when switching to view only', async t => {
  const peer = await start(t, { pin: '' });
  peer.frames.open();
  peer.control.open();
  assert.equal(JSON.parse(peer.control.sent[0]).payload.pin, '');
  await meta(peer, { type: 'approved', control: true });
  peer.setStream('720p', 30, 2);
  const move = { type: 'move', x: 0.2, y: 0.4 };
  assert.equal(peer.sendInput(move), true);
  peer.setViewOnly(true);
  assert.equal(peer.sendInput(move), false);
  assert.deepEqual(peer.control.sent.slice(-2).map(b => JSON.parse(b).payload), [
    { ...move, monitor: 2 }, { type: 'releaseAll', monitor: 2 }
  ]);
  peer.close();
  assert.equal(peer.sendInput(move), false);
});

test('native and fragmented frame formats, authorization boundary, acknowledgements and size limits', async t => {
  const frames = [];
  const peer = await start(t, { onFrame: (...args) => frames.push(args) });
  peer.frames.open();
  peer.control.open();
  const image = Buffer.from([255, 216, 255, 217]);
  const packet = Buffer.concat([Buffer.from([0x80, 0x07, 0x38, 0x04, sessionId.length]), Buffer.from(sessionId), image]);
  const deliver = data => { peer.frames.onmessage({ data }); return peer.imageQueue; };
  await deliver(packet);
  assert.equal(frames.length, 0);
  await meta(peer, { type: 'approved', control: false });
  await deliver(new Blob([packet]));
  for (let offset = 0; offset < packet.length; offset += 8) {
    const header = Buffer.alloc(12);
    header.writeUInt32LE(packet.length, 4);
    header.writeUInt32LE(offset, 8);
    await deliver(Buffer.concat([header, packet.subarray(offset, offset + 8)]));
  }
  assert.equal(frames.length, 2);
  for (const [bytes, w, h] of frames) {
    assert.deepEqual(Buffer.from(bytes), image);
    assert.deepEqual([w, h], [1920, 1080]);
  }
  assert.deepEqual(peer.frames.sent.map(b => [...b]), [[0], [0], [0]]);
  const oversized = Buffer.alloc(13);
  oversized.writeUInt32LE(0x7fffffff, 4);
  await deliver(oversized);
  assert.ok(peer.closed);
});

const jpeg = Buffer.from([255, 216, 255, 217]);
function screenPacket(revision) {
  const parts = [Buffer.from([160, 0, 90, 0, sessionId.length]), Buffer.from(sessionId)];
  if (revision != null) {
    const tag = Buffer.alloc(8);
    tag.write('WTM1');
    tag.writeInt32LE(revision, 4);
    parts.push(tag);
  }
  return Buffer.concat([...parts, jpeg]);
}

test('rapid monitor changes skip stale frames, retain acknowledgements and gate input until the requested screen', async t => {
  const painted = [];
  const peer = await start(t, { onFrame: data => painted.push(Buffer.from(data)) });
  peer.frames.open();
  peer.control.open();
  await meta(peer, { type: 'approved', control: true, monitorRevision: true });
  const deliver = data => { peer.frames.onmessage({ data }); return peer.imageQueue; };
  await deliver(screenPacket());
  assert.deepEqual(painted, [jpeg]);
  const move = { type: 'move', x: 0.1, y: 0.2 };
  assert.ok(peer.sendInput(move));
  for (const monitor of [1, 1, 0]) assert.ok(peer.setStream('native', 60, monitor));
  const changes = peer.control.sent.map(b => JSON.parse(b).payload).filter(p => p.type === 'monitor');
  assert.deepEqual(changes, [{ type: 'monitor', monitor: 1, revision: 1 }, { type: 'monitor', monitor: 0, revision: 2 }]);
  assert.equal(peer.sendInput(move), false);
  assert.equal(peer.sendInput({ type: 'releaseAll' }), true);
  for (const rev of [undefined, 1, 3, -1, 0]) await deliver(screenPacket(rev));
  assert.deepEqual(painted, [jpeg]);
  assert.equal(peer.sendInput(move), false);
  const frame = screenPacket(2);
  for (let offset = 0; offset < frame.length; offset += 7) {
    const chunk = Buffer.alloc(12);
    chunk.writeUInt32LE(frame.length, 4);
    chunk.writeUInt32LE(offset, 8);
    await deliver(Buffer.concat([chunk, frame.subarray(offset, offset + 7)]));
  }
  await deliver(screenPacket(1));
  assert.deepEqual(painted, [jpeg, jpeg]);
  assert.deepEqual(peer.frames.sent.map(b => [...b]), Array(8).fill([0]));
  assert.ok(peer.sendInput(move));
});

test('an asynchronous decode that finishes after a second switch cannot enable pointer input', async t => {
  let unblock;
  const wait = new Promise(resolve => { unblock = resolve; });
  const peer = await start(t, { onFrame: () => wait });
  peer.frames.open();
  peer.control.open();
  await meta(peer, { type: 'approved', control: true, monitorRevision: true });
  peer.setStream('native', 60, 1);
  const old = peer.handleImage(screenPacket(1));
  peer.setStream('native', 60, 0);
  unblock();
  await old;
  const click = { type: 'mouse', action: 'down', button: 'left', x: 0.2, y: 0.3 };
  assert.equal(peer.sendInput(click), false);
  await peer.handleImage(screenPacket(2));
  assert.equal(peer.sendInput(click), true);
  assert.deepEqual(peer.frames.sent.map(b => [...b]), [[0], [0]]);
});

test('a legacy host continues to use untagged JPEGs after monitor changes', async t => {
  const painted = [];
  const peer = await start(t, { onFrame: data => painted.push(Buffer.from(data)) });
  peer.frames.open();
  peer.control.open();
  await meta(peer, { type: 'approved', control: false });
  assert.ok(peer.setStream('native', 60, 1));
  assert.deepEqual(JSON.parse(peer.control.sent[1]).payload, { type: 'monitor', monitor: 1 });
  await peer.handleImage(screenPacket());
  assert.deepEqual(painted, [jpeg]);
  assert.equal(peer.frames.sent.length, 1);
});

test('manual approval reports bounded monitor dimensions without changing screen indexes', async t => {
  const screen = { width: 1920, height: 1080, primary: true };
  const extra = { ...screen, primary: 'yes', hostname: 'unexpected' };
  const normal = { ...screen, primary: false };
  for (const [list, expected] of [
    [null, []], [[screen, extra], [screen, normal]],
    [[screen, { width: -1, height: 90 }, extra], [screen]],
    [Array(25).fill(screen), Array(16).fill(screen)]
  ]) {
    let result;
    const peer = await start(t, { onApproved: value => { result = value; } });
    peer.frames.open();
    peer.control.open();
    await meta(peer, { type: 'approved', control: false, files: true, monitors: list });
    assert.deepEqual(result, { control: false, files: true, monitors: expected });
  }
});

test('text requires consent, printable Unicode and at most 500 UTF-16 units', async t => {
  const peer = await start(t);
  peer.frames.open();
  peer.control.open();
  const text = value => peer.sendInput({ type: 'text', text: value });
  assert.equal(text('hello'), false);
  await meta(peer, { type: 'approved', control: true });
  for (const invalid of ['', null, 'x\r', '\0', 'a\u009d', '\ud800', '😀'.repeat(251)]) assert.equal(text(invalid), false);
  assert.equal(text('中文\t😀\n'), true);
  assert.equal(text('😀'.repeat(250)), true);
  peer.setViewOnly(true);
  assert.equal(text('hello'), false);
});

function fileReply(peer, payload, id = sessionId) {
  const data = Buffer.from(JSON.stringify({ type: 'native-bulk', sessionId: id, payload }));
  peer.control.onmessage({ data });
  return peer.metaQueue;
}

test('file transfer requires distinct permission and a matching save receipt', async t => {
  const replies = [];
  const peer = await start(t, { onFileReply: msg => replies.push(msg) });
  peer.frames.open();
  peer.control.open();
  const bytes = Buffer.alloc(72000, 191);
  const file = new File([bytes], '测试.txt');
  await assert.rejects(peer.sendFile(file), /不允许/);
  await meta(peer, { type: 'approved', control: true, files: true });
  await assert.rejects(peer.sendFile(new File([], '../invalid.txt')), /文件名/);
  await assert.rejects(peer.sendFile({ size: 1024 ** 3 + 1 }), /1 GB/);
  const progress = [];
  const result = peer.sendFile(file, (offset, size) => {
    progress.push(offset);
    if (offset === size) {
      const { transferId } = JSON.parse(peer.control.sent.at(-1)).payload;
      const receipt = { type: 'file-saved', transferId, name: file.name };
      fileReply(peer, receipt, 'stale');
      fileReply(peer, { type: 'file-error', transferId: 'stale' });
      fileReply(peer, receipt);
    }
  });
  await assert.rejects(peer.sendFile(file), /上一个/);
  assert.deepEqual(await result, replies[0]);
  assert.equal(replies.length, 1);
  assert.deepEqual(progress, [32768, 65536, bytes.length]);
  const packets = peer.control.sent.slice(1).map(b => JSON.parse(b));
  for (const [i, packet] of packets.entries()) {
    assert.equal(packet.type, 'native-bulk');
    assert.equal(packet.payload.type, 'file-chunk');
    assert.match(packet.payload.transferId, /^[a-f0-9]{32}$/);
    assert.equal(packet.payload.transferId, replies[0].transferId);
    assert.equal(packet.payload.offset, i * 32768);
    assert.equal(packet.payload.done, i === 2);
  }
  assert.deepEqual(Buffer.concat(packets.map(p => Buffer.from(p.payload.dataBase64, 'base64'))), bytes);
  await assert.rejects(peer.sendFile(new File([], 'empty.txt'), () => {
    const { transferId, done, dataBase64 } = JSON.parse(peer.control.sent.at(-1)).payload;
    assert.equal(done, true);
    assert.equal(dataBase64, '');
    fileReply(peer, { type: 'file-error', transferId });
  }), /未能保存/);
});

test('the final chunk cannot be cancelled while waiting for the save receipt', async t => {
  for (const action of ['cancel', 'view', 'disconnect']) {
    const peer = await start(t);
    peer.frames.open();
    peer.control.open();
    await meta(peer, { type: 'approved', control: true, files: true });
    const file = new File([Buffer.alloc(action === 'view' ? 40000 : 6)], 'finish.txt');
    const done = peer.sendFile(file, (sent, size) => {
      if (sent !== size) return;
      const { transferId } = JSON.parse(peer.control.sent.at(-1)).payload;
      assert.equal(peer.awaitingFileReceipt, true);
      if (action === 'disconnect') return peer.close();
      if (action === 'cancel') peer.cancelFile();
      else peer.setViewOnly(true);
      fileReply(peer, { type: 'file-saved', transferId });
    });
    if (action === 'disconnect') await assert.rejects(done, /可能已保存/);
    else assert.equal((await done).type, 'file-saved');
    assert.equal(peer.awaitingFileReceipt, false);
    assert(!peer.control.sent.some(row => JSON.parse(row).payload?.type === 'file-cancel'));
  }
});

test('reserved Windows device names are rejected before reading file data', async t => {
  const peer = await start(t);
  peer.frames.open();
  peer.control.open();
  await meta(peer, { type: 'approved', control: true, files: true });
  for (const name of ['CONIN$', 'ConOut$.txt', 'NUL   .txt', 'CoM¹', 'LPT².log', 'COM³ .zip', 'lpt0.x', 'AUX.1.2']) {
    await assert.rejects(peer.sendFile({ name, size: 5 }), /文件名/);
  }
  assert.equal(peer.control.sent.length, 1);
  for (const name of ['Auxiliary.txt', 'COM10.log', '文档 LPT².txt']) {
    await peer.sendFile(new File(['a'], name), () => {
      const { transferId } = JSON.parse(peer.control.sent.at(-1)).payload;
      fileReply(peer, { type: 'file-saved', transferId });
    });
  }
});

test('file send stops on permission change, queue pressure and disconnect', async t => {
  const file = new File([Buffer.alloc(40000)], 'test.txt');
  for (const permissions of [{ control: false, files: true }, { control: true, files: 'true' }, { control: true }]) {
    const denied = await start(t);
    denied.frames.open();
    denied.control.open();
    await meta(denied, { type: 'approved', ...permissions });
    await assert.rejects(denied.sendFile(file), /不允许/);
  }
  const peer = await start(t);
  peer.frames.open();
  peer.control.open();
  await meta(peer, { type: 'approved', control: true, files: true });
  await assert.rejects(peer.sendFile(file, () => peer.setViewOnly(true)), /取消/);
  assert.deepEqual(peer.control.sent.slice(1).map(b => JSON.parse(b).payload.type),
    ['file-chunk', 'file-cancel', 'releaseAll']);
  await assert.rejects(peer.sendFile(file), /不允许/);
  peer.setViewOnly(false);
  peer.control.bufferedAmount = 300000;
  const pending = peer.sendFile(file);
  peer.close();
  await assert.rejects(pending, /已断开/);
  assert.equal(peer.control.sent.length, 4);
});

test('cancel, disconnect or a negative receipt interrupts a stalled document read', async t => {
  for (const reason of ['cancel', 'close', 'file-error']) {
    const peer = await start(t);
    peer.frames.open();
    peer.control.open();
    await meta(peer, { type: 'approved', control: true, files: true });
    let unblock, reading;
    const started = new Promise(resolve => { reading = resolve; });
    const delayed = new Promise(resolve => { unblock = resolve; });
    const file = {
      size: 32769, name: '来自手机.txt',
      slice: offset => !offset ? new Uint8Array(32768) : { arrayBuffer() { reading(); return delayed; } }
    };
    const result = peer.sendFile(file).catch(e => e.message);
    await started;
    const id = JSON.parse(peer.control.sent.at(-1)).payload.transferId;
    if (reason === 'cancel') peer.cancelFile();
    else if (reason === 'close') peer.close();
    else await fileReply(peer, { type: reason, transferId: id });
    let timeout;
    try {
      const message = await Promise.race([result, new Promise(resolve => {
        timeout = setTimeout(() => resolve('still waiting for the document provider'), 300);
      })]);
      assert.match(message, { cancel: /已取消/, close: /已断开/, 'file-error': /未能保存/ }[reason]);
      assert.equal(peer.upload, null);
    } finally {
      clearTimeout(timeout);
      unblock(new ArrayBuffer(1));
      await result;
    }
    const sent = peer.control.sent.slice(1).map(b => JSON.parse(b).payload.type);
    assert.deepEqual(sent, reason === 'cancel' ? ['file-chunk', 'file-cancel'] : ['file-chunk']);
  }
});

// Synthetic event target only. No browser, keyboard, desktop or OS pointer.
function surface() {
  const listeners = {};
  const captures = new Set();
  const canvas = {
    width: 1600, height: 900, style: {}, focus() {},
    addEventListener(name, fn) { listeners[name] = fn; },
    setPointerCapture(id) { captures.add(id); },
    hasPointerCapture(id) { return captures.has(id); },
    releasePointerCapture(id) { captures.delete(id); }
  };
  const stage = { getBoundingClientRect: () => ({ width: 400, height: 400, left: 0, top: 0 }) };
  const packets = [];
  const touch = new WaterTubeTouch({ canvas, stage, isViewOnly: () => !!canvas.locked, onInput: m => packets.push(m) });
  function fire(type, id, x, y, timeStamp = 0, props = {}) {
    listeners[type]({ pointerId: id, pointerType: 'touch', clientX: x, clientY: y, timeStamp,
      preventDefault() {}, ...props });
    if (type === 'pointerup') captures.delete(id);
  }
  return { canvas, touch, packets, fire, captures };
}

test('direct taps, hold, drag, letterboxing, physical mouse and lost capture', () => {
  const { fire, packets, captures } = surface();
  fire('pointerdown', 1, 50, 10);
  fire('pointerup', 1, 50, 10);
  assert.equal(packets.length, 0);
  fire('pointerdown', 1, 100, 200);
  fire('pointerup', 1, 100, 200, 100);
  fire('pointerdown', 1, 100, 200);
  fire('pointerup', 1, 100, 200, 600);
  assert.deepEqual(packets.splice(0), ['left', 'right'].map(button =>
    ({ type: 'mouse', button, action: 'click', x: 0.25, y: 0.5 })));
  fire('pointerdown', 1, 200, 200);
  fire('pointermove', 1, 310, 200, 400);
  fire('blur');
  fire('pointerup', 1, 310, 200, 600);
  assert.equal(captures.size, 0);
  assert.deepEqual(packets.splice(0).map(m => m.action || m.type), ['down', 'move', 'releaseAll']);
  const mouse = { pointerType: 'mouse', button: 2 };
  fire('pointerdown', 7, 100, 200, 0, mouse);
  fire('pointerup', 7, 450, 200, 20, mouse);
  assert.deepEqual(packets.splice(0).map(m => [m.action, m.button, m.x]), [['down', 'right', 0.25], ['up', 'right', 1]]);
  fire('pointerdown', 7, 200, 200, 0, mouse);
  fire('lostpointercapture', 7);
  assert.equal(packets.at(-1).type, 'releaseAll');
});

test('an unrelated pen or touch cancellation cannot steal a held mouse button', () => {
  const { fire, packets } = surface();
  const mouse = { pointerType: 'mouse', button: 0 };
  fire('pointerdown', 2, 200, 200, 0, mouse);
  fire('pointerdown', 3, 210, 200, 10, { pointerType: 'pen', button: 2 });
  fire('pointercancel', 4, 190, 200);
  fire('pointerup', 3, 210, 200, 20, { pointerType: 'pen', button: 2 });
  fire('pointerup', 2, 200, 200, 30, mouse);
  assert.deepEqual(packets.map(p => [p.button, p.action]), [['left', 'down'], ['left', 'up']]);
});

test('a pointer that disappeared before capture produces no remote click', () => {
  const { canvas, touch, fire, packets } = surface();
  canvas.setPointerCapture = () => { throw new DOMException('gone', 'NotFoundError'); };
  fire('pointerdown', 1, 200, 200);
  fire('pointerup', 1, 200, 200);
  assert.equal(touch.touches.size, 0);
  assert.deepEqual(packets, []);
});

test('two-finger tap, scrolling and pinch zoom are mutually exclusive', () => {
  const { fire, packets, touch } = surface();
  const start = () => { fire('pointerdown', 1, 150, 200); fire('pointerdown', 2, 250, 200); };
  const end = () => { fire('pointerup', 1, 150, 200, 150); fire('pointerup', 2, 250, 200, 180); };
  start(); end();
  assert.deepEqual(packets.splice(0), [{ type: 'mouse', x: 0.5, y: 0.5, button: 'right', action: 'click' }]);
  start();
  fire('pointermove', 1, 150, 230, 20);
  fire('pointermove', 2, 250, 230, 40);
  end();
  assert.deepEqual(packets.map(m => m.type), ['move', 'wheel']);
  assert.equal(packets.at(-1).dy, 120);
  packets.length = 0;
  start();
  fire('pointermove', 1, 100, 200, 20);
  fire('pointermove', 2, 300, 200, 40);
  end();
  assert.equal(touch.scale, 2);
  assert.equal(packets.length, 0);
  fire('pointerdown', 3, 100, 200);
  fire('pointerup', 3, 100, 200);
  assert.equal(packets.at(-1).x, 0.375);
  touch.reset();
  assert.equal(touch.scale, 1);
});

test('parallel swipes coalesce in one animation frame and never outlive a reset', t => {
  const frames = [];
  const previous = globalThis.requestAnimationFrame;
  t.after(() => {
    if (previous) globalThis.requestAnimationFrame = previous;
    else delete globalThis.requestAnimationFrame;
  });
  globalThis.requestAnimationFrame = fn => frames.push(fn);
  const { fire, packets, touch } = surface();
  fire('pointerdown', 1, 200, 130);
  fire('pointerdown', 2, 200, 230);
  fire('pointermove', 1, 200, 160);
  fire('pointermove', 2, 200, 260);
  assert.equal(frames.length, 1);
  frames.shift()();
  assert.equal(touch.scale, 1);
  assert.equal(packets.at(-1).dy, 120);
  fire('pointermove', 1, 200, 220);
  fire('pointermove', 2, 200, 320);
  touch.reset();
  frames.shift()();
  assert.deepEqual(packets.map(m => m.type), ['move', 'wheel']);
});

test('trackpad moves relative to the last position; pause, reset and view-only never click', () => {
  const { canvas, fire, packets, touch } = surface();
  touch.setMode('trackpad');
  fire('pointerdown', 1, 20, 200);
  fire('pointermove', 1, 120, 200, 40);
  fire('pointerup', 1, 120, 200, 50);
  fire('pointerdown', 2, 10, 200);
  fire('pointerup', 2, 10, 200, 50);
  assert.deepEqual(packets.splice(0).map(p => [p.type, p.x]), [['move', 0.75], ['mouse', 0.75]]);
  fire('pointerdown', 1, 100, 200);
  fire('pointermove', 1, 120, 200, 400);
  fire('pointerup', 1, 120, 200, 500);
  assert.deepEqual(packets.splice(0).map(p => p.action || p.type), ['down', 'move', 'up']);
  fire('pointerdown', 2, 100, 200);
  touch.release();
  fire('pointerup', 2, 100, 200, 500);
  canvas.locked = true;
  fire('pointerdown', 1, 100, 200);
  canvas.locked = false;
  fire('pointerup', 1, 100, 200);
  canvas.locked = true;
  fire('pointerdown', 1, 100, 200);
  fire('pointerdown', 2, 300, 200);
  fire('pointermove', 2, 380, 200);
  assert.ok(touch.scale > 1);
  touch.reset();
  canvas.locked = false;
  fire('pointerup', 1, 100, 200);
  fire('pointerup', 2, 380, 200);
  assert.equal(packets.length, 0);
});

'use strict';

const { test } = require('node:test');
const assert = require('node:assert/strict');
require('../public/js/native-peer');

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

const crypto = require('node:crypto');

// Coturn REST credentials are created for one endpoint at pairing time.
// The long-lived shared secret never leaves this process or the TURN server.
function configureIce(options, tokenRequired) {
  const stun = String(options.stunUrl ?? process.env.STUN_URL ?? '');
  const host = String(options.turnHost ?? process.env.TURN_HOST ?? '');
  const port = Number(options.turnPort ?? process.env.TURN_PORT ?? 3478);
  const secret = String(options.turnSecret ?? process.env.TURN_SECRET ?? '');
  if (stun) {
    const match = /^stun:[a-z0-9][a-z0-9.-]{0,252}:(\d{1,5})$/i.exec(stun);
    if (!match || Number(match[1]) < 1 || Number(match[1]) > 65535) {
      throw new Error('Provide STUN_URL in the form stun:host:port');
    }
  }
  if (!host && !secret) return () => stun ? [stun] : [];
  if (!/^[a-z0-9][a-z0-9.-]{0,252}$/i.test(host) ||
      !Number.isInteger(port) || port < 1 || port > 65535) {
    throw new Error('Provide a valid TURN_HOST (DNS name or IPv4) and TURN_PORT');
  }
  if (secret && (!tokenRequired || secret.length < 32)) {
    throw new Error('TURN requires SIGNAL_TOKEN and a TURN_SECRET of at least 32 characters');
  }
  const endpoint = host + ':' + port;
  return () => {
    const urls = [stun || 'stun:' + endpoint];
    if (secret) {
      const expiresAt = Math.floor(Date.now() / 1000) + 3600;
      const username = expiresAt + ':' + crypto.randomBytes(12).toString('hex');
      const password = crypto.createHmac('sha1', secret).update(username).digest('base64');
      urls.push('turn:' + encodeURIComponent(username) + ':' + encodeURIComponent(password) + '@' + endpoint);
    }
    return urls;
  };
}

module.exports = { configureIce };

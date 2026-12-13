'use strict';

const { X509Certificate, createHash } = require('node:crypto');
const fs = require('node:fs');
const { isIPv4 } = require('node:net');
const path = require('node:path');

const fontFiles = Object.freeze([
  'fonts/HarmonyOS_Sans_SC_Regular.ttf', 'fonts/HarmonyOS_Sans_SC_Bold.ttf', 'fonts/LICENSE.txt'
]);
const files = ['index.html', 'styles.css', 'icon.svg', 'manifest.webmanifest', 'js/app.js', 'js/native-peer.js', ...fontFiles];
const root = path.resolve(__dirname, '..');

function privateEndpoint() {
  const url = process.env.WT_CONTROLLER_WSS;
  const file = process.env.WT_CONTROLLER_CERT;
  if (!url && !file) return null;
  if (!url || !file) throw new Error('Supply both WT_CONTROLLER_WSS and WT_CONTROLLER_CERT for a pinned client.');
  const endpoint = new URL(url);
  if (!isIPv4(endpoint.hostname) || endpoint.protocol !== 'wss:' || endpoint.pathname !== '/ws' ||
      endpoint.search || endpoint.hash || endpoint.username || endpoint.password || endpoint.href !== url) {
    throw new Error('Use a canonical wss://IPv4:port/ws endpoint without credentials.');
  }
  const cert = new X509Certificate(fs.readFileSync(file));
  if (cert.ca || !cert.checkIP(endpoint.hostname) || !cert.verify(cert.publicKey) ||
      Date.now() < Date.parse(cert.validFrom) || Date.now() > Date.parse(cert.validTo)) {
    throw new Error('The self-signed server certificate must currently be valid for this IP.');
  }
  // Only the parsed public certificate ever enters the bundle.
  return {
    endpoint: endpoint.href, host: endpoint.hostname, origin: endpoint.origin,
    pem: cert.toString(), sha256: cert.fingerprint256,
    spki: createHash('sha256').update(cert.publicKey.export({ format: 'der', type: 'spki' })).digest('base64')
  };
}

function stageController(dest) {
  const pin = privateEndpoint();
  const connect = pin ? pin.origin : 'wss:';
  const csp = "default-src 'self'; script-src 'self'; style-src 'self'; img-src 'self' data: blob:; " +
    "connect-src 'self' " + connect + "; object-src 'none'; base-uri 'none'; frame-src 'none'; form-action 'none'";
  for (const name of files) {
    const source = path.join(root, 'public', name);
    const target = path.join(dest, name);
    fs.mkdirSync(path.dirname(target), { recursive: true });
    if (name !== 'index.html') { fs.copyFileSync(source, target); continue; }
    const html = fs.readFileSync(source, 'utf8');
    if (!html.includes('native-peer.js')) throw new Error('Missing native WebRTC controller');
    const settings = '<meta http-equiv="Content-Security-Policy" content="' + csp + '">' +
      (pin ? '<meta name="watertube-server" content="' + pin.endpoint + '">' : '');
    fs.writeFileSync(target, html.replace(/<head>/i, '<head>' + settings));
  }
  return pin;
}

if (require.main === module) {
  const pin = stageController(process.argv[2]);
  process.stdout.write(JSON.stringify(pin && { endpoint: pin.endpoint, sha256: pin.sha256 }));
}
module.exports = { stageController, fontFiles };

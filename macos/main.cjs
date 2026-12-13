'use strict';

const { app, BrowserWindow, protocol, session } = require('electron');
const { X509Certificate } = require('node:crypto');
const fs = require('node:fs');
const path = require('node:path');
const { pinned } = require('./package.json');

const types = new Map([
  ['index.html', 'text/html'], ['icon.svg', 'image/svg+xml'], ['manifest.webmanifest', 'application/manifest+json'],
  ['styles.css', 'text/css'], ['js/app.js', 'application/javascript'], ['js/native-peer.js', 'application/javascript'],
  ['fonts/HarmonyOS_Sans_SC_Regular.ttf', 'font/ttf'], ['fonts/HarmonyOS_Sans_SC_Bold.ttf', 'font/ttf'],
  ['fonts/LICENSE.txt', 'text/plain']
]);
const origin = 'watertube://controller/';
protocol.registerSchemesAsPrivileged([
  { scheme: 'watertube', privileges: { standard: true, secure: true, supportFetchAPI: true } }
]);

function configure(ses) {
  ses.setPermissionRequestHandler((_contents, _permission, callback) => callback(false));
  ses.setPermissionCheckHandler(() => false);
  ses.on('will-download', event => event.preventDefault());
  ses.protocol.handle('watertube', request => {
    const name = request.url.slice(origin.length);
    if (!request.url.startsWith(origin) || request.method !== 'GET' || !types.has(name)) {
      return new Response(null, { status: 403 });
    }
    const mime = types.get(name);
    return new Response(fs.readFileSync(path.join(__dirname, 'public', name)), {
      headers: { 'Content-Type': mime === 'font/ttf' ? mime : mime + '; charset=utf-8', 'X-Content-Type-Options': 'nosniff' }
    });
  });
  ses.webRequest.onBeforeRequest((details, callback) => {
    const url = details.url;
    const local = url.startsWith(origin) || url.startsWith('blob:' + origin);
    const allowed = url.startsWith('wss://') && (!pinned || url === pinned.endpoint);
    callback({ cancel: !local && !allowed });
  });

  if (!pinned) return;
  const server = new URL(pinned.endpoint);
  // The private app's only remote request is the exact WSS endpoint above.
  // Trust one self-signed TLS leaf, including the IP SAN, dates and signature.
  ses.setCertificateVerifyProc((request, complete) => {
    if (request.hostname !== server.hostname) return complete(-3);
    let match = false;
    try {
      const leaf = new X509Certificate(request.certificate.data);
      match = (request.errorCode === 0 || request.errorCode === -202) &&
        leaf.fingerprint256 === pinned.sha256 && !leaf.ca &&
        leaf.checkIP(server.hostname) === server.hostname && leaf.verify(leaf.publicKey) &&
        Date.parse(leaf.validFrom) <= Date.now() && Date.parse(leaf.validTo) >= Date.now();
    } catch { /* reject malformed certificates */ }
    complete(match ? 0 : -2);
  });
}

app.setName('水管远控');
let win;
app.whenReady().then(() => {
  configure(session.defaultSession);
  win = new BrowserWindow({
    title: app.name, width: 1120, height: 752, minWidth: 420, minHeight: 560,
    show: false, backgroundColor: '#f3f6fb',
    webPreferences: {
      nodeIntegration: false, nodeIntegrationInSubFrames: false, contextIsolation: true,
      sandbox: true, webSecurity: true, webviewTag: false, devTools: false,
      allowRunningInsecureContent: false, navigateOnDragDrop: false
    }
  });
  win.webContents.setWindowOpenHandler(() => ({ action: 'deny' }));
  win.webContents.on('will-navigate', event => event.preventDefault());
  win.webContents.on('will-attach-webview', event => event.preventDefault());
  win.once('ready-to-show', () => win.show());
  win.once('closed', () => { win = null; });
  win.loadURL(origin + 'index.html');
});
app.on('window-all-closed', () => app.quit());

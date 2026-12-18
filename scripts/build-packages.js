'use strict';

const fs = require('node:fs');
const path = require('node:path');
const { execFileSync } = require('node:child_process');
const { createHash } = require('node:crypto');
const { root, nativeDir, icoFile, compile, ensureDesktop } = require('./build-native');
const { stagePeerRuntime } = require('./peer-runtime');
const pkg = require('../package.json');

const dist = path.join(root, 'dist');
const winZip = 'WaterTube-Remote-Win64-Portable.zip';
const liteZip = 'WaterTube-Remote-Win64-Lite.zip';
const setup = 'WaterTube-Remote-Win64-Setup.exe';
const serverZip = 'WaterTube-Server-Standalone.zip';
const webZip = 'WaterTube-Remote-Web.zip';

function zipFolder(src, output) {
  // Windows bsdtar writes forward slashes, so Linux can unpack deploy/ directly.
  execFileSync('tar.exe', ['-a', '-cf', output, '-C', src, ...fs.readdirSync(src)], {
    stdio: 'inherit', windowsHide: true
  });
}

function copy(src, dest) {
  fs.mkdirSync(path.dirname(dest), { recursive: true });
  fs.copyFileSync(src, dest);
}

const { fontFiles } = require('./controller-assets');
function stageFonts(dest) {
  for (const name of fontFiles) copy(path.join(root, 'public', name), path.join(dest, name));
}

function stageWeb(dest) {
  stageFonts(dest);
  for (const item of ['index.html', 'styles.css', 'manifest.webmanifest', 'js/app.js', 'js/native-peer.js']) {
    copy(path.join(root, 'public', item), path.join(dest, item));
  }
  copy(path.join(root, 'icon.svg'), path.join(dest, 'icon.svg'));
}

function stageServer(dest) {
  for (const item of [
    'server/signaling-server.js', 'server/ice-servers.js', 'server/tiny-ws.js',
    'deploy/install-server.sh', 'deploy/install-nat.sh', 'deploy/SETUP.md', 'deploy/compose.yaml', 'deploy/Caddyfile',
    'README.md', 'DESIGN.md', 'PRODUCT.md', 'icon.svg'
  ]) {
    copy(path.join(root, item), path.join(dest, item));
  }
  stageWeb(path.join(dest, 'public'));
  const serverCommand = 'node server/signaling-server.js';
  fs.writeFileSync(path.join(dest, 'package.json'), JSON.stringify({
    name: 'watertube-server', version: pkg.version, private: true,
    scripts: { start: serverCommand, server: serverCommand }, engines: pkg.engines
  }, null, 2) + '\n');
  fs.writeFileSync(path.join(dest, 'start.sh'),
    '#!/bin/sh\nset -eu\ncd "$(dirname "$0")"\nexec node server/signaling-server.js\n');
}

function packageWindows(stage) {
  const payload = path.join(stage, 'portable');
  const desktop = ensureDesktop(true);
  // A clean stage prevents developer settings, downloads and credentials leaking into release builds.
  copy(desktop, path.join(payload, 'WaterTubeRemote.exe'));
  copy(icoFile, path.join(payload, 'assets', 'icon.ico'));
  for (const item of ['README.md', 'DESIGN.md', 'PRODUCT.md', 'deploy/SETUP.md', 'icon.svg']) {
    copy(path.join(root, item), path.join(payload, item));
  }
  stagePeerRuntime(payload);
  // The same binary, runtime and notices ship in both editions. Only the
  // offline package embeds font files. Lite resolves installed fonts locally.
  copy(path.join(root, 'public', 'fonts', 'LICENSE.txt'), path.join(payload, 'fonts', 'LICENSE.txt'));
  zipFolder(payload, path.join(stage, liteZip));
  stageFonts(payload);
  zipFolder(payload, path.join(stage, winZip));

  const manifest = path.join(stage, 'installed-files.txt');
  const files = fs.readdirSync(payload, { recursive: true })
    .filter(item => fs.statSync(path.join(payload, item)).isFile());
  fs.writeFileSync(manifest, files.join('\n') + '\n');
  const installerSource = ['SetupInstaller.cs', 'AppFonts.cs', 'Ink.cs', 'PopupMenu.cs'].map(name => path.join(nativeDir, name));
  const commonFlags = [
    '/target:winexe', '/win32icon:' + icoFile,
    '/r:System.IO.Compression.dll', '/r:System.IO.Compression.FileSystem.dll', '/r:Microsoft.CSharp.dll'
  ];
  // Keep uninstall separate from the portable payload, with an exact list of owned files.
  const remover = path.join(stage, 'Uninstall.exe');
  compile(remover, installerSource, [
    ...commonFlags, '/main:WaterTubeSetup.Uninstaller', '/resource:' + manifest + ',InstalledFiles'
  ]);
  compile(path.join(stage, setup), installerSource, [
    ...commonFlags, '/main:WaterTubeSetup.Program',
    '/resource:' + path.join(stage, winZip) + ',Payload.zip', '/resource:' + remover + ',Uninstall.exe'
  ]);
}

function buildAll() {
  fs.mkdirSync(dist, { recursive: true });
  const stage = fs.mkdtempSync(path.join(dist, '.package-'));
  try {
    packageWindows(stage);
    const server = path.join(stage, 'server');
    stageServer(server);
    zipFolder(server, path.join(stage, serverZip));
    const web = path.join(stage, 'web');
    stageWeb(web);
    zipFolder(web, path.join(stage, webZip));

    const sums = [];
    for (const name of [setup, winZip, liteZip, webZip, serverZip]) {
      const file = path.join(stage, name);
      sums.push(createHash('sha256').update(fs.readFileSync(file)).digest('hex') + '  ' + name);
      copy(file, path.join(dist, name));
      console.log('[pack] ' + name + ' (' + (fs.statSync(file).size / 1024).toFixed(1) + ' KB)');
    }
    fs.writeFileSync(path.join(dist, 'SHA256SUMS.txt'), sums.join('\n') + '\n');
  } finally {
    const resolved = fs.realpathSync(stage);
    if (path.dirname(resolved) === fs.realpathSync(dist) && path.basename(resolved).startsWith('.package-')) {
      fs.rmSync(resolved, { recursive: true, force: true });
    }
  }
}

if (process.argv[2] === '--stage-server' || process.argv[2] === '--stage-web') {
  if (!process.argv[3]) throw new Error('Provide a destination for staging');
  const target = path.resolve(process.argv[3]);
  if (fs.existsSync(target)) throw new Error('Staging directory must be new');
  if (process.argv[2] === '--stage-web') stageWeb(target);
  else stageServer(target);
} else {
  buildAll();
}

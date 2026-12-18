'use strict';

// Verify exactly what ships. This test never installs the program, registers
// shortcuts, opens the interactive desktop or uses a real connection profile.
const assert = require('node:assert/strict');
const { execFileSync } = require('node:child_process');
const { createHash } = require('node:crypto');
const fs = require('node:fs');
const os = require('node:os');
const path = require('node:path');

const dist = path.resolve(__dirname, '..', 'dist');
const archive = path.join(dist, 'WaterTube-Remote-Win64-Portable.zip');
const setup = path.join(dist, 'WaterTube-Remote-Win64-Setup.exe');
const lite = path.join(dist, 'WaterTube-Remote-Win64-Lite.zip');

function withoutFonts(expected) {
  const result = { ...expected };
  for (const weight of ['Regular', 'Bold']) {
    const name = 'fonts/HarmonyOS_Sans_SC_' + weight + '.ttf';
    assert(Object.hasOwn(result, name), 'Offline package needs ' + name);
    delete result[name];
  }
  return result;
}
const sha256 = bytes => createHash('sha256').update(bytes).digest('hex');

function packageFiles(dir) {
  const files = {};
  for (const relative of fs.readdirSync(dir, { recursive: true })) {
    const file = path.join(dir, relative);
    const stat = fs.lstatSync(file);
    assert(!stat.isSymbolicLink(), 'Unexpected package link: ' + relative);
    if (stat.isDirectory()) continue;
    assert(stat.isFile());
    files[relative.split(path.sep).join('/')] = sha256(fs.readFileSync(file));
  }
  return files;
}

function checkPreviews(dir) {
  const layouts = {
    normal: [840, 544], dark: [840, 544], compact: [736, 484], devices: [840, 544],
    network: [840, 544], settings: [840, 544], full: [1920, 1080],
      stream: [612, 414], 'stream-join': [612, 414]
  };
  const images = new Set();
  for (const [name, dimensions] of Object.entries(layouts)) {
    const bytes = fs.readFileSync(path.join(dir, 'preview-' + name + '.png'));
    assert.equal(bytes.subarray(0, 16).toString('hex'), '89504e470d0a1a0a0000000d49484452');
    assert.deepEqual([bytes.readUInt32BE(16), bytes.readUInt32BE(20)], dimensions, name);
    assert(bytes.length > 4096 && bytes.subarray(-8).toString('hex') === '49454e44ae426082', name);
    images.add(sha256(bytes));
  }
  assert.equal(images.size, Object.keys(layouts).length, 'Distinct screens rendered identically');
}

function checkInstallerFailures(dir, run, expected) {
  const collision = path.join(dir, 'Path collision');
  fs.mkdirSync(path.join(collision, 'WaterTubeRemote.exe'), { recursive: true });
  assert.throws(() => run(setup, ['--extract-only', '--dir=' + collision]), { status: 1 });
  assert.deepEqual(fs.readdirSync(collision), ['WaterTubeRemote.exe'], 'Partial extraction after a path conflict');

  const target = path.join(dir, 'Upgrade fixture');
  fs.mkdirSync(path.join(target, 'data'), { recursive: true });
  for (const name of ['WaterTubeRemote.exe', 'datachannel.dll', 'README.md', 'Uninstall.exe', 'data/user.txt']) {
    fs.writeFileSync(path.join(target, name), 'original ' + name);
  }
  const original = packageFiles(target);
  // Invoke only the shipped file installation routine. Never run registration or shortcut creation.
  const upgrade = (locked = '') => run('powershell.exe', ['-NoProfile', '-NonInteractive', '-Command', `
    $ErrorActionPreference = 'Stop'
    $assembly = [Reflection.Assembly]::LoadFrom($env:WT_TEST_SETUP)
    $install = $assembly.GetType('WaterTubeSetup.Program').GetMethod('InstallFiles', [Reflection.BindingFlags]'NonPublic,Static')
    if ($env:WT_TEST_LOCK) {
      $lock = [IO.File]::Open((Join-Path $PWD.Path $env:WT_TEST_LOCK), 'Open', 'Read', 'None')
    }
    try {
      if (!$install.Invoke($null, @($PWD.Path, $false))) { throw 'Expected an upgrade' }
      if ($lock) { throw 'Overwrote locked file' }
      $hasFaces = $assembly.GetType('WaterTubeDesktop.AppFonts').GetMethod('HasInstalledFaces', [Reflection.BindingFlags]'NonPublic,Static')
      Write-Output $hasFaces.Invoke($null, @())
    } catch {
      $reason = $_.Exception.GetBaseException()
      if (!$lock -or $reason -isnot [IO.IOException] -or !$reason.Message.Contains($env:WT_TEST_LOCK)) { throw }
    } finally {
      if ($lock) { $lock.Dispose() }
    }
  `], target, { WT_TEST_SETUP: setup, WT_TEST_LOCK: locked });
  for (const locked of ['README.md', 'WaterTubeRemote.exe', 'Uninstall.exe']) {
    upgrade(locked);
    assert.deepEqual(packageFiles(target), original, 'Partial upgrade with locked ' + locked);
  }
  const systemFonts = upgrade().toString().trim();
  assert.match(systemFonts, /^(True|False)$/);
  const result = packageFiles(target);
  assert.notEqual(result['Uninstall.exe'], original['Uninstall.exe']);
  assert.equal(fs.readFileSync(path.join(target, 'Uninstall.exe')).subarray(0, 2).toString(), 'MZ');
  delete result['Uninstall.exe'];
  const deployed = systemFonts === 'True' ? withoutFonts(expected) : expected;
  assert.deepEqual(result, { ...deployed, 'data/user.txt': original['data/user.txt'] });
  console.log('[packaged-desktop] Installed font reuse: ' + systemFonts);
}

function verify(dir) {
  const installed = path.join(dir, 'Extracted desktop');
  const previews = path.join(dir, 'Preview output');
  const profile = path.join(dir, 'Empty profile');
  // Leave USERPROFILE intact. Windows input methods may start an independent
  // helper for any WinForms window if they encounter a new Windows profile.
  const env = { ...process.env, TEMP: dir, TMP: dir,
    LOCALAPPDATA: path.join(profile, 'Local'), APPDATA: path.join(profile, 'Roaming') };
  fs.mkdirSync(env.LOCALAPPDATA, { recursive: true });
  fs.mkdirSync(env.APPDATA, { recursive: true });
  const run = (exe, args, cwd = dir, extraEnv) => execFileSync(exe, args, {
    cwd, env: { ...env, ...extraEnv }, windowsHide: true, stdio: 'pipe', timeout: 45000, maxBuffer: 32 * 1024 * 1024
  });

  // Fail closed on old binaries that would otherwise ignore these switches.
  const installer = fs.readFileSync(setup);
  for (const arg of ['--extract-only', '--dir=']) {
    assert(installer.includes(Buffer.from(arg, 'utf16le')), 'Unsupported installer: ' + arg);
  }
  const entries = run('tar.exe', ['-tf', archive]).toString('utf8').split(/\r?\n/)
    .filter(name => name && !name.endsWith('/'));
  const expected = {};
  for (const name of entries) {
    assert(/^[a-zA-Z0-9][a-zA-Z0-9._/-]*$/.test(name) && !name.includes('..'));
    assert(!Object.hasOwn(expected, name), 'Duplicate portable entry: ' + name);
    expected[name] = sha256(run('tar.exe', ['-xOf', archive, name]));
  }
  for (const name of ['WaterTubeRemote.exe', 'datachannel.dll', 'assets/icon.ico', 'licenses/libdatachannel/LICENSE']) {
    assert(Object.hasOwn(expected, name), 'Missing dependency: ' + name);
  }
  assert(!entries.some(name => /(^|\/)(data\/|desktop-config\.json|server-profile\.json|uninstall\.exe)/i.test(name)));
  run(setup, ['--extract-only', '--dir=' + installed]);
  assert.deepEqual(packageFiles(installed), expected, 'Installer and portable ZIP differ');
  checkInstallerFailures(dir, run, expected);

  const desktop = path.join(installed, 'WaterTubeRemote.exe');
  const binary = fs.readFileSync(desktop);
  for (const arg of ['--self-test', '--render-preview=']) {
    assert(binary.includes(Buffer.from(arg, 'utf16le')), 'Unsupported desktop: ' + arg);
  }
  run(desktop, ['--self-test'], installed);
  run(desktop, ['--render-preview=' + previews], installed);
  checkPreviews(previews);

  const lean = path.join(dir, 'Lite desktop');
  const litePreviews = path.join(dir, 'Lite previews');
  fs.mkdirSync(lean);
  assert(fs.statSync(lite).size < fs.statSync(archive).size / 3, 'Lite ZIP unexpectedly large');
  run('tar.exe', ['-xf', lite, '-C', lean]);
  const liteFiles = withoutFonts(expected);
  assert.deepEqual(packageFiles(lean), liteFiles, 'Lite should differ only by the two font files');
  const liteExe = path.join(lean, 'WaterTubeRemote.exe');
  run(liteExe, ['--self-test'], lean);
  run(liteExe, ['--render-preview=' + litePreviews], lean);
  checkPreviews(litePreviews);
  assert.deepEqual(packageFiles(lean), liteFiles, 'Lite wrote to the application directory');
  console.log('[packaged-desktop] Lite archive, identical binaries, self-test and nine previews passed');
  assert.deepEqual(packageFiles(installed), expected, 'Running previews changed the installation');
  assert(!fs.existsSync(path.join(installed, 'data')), 'Preview created an app data directory');
  for (const root of [env.LOCALAPPDATA, env.APPDATA]) {
    assert(!fs.existsSync(path.join(root, 'WaterTubeRemote')), 'Preview created a per-user app profile');
  }
  console.log('[packaged-desktop] ' + entries.length + ' matching files, upgrade checks, self-test, 9 offscreen previews, clean profile');
}

if (process.platform !== 'win32') {
  console.log('[packaged-desktop] Windows package check skipped on ' + process.platform);
} else {
  const parent = fs.realpathSync(os.tmpdir());
  const dir = fs.mkdtempSync(path.join(parent, 'watertube-package-'));
  try { verify(dir); }
  finally {
    const resolved = fs.realpathSync(dir);
    if (resolved === dir && path.dirname(resolved) === parent && path.basename(resolved).startsWith('watertube-package-')) {
      fs.rmSync(resolved, { recursive: true, force: true, maxRetries: 4 });
    }
  }
}

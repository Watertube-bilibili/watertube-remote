'use strict';

// Uses the Android SDK command-line tools directly. No dependency installation,
// browser server, remote code or signing credentials in the source tree.
const fs = require('node:fs');
const os = require('node:os');
const path = require('node:path');
const { randomBytes } = require('node:crypto');
const { execFileSync } = require('node:child_process');
const { stageController } = require('./controller-assets');
const { version } = require('../package.json');

const root = path.resolve(__dirname, '..');
const android = path.join(root, 'android');
const dist = path.join(root, 'dist');
const sdk = process.env.ANDROID_HOME || process.env.ANDROID_SDK_ROOT;
if (!sdk) throw new Error('Set ANDROID_HOME to the Android SDK root.');
const javaBin = process.env.JAVA_HOME ? path.join(process.env.JAVA_HOME, 'bin') : '';
const windows = process.platform === 'win32';
const exe = windows ? '.exe' : '';
const tools = path.join(sdk, 'build-tools', process.env.WT_ANDROID_TOOLS || '36.0.0');
const platform = path.join(sdk, 'platforms', 'android-36', 'android.jar');
const java = path.join(javaBin, 'java' + exe);
const aapt = path.join(tools, 'aapt2' + exe);
const signer = path.join(tools, 'lib', 'apksigner.jar');
const testOnly = process.argv.includes('--test-key');
const parent = fs.realpathSync(os.tmpdir());
const dir = fs.mkdtempSync(path.join(parent, 'wt-android-'));

function run(bin, args, extra = {}) {
  return execFileSync(bin, args, { windowsHide: true, stdio: 'inherit', cwd: dir, ...extra });
}

function localPassword(file, create) {
  // The Windows development key survives rebuilds. DPAPI ties its password to
  // this Windows login. CI can instead supply an existing signing keystore.
  const env = { ...process.env, WT_PASSWORD_BLOB: file };
  const ps = script => run('powershell.exe', ['-NoProfile', '-NonInteractive', '-Command',
    "$ErrorActionPreference='Stop'; Add-Type -AssemblyName System.Security; " + script],
    { env, stdio: ['ignore', 'pipe', 'inherit'], encoding: 'utf8' });
  if (create) {
    env.WT_PASSWORD = randomBytes(32).toString('hex');
    ps('$bytes = [Text.Encoding]::UTF8.GetBytes($env:WT_PASSWORD); ' +
       '[IO.File]::WriteAllBytes($env:WT_PASSWORD_BLOB,[Security.Cryptography.ProtectedData]::Protect($bytes,$null,"CurrentUser"))');
    return env.WT_PASSWORD;
  }
  return ps('$bytes = [IO.File]::ReadAllBytes($env:WT_PASSWORD_BLOB); ' +
            '[Text.Encoding]::UTF8.GetString([Security.Cryptography.ProtectedData]::Unprotect($bytes,$null,"CurrentUser"))').trim();
}

function signingKey() {
  let keystore = testOnly ? null : process.env.WT_ANDROID_KEYSTORE;
  let password = testOnly ? null : process.env.WT_ANDROID_STOREPASS;
  const alias = !testOnly && process.env.WT_ANDROID_ALIAS || 'watertube';
  if (keystore) {
    keystore = path.resolve(keystore);
    if (!password || !fs.existsSync(keystore)) throw new Error('Signing credentials incomplete.');
  } else {
    if (!windows && !testOnly) throw new Error('Set WT_ANDROID_KEYSTORE and WT_ANDROID_STOREPASS or use --test-key.');
    const vault = testOnly ? dir : path.join(os.homedir(), '.watertube-remote', 'signing');
    fs.mkdirSync(vault, { recursive: true, mode: 0o700 });
    keystore = path.join(vault, 'android.p12');
    const create = !fs.existsSync(keystore);
    password = testOnly ? randomBytes(32).toString('hex') : localPassword(path.join(vault, 'android.dpapi'), create);
    if (create) {
      run(path.join(javaBin, 'keytool' + exe), [
        '-genkeypair', '-keystore', keystore, '-storetype', 'PKCS12',
        '-alias', alias, '-keyalg', 'RSA', '-keysize', '3072', '-validity', '10000',
        '-storepass:env', 'WT_ANDROID_STOREPASS', '-dname', 'CN=WaterTube Remote'
      ], { env: { ...process.env, WT_ANDROID_STOREPASS: password } });
    }
  }
  return { keystore, password, alias };
}

function build() {
  const pin = stageController(path.join(dir, 'assets', 'public'));
  const res = path.join(dir, 'res');
  fs.cpSync(path.join(android, 'res'), res, { recursive: true });
  if (pin) {
    fs.mkdirSync(path.join(res, 'raw'), { recursive: true });
    fs.writeFileSync(path.join(res, 'raw', 'controller_cert.pem'), pin.pem + '\n');
    const policy = path.join(res, 'xml', 'network_security_config.xml');
    const domain = [
      '    <domain-config cleartextTrafficPermitted="false">',
      '        <domain includeSubdomains="false">' + pin.host + '</domain>',
      '        <trust-anchors><certificates src="@raw/controller_cert" /></trust-anchors>',
      '        <pin-set><pin digest="SHA-256">' + pin.spki + '</pin></pin-set>',
      '    </domain-config>'
    ].join('\n');
    fs.writeFileSync(policy, fs.readFileSync(policy, 'utf8')
      .replace('</network-security-config>', domain + '\n</network-security-config>'));
  }
  const manifest = fs.readFileSync(path.join(android, 'AndroidManifest.xml'), 'utf8');
  const code = version.split('.').reduce((sum, n) => sum * 100 + Number(n), 0);
  const suffix = testOnly ? '.test' : pin ? '.privateclient' : '';
  fs.writeFileSync(path.join(dir, 'AndroidManifest.xml'), manifest
    .replace('package="com.watertube.remote"', 'package="com.watertube.remote' + suffix + '"')
    .replace(/android:versionCode="\d+"/, 'android:versionCode="' + code + '"')
    .replace(/android:versionName="[^"]+"/, 'android:versionName="' + version + '"'));
  fs.mkdirSync(path.join(dir, 'classes'));
  fs.mkdirSync(path.join(dir, 'dex'));
  run(aapt, ['compile', '--dir', 'res', '-o', 'res.zip']);
  run(aapt, ['link', '-o', 'payload.apk', '-I', platform, '--manifest', 'AndroidManifest.xml', 'res.zip']);
  const sources = path.join(android, 'java', 'com', 'watertube', 'remote');
  const units = ['MainActivity', 'LanActivity', 'LanLink', 'LanProtocol', 'LanRenderer', 'LanSound', 'LanPad', 'LanGamepad', 'LanController'];
  run(path.join(javaBin, 'javac' + exe), ['--release', '11', '-encoding', 'UTF-8', '-cp', platform, '-d', 'classes',
    ...units.map(name => path.join(sources, name + '.java'))]);
  const classes = fs.readdirSync(path.join(dir, 'classes'), { recursive: true })
    .filter(name => name.endsWith('.class')).map(name => path.join('classes', name));
  run(java, ['-cp', path.join(tools, 'lib', 'd8.jar'), 'com.android.tools.r8.D8',
    '--min-api', '26', '--lib', platform, '--output', 'dex', ...classes]);
  if (windows) {
    run('powershell.exe', ['-NoProfile', '-NonInteractive', '-Command',
      "$ErrorActionPreference='Stop'; Add-Type -AssemblyName System.IO.Compression.FileSystem; " +
      "$apk=[IO.Compression.ZipFile]::Open((Resolve-Path 'payload.apk'), 'Update'); " +
      // Some Windows aapt2 builds write backslashes under assets/. Android
      // AssetManager always looks up these ZIP members using forward slashes.
      "try { [void][IO.Compression.ZipFileExtensions]::CreateEntryFromFile($apk, (Resolve-Path 'dex/classes.dex'), 'classes.dex'); " +
      "$base=(Resolve-Path '.').Path; foreach($file in Get-ChildItem -LiteralPath 'assets' -Recurse -File) { " +
      "$entry=$file.FullName.Substring($base.Length+1).Replace('\\','/'); " +
      "[void][IO.Compression.ZipFileExtensions]::CreateEntryFromFile($apk,$file.FullName,$entry) } " +
      "} finally { $apk.Dispose() }"]);
  } else {
    run('zip', ['-qj', 'payload.apk', 'dex/classes.dex']);
    run('zip', ['-qr', 'payload.apk', 'assets']);
  }
  run(path.join(tools, 'zipalign' + exe), ['-f', '4', 'payload.apk', 'aligned.apk']);
  const key = signingKey();
  run(java, ['-jar', signer, 'sign', '--ks', key.keystore, '--ks-key-alias', key.alias,
    '--ks-pass', 'env:WT_ANDROID_STOREPASS', '--key-pass', 'env:WT_ANDROID_KEYPASS',
    '--out', 'signed.apk', 'aligned.apk'], {
    env: { ...process.env, WT_ANDROID_STOREPASS: key.password, WT_ANDROID_KEYPASS: !testOnly && process.env.WT_ANDROID_KEYPASS || key.password }
  });
  run(path.join(tools, 'zipalign' + exe), ['-c', '4', 'signed.apk']);
  run(java, ['-jar', signer, 'verify', '--verbose', '--print-certs', 'signed.apk']);
  fs.mkdirSync(dist, { recursive: true });
  const tag = testOnly ? '-Test' : pin ? '-Private' : '';
  const target = path.join(dist, 'WaterTube-Remote-Android' + tag + '.apk');
  fs.copyFileSync(path.join(dir, 'signed.apk'), target);
  console.log('[android] ' + target);
}

try { build(); }
finally {
  const resolved = fs.realpathSync(dir);
  if (path.dirname(resolved) === parent && path.basename(resolved).startsWith('wt-android-')) {
    fs.rmSync(resolved, { recursive: true, force: true, maxRetries: 3 });
  }
}

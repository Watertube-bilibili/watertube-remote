'use strict';

// Optional, requires JDK 11+ and the Windows C# tools. The isolated JVM
// receiver and C# sender are both restricted to a loopback test transport.
const fs = require('node:fs');
const path = require('node:path');
const assert = require('node:assert/strict');
const { execFileSync, spawn } = require('node:child_process');
const { once } = require('node:events');
const { compile, nativeDir, root } = require('../scripts/build-native');

async function run(dir) {
  const java = name => process.env.JAVA_HOME ? path.join(process.env.JAVA_HOME, 'bin', name + '.exe') : name;
  const android = path.join(root, 'android', 'java', 'com', 'watertube', 'remote');
  const source = fs.readFileSync(path.join(android, 'LanProtocol.java'), 'utf8');
  const start = source.indexOf('        InetAddress bindAddress()');
  const stop = source.indexOf('\n        }', start);
  assert(start > 0 && stop > start);
  const testCopy = path.join(dir, 'LanProtocol.java');
  fs.writeFileSync(testCopy, source.slice(0, start) +
    '        InetAddress bindAddress() { return remote.isLoopbackAddress() ? remote : null;' + source.slice(stop));
  const options = { windowsHide: true, cwd: dir };
  execFileSync(java('javac'), ['--release', '11', '-encoding', 'UTF-8', '-d', dir,
    testCopy, path.join(android, 'LanLink.java'), path.join(android, 'LanController.java'),
    path.resolve(__dirname, 'AndroidPadChecks.java'), path.resolve(__dirname, 'android-stream.java')],
  { ...options, stdio: 'inherit', timeout: 60000 });

  execFileSync(java('java'), ['-cp', dir, 'com.watertube.remote.AndroidPadChecks'],
    { ...options, stdio: 'inherit', timeout: 15000 });
  const exe = path.join(dir, 'AndroidStreamHost.exe');
  compile(exe, [...['LanFrames', 'LanRuns', 'LanWire', 'LanMedia', 'LanStream']
    .map(name => path.join(nativeDir, name + '.cs')), path.resolve(__dirname, 'android-stream.cs')],
  ['/target:exe', '/langversion:5', '/main:AndroidStreamHost', '/define:LAN_CHECKS', '/r:System.Security.dll']);

  for (const revision of ['2', '3']) {
    const host = spawn(exe, [revision], { ...options, stdio: ['ignore', 'pipe', 'inherit'], timeout: 60000 });
    const receiver = spawn(java('java'), ['-Djava.awt.headless=true', '-cp', dir, 'com.watertube.remote.AndroidStreamChecks', revision],
      { ...options, stdio: ['pipe', 'inherit', 'inherit'], timeout: 60000 });
    host.stdout.pipe(receiver.stdin);
    receiver.stdin.on('error', () => host.kill());
    const stopOther = other => code => { if (code !== 0 && other.exitCode === null) other.kill(); };
    host.once('exit', stopOther(receiver));
    receiver.once('exit', stopOther(host));
    const results = await Promise.all([once(host, 'exit'), once(receiver, 'exit')]);
    for (const [code] of results) assert.equal(code, 0, 'WTL' + revision + ' interoperability check failed');
  }
}

async function main() {
  if (process.platform !== 'win32') {
    console.log('[android-stream] Windows integration check skipped.');
    return;
  }
  const parent = fs.realpathSync(require('node:os').tmpdir());
  const dir = fs.mkdtempSync(path.join(parent, 'wt-android-interop-'));
  try { await run(dir); }
  finally {
    const actual = fs.realpathSync(dir);
    if (path.dirname(actual) === parent && path.basename(actual).startsWith('wt-android-interop-')) {
      fs.rmSync(actual, { recursive: true, force: true, maxRetries: 4 });
    }
  }
}
main().catch(error => { console.error(error); process.exitCode = 1; });

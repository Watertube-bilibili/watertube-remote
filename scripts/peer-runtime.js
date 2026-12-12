// Stage the official Windows build, including its complete set of license notices.
// The release asset's SHA-256 is pinned here so an untrusted cache is safe to reuse.
const { execFileSync } = require('node:child_process');
const { createHash } = require('node:crypto');
const fs = require('node:fs');
const os = require('node:os');
const path = require('node:path');

const tag = 'v0.25.0';
const name = `libdatachannel-${tag}-windows-x64`;
const repository = 'https://github.com/paullouisageneau/libdatachannel';
const url = `${repository}/releases/download/${tag}/${name}.zip`;
const zipSha = '9b7b0bc1446af329290adccde2bc17034991b09ec23321e64115ac8fd9330e52';
const dllSha = '2c80edaf1900e09d62a8cc71c5495f91c2a2b4606565a49b4c0c248ddf5bf2bc';

function hash(file) {
  if (!fs.existsSync(file)) return '';
  return createHash('sha256').update(fs.readFileSync(file)).digest('hex');
}

function stagePeerRuntime(destDir) {
  const cache = path.resolve(process.env.LOCALAPPDATA || os.tmpdir(), 'WaterTubeRemote', 'Cache');
  const archive = path.join(cache, name + '.zip');
  const dll = path.join(destDir, 'datachannel.dll');
  const notices = path.join(destDir, 'licenses', 'libdatachannel');
  const licenses = ['libjuice.txt', 'libsrtp.txt', 'OpenSSL.txt', 'usrsctp.txt'];
  const installed = hash(dll) === dllSha;
  if (installed && ['LICENSE', 'SOURCE.txt', ...licenses].every(f => fs.existsSync(path.join(notices, f)))) {
    return dll;
  }

  fs.mkdirSync(cache, { recursive: true });
  const temp = fs.mkdtempSync(path.join(cache, 'stage-'));
  try {
    const zip = path.join(temp, name + '.zip');
    if (fs.existsSync(archive)) fs.copyFileSync(archive, zip);
    if (hash(zip) !== zipSha) {
      console.log(`[peer] Fetching ${name}.zip from the upstream GitHub release`);
      execFileSync('curl.exe', [
        '--disable', '--fail', '--silent', '--show-error', '--location', '--proto', '=https',
        '--retry', '2', '--max-time', '120', '--output', zip, url
      ], { stdio: 'inherit', windowsHide: true });
      if (hash(zip) !== zipSha) throw new Error('libdatachannel ZIP SHA-256 mismatch');
      fs.copyFileSync(zip, archive);
    }
    execFileSync('tar.exe', ['-xf', zip, '-C', temp], { windowsHide: true });
    const root = path.join(temp, name);
    const binary = path.join(root, 'bin', 'datachannel.dll');
    if (hash(binary) !== dllSha) throw new Error('libdatachannel DLL SHA-256 mismatch');
    fs.mkdirSync(notices, { recursive: true });
    fs.copyFileSync(path.join(root, 'LICENSE'), path.join(notices, 'LICENSE'));
    for (const f of licenses) {
      fs.copyFileSync(path.join(root, 'share', 'licenses', f), path.join(notices, f));
    }
    fs.writeFileSync(path.join(notices, 'SOURCE.txt'), [
      `libdatachannel ${tag} (MPL 2.0), unmodified upstream binary`,
      url, `Source code and dependency revisions: ${repository}/tree/${tag}`,
      `Source archive including submodules: ${repository}/releases/download/${tag}/libdatachannel-${tag}.zip`,
      `datachannel.dll SHA-256: ${dllSha}`, ''
    ].join('\r\n'));
    if (!installed) fs.copyFileSync(binary, dll);
    return dll;
  } finally {
    if (path.dirname(temp) === cache && path.basename(temp).startsWith('stage-')) {
      fs.rmSync(temp, { recursive: true, force: true });
    }
  }
}

module.exports = { stagePeerRuntime };

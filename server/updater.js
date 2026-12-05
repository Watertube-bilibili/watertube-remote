const fs = require('fs');
const path = require('path');
const crypto = require('crypto');
const { spawn } = require('child_process');
const { pipeline } = require('stream/promises');
const { Readable } = require('stream');

const DEFAULT_FEED_URL = 'https://api.github.com/repos/Watertube-bilibili/watertube-remote/releases/latest';

function readPackageVersion(rootDir) {
  try {
    const pkg = JSON.parse(fs.readFileSync(path.join(rootDir, 'package.json'), 'utf8'));
    return String(pkg.version || '1.1.0').replace(/^v/i, '');
  } catch {
    return '1.1.0';
  }
}

function parseSemver(v) {
  const m = String(v || '').trim().replace(/^v/i, '').match(/^(\d+)\.(\d+)\.(\d+)/);
  if (!m) return [0, 0, 0];
  return [Number(m[1]), Number(m[2]), Number(m[3])];
}

function compareSemver(a, b) {
  const pa = parseSemver(a);
  const pb = parseSemver(b);
  for (let i = 0; i < 3; i++) {
    if (pa[i] !== pb[i]) return pa[i] - pb[i];
  }
  return 0;
}

function pickAssetForPlatform(assets, platform = process.platform) {
  const list = Array.isArray(assets) ? assets : [];
  if (list.length === 0) return null;

  let patterns = [];
  if (platform === 'win32') {
    patterns = [/Win64-Setup\.exe$/i, /Setup.*\.exe$/i, /Win64-Portable\.zip$/i, /\.exe$/i];
  } else if (platform === 'darwin') {
    patterns = [/macOS-Portable\.zip$/i, /\.dmg$/i, /mac.*\.zip$/i];
  } else {
    patterns = [/Linux-Portable\.zip$/i, /\.AppImage$/i, /linux.*\.zip$/i];
  }

  for (const re of patterns) {
    const found = list.find((a) => a && a.name && re.test(a.name) && a.browser_download_url);
    if (found) return found;
  }
  return list.find((a) => a && a.name && a.browser_download_url) || null;
}

class AutoUpdater {
  constructor(options = {}) {
    this.rootDir = options.rootDir || path.resolve(__dirname, '..');
    this.dataDir = path.join(this.rootDir, 'data');
    this.updatesDir = path.join(this.dataDir, 'updates');
    this.prefsPath = path.join(this.dataDir, 'updater-prefs.json');
    this.feedUrl = options.feedUrl || process.env.WATERTUBE_UPDATE_URL || DEFAULT_FEED_URL;
    this.platform = options.platform || process.platform;
    this.onExit = typeof options.onExit === 'function' ? options.onExit : null;

    this.currentVersion = options.currentVersion || readPackageVersion(this.rootDir);
    this.prefs = this._loadPrefs();
    this._assetUrl = '';
    this._downloadingPromise = null;

    this.status = {
      state: 'idle', // 'idle' | 'checking' | 'up-to-date' | 'available' | 'downloading' | 'ready' | 'error'
      currentVersion: this.currentVersion,
      latestVersion: this.currentVersion,
      releaseNotes: '',
      releaseUrl: 'https://github.com/Watertube-bilibili/watertube-remote/releases',
      assetName: '',
      assetSize: 0,
      downloadedBytes: 0,
      progressPct: 0,
      sha256: '',
      downloadedPath: '',
      checkedAt: null,
      error: null
    };
  }

  _loadPrefs() {
    const defaults = { autoCheck: true, autoDownload: false };
    try {
      if (fs.existsSync(this.prefsPath)) {
        const parsed = JSON.parse(fs.readFileSync(this.prefsPath, 'utf8'));
        return {
          autoCheck: parsed.autoCheck !== undefined ? Boolean(parsed.autoCheck) : true,
          autoDownload: Boolean(parsed.autoDownload)
        };
      }
    } catch {}
    return defaults;
  }

  _savePrefs() {
    try {
      fs.mkdirSync(this.dataDir, { recursive: true });
      fs.writeFileSync(this.prefsPath, JSON.stringify(this.prefs, null, 2), 'utf8');
    } catch {}
  }

  setPrefs(next) {
    if (next && typeof next === 'object') {
      if (next.autoCheck !== undefined) this.prefs.autoCheck = Boolean(next.autoCheck);
      if (next.autoDownload !== undefined) this.prefs.autoDownload = Boolean(next.autoDownload);
      this._savePrefs();
    }
    return this.getStatus();
  }

  getStatus() {
    return {
      ok: true,
      ...this.status,
      prefs: { ...this.prefs }
    };
  }

  async checkForUpdate(opts = {}) {
    if (this.status.state === 'downloading') {
      return this.getStatus();
    }
    this.status.state = 'checking';
    this.status.error = null;

    try {
      const feedUrl = opts.feedUrl || this.feedUrl;
      const res = await fetch(feedUrl, {
        headers: {
          'User-Agent': `WaterTube-Remote/${this.currentVersion}`,
          Accept: 'application/vnd.github+json'
        }
      });
      if (!res.ok) {
        throw new Error(`检查更新失败（HTTP ${res.status}）`);
      }
      const release = await res.json();
      const tag = String(release.tag_name || release.version || '').replace(/^v/i, '');
      const picked = pickAssetForPlatform(release.assets, this.platform);

      this.status.checkedAt = new Date().toISOString();
      this.status.latestVersion = tag || this.currentVersion;
      this.status.releaseNotes = String(release.body || '').slice(0, 2000);
      this.status.releaseUrl = String(release.html_url || this.status.releaseUrl);
      this.status.assetName = picked ? picked.name : '';
      this.status.assetSize = picked ? Number(picked.size || 0) : 0;
      this._assetUrl = picked ? picked.browser_download_url : '';

      if (tag && compareSemver(tag, this.currentVersion) > 0 && this._assetUrl) {
        const expectedPath = path.join(this.updatesDir, this.status.assetName);
        if (this.status.downloadedPath === expectedPath && fs.existsSync(expectedPath) && this.status.sha256) {
          this.status.state = 'ready';
          this.status.progressPct = 100;
        } else {
          this.status.state = 'available';
          this.status.downloadedBytes = 0;
          this.status.progressPct = 0;
          this.status.sha256 = '';
          this.status.downloadedPath = '';
          if (this.prefs.autoDownload) {
            this.downloadUpdate().catch(() => {});
          }
        }
      } else {
        this.status.state = 'up-to-date';
        this.status.progressPct = 0;
      }
    } catch (err) {
      this.status.checkedAt = new Date().toISOString();
      this.status.state = 'error';
      this.status.error = err.message;
    }
    return this.getStatus();
  }

  async downloadUpdate() {
    if (this._downloadingPromise) return this._downloadingPromise;
    if (!this._assetUrl || !this.status.assetName) {
      await this.checkForUpdate();
      if (!this._assetUrl) {
        return this.getStatus();
      }
    }

    this._downloadingPromise = (async () => {
      this.status.state = 'downloading';
      this.status.error = null;
      this.status.downloadedBytes = 0;
      this.status.progressPct = 0;
      this.status.sha256 = '';

      fs.mkdirSync(this.updatesDir, { recursive: true });
      const safeName = path.basename(this.status.assetName);
      const partPath = path.join(this.updatesDir, `${safeName}.part`);
      const finalPath = path.join(this.updatesDir, safeName);

      try {
        const res = await fetch(this._assetUrl, {
          redirect: 'follow',
          headers: { 'User-Agent': `WaterTube-Remote/${this.currentVersion}` }
        });
        if (!res.ok || !res.body) {
          throw new Error(`下载更新失败（HTTP ${res.status}）`);
        }

        const total = Number(res.headers.get('content-length') || this.status.assetSize || 0);
        this.status.assetSize = total;
        const hash = crypto.createHash('sha256');
        const ws = fs.createWriteStream(partPath);
        const nodeReadable = Readable.fromWeb(res.body);

        nodeReadable.on('data', (chunk) => {
          hash.update(chunk);
          this.status.downloadedBytes += chunk.length;
          if (total > 0) {
            this.status.progressPct = Math.min(100, Math.round((this.status.downloadedBytes / total) * 100));
          }
        });

        await pipeline(nodeReadable, ws);
        if (fs.existsSync(finalPath)) fs.unlinkSync(finalPath);
        fs.renameSync(partPath, finalPath);

        this.status.sha256 = hash.digest('hex');
        this.status.downloadedPath = finalPath;
        this.status.progressPct = 100;
        this.status.state = 'ready';
      } catch (err) {
        try { if (fs.existsSync(partPath)) fs.unlinkSync(partPath); } catch {}
        this.status.state = 'error';
        this.status.error = err.message;
      } finally {
        this._downloadingPromise = null;
      }
      return this.getStatus();
    })();

    return this._downloadingPromise;
  }

  applyUpdate(opts = {}) {
    if (opts.activeSession) {
      return {
        ok: false,
        error: '当前有远控会话进行中，请先断开后再应用更新，绝不强行打断'
      };
    }
    const pkgPath = this.status.downloadedPath;
    if (!pkgPath || !fs.existsSync(pkgPath) || this.status.state !== 'ready') {
      return {
        ok: false,
        error: '尚未下载完成安装包'
      };
    }

    const allowExit = opts.allowExit !== false;

    if (this.platform === 'win32' && pkgPath.toLowerCase().endsWith('.exe')) {
      const targetDir = this.rootDir;
      const launcherExe = path.join(targetDir, 'WaterTubeRemote.exe');
      const restartCmd = fs.existsSync(launcherExe) ? ` & start "" "${launcherExe}"` : '';
      const cmdLine = `ping -n 2 127.0.0.1 >nul & "${pkgPath}" --silent --dir="${targetDir}"${restartCmd}`;
      const child = spawn('cmd.exe', ['/c', cmdLine], {
        detached: true,
        windowsHide: true,
        stdio: 'ignore'
      });
      child.unref();

      if (allowExit) {
        setTimeout(() => {
          if (this.onExit) this.onExit();
          process.exit(0);
        }, 350);
      }

      return {
        ok: true,
        installing: true,
        targetDir,
        downloadedPath: pkgPath,
        message: '正在后台静默覆盖更新并重启 WaterTube Remote…'
      };
    }

    return {
      ok: true,
      installing: false,
      downloadedPath: pkgPath,
      message: `便携包已下载就绪：${pkgPath}`
    };
  }
}

module.exports = {
  AutoUpdater,
  compareSemver,
  pickAssetForPlatform,
  readPackageVersion
};

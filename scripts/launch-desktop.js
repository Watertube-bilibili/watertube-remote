'use strict';

const { spawn } = require('node:child_process');
const { ensureDesktop, nativeDir } = require('./build-native');

const child = spawn(ensureDesktop(), process.argv.slice(2), { cwd: nativeDir, stdio: 'inherit' });
child.once('error', err => {
  console.error('水管远控启动失败', err.message);
  process.exitCode = 1;
});
child.once('exit', code => { process.exitCode = code ?? 1; });

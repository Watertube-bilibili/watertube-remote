const fs = require('fs');
const path = require('path');
const { execFileSync } = require('child_process');

const root = path.resolve(__dirname, '..');
const publicDir = path.join(root, 'public');
const assetsDir = path.join(root, 'assets');
const nativeDir = path.join(root, 'native');

fs.mkdirSync(publicDir, { recursive: true });
fs.mkdirSync(assetsDir, { recursive: true });
fs.mkdirSync(nativeDir, { recursive: true });

// 1. Copy root icon.svg -> public/icon.svg
const rootIcon = path.join(root, 'icon.svg');
const publicIcon = path.join(publicDir, 'icon.svg');
if (fs.existsSync(rootIcon)) {
  fs.copyFileSync(rootIcon, publicIcon);
  console.log('[build-native] Copied icon.svg -> public/icon.svg');
}

// 2. Compile WaterTubeHost.cs -> WaterTubeHost.exe via built-in .NET csc.exe
const cscPaths = [
  'C:\\Windows\\Microsoft.NET\\Framework64\\v4.0.30319\\csc.exe',
  'C:\\Windows\\Microsoft.NET\\Framework\\v4.0.30319\\csc.exe'
];
const csc = cscPaths.find((p) => fs.existsSync(p));
if (!csc) {
  throw new Error('Could not find .NET Framework csc.exe compiler.');
}

const csFile = path.join(nativeDir, 'WaterTubeHost.cs');
const exeFile = path.join(nativeDir, 'WaterTubeHost.exe');
console.log('[build-native] Compiling WaterTubeHost.cs ...');
execFileSync(
  csc,
  [
    '/nologo',
    '/optimize+',
    '/target:exe',
    '/r:System.dll',
    '/r:System.Drawing.dll',
    '/r:System.Windows.Forms.dll',
    '/r:System.Web.Extensions.dll',
    `/out:${exeFile}`,
    csFile
  ],
  { stdio: 'inherit' }
);

// 3. Generate compact 64x64 assets/icon.ico via PowerShell + System.Drawing if missing
const icoFile = path.join(assetsDir, 'icon.ico');
if (!fs.existsSync(icoFile)) {
  const psScript = `
Add-Type -AssemblyName System.Drawing
$bmp = New-Object System.Drawing.Bitmap(64, 64)
$g = [System.Drawing.Graphics]::FromImage($bmp)
$g.SmoothingMode = [System.Drawing.Drawing2D.SmoothingMode]::AntiAlias
$g.Clear([System.Drawing.Color]::Transparent)
$bgBrush = New-Object System.Drawing.SolidBrush([System.Drawing.Color]::FromArgb(16, 22, 20))
$g.FillRectangle($bgBrush, 4, 4, 56, 56)
$green = New-Object System.Drawing.SolidBrush([System.Drawing.Color]::FromArgb(14, 218, 48))
$blackPen = New-Object System.Drawing.Pen([System.Drawing.Color]::Black, 3)
$g.FillRectangle($green, 12, 34, 40, 12)
$g.DrawRectangle($blackPen, 14, 36, 36, 8)
$g.FillRectangle($green, 18, 46, 28, 14)
$g.DrawRectangle($blackPen, 20, 46, 24, 14)
$white = New-Object System.Drawing.SolidBrush([System.Drawing.Color]::White)
$g.FillRectangle($white, 16, 10, 32, 22)
$dark = New-Object System.Drawing.SolidBrush([System.Drawing.Color]::FromArgb(13, 23, 18))
$g.FillRectangle($dark, 19, 13, 26, 16)
$hIcon = $bmp.GetHicon()
$icon = [System.Drawing.Icon]::FromHandle($hIcon)
$fs = [System.IO.File]::OpenWrite('${icoFile.replace(/\\/g, '\\\\')}')
$icon.Save($fs)
$fs.Close()
$g.Dispose(); $bmp.Dispose()
`;
  execFileSync('powershell.exe', ['-NoProfile', '-Command', psScript], { stdio: 'inherit' });
  console.log('[build-native] Generated assets/icon.ico');
}

const exeStats = fs.statSync(exeFile);
console.log(`[build-native] Ready: WaterTubeHost.exe (${(exeStats.size / 1024).toFixed(1)} KB)`);

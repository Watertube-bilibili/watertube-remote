'use strict';

const fs = require('node:fs');
const os = require('node:os');
const path = require('node:path');
const { execFileSync } = require('node:child_process');
const { version } = require('../package.json');
const { stagePeerRuntime } = require('./peer-runtime');

const root = path.resolve(__dirname, '..');
const nativeDir = path.join(root, 'native');
const desktopExe = path.join(nativeDir, 'WaterTubeRemote.exe');
const icoFile = path.join(nativeDir, 'assets', 'icon.ico');
const rootIcon = path.join(root, 'icon.svg');
const framework = path.join(process.env.SystemRoot || 'C:\\Windows', 'Microsoft.NET', 'Framework64', 'v4.0.30319');

function needsBuild(output, sources) {
  if (!fs.existsSync(output)) return true;
  const time = fs.statSync(output).mtimeMs;
  return sources.some(src => fs.statSync(src).mtimeMs > time);
}

function compile(output, sources, flags = []) {
  const compiler = path.join(framework, 'csc.exe');
  if (!fs.existsSync(compiler)) throw new Error('需要 Windows x64 与 .NET Framework 4.8。');
  if (!/^\d+\.\d+\.\d+$/.test(version)) throw new Error('Expected numeric desktop version');
  const temp = fs.mkdtempSync(path.join(os.tmpdir(), 'watertube-csc-'));
  const info = path.join(temp, 'Version.cs');
  try {
    fs.writeFileSync(info, [
      '[assembly: System.Reflection.AssemblyVersion("' + version + '.0")]',
      '[assembly: System.Reflection.AssemblyFileVersion("' + version + '.0")]',
      '[assembly: System.Reflection.AssemblyProduct("WaterTube Remote")]'
    ].join('\n'));
    console.log('[build] ' + path.basename(output) + ' v' + version);
    execFileSync(compiler, [
      '/nologo', '/optimize+', '/codepage:65001', '/platform:x64',
      '/r:System.dll', '/r:System.Core.dll', '/r:System.Drawing.dll', '/r:System.Windows.Forms.dll',
      ...flags, '/out:' + output, info, ...sources
    ], { stdio: 'inherit', windowsHide: true });
  } finally {
    fs.rmSync(info, { force: true });
    fs.rmdirSync(temp);
  }
}

// Render the project's SVG shapes offscreen with Windows' vector drawing APIs.
// PNG frames keep the cursor and pipe sharp in both the taskbar and Explorer.
function buildIcon() {
  if (!needsBuild(icoFile, [rootIcon, __filename])) return;
  fs.mkdirSync(path.dirname(icoFile), { recursive: true });
  const script = `
$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName PresentationCore, WindowsBase
[xml]$doc = Get-Content -Raw -LiteralPath $env:WT_ICON_SVG
$frames = foreach ($size in 16,24,32,48,64,128,256) {
  $visual = [System.Windows.Media.DrawingVisual]::new()
  $g = $visual.RenderOpen()
  $g.PushTransform([System.Windows.Media.ScaleTransform]::new($size/512.0,$size/512.0))
  foreach ($shape in $doc.svg.SelectNodes(".//*")) {
    if ($shape.LocalName -notin 'path','rect','circle','ellipse' -or $shape.ParentNode.LocalName -eq 'clipPath') { continue }
    $brush = $null
    if ($shape.fill -like 'url*') {
      $brush = [System.Windows.Media.LinearGradientBrush]::new([System.Windows.Media.Color]'#101614',[System.Windows.Media.Color]'#18241E',45.0)
    } elseif ($shape.fill -and $shape.fill -ne 'none') {
      $brush = [System.Windows.Media.Brush]$shape.fill
    }
    $pen = $null
    if ($shape.stroke) {
      $pen = [System.Windows.Media.Pen]::new([System.Windows.Media.Brush]$shape.stroke,[double]$shape.'stroke-width')
      $pen.StartLineCap = 'Round'
      $pen.EndLineCap = 'Round'
      $pen.LineJoin = 'Round'
    }
    $clipped = $shape.ParentNode.'clip-path' -eq 'url(#wtp1-sq-clip)'
    if ($clipped) { $g.PushClip([System.Windows.Media.RectangleGeometry]::new([System.Windows.Rect]::new(16,16,480,480),112,112)) }
    $opacity = if ($shape.'fill-opacity') { [double]$shape.'fill-opacity' } elseif ($shape.'stroke-opacity') { [double]$shape.'stroke-opacity' } else { 1.0 }
    $g.PushOpacity($opacity)
    if ($shape.LocalName -eq 'rect') {
      $g.DrawRoundedRectangle($brush,$pen,[System.Windows.Rect]::new($shape.x,$shape.y,$shape.width,$shape.height),[double]$shape.rx,[double]$shape.rx)
    } elseif ($shape.LocalName -eq 'path') {
      $g.DrawGeometry($brush,$pen,[System.Windows.Media.Geometry]::Parse($shape.d))
    } else {
      $rx = if ($shape.r) { $shape.r } else { $shape.rx }
      $ry = if ($shape.r) { $shape.r } else { $shape.ry }
      $g.DrawEllipse($brush,$pen,[System.Windows.Point]::new($shape.cx,$shape.cy),$rx,$ry)
    }
    $g.Pop()
    if ($clipped) { $g.Pop() }
  }
  $g.Pop()
  $g.Close()
  $bitmap = [System.Windows.Media.Imaging.RenderTargetBitmap]::new($size,$size,96,96,[System.Windows.Media.PixelFormats]::Pbgra32)
  $bitmap.Render($visual)
  $encoder = [System.Windows.Media.Imaging.PngBitmapEncoder]::new()
  $encoder.Frames.Add([System.Windows.Media.Imaging.BitmapFrame]::Create($bitmap))
  $bytes = [System.IO.MemoryStream]::new()
  $encoder.Save($bytes)
  [PSCustomObject]@{ Size=$size; Data=$bytes.ToArray() }
  $bytes.Dispose()
}
$w = [System.IO.BinaryWriter]::new([System.IO.File]::Create($env:WT_ICON_ICO))
try {
  $w.Write([uint16]0); $w.Write([uint16]1); $w.Write([uint16]$frames.Count)
  $offset = 6 + 16 * $frames.Count
  foreach ($frame in $frames) {
    $w.Write([byte]($frame.Size % 256)); $w.Write([byte]($frame.Size % 256))
    $w.Write([uint16]0); $w.Write([uint16]1); $w.Write([uint16]32)
    $w.Write([uint32]$frame.Data.Length); $w.Write([uint32]$offset)
    $offset += $frame.Data.Length
  }
  foreach ($frame in $frames) { $w.Write([byte[]]$frame.Data) }
} finally { $w.Dispose() }
`;
  execFileSync('powershell.exe', ['-NoProfile', '-NonInteractive', '-STA', '-Command', script], {
    stdio: 'inherit', windowsHide: true,
    env: { ...process.env, WT_ICON_SVG: rootIcon, WT_ICON_ICO: icoFile }
  });
}

function ensureDesktop(force = false) {
  if (process.platform !== 'win32') throw new Error('原生桌面端需要 Windows x64。独立信令服务请使用 npm run server。');
  const excluded = new Set(['SetupInstaller.cs']);
  const sources = fs.readdirSync(nativeDir)
    .filter(name => name.endsWith('.cs') && !excluded.has(name))
    .sort().map(name => path.join(nativeDir, name));
  buildIcon();
  // Also checks the installed DLL digest, even when the app itself is up to date.
  const runtime = stagePeerRuntime(nativeDir);
  if (force || needsBuild(desktopExe, [
    ...sources, __filename, icoFile, runtime, require.resolve('./peer-runtime'), require.resolve('../package.json')
  ])) {
    compile(desktopExe, sources, [
      '/target:winexe', '/win32icon:' + icoFile, '/r:System.Web.Extensions.dll',
      '/r:System.Security.dll', '/r:System.Net.Http.dll'
    ]);
  }
  return desktopExe;
}

if (require.main === module) ensureDesktop(true);

module.exports = { root, nativeDir, icoFile, compile, ensureDesktop };

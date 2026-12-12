# 水管远控 · WaterTube Remote 1.3.0

从 Windows、Mac、Android 或浏览器连接一台有人确认的 Windows 电脑。Windows 主界面用 WinForms 实现，双击即可启动。默认关闭共享、远端键鼠、文件接收和接力。

[下载最新版本](https://github.com/Watertube-bilibili/watertube-remote/releases/latest) · [打开网页控制端](https://watertube-bilibili.github.io/watertube-remote/) · [部署信令和中转](deploy/SETUP.md)

## 选择版本

| 平台 | 发行文件 | 可以做什么 |
| --- | --- | --- |
| Windows 10 / 11 x64 | [安装程序](https://github.com/Watertube-bilibili/watertube-remote/releases/download/v1.3.0/WaterTube-Remote-Win64-Setup.exe) 或 [便携版](https://github.com/Watertube-bilibili/watertube-remote/releases/download/v1.3.0/WaterTube-Remote-Win64-Portable.zip) | 控制和被控、局域网发现、P2P、TURN、TCP 中转、文件接收、接力 |
| macOS 13+ | [Apple 芯片](https://github.com/Watertube-bilibili/watertube-remote/releases/download/v1.3.0/WaterTube-Remote-macOS-arm64.zip) 或 [Intel](https://github.com/Watertube-bilibili/watertube-remote/releases/download/v1.3.0/WaterTube-Remote-macOS-x64.zip) | 控制 Windows，支持手动配对、P2P 和 UDP TURN |
| Android 8.0+ | [APK](https://github.com/Watertube-bilibili/watertube-remote/releases/download/v1.3.0/WaterTube-Remote-Android.apk) | 控制 Windows，建议使用新版 Android System WebView |
| Web | [在线使用](https://watertube-bilibili.github.io/watertube-remote/) 或 [静态文件](https://github.com/Watertube-bilibili/watertube-remote/releases/download/v1.3.0/WaterTube-Remote-Web.zip) | 支持 WebRTC 数据通道的现代浏览器，控制 Windows |
| 自建服务 | [服务端 ZIP](https://github.com/Watertube-bilibili/watertube-remote/releases/download/v1.3.0/WaterTube-Server-Standalone.zip) | Node.js 20+，含信令、可选 TCP 中转和部署脚本 |

Windows 需要 .NET Framework 4.8 和 [Visual C++ x64 运行库](https://aka.ms/vs/17/release/vc_redist.x64.exe)。便携版请完整解压再运行 `WaterTubeRemote.exe`。Windows 应用未做代码签名。Mac 包没有 Apple Developer ID 签名或公证，系统可能限制首次运行。Android 包已签名。可对照发行页 `SHA256SUMS.txt` 检查下载内容。

**从 1.2 升级**　请让两端和自建服务器同时升级到 1.3。旧的远程 `ws://` 地址和旧版控制权限不会自动生效。此次发布面向 Windows x64，不提供 Win7 包。公开下载不含共享服务器账号、地址或令牌。

## 第一次连接

1. 在被控 Windows 电脑上打开「设置」。默认仅允许看屏幕。如需操作电脑，勾选「允许操作键盘和鼠标」。文件接收和接力分别授权。
2. 返回「远程连接」，点「开启共享」。设备码是 9 位，临时密码是 6 位。同一局域网里的另一台 Windows 电脑可以从「在线设备」双击填入设备码。
3. 在控制端发起连接。被控电脑核对请求和权限，点「允许本次连接」后才开始发送桌面。设备名可由对方填写，请通过可信渠道核实对方身份。
4. 点「断开连接」即可结束本次会话。若不想再收到新请求，请再点「关闭共享」或退出应用。

**跨网使用设备码**　两端填写同一可信信令服务的 WSS 地址与访问令牌，详见[部署说明](deploy/SETUP.md)。需要自签名证书时，Windows 支持填写完整的 SHA-256 指纹。公网版浏览器需要浏览器认可的证书。

**不用域名或信令**　先开启 Windows 共享。在网页、Android 或 Mac 上点「手动配对」，输入密码并生成邀请。将整段 `WT1.` 邀请交给 Windows 端，在顶部「网页配对」生成应答，再将应答粘回控制端。3 分钟内完成交换。邀请和应答含网络地址，请私下传递。此路径使用 Cloudflare STUN 尝试直连，不支持 TCP 中转。

## 常用操作

- **免密码**　首页「密码选项」可选「仅下次免密码」或「始终免密码」。对方将密码框留空。一次免密码只在成功允许后消耗，拒绝不消耗，重启后失效。首页「启用密码」或「设置」可随时恢复。免密仍需本机逐次确认。
- **看清小字**　悬浮工具栏里选「画质 → 不限制」。按原始分辨率使用 JPEG 质量 100，目标 144 FPS。JPEG 仍有损，帧率取决于采集、编码、网络和解码。仍保留单帧大小和待确认帧数上限。
- **网络慢**　看工具栏上的实际路径、往返时间、帧率和带宽。Windows 间 TCP 中转默认 540P、目标 20 FPS。可在「网络」勾选「连接时优先使用 TCP 中转」。服务器需提供这项功能。UDP TURN 需要单独部署。
- **发文件**　Windows 控制端可发送单个不超过 1 GiB 的文件。接收方在「设置」打开收件目录。重名文件不会被覆盖，未传完的临时文件在正常断开时清理。
- **快捷键**　主窗口 `Ctrl+L` 聚焦设备码，`F11` 切换全屏。Windows 会话中 `Ctrl+Shift+V` 切换仅查看，不会提升对方授予的权限。

## 开发和验证

Windows 上使用 Node.js 22+、Git for Windows、系统 PowerShell 和 .NET Framework 4.8。首次构建会从上游获取指定版本的 libdatachannel 并核验 ZIP 和 DLL 的 SHA-256。许可和源代码链接随 Windows 包提供。

```powershell
npm run pack
npm test
npm run test:peer
npm start
```

`npm test` 在 Windows 上先检查已有安装包，再测试协议、直连、授权、合成画面、文件写入、中转和断线。测试使用隔离目录和本机回环地址。另有使用 `@roamhq/wrtc@0.10.0` 的可选跨实现测试，安装该开发依赖并设置 `NODE_PATH` 后运行 `npm run test:browser`。

```powershell
npm start -- --self-test
npm start -- --check-server
```

`--check-server` 使用本机保存的地址、证书指纹和令牌，完成一次信令登录和延迟检查。退出码 0 表示成功，2 表示没有设置服务器，3 表示连接、认证或应答失败。该命令不会开启共享。

[Android 构建](android/README.md) · [macOS 构建](macos/README.md) · [连接与权限设计](DESIGN.md) · [版本范围](PRODUCT.md)

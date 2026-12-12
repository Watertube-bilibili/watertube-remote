# 水管远控 macOS 控制端

支持 macOS 13 及以上版本。Apple 芯片选择 arm64，Intel 芯片选择 x64。用系统归档实用工具解压 ZIP，把 `WaterTube Remote.app` 放入“应用程序”文件夹。跨平台构建的包没有 Apple Developer ID 签名和公证，系统可能限制首次打开。使用前请核对来源及发布页的 SHA-256。

应用内置本地控制界面和独立的 Chromium 运行时。它不启动本地网页服务，不加载旧版 Swift 助手，也不在 Mac 上获取屏幕录制或辅助功能权限。连接流程支持服务器 WSS 加令牌和手动配对，目标 Windows 设备必须确认。WebRTC 支持直连或服务器配置的 TURN。Windows 专用的 TCP 中继不适用于本客户端。

## 构建两种架构

需要 Node.js 20+、Python 3.9+ 和 curl。在项目根目录执行以下命令。

```sh
python3 macos/package-client.py
```

程序从 Electron 官方 GitHub Release 获取固定版本的运行时并比对 SHA-256，随后验证 ZIP 完整性、执行权限、符号链接及 Mach-O 架构。可通过 `WT_ELECTRON_CACHE` 指定运行时缓存目录。`--arch arm64` 或 `--arch x64` 只构建指定架构。

通用版输出 `dist/WaterTube-Remote-macOS-arm64.zip` 和 `dist/WaterTube-Remote-macOS-x64.zip`。在 macOS 上也可以运行 `bash macos/build-macos-app.sh`，使用本机的 codesign 添加并验证临时签名，同时生成独立的信令服务端包。临时签名不具备 Developer ID 公证。

## 私人服务器版

若要固定自有 NAT 服务器，构建前同时设置 `WT_CONTROLLER_WSS` 和 `WT_CONTROLLER_CERT`。例如前者设为 `wss://192.0.2.10:40767/ws`，后者指向包含匹配 IP SAN 的有效自签名叶证书文件。客户端只向指定的 WSS 地址发送信令，逐项验证证书指纹、签名、有效期和 IP。构建时不使用私钥或访问令牌。

文件名带 `-Private` 的 ZIP 包含服务器地址和证书指纹，请勿公开发布。服务器换证后需要重建私人版。

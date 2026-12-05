# WaterTube Remote

极简轻量级（零依赖 `< 500 KB`，无需 Electron）WebRTC P2P 远程控制电脑工具，采用 **Apple iOS 27 液态玻璃（Liquid Glass）** 界面，支持桌面 App-Mode 主被控一体 + 手机/电脑网页免安装控制。

## 核心特性
- **超小体积**：零 `node_modules`，不打包 Electron；原生 Win32 桥接助手 `WaterTubeHost.exe` 仅约 `20 KB`。
- **P2P 低延迟串流与 UU 同款悬浮控制球**：
  - 实时显示 P2P / TURN 状态、延迟（ms）、帧率（FPS）、实时码率（Mbps）。
  - 画质档位支持 **不限制**（悬停提示：“让画质自己飞，不限制”，自动解除分辨率/帧率/码率上限）、`原画`、`1080P`、`720P`、`540P`；帧率支持 `30 / 60 / 144 FPS`。
  - 多屏切换、观看模式（`Ctrl+Shift+V` 仅看防误触）、画笔/激光笔屏幕批注、`Ctrl + 滚轮` 缩放、本地热键防串键（`Ctrl+Shift+V/F/S/B`）。
  - 防窥隐私遮罩（物理屏黑屏提示，按 `Esc` 或 `Ctrl+Alt+P` 随时恢复）与被控端静音。
- **自建服务器与穿透诊断**：支持本地内置信令或自定义 `ws://` / `wss://` 信令 + `Token`、自定义 `STUN / TURN` 与实时打洞诊断。
- **移动触控 & 运维工具箱**：触控板/直触模式、可拖拽 WASD 虚拟云键位、P2P 双向文件拖拽传输、远程 PowerShell 终端、TCP 端口映射与局域网自动发现 / WOL 唤醒。

## 快速使用

```powershell
# 1. 编译原生 Win32 助手（仅首次需要，需 Windows 内置 .NET Framework）
npm run build

# 2. 启动桌面客户端（自动开启本机信令与 Edge/Chrome App-Mode 窗口）
npm start

# 3. 仅部署自建公网信令服务器（可运行在任意 Node.js 服务器上）
PORT=8787 SIGNAL_TOKEN=mysecret npm run server

# 3b. 雨云 / Ubuntu VPS 一键部署信令 + Coturn TURN 中继（弱网/对称 NAT 兜底）：
sudo bash deploy/install-server.sh

# 4. 构建本地 Windows 安装包与绿色包（输出至 dist/）
npm run pack

# 5. 运行自动化验证
npm test
```

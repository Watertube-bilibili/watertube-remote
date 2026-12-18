# 水管远控 · WaterTube Remote 1.6.2

**Windows 1.6.2**　新增约 2.9 MiB 的轻量便携版。它与完整便携版共用同一份程序和 P2P 运行库，解压后约 7.1 MiB。安装程序会复用系统里的鸿蒙黑体。设备列表、网络和设置页等到第一次进入时才加载。其他平台继续使用 1.6.1。

从 Windows、Mac、Android 或浏览器连接一台有人确认的 Windows 电脑。Windows 主界面用 WinForms 实现，双击即可启动。默认关闭共享、远端键鼠、文件接收和接力。

[下载最新版本](https://github.com/Watertube-bilibili/watertube-remote/releases/latest) · [打开网页控制端](https://watertube-bilibili.github.io/watertube-remote/) · [部署信令和中转](deploy/SETUP.md)

## 选择版本

| 平台 | 发行文件 | 可以做什么 |
| --- | --- | --- |
| Windows 10 / 11 x64 | [轻量便携版](https://github.com/Watertube-bilibili/watertube-remote/releases/download/v1.6.2/WaterTube-Remote-Win64-Lite.zip) · [安装程序](https://github.com/Watertube-bilibili/watertube-remote/releases/download/v1.6.2/WaterTube-Remote-Win64-Setup.exe) · [完整便携版](https://github.com/Watertube-bilibili/watertube-remote/releases/download/v1.6.2/WaterTube-Remote-Win64-Portable.zip) | 控制和被控、局域网串流、局域网发现、P2P、TURN、TCP 中转、文件接收、接力 |
| macOS 13+ | [Apple 芯片](https://github.com/Watertube-bilibili/watertube-remote/releases/download/v1.6.1/WaterTube-Remote-macOS-arm64.zip) 或 [Intel](https://github.com/Watertube-bilibili/watertube-remote/releases/download/v1.6.1/WaterTube-Remote-macOS-x64.zip) | 控制 Windows，支持手动配对、P2P 和 UDP TURN |
| Android 8.0+ | [APK](https://github.com/Watertube-bilibili/watertube-remote/releases/download/v1.6.1/WaterTube-Remote-Android.apk) | 接收 Windows 游戏串流、常规控制，建议更新 Android System WebView |
| Web | [在线使用](https://watertube-bilibili.github.io/watertube-remote/) 或 [静态文件](https://github.com/Watertube-bilibili/watertube-remote/releases/download/v1.6.1/WaterTube-Remote-Web.zip) | 支持 WebRTC 数据通道的现代浏览器，控制 Windows |
| 自建服务 | [服务端 ZIP](https://github.com/Watertube-bilibili/watertube-remote/releases/download/v1.6.1/WaterTube-Server-Standalone.zip) | Node.js 20+，含信令、可选 TCP 中转和部署脚本 |

Windows 需要 .NET Framework 4.8 和 [Visual C++ x64 运行库](https://aka.ms/vs/17/release/vc_redist.x64.exe)。便携版请完整解压再运行 `WaterTubeRemote.exe`。Windows 应用未做代码签名。Mac 包没有 Apple Developer ID 签名或公证，系统可能限制首次运行。Android 包已签名。可对照发行页 `SHA256SUMS.txt` 检查下载内容。

**切换到轻量版**　先从托盘选择「退出水管远控」，把轻量包解压到新文件夹。需要保留本机设备码和设置时，将旧目录的 `data` 复制到新目录，在同一 Windows 账户中运行。覆盖旧版解压会留下原有的字体文件。

**从 1.2 升级**　请让两端和自建服务器同时升级到 1.3。旧的远程 `ws://` 地址和旧版控制权限不会自动生效。此次发布面向 Windows x64，不提供 Win7 包。公开下载不含共享服务器账号、地址或令牌。

## 局域网游戏串流

1. Windows 电脑关闭常规共享，点「局域网串流 → 发送画面」。选和接收端互通的网卡、游戏所在屏幕、分辨率上限、目标帧率和画质。玩手柄游戏时保留「支持手柄」，点「生成串流码」，将完整的 `WTL3-` 串流码私下交给接收端。连接 1.5 版客户端时取消勾选，生成 `WTL2-`。2 分钟有效，一次使用。
2. 安卓手机点首页顶部「局域网串流 · 连接游戏电脑」，粘贴串流码，点「连接电脑」。另一台 Windows 电脑可在「局域网串流 → 接收画面」粘贴，点「连接并观看」。
3. 电脑端在 30 秒内核对地址和屏幕。按需勾选「共享系统声音」「允许键鼠控制」「允许手柄」，再点「允许本次串流」。默认不允许操作电脑。控制范围包括整个桌面，通知与其他应用的声音也可能被传出。请仅授权给可信设备。
4. 电脑可以暂停、恢复、停止串流，也可以单独关闭声音、收回键鼠或手柄。暂停会清屏、停止声音并释放已按下的键。撤回的权限必须重新连接才能再授权。

**赛车游戏**　游戏电脑需有可用且签名通过校验的 ViGEmBus 和一个空闲的 Xbox 手柄槽。应用不会安装驱动。未检测到驱动时，手柄选项不可用，声音、画面和键鼠仍可用。建议连好串流再开游戏，在游戏里选择 Xbox 手柄，核对 LT 刹车、RT 油门的绑定。

**手机手柄**　横屏时左侧红色 LT 和右侧绿色 RT 各自显示百分比。按住中间约 50%，往上滑加力，往下滑减力，松手归零。点工具栏「手柄」切到「直按扳机」，按下立刻 100%，松手为零。蓝牙或 USB 手柄先连到手机，在「手柄 → 实体手柄按键映射」里选择来源和目标即可互换，随时可以还原。

**手机键鼠**　获准键鼠控制后，点「键鼠」隐藏屏幕手柄。左手按 WASD，右手在空白区域滑动转向，左右键、空格等支持多点操作。「直触」用于点选和拖动桌面。也可接外置键鼠，用「锁鼠」控制视角，手机返回键释放指针。轻点帧率区域收起工具栏。应用进入后台会断开串流。详见 [Android 操作说明](https://github.com/Watertube-bilibili/watertube-remote/blob/v1.6.1/android/README.md)。

**在 Windows 上玩**　获准手柄后点「手柄关」启用本机第一只可用的 XInput 手柄。工具栏可以静音、切换只看或控制、切换绝对定位或相对移动。F11 全屏，Esc 还原。键鼠仅在画面获得焦点时生效。相对模式按窗口内移动的距离转向，指针到边缘时需要移回。游戏若只接受专用设备、原始输入或更高权限输入，普通模拟键鼠可能无效。

**网络与帧率**　两端须在同一可信 IPv4 子网，访客网络隔离会阻断连接。无需账号、局域网发现、信令或云中转。生成串流码才会临时监听所选局域网地址，Windows 可能询问网络权限。优先使用有线千兆网络，手机可用信号好的 5 GHz 或 6 GHz Wi-Fi。

默认 1080p、120 FPS、均衡，帧率可选 30、60、90、120、144、165、240。画质调节会改变 JPEG 压缩质量，分辨率按所选上限处理。接收端分别显示接收解码和窗口绘制帧率。静止时只保留心跳。实际显示还取决于游戏、主机刷新、采集、网络、客户端与屏幕，120 FPS 需要两端都有相应能力。卡顿时先试「流畅」，再试 1080p 60 FPS 或 720p。

串流协议、分区变化检测、无损行程编码、流控和交互在本项目中独立实现，未引入 Moonlight、Sunshine 或其他第三方串流引擎。使用 Windows 自带 GDI、WIC、GDI+ JPEG、WASAPI、.NET Framework 和 TLS，以及 Android 平台的图像、音频、输入和网络接口。常规远控仍采用 WebRTC。新版 Windows 可接收 1.4.0 的 `WTL1-` 仅画面串流。WTL2 支持 1.5 及以上版本，使用手柄请将两端都升级到 1.6.0。

## 鸿蒙黑体

本软件使用 HarmonyOS Sans SC，字体版权归华为及相应权利人所有。常规和粗体文件随软件按原样分发，受[字体许可](https://github.com/Watertube-bilibili/watertube-remote/blob/main/public/fonts/LICENSE.txt)约束。包内保留许可原文。

Windows 轻量便携版优先使用系统已有的鸿蒙黑体。缺少字体时回退到系统中文字体，不会联网下载。需要离线自带鸿蒙黑体时，请选完整便携版或安装程序。安装器检测到系统已有常规和粗体时会省去两份重复文件，缺少时默认仅为当前用户安装，并保留内置字体供回退。网页、Android 和 macOS 使用本地字体或随包字体。

## 第一次连接

1. 在被控 Windows 电脑上打开「设置」。默认仅允许看屏幕。如需操作电脑，勾选「允许操作键盘和鼠标」。文件接收和接力分别授权。
2. 返回「远程连接」，点「开启共享」。设备码是 9 位，临时密码是 6 位。使用同一局域网连接时，在两台 Windows 电脑的「网络」中勾选「启用局域网发现与连接」，然后在「在线设备」双击填入设备码。
3. 在控制端发起连接。被控电脑核对请求和权限，点「允许本次连接」后才开始发送桌面。设备名可由对方填写，请通过可信渠道核实对方身份。
4. 点「断开连接」即可结束本次会话。若不想再收到新请求，请再点「关闭共享」或退出应用。

**跨网使用设备码**　两端填写同一可信信令服务的 WSS 地址与访问令牌，详见[部署说明](deploy/SETUP.md)。需要自签名证书时，Windows 支持填写完整的 SHA-256 指纹。公网版浏览器需要浏览器认可的证书。

**局域网开关**　新装或从没有此设置的版本升级后，默认不监听 UDP 8788 和 TCP 8789。手动配对和服务器连接都可以独立使用。勾选局域网开关后会保存偏好并启动发现，开启共享时才接收局域网连接。取消勾选会停止两个监听。首次使用局域网或 P2P 时，Windows 仍可能提示联网权限。

**免账号手动配对**　先开启 Windows 共享。在网页、Android 或 Mac 上点「手动配对」，输入密码并生成邀请。将整段 `WT1.` 邀请交给 Windows 端，在顶部「网页配对」生成应答，再将应答粘回控制端。3 分钟内完成交换。邀请和应答含网络地址，请私下传递。此路径使用 Cloudflare STUN 尝试直连，不支持 TCP 中转。

## Windows 托盘与后台运行

主窗口默认在最小化或点关闭按钮时收进右下角系统托盘，也可以点击左侧「收起到托盘」。如果没看见水管图标，展开时钟旁的隐藏图标。收起主窗口会保留当前共享状态和已批准的会话。独立的远控画面窗口仍可正常使用。

- **打开窗口**　单击托盘图标、点击连接通知或再次运行程序。新请求仍须在主窗口确认，超时后自动失效。
- **暂停或停止**　右键单击图标可以暂停或继续当前共享、拒绝请求、断开会话或关闭共享。只断开会话仍可接收新请求。
- **彻底退出**　右键选择「退出水管远控」，或在「设置」点击「退出应用」。安装更新前请先退出。
- **更改习惯**　在「设置 → 应用偏好」分别调整最小化和关闭行为。关闭后台运行选项后，点主窗口关闭按钮就会退出。

## 从手机或网页操作

连接时需要对方在 Windows 设置中允许键鼠并确认本次请求。点画面上方的键盘图标，可在以下模式间切换。

| 模式 | 用法 |
| --- | --- |
| 手机输入 | 使用手机系统输入法。拼音选词完成后发送文字，也可粘贴文字。 |
| 电脑键盘 | 104 键布局，包含 F1–F12、方向键和数字小键盘。竖屏可横向滑动。点修饰键后再点目标键。 |
| 快捷键 | 一键发送常用的编辑、桌面和窗口操作。 |
| 实体键盘 | 点击画面后直接输入，按 Esc 释放键盘。部分系统保留快捷键请从快捷键面板发送。 |
| 游戏键位 | 支持多指按键，可添加、移动、删除和重置按键。 |

点触控图标切换直触或触控板。点按左击、长按右击、双指滚动或捏合缩放。仅查看时也能在本地放大画面。切到仅查看或移开输入焦点时，客户端会释放已按下的键。

## 常用操作

- **免密码**　首页「密码选项」可选「仅下次免密码」或「始终免密码」。对方将密码框留空。一次免密码只在成功允许后消耗，拒绝不消耗，重启后失效。首页「启用密码」或「设置」可随时恢复。免密仍需本机逐次确认。
- **看清小字**　悬浮工具栏里选「画质 → 不限制」。按原始分辨率使用 JPEG 质量 100，目标 144 FPS。JPEG 仍有损，帧率取决于采集、编码、网络和解码。仍保留单帧大小和待确认帧数上限。
- **网络慢**　看工具栏上的实际路径、往返时间、帧率和带宽。Windows 间 TCP 中转默认 540P、目标 20 FPS。可在「网络」勾选「连接时优先使用 TCP 中转」。服务器需提供这项功能。UDP TURN 需要单独部署。
- **发文件**　经对方授权可发送单个不超过 1 GiB 的文件。网页、Mac 和 Android 的发送入口需要已允许键鼠、允许文件且退出仅查看模式。Windows 发送大文件时，可点工具栏上的「取消」停止发送。显示「等回执」时文件已提交，请等对方确认。超过 60 秒没有进展会释放传输。等待回执超时时，先核对对方是否已收到。接收方在「设置」打开收件目录。重名文件不会被覆盖，未传完的临时文件在正常断开时清理。
- **快捷键**　主窗口 `Ctrl+L` 聚焦设备码，`F11` 切换全屏。Windows 会话中 `Ctrl+Shift+V` 切换仅查看，不会提升对方授予的权限。
- **暂停共享**　Windows 被控端可暂时停止画面、键鼠与文件接收。对方会看到暂停提示，点击「继续」恢复画面。传输中的文件需要重新发送。
- **查看细节**　Windows 查看器用 Ctrl 加滚轮以鼠标位置为中心放大，中键拖动平移。「调控」可切换屏幕、调整帧率、置顶或恢复适应窗口。双方都升级到 1.3.3 后，切屏会忽略上一块屏幕迟到的画面。旧主机没有切屏序号，操作前请先核对画面。

## 水管命令行

在主窗口按 Ctrl+K，或在远程窗口按 Ctrl+Shift+K。输入 help 查看内置命令，按上下方向键回看本次窗口中的命令。

| 输入 | 作用 |
| --- | --- |
| status、devices、ping、version | 查看本机共享状态、在线设备、信令延迟和当前版本 |
| stats、screen 2 | 查看线路、往返时间、帧率目标和当前屏幕，或切到第二块屏幕 |
| quality 720p、quality unlimited、fps 45 | 调整画质和帧率目标 |
| zoom 150、fit、top、fullscreen | 调整远程窗口缩放、置顶和全屏 |
| view on、view off、disconnect | 切换仅查看或断开，不能越过对方的授权 |

水管命令行仅识别列出的应用命令。设置中的 CMD 和 PowerShell 在本机启动，作为被控端共享时不可从这里打开。没有开放远端后台执行任意系统命令的接口。

## 升级和设置恢复

升级遇到文件占用时，先退出仍在运行的旧版，再重新安装。配置文件损坏时，客户端会在原位置备份为 `desktop-config.json.<随机标识>.bak`，重建设备码，恢复默认权限。若文件被锁定或由更高版本创建，使用临时设备码，保留原文件。跨 Windows 账户复制后，如果原令牌无法解密，需要在「网络」重新填写。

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

[测试范围和发布检查](https://github.com/Watertube-bilibili/watertube-remote/blob/main/TESTING.md) · [Android 构建](https://github.com/Watertube-bilibili/watertube-remote/blob/v1.6.1/android/README.md) · [macOS 构建](https://github.com/Watertube-bilibili/watertube-remote/blob/v1.6.1/macos/README.md) · [连接与权限设计](DESIGN.md) · [版本范围](PRODUCT.md)

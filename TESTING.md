# 水管远控回归测试

## 在隔离目录里验收

Windows x64 环境需要 Node.js 22 或更新版本、.NET Framework 4.8、PowerShell 和 Git for Windows。以下命令使用构建结果，不会启动交互式安装器。先运行打包命令，避免拿旧的安装包做验收。

```powershell
npm run pack
npm test
npm run test:peer
```

浏览器互通测试还需要在开发目录中安装 `@roamhq/wrtc@0.10.0`，将 `NODE_PATH` 指向这个目录的 `node_modules`，再执行 `npm run test:browser`。检查是否打印了交换字节数以及手动配对结果。缺少依赖时这项会明确跳过。

## 场景和判断标准

| 场景 | 测试入口 | 通过条件 |
| --- | --- | --- |
| 临时密码、仅下次免密、始终免密、重新开启 | NativeUi、NativeConsent | 菜单关闭无异常，重启保留设置，拒绝不消耗单次机会，免密仍需逐次同意 |
| 主窗口抖动和列表刷新 | NativeUi | 121 个宽度下布局有效，60 次相同心跳不破坏选择和滚动位置 |
| 最小化、点关闭、重复启动、完全退出 | NativeTray | 连续 12 轮可还原，保留批准后的连接，关闭托盘选项仍能按正常窗口行为退出 |
| 启动、仅通过服务器共享、显式开启局域网 | NativeRequests、NativeNetwork | 默认不绑定局域网端口，开关连续切换 12 次后没有旧监听残留，局域网关闭不影响服务器连接 |
| 同一设备取消后重拨、认证超时、接力码错误 | NativeRequests、NativeNetwork | 迟到的旧请求不能占用新请求，超时可继续拨号，注册后同步最新密码状态 |
| 画面黑边、拖出窗口、焦点丢失、长按快捷键 | NativeViewer | 黑边按下不远传，跨边界释放有效，快捷键只切换一次，只读禁止操作 |
| 切屏和缩放 | NativeViewer、controller-ui、native-peer | 连续切屏遇到旧帧不会提前开放点击，异步解码不能覆盖新画面，工具栏在 20 组尺寸与缩放下保持可用 |
| 直接连接、中转、暂停、断线重连 | native-session、relay-transport、native-network、peer-transport | 未批准前无画面，暂停只发提示画面，断开清理资源，接收端卡住时限制待处理帧数 |
| 输入法、实体键盘、虚拟按键、触摸 | NativeFeatures、controller-ui、native-peer | 中文和辅助字符完整，取消或切换焦点不残留按键，多点手势不产生错误点击 |
| 文件权限、空文件、同名、乱序、中途取消、回执丢失 | NativeFeatures、NativeUploads、native-peer | 保留已有文件，异常数据不提交，释放超时任务，迟到回执不影响下一次传输 |
| 配置截断、锁定、较新版本和令牌失效 | NativeFeatures | 原始配置有备份或保留原位，权限使用安全默认值或原始有效配置，无法解密的令牌不会自动联网 |
| 安装器升级、目标文件锁定、解锁重试 | packaged-desktop | 覆盖受阻时旧文件不变，重试后与便携包匹配，个人数据不受影响，七种离屏预览尺寸正确 |
| 手动配对和跨实现传输 | browser-interop、manual-interop | 原生与 libwebrtc 交换带切屏序号的 700,000 字节分片，配对拒绝、等待本机同意和断开均有效 |

自动化用合成画面、模拟键鼠事件和临时目录。手动复测时使用自己的两台设备，连接完成后再共享。先拒绝一次，再允许一次。切换显示器时等候新画面，检查暂停、继续和断开。两端升级到 1.3.3 才能识别网络中延迟的旧屏幕帧。旧版主机没有这项标记。

## 发布检查

按 [Android](android/README.md) 与 [macOS](macos/README.md) 的说明构建通用包。保留 Android 构建日志中的签名校验结果。使用 Python 3.12 运行下列命令，目标必须是独立的公开发布目录。

```powershell
python scripts/verify-release.py dist/v1.3.3
```

脚本按固定清单检查七个公开文件，核对程序版本、安装器内嵌 ZIP、运行库摘要、Android 资源路径、两种 Mac 架构、网页资源和服务端源码。通过后生成 `SHA256SUMS.txt`。上传时仅选择该目录内的八个文件。发布后再次对照 GitHub 的文件大小、SHA-256 和标签所指提交。

## 仍需实机覆盖

- Windows 的托盘图标折叠、通知策略、真实多显示器热插拔，安装向导的快捷方式和卸载注册。
- Android 真机的 WebView、软键盘、横竖屏、文件选择器，以及两种 Mac 处理器上的首次启动与权限提示。
- 不同运营商和 NAT 下的连接成功率，真实公网 TURN、长时间弱网和多人并发。回环测试无法据此推算云主机并发上限。
- 自动化没有向真实桌面注入键鼠或采集用户屏幕。

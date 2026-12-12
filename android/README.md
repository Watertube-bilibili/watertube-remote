# 水管远控 Android 控制端

Android 8.0 或更新系统可以安装 APK，建议先更新 Android System WebView。应用从安装包读取控制界面，仅声明网络权限。它能控制对方已授权的 Windows 桌面，不提供手机被控功能。

打开应用，输入服务器的 WSS 地址和令牌，再填写 Windows 端的设备码及临时密码。若对方主动免密，可留空密码。对方确认后才建立会话。也可使用手动配对。数据通道使用 WebRTC，跨网直连失败时可使用服务器配置的 TURN。Windows 专用的 TCP 中继不适用于本客户端。

## 从源代码构建

在项目根目录运行。需要 Node.js 20+、JDK 17+、Android SDK Platform 36 和 Build Tools 36.0.0。将 ANDROID_HOME 指向 SDK 根目录，将 JAVA_HOME 指向 JDK 根目录。Linux 和 macOS 另需 zip 命令。

```sh
node scripts/build-android.js
```

Windows 首次构建时在用户主目录的 `.watertube-remote/signing` 下生成 android.p12，随机口令由当前 Windows 账户的 DPAPI 保护，保存在 android.dpapi。保留这两个文件和对应用户配置才能复用本地签名。跨机器构建请提供独立保管的签名文件和以下环境变量。

- `WT_ANDROID_KEYSTORE` 指向签名文件。
- `WT_ANDROID_STOREPASS` 是文件口令。
- `WT_ANDROID_ALIAS` 默认为 watertube。`WT_ANDROID_KEYPASS` 默认为文件口令。

构建程序会验证 ZIP 对齐与 APK 签名，输出 `dist/WaterTube-Remote-Android.apk`。在任意平台仅做编译测试可以使用 `node scripts/build-android.js --test-key`，生成独立包名、临时签名的测试版。不要用测试签名发布更新。

## 私人服务器版

构建前同时设置 `WT_CONTROLLER_WSS` 和 `WT_CONTROLLER_CERT`。前者是形如 `wss://192.0.2.10:40767/ws` 的标准 IPv4 地址，后者指向该服务器带相同 IP SAN 的有效自签名叶证书公钥文件。不要提供私钥或令牌。

产物 `dist/WaterTube-Remote-Android-Private.apk` 的应用包名与通用版不同，内含服务器地址和公开证书。证书信任限定在本应用的指定 IP，并校验公钥摘要。只向受信任的使用者分发。服务器换证后需要重建私人版。若设备 WebView 不接受应用的私有证书策略，请改用手动配对或带公共信任证书的服务器。

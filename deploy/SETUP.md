# 水管远控 · 信令服务部署

使用设备码跨网连接时，两端连接同一台可信的信令服务器。服务器验证令牌和设备密码，并转发 WebRTC 协商信息。Windows 之间直连失败时，可使用 TURN 或 TCP 中转。浏览器、Android 和 Mac 控制端支持 WebRTC 直连及配置好的 UDP TURN，暂不支持 Windows 专用的 TCP 中转。所有方式都需要在被控电脑确认本次连接。

| VPS 的网络条件 | 部署方式 | 桌面端信令地址示例 |
| --- | --- | --- |
| 只有公网 IP 和一个 TCP 映射，没有域名 | systemd 安装信令和 TCP 中转，客户端核对证书指纹 | `wss://203.0.113.20:40767/ws` |
| 仅有 TCP 端口映射，已有域名证书 | 只装信令，Node 直接提供 WSS，可另配外部 STUN | `wss://remote.example.com:40767/ws` |
| 有域名，能接收 TCP 80 和 443 | Caddy 自动申请证书，只装信令 | `wss://remote.example.com/ws` |
| 网卡有独立公网 IPv4，还能开放 UDP 端口 | Caddy、信令与 Coturn 一起部署 | `wss://remote.example.com/ws` |

## 无服务器时手动配对

1. 打开 Web、Android 或 Mac 控制端，点「手动配对」。填写 Windows 电脑的临时密码，免密时留空，点「生成邀请」。此方式不用设备码。
2. 用可信渠道把整段 `WT1.` 邀请交给 Windows 端。在 Windows 端开启共享，点「网页配对」并粘贴邀请，再将生成的应答发回控制端。
3. 控制端粘贴应答，点「使用应答连接」。被控电脑核对请求后点「允许本次连接」。不再需要时点「断开」。

邀请生成时会向 [Cloudflare STUN](https://developers.cloudflare.com/realtime/turn/#service-address-and-ports) 查询网络地址。邀请和应答包含临时连接信息，请勿公开。请在 3 分钟内完成交换，逾时重新生成。手动配对只尝试直连，受限网络可改用支持 TURN 的信令服务器。

## 无域名的 NAT 主机

在运行 systemd 的 Ubuntu 24.04 VPS 上准备 Node.js 20 或以上版本、OpenSSL 和 iproute2。解压服务端压缩包，进入含 `package.json` 的目录。示例假设公网 TCP 40767 映射到内网 TCP 8787。将下列保留地址替换为实际公网 IPv4，确认映射、安全组与服务器防火墙允许该连接。

```bash
sudo PUBLIC_IP=203.0.113.20 PUBLIC_PORT=40767 PORT=8787 \
  STUN_URL=stun:stun.cloudflare.com:3478 bash deploy/install-nat.sh
```

脚本安装或升级 `watertube-signaling.service`，创建自签名证书并启用 `TCP_RELAY=1`。升级会中断正在进行的会话。服务端通过同一端口提供 `/ws` 信令和 `/relay` 中转，无需开放 UDP 入站端口。若不希望客户端访问示例外部 STUN，首次安装时可以省略 `STUN_URL`。

1. 在可信的服务器控制台核对脚本输出的 `WSS_URL` 和 `CERT_SHA256`。使用 `sudo grep '^SIGNAL_TOKEN=' /etc/watertube-nat/server.env` 单独读取令牌。请勿把令牌放入地址或公开截图。
2. 在两台 Windows 电脑的「网络」中填写同一地址、访问令牌和 SHA-256 证书指纹，然后「保存并连接」。更换证书后须重新核对指纹。浏览器不能自行固定自签名证书指纹，可使用手动配对或受浏览器信任的证书。
3. 被控端开启共享，控制端用设备码请求连接。画面上显示「TCP 中转」时，两端已通过独立的加密通道转发数据。中转会消耗 VPS 的流量和带宽，网络较慢时建议先用 720P 或 540P。

服务状态可用 `sudo systemctl status watertube-signaling.service` 查看。服务端的 `/api/info` 应返回 `"tcpRelay":true`。这仅表示提供中转能力，实际路径以会话中的显示为准。

## 有域名时使用 Docker 部署

在 Linux VPS 解压服务端压缩包，进入含 `package.json` 的目录。脚本使用 Docker Engine、Docker Compose v2.20+、Bash、OpenSSL 和 iproute2，需要目标镜像仓库可访问。替换下文中的示例域名和文档保留地址。脚本会在 `/etc/watertube-remote` 创建配置，重跑会保留现有令牌并重启服务，当前会话会中断。它不会改云防火墙，也不会关闭原有服务。

如果旧版 systemd 服务占用 8787 或已有网站占用 80/443，请先安排服务迁移，或改用本文末尾的独立 Node 部署方式。

### 方案一　只有 TCP 映射的 NAT 主机

假设公网 TCP 40767 映射到 VPS 内部 TCP 8787。让域名解析到映射所在的公网 IP，准备对应域名的受信任证书链和私钥。没有公网 80/443 时，可以用 [DNS-01 域名验证](https://letsencrypt.org/docs/challenge-types/#dns-01-challenge)申请证书。

```bash
sudo DOMAIN=remote.example.com PORT=8787 \
  TLS_CERT_FILE=/path/to/fullchain.pem TLS_KEY_FILE=/path/to/privkey.pem \
  STUN_URL=stun:stun.cloudflare.com:3478 \
  bash deploy/install-server.sh --signaling-only
```

此模式直接在内部端口 8787 提供 TLS。证书更新后用相同命令重装，脚本会复制新证书。桌面端使用公网端口 40767。`STUN_URL` 可替换为自己的 STUN 服务。使用[示例外部服务](https://developers.cloudflare.com/realtime/turn/#service-address-and-ports)时，两台客户端都会向该服务发送 UDP 请求，服务商可以看到来源地址。请确认两端网络可以访问它。

此命令仅安装信令服务。两端可以通过各自的网络尝试 UDP 直连。一个 TCP 映射无法承担 UDP TURN 中继，如需 Windows 间的 TCP 中转，可选用上面的 systemd 方案。

### 方案二　有公网 80 和 443

域名应直接解析到 VPS，在云防火墙和本机防火墙放行 TCP 80 和 443，供 [Caddy 签发并续期证书](https://caddyserver.com/docs/quick-starts/reverse-proxy#https-from-client-to-proxy)。此模式只在回环地址监听内部信令端口，不需要开放 8787。

仅部署信令时运行以下命令。

```bash
sudo DOMAIN=remote.example.com STUN_URL=stun:stun.cloudflare.com:3478 \
  bash deploy/install-server.sh --signaling-only
```

### 方案三　增加自建 STUN 和 TURN

确认 `ip -4 address` 列出的网卡地址包含 VPS 的独立公网 IPv4，且具备方案二的条件。在云防火墙和本机防火墙额外放行 UDP 3478 和 UDP 49152–49352。完整安装首次运行时执行以下命令。

```bash
sudo DOMAIN=remote.example.com PUBLIC_IP=203.0.113.20 \
  bash deploy/install-server.sh
```

Coturn 使用[限时凭据](https://github.com/coturn/coturn/wiki/turnserver)认证。每次完成设备密码校验后，双方分别收到一小时内有效的凭据。新桌面端支持 UDP TURN。若某端网络完全禁用 UDP，此方案也可能无法建立会话。中继会消耗服务器带宽和流量，建议先低分辨率测试。

### Docker 部署后的连接和检查

1. 在可信终端执行 `sudo grep '^SIGNAL_TOKEN=' /etc/watertube-remote/signal/server.env`。将等号右侧的值单独填入两端的令牌框。不要将令牌附在信令 URL 后，也不要将 `TURN_SECRET` 发给客户端。
2. 在外网检查 `curl -fsS https://remote.example.com:40767/api/info`。使用 Caddy 时去掉 `:40767`。响应应含 `"tokenRequired":true` 和 `rtc-v1`。如果证书校验失败，先核对域名、证书链、映射和时间。
3. 在被控电脑开启共享，再从控制电脑使用设备码和密码连接。换到另一张网络，检查实际连接方式。登录成功只能证明信令可用，不能证明打洞或中继可用。
4. 查看运行状态和最近日志时运行 `sudo sh -c 'cd /etc/watertube-remote && docker compose ps && docker compose logs --tail 50'`。停服可在同一目录执行 `docker compose down`。更改部署模式前先停服，检查原有凭据和证书并备份配置，再调整 `.env` 中的 `COMPOSE_PROFILES` 和相关参数。

## 已有 Node 服务环境

可直接使用 Node.js 20 或以上版本运行 `node server/signaling-server.js`，无需安装 npm 依赖。通过服务管理器从权限受限的环境文件注入以下参数。

| 参数 | 说明 |
| --- | --- |
| `PORT`、`BIND_HOST` | 默认使用 `127.0.0.1` 和 8787。已有 HTTPS 反向代理时保留回环监听，代理 `/ws` 的 WebSocket 升级和 `/api/info`。 |
| `TCP_RELAY` | 可选，设为 `1` 后启用 Windows 间的 TCP 中转。要求令牌验证，公网监听时必须开启 TLS。反向代理还需要转发 `/relay` 的 WebSocket 升级。 |
| `SIGNAL_TOKEN` | 使用随机令牌，例如 `openssl rand -hex 32` 生成的值。外网监听要求至少 16 个字符。反向代理后仍需显式设置。 |
| `TLS_CERT_FILE`、`TLS_KEY_FILE` | Node 直接提供 WSS 时同时指定受信任证书链和私钥文件，另设 `BIND_HOST=0.0.0.0`。未指定证书时不要把明文服务暴露到公网。 |
| `STUN_URL` | 可选，格式为 `stun:域名或IPv4:端口`。 |
| `TURN_HOST`、`TURN_PORT` | 可选，指定同一台 Coturn 的域名或 IPv4 和端口。默认端口 3478，未指定 `STUN_URL` 时也使用此节点做 STUN。 |
| `TURN_SECRET` | 与 Coturn 配置的 `static-auth-secret` 完全相同，至少 32 个字符，需开启 `use-auth-secret`。未填时不会发放 TURN 凭据。 |
| `ALLOW_LEGACY_FRAMES` | 默认关闭。值为 `1` 时仅为兼容旧版原生客户端启用旧的 WebSocket 帧转发，`rtc-v1` 会话永远不走该通道。 |

手工运行时若目录内含 `public`，服务器还可提供控制端网页。信令服务不提供操作系统控制、文件管理、终端、隧道或更新接口。

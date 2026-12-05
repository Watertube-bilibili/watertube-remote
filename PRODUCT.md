# Product

<!-- impeccable:product-schema 1 -->

## Platform

web

## Stack

delegated: Ultra-compact (<500 KB) zero-dependency Node.js v26 signaling/host server + ~40 KB .NET Framework Win32 helper (`WaterTubeHost.exe`) + System Edge/Chrome App-Mode WebRTC (zero `node_modules`, zero Electron bloat)

## Users

Individual PC owners, developers, and remote gamers who want a fast, low-footprint UU-style P2P remote desktop and device controller across Windows PCs and mobile/desktop web browsers.

## Product Purpose

Deliver an ultra-compact (<500 KB total footprint), responsive P2P desktop sharing and remote control workstation (**WaterTube Remote**) with zero-install browser control, desktop app-mode integration, and self-hostable signaling/ICE configuration.

## Positioning

Combines UU-Remote-inspired real-time streaming controls (high-FPS/bitrate + uncapped "不限制" quality tier, floating capsule HUD, privacy curtain, view-only & annotation modes, mobile touch + WASD cloud pad, file transfer, terminal & TCP port mapping) with a zero-dependency tiny footprint (<500 KB) and user-owned signaling/STUN/TURN servers.

## Operating Context

Used on Windows desktops (`msedge.exe --app` / `chrome.exe --app` + native Win32 helper) and mobile/desktop browsers (`360px+` responsive viewport) in both LAN auto-discovery and cross-network P2P/TURN environments.

## Capabilities and Constraints

- **Tiny Disk Footprint Constraint**: Total workspace footprint must stay `< 500 KB` (zero `node_modules`, zero Electron bundle).
- **Zero-Install Dual-Mode Access**: Desktop all-in-one host/controller app-mode UI plus browser web controller (`http://<lan-ip>:8787` or custom server).
- **Pairing & Discovery**: 9-digit Device ID (`XXX XXX XXX`) + dynamic/fixed passcode + UDP LAN auto-discovery + Wake-on-LAN (WOL).
- **Custom Infrastructure**: User-configurable custom signaling server (`ws://`/`wss://`, token) and custom `STUN`/`TURN` ICE servers with live ICE candidate diagnostics.
- **WebRTC P2P Engine & Capsule HUD**: Live RTT/FPS/Mbps telemetry, quality tiers (`不限制` with hover tooltip `"让画质自己飞，不限制"`, `原画`, `1080P`, `720P`, `540P`), frame rate (`144/60/30 FPS`), bitrate (`自适应/2/8/20/50 Mbps`), multi-monitor switching, `Ctrl+Shift+V` View-Only mode, collaborative Pen/Laser annotation overlay, `Ctrl+Wheel` canvas zoom, local hotkey isolation, Privacy Curtain (`Ctrl+Alt+P`/`Esc`), and remote audio mute.
- **Mobile & Cloud Gaming Controls**: Trackpad virtual cursor + direct touch + toggleable draggable WASD/action virtual pad.
- **Productivity & Dev Tools**: P2P chunked bidirectional file transfer, remote PowerShell terminal, and multiplexed TCP port forwarding.

## Brand Commitments

- **Product Name**: WaterTube Remote
- **Visual Anchor (`icon.svg`)**: `icon.svg` is kept strictly as the app logo mark; **UI aesthetic is explicitly pinned by the user to Apple iOS 27 Liquid Glass (Pearl Ice & Sapphire Twilight) with NO green UI theme.**

## Evidence on Hand

- `icon.svg` at workspace root (`d:\watertube remote\icon.svg`).
- Local machine capabilities verified: Node `v26.7.0`, Edge & Chrome installed, `.NET Framework 4.0 csc.exe`, `gh` CLI (`v2.106.1`).

## Product Principles

1. **Operate-First Clarity**: Task controls, connection state, and live telemetry are immediately scannable inside refined optical Liquid Glass layers.
2. **Tiny Footprint Everywhere**: Every runtime, asset, and dependency must earn its kilobytes (zero `node_modules`).
3. **Host-Safe & Self-Hostable**: Explicit host permission toggles, safe loopback handling, instant privacy-curtain escape, and full user control over signaling/TURN servers.

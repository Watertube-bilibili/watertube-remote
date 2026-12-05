# Product

<!-- impeccable:product-schema 1 -->

## Platform

web

## Stack

delegated: Ultra-compact (<3MB) System Edge/Chrome App-Mode WebRTC + ~45KB Native .NET Win32 Helper (`WaterTubeHost.exe`) + Node.js Signaling Server (zero Electron bloat)

## Users

Individual PC owners, developers, and remote gamers who want a fast, low-footprint UU-style P2P remote desktop and device controller across Windows PCs and mobile/desktop web browsers.

## Product Purpose

Deliver a lightweight (<3MB total footprint), ultra-responsive P2P desktop sharing and remote control workstation (**WaterTube Remote**) with zero-install browser control, desktop app-mode tray integration, and self-hostable signaling/ICE configuration.

## Positioning

Combines UU-Remote-inspired real-time streaming controls (high-FPS/bitrate capsule HUD, privacy curtain, view-only & annotation modes, mobile touch + WASD cloud pad, file transfer, terminal & port mapping) with a radical tiny-footprint architecture (`<3MB`, zero Electron bundle) and user-owned signaling/STUN/TURN servers.

## Operating Context

Used on Windows desktops (`msedge.exe --app` / `chrome.exe --app` + native Win32 tray helper) and mobile/desktop browsers (`360px+` responsive viewport) in both LAN auto-discovery and cross-network P2P/TURN environments.

## Capabilities and Constraints

- **Tiny Disk Footprint Constraint**: Total workspace footprint must stay `< 3 MB` (`node_modules` kept minimal, no Electron ~350MB bundle, mock comps compressed to `.webp` with raw `.png` intermediates deleted).
- **Zero-Install Dual-Mode Access**: Desktop all-in-one host/controller app-mode UI plus browser web controller (`http://<lan-ip>:8787` or custom server).
- **Pairing & Discovery**: 9-digit Device ID (`XXX XXX XXX`) + dynamic/fixed passcode + UDP LAN auto-discovery + Wake-on-LAN (WOL).
- **Custom Infrastructure**: User-configurable custom signaling server (`ws://`/`wss://`, token) and custom `STUN`/`TURN` ICE servers with live ICE candidate diagnostics.
- **WebRTC P2P Engine & UU-Style Capsule HUD**: Live RTT/FPS/Mbps telemetry, resolution (`Native/1080P/720P/540P`), frame rate (`144/60/30 FPS`), bitrate (`Auto/2/8/20/50 Mbps`), multi-monitor switching, `Ctrl+Shift+V` View-Only mode, collaborative Pen/Laser annotation overlay, `Ctrl+Wheel` canvas zoom, local hotkey isolation, Privacy Curtain (`Ctrl+Alt+P`/`Esc`), and remote audio mute.
- **Mobile & Cloud Gaming Controls**: Trackpad virtual cursor + direct touch + toggleable draggable WASD/action virtual pad.
- **Productivity & Dev Tools**: P2P chunked bidirectional file transfer, remote PowerShell terminal, and multiplexed TCP port forwarding.

## Brand Commitments

- **Product Name**: WaterTube Remote
- **Visual Anchor (`icon.svg`)**: Signature `#0EDA30` bright pipe green + `#000000` double-bordered pixel/vector warp pipe emerging into a remote PC display.

## Evidence on Hand

- `icon.svg` at workspace root (`d:\watertube remote\icon.svg`).
- Local machine capabilities verified: Node `v26.7.0`, Edge & Chrome installed, `.NET Framework 4.0 csc.exe`, `ffmpeg`, `gh` CLI (`v2.106.1`).

## Product Principles

1. **Operate-First Clarity**: Task controls, connection state, and live telemetry are immediately scannable with zero decorative bloat.
2. **Tiny Footprint Everywhere**: Every runtime, asset, and dependency must earn its kilobytes.
3. **Host-Safe & Self-Hostable**: Explicit host permission toggles, safe loopback handling, instant privacy-curtain escape, and full user control over signaling/TURN servers.

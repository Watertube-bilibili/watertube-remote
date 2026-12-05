# Design System — WaterTube Remote

## Aesthetic World: Disciplined Apple iOS 26/27 Liquid Glass
User-pinned optical Liquid Glass with **strict zero-abuse restraint** and **zero green UI theme** (`icon.svg` stands alone strictly as the 32×32 brand mark).

## Two-Tier Material Architecture (Anti-Abuse Separation)
1. **Tier 1 — Clean Native Content Layer (`.surface-card`, `.inspector-sheet`)**:
   - Crisp opaque solid surfaces (`#FFFFFF` Light / `#121A2B` Dark) on a calm architectural canvas (`#F2F5FA` / `#090E1A`), subtle `1px` hairline borders, soft neutral elevation shadows, and **zero** `backdrop-filter` or frosted fog so credentials, forms, peer lists, and switches remain razor-sharp.
2. **Tier 2 — True Optical Liquid Glass Layer (`.lg-capsule`, `.lg-popover`, `.lg-droplet`)**:
   - Reserved **strictly** for floating navigation & overlay controls:
     1. Top sticky floating navigation capsule + sliding droplet tab lens (`#nav-slider`).
     2. Remote desktop floating UU-style HUD capsule (`#hud-pill`), expandable popover (`#hud-popover`), and virtual WASD pad (`#virtual-pad`).
     3. Floating toast droplet (`#toast-pill`).
   - Uses low-blur crystal optical lensing (`backdrop-filter: url(#lg-refract-*) blur(1.8px–2.4px) saturate(185%) brightness(1.04)`) powered by procedurally generated convex-bevel SVG `<feDisplacementMap>` maps in `public/js/liquid-glass.js`, paired with directional Fresnel caustic bevel rims (`::before`).

## Color Tokens
Two themes live in `public/styles.css` via `[data-theme="pearl"]` (default Light) and `[data-theme="twilight"]` (Dark):

| Token | Pearl Light (`pearl`) | Midnight Twilight (`twilight`) | Role |
|---|---|---|---|
| `--bg-canvas` | `#f2f5fa` | `#090e1a` | Architectural canvas |
| `--surface-card` | `#ffffff` | `#121a2b` | Opaque Tier-1 workbench cards |
| `--lg-capsule-fill` | `rgba(255, 255, 255, 0.58)` | `rgba(16, 25, 44, 0.56)` | Floating optical glass capsule |
| `--lg-popover-fill` | `rgba(255, 255, 255, 0.72)` | `rgba(14, 22, 40, 0.68)` | Floating optical glass popover |
| `--fg` | `#0b1324` | `#f8fafc` | Primary ink (>10:1 contrast) |
| `--fg-muted` | `#475569` | `#b4c4dd` | Secondary labels (>=4.5:1 contrast) |
| `--accent` | `#0049b8` | `#3898ff` | Apple Sapphire primary CTA & active state |
| `--danger` | `#9f1239` | `#fb7185` | Disconnect & laser pointer accent |
| `--warn` | `#b45309` | `#f59e0b` | Pending signaling state |

## Tactile "Duang Duang" Spring Physics (`public/js/liquid-glass.js`)
- Hooke's-law damped harmonic oscillator (`k = 340–540, c = 14–26`, honoring `prefers-reduced-motion: reduce`):
  - **Nav Droplet Lens**: velocity-driven horizontal squash-and-stretch + underdamped settle overshoot when switching tabs.
  - **Tactile Press**: `pointerdown` elastic compression (`1.055 × 0.92`) with buoyant spring rebound on release for floating capsules, HUD buttons, quality chips, and CTAs.
  - **HUD Drag Inertia & Popover Spring**: subtle viscous tilt/stretch while dragging `#hud-pill` / `#virtual-pad`, elastic settle on release, and jelly pop-in on popover open.

## Typography, Radii & Icons
- **UI Stack**: `-apple-system, BlinkMacSystemFont, "SF Pro Display", "SF Pro Text", "Segoe UI Variable Text", "PingFang SC", "Microsoft YaHei UI", sans-serif`
- **Tabular Telemetry Stack**: `"SF Mono", "Cascadia Mono", ui-monospace, Consolas, monospace` with `font-variant-numeric: tabular-nums`
- **Radii**: `999px` capsules/pills/chips, `24px–26px` cards/popovers, `12px–14px` inputs
- **Icons**: Uniform `1.75px` stroke inline SVGs
- **Quality Tooltip**: Hovering/focusing the `不限制` quality chip reveals `让画质自己飞，不限制`.

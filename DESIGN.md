# Design System — WaterTube Remote

## Aesthetic World: Apple iOS 27 Spatial Liquid Glass
Explicitly user-pinned aesthetic: optical refractive glass layers over luminous spatial light fields (**zero green UI theme** — `icon.svg` stands alone strictly as the brand logo mark).

## Color Tokens
Two themes live in `public/styles.css` via `[data-theme="pearl"]` (default) and `[data-theme="twilight"]`:

| Token | Pearl Ice (`pearl`) | Sapphire Twilight (`twilight`) | Role |
|---|---|---|---|
| `--bg-base` | `#eef4ff` | `#070d1c` | Spatial canvas base |
| `--glass-bg` | `rgba(255, 255, 255, 0.62)` | `rgba(18, 30, 58, 0.58)` | Primary Liquid Glass sheet/capsule |
| `--glass-bg-elevated` | `rgba(255, 255, 255, 0.78)` | `rgba(22, 36, 68, 0.78)` | Active tabs, buttons, popovers |
| `--fg` | `#0b1324` | `#f8fafc` | Primary ink (>10:1 contrast) |
| `--fg-muted` | `#43536b` | `#a3b5d1` | Secondary labels & subtitles (>=4.5:1 contrast) |
| `--accent` | `#007aff` | `#3898ff` | Apple Sapphire primary CTA & active state |
| `--danger` | `#e11d48` | `#fb7185` | Disconnect & laser pointer accent |
| `--warn` | `#b45309` | `#f59e0b` | Unconnected / pending signaling state |

## Optical Glass Material Rules
- **Refraction**: `backdrop-filter: blur(28px..32px) saturate(185%..190%)`.
- **Fresnel Inner Rim**: Top specular highlight (`inset 0 1.5px 0.5px rgba(255,255,255,0.94)` on Pearl; `0.26` on Twilight) paired with subtle lower counter-rim.
- **Elevation**: Offset soft multi-layer drop shadows (`0 20px 44px -14px rgba(15, 35, 75, 0.14)`).
- **Interactive Specular**: Pointer-tracked radial highlight (`--mx`, `--my`) on `.specular-track` sheets.

## Typography & Scale
- **UI Stack**: `-apple-system, BlinkMacSystemFont, "SF Pro Text", "Segoe UI Variable Text", "PingFang SC", "Microsoft YaHei UI", sans-serif`
- **Tabular Telemetry Stack**: `"SF Mono", "Cascadia Mono", ui-monospace, Consolas, monospace` with `font-variant-numeric: tabular-nums` strictly on Device IDs, passcodes, IPs/ports, and HUD metrics.
- **Fixed Scale**: `0.75rem` (12px labels/chips), `0.875rem` (14px body/controls), `1.25rem` (20px sheet titles), `1.625rem` (26px Device ID).

## Component & Motion Conventions
- **Radii**: `999px` capsules/pills/buttons, `26px` primary glass sheets, `14px–18px` inner sub-panels and inputs.
- **Icons**: Uniform `1.75px` stroke inline SVGs (zero emoji/glyph icons).
- **Motion**: `150ms–180ms` `cubic-bezier(0.22, 1, 0.36, 1)` state transitions only; zero decorative loops.
- **Quality Tooltip**: Hovering/focusing the `不限制` quality chip renders a frosted tooltip popover reading `让画质自己飞，不限制`.

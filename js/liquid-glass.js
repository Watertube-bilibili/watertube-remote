(function (global) {
  'use strict';

  const reducedMotion = Boolean(
    global.matchMedia && global.matchMedia('(prefers-reduced-motion: reduce)').matches
  );

  const metrics = {
    filtersReady: false,
    springActivations: 0,
    maxOvershoot: 0,
    lastDropletStretch: 1
  };
  global.__wtLiquidGlass = metrics;

  /**
   * Generates a 256-level RGB convex bevel + Fresnel meniscus displacement map.
   * Neutral (128, 128) across the flat interior keeps text razor-sharp, while the
   * outer curved bezel bends background light cleanly like real optical glass.
   */
  function buildBevelMapDataUrl(w, h, cornerRadius, bezelPx) {
    const canvas = document.createElement('canvas');
    canvas.width = w;
    canvas.height = h;
    const ctx = canvas.getContext('2d');
    const img = ctx.createImageData(w, h);
    const data = img.data;

    const rMax = Math.min(cornerRadius, w * 0.5, h * 0.5);
    const halfW = w * 0.5;
    const halfH = h * 0.5;
    const innerHalfW = Math.max(0, halfW - rMax);
    const innerHalfH = Math.max(0, halfH - rMax);

    for (let y = 0; y < h; y++) {
      const py = y + 0.5 - halfH;
      const ay = Math.abs(py);
      const qy = ay - innerHalfH;
      for (let x = 0; x < w; x++) {
        const px = x + 0.5 - halfW;
        const ax = Math.abs(px);
        const qx = ax - innerHalfW;

        // Signed distance to rounded-rect boundary (negative inside)
        const ox = Math.max(qx, 0);
        const oy = Math.max(qy, 0);
        const outLen = Math.hypot(ox, oy);
        const sd = outLen + Math.min(Math.max(qx, qy), 0) - rMax;
        const depthIn = -sd;

        let nx = 0;
        let ny = 0;

        if (depthIn > 0 && depthIn < bezelPx) {
          // Outward unit normal of the rounded rect SDF
          if (qx > 0 && qy > 0) {
            const len = outLen || 1;
            nx = (px >= 0 ? 1 : -1) * (ox / len);
            ny = (py >= 0 ? 1 : -1) * (oy / len);
          } else if (qx > qy) {
            nx = px >= 0 ? 1 : -1;
            ny = 0;
          } else {
            nx = 0;
            ny = py >= 0 ? 1 : -1;
          }

          // Convex lens profile: strongest bend near outer lip, smoothly zero inside
          const t = 1 - depthIn / bezelPx; // 1 at rim -> 0 at bezel inner edge
          const curve = Math.sin(t * Math.PI * 0.5);
          const strength = curve * curve;
          nx *= strength;
          ny *= strength;
        }

        const idx = (y * w + x) * 4;
        data[idx] = Math.round(128 + nx * 124);
        data[idx + 1] = Math.round(128 + ny * 124);
        data[idx + 2] = 128;
        data[idx + 3] = 255;
      }
    }

    ctx.putImageData(img, 0, 0);
    return canvas.toDataURL('image/png');
  }

  function createSvgFilter(id, mapUrl, scale) {
    const NS = 'http://www.w3.org/2000/svg';
    const filter = document.createElementNS(NS, 'filter');
    filter.setAttribute('id', id);
    filter.setAttribute('filterUnits', 'objectBoundingBox');
    filter.setAttribute('x', '0%');
    filter.setAttribute('y', '0%');
    filter.setAttribute('width', '100%');
    filter.setAttribute('height', '100%');
    filter.setAttribute('color-interpolation-filters', 'sRGB');

    const feImg = document.createElementNS(NS, 'feImage');
    feImg.setAttribute('href', mapUrl);
    feImg.setAttribute('preserveAspectRatio', 'none');
    feImg.setAttribute('x', '0%');
    feImg.setAttribute('y', '0%');
    feImg.setAttribute('width', '100%');
    feImg.setAttribute('height', '100%');
    feImg.setAttribute('result', 'refractMap');

    const feDisp = document.createElementNS(NS, 'feDisplacementMap');
    feDisp.setAttribute('in', 'SourceGraphic');
    feDisp.setAttribute('in2', 'refractMap');
    feDisp.setAttribute('scale', String(scale));
    feDisp.setAttribute('xChannelSelector', 'R');
    feDisp.setAttribute('yChannelSelector', 'G');
    feDisp.setAttribute('result', 'disp');

    const feBlur = document.createElementNS(NS, 'feGaussianBlur');
    feBlur.setAttribute('in', 'disp');
    feBlur.setAttribute('stdDeviation', '1.15');

    filter.appendChild(feImg);
    filter.appendChild(feDisp);
    filter.appendChild(feBlur);
    return filter;
  }

  function initOpticalFilters() {
    if (document.getElementById('lg-svg-defs')) {
      metrics.filtersReady = true;
      return;
    }
    const NS = 'http://www.w3.org/2000/svg';
    const svg = document.createElementNS(NS, 'svg');
    svg.setAttribute('id', 'lg-svg-defs');
    svg.setAttribute('width', '0');
    svg.setAttribute('height', '0');
    svg.setAttribute('aria-hidden', 'true');
    svg.style.position = 'fixed';
    svg.style.pointerEvents = 'none';
    svg.style.opacity = '0';

    const defs = document.createElementNS(NS, 'defs');
    const capsuleMap = buildBevelMapDataUrl(256, 72, 36, 18);
    const sheetMap = buildBevelMapDataUrl(256, 256, 28, 26);

    defs.appendChild(createSvgFilter('lg-refract-capsule', capsuleMap, 26));
    defs.appendChild(createSvgFilter('lg-refract-sheet', sheetMap, 30));
    svg.appendChild(defs);
    document.body.appendChild(svg);
    metrics.filtersReady = true;
  }

  /**
   * Lightweight Hooke's Law damped harmonic oscillator (stiffness k, damping c).
   * Produces authentic "duang duang" underdamped rebound with physical velocity.
   */
  function runSpring(initial, target, opts, onFrame, onDone) {
    if (reducedMotion) {
      onFrame(target, 0);
      if (onDone) onDone();
      return { cancel() {} };
    }
    const k = (opts && opts.stiffness) || 340;
    const c = (opts && opts.damping) || 16;
    const keys = Object.keys(target);
    const pos = {};
    const vel = {};
    keys.forEach((key) => {
      pos[key] = initial[key] !== undefined ? initial[key] : target[key];
      vel[key] = (opts && opts.initialVelocity && opts.initialVelocity[key]) || 0;
    });

    let rafId = 0;
    let lastTs = performance.now();
    let cancelled = false;

    function tick(ts) {
      if (cancelled) return;
      const dt = Math.min(0.032, Math.max(0.001, (ts - lastTs) / 1000));
      lastTs = ts;

      let maxDisp = 0;
      let maxVel = 0;

      for (let i = 0; i < keys.length; i++) {
        const key = keys[i];
        const x = pos[key] - target[key];
        const a = -k * x - c * vel[key];
        vel[key] += a * dt;
        pos[key] += vel[key] * dt;
        const absX = Math.abs(pos[key] - target[key]);
        const absV = Math.abs(vel[key]);
        if (absX > maxDisp) maxDisp = absX;
        if (absV > maxVel) maxVel = absV;
      }

      onFrame(pos, vel);

      if (maxDisp < 0.002 && maxVel < 0.004) {
        onFrame(target, {});
        if (onDone) onDone();
        return;
      }
      rafId = requestAnimationFrame(tick);
    }

    rafId = requestAnimationFrame(tick);
    return {
      cancel() {
        cancelled = true;
        if (rafId) cancelAnimationFrame(rafId);
      }
    };
  }

  // Droplet tab slider with liquid squash-and-stretch ("duang duang" underdamped spring)
  const sliderState = new WeakMap();
  function dropletSlider(sliderEl, targetEl, immediate) {
    if (!sliderEl || !targetEl) return;
    const nextX = targetEl.offsetLeft;
    const nextW = targetEl.offsetWidth;
    if (nextW <= 0) return;

    let st = sliderState.get(sliderEl);
    if (!st) {
      st = { x: nextX, w: nextW, anim: null };
      sliderState.set(sliderEl, st);
      sliderEl.style.width = `${nextW}px`;
      sliderEl.style.transform = `translate3d(${nextX}px, 0, 0)`;
      return;
    }

    if (immediate || reducedMotion) {
      if (st.anim) st.anim.cancel();
      st.x = nextX;
      st.w = nextW;
      sliderEl.style.width = `${nextW}px`;
      sliderEl.style.transform = `translate3d(${nextX}px, 0, 0)`;
      return;
    }

    if (st.anim) st.anim.cancel();
    metrics.springActivations += 1;

    st.anim = runSpring(
      { x: st.x, w: st.w, sx: 1.04, sy: 0.96 },
      { x: nextX, w: nextW, sx: 1, sy: 1 },
      { stiffness: 360, damping: 16.5 },
      (p, v) => {
        st.x = p.x;
        st.w = p.w;
        const speed = Math.abs(v.x || 0);
        const stretch = Math.min(0.20, speed * 0.00028);
        const scaleX = p.sx + stretch;
        const scaleY = (p.sy || 1) / Math.sqrt(Math.max(0.85, scaleX));
        const overshoot = Math.abs(scaleX - 1);
        if (overshoot > metrics.maxOvershoot) metrics.maxOvershoot = overshoot;
        metrics.lastDropletStretch = Number(scaleX.toFixed(3));
        sliderEl.style.width = `${Math.max(24, p.w)}px`;
        sliderEl.style.transform = `translate3d(${p.x}px, 0, 0) scale(${scaleX.toFixed(4)}, ${scaleY.toFixed(4)})`;
      },
      () => {
        sliderEl.style.transform = `translate3d(${nextX}px, 0, 0) scale(1, 1)`;
      }
    );
  }

  const SPRING_SELECTOR =
    '.lg-spring, .glass-btn, .glass-mini-btn, .glass-icon-btn, .primary-sapphire-btn, .glass-chip, .seg-btn, .pad-key, .hud-btn, .nav-tab';

  // Tactile jelly-press physics on interactive Liquid Glass pills & buttons (delegated so dynamic chips work too)
  const pressAnimMap = new WeakMap();
  const pressCurMap = new WeakMap();

  function animatePressTo(el, target, stiffness, damping) {
    const prev = pressAnimMap.get(el);
    if (prev) prev.cancel();
    const cur = pressCurMap.get(el) || { sx: 1, sy: 1 };
    metrics.springActivations += 1;
    const anim = runSpring(
      cur,
      target,
      { stiffness, damping },
      (p) => {
        const next = { sx: p.sx, sy: p.sy };
        pressCurMap.set(el, next);
        const overshoot = Math.max(Math.abs(p.sx - 1), Math.abs(p.sy - 1));
        if (overshoot > metrics.maxOvershoot) metrics.maxOvershoot = overshoot;
        el.style.transform = `scale(${p.sx.toFixed(4)}, ${p.sy.toFixed(4)})`;
      },
      () => {
        if (Math.abs(target.sx - 1) < 0.001 && Math.abs(target.sy - 1) < 0.001) {
          el.style.transform = '';
          pressCurMap.delete(el);
        }
      }
    );
    pressAnimMap.set(el, anim);
  }

  let delegatedBound = false;
  function bindDelegatedSprings() {
    if (delegatedBound) return;
    delegatedBound = true;

    let activeEl = null;
    document.addEventListener('pointerdown', (e) => {
      if (e.button && e.button !== 0) return;
      const el = e.target && e.target.closest ? e.target.closest(SPRING_SELECTOR) : null;
      if (!el || el.disabled) return;
      activeEl = el;
      const r = el.getBoundingClientRect();
      el.style.setProperty('--mx', `${e.clientX - r.left}px`);
      el.style.setProperty('--my', `${e.clientY - r.top}px`);
      animatePressTo(el, { sx: 1.055, sy: 0.92 }, 540, 26);
    });

    function releaseActive() {
      if (!activeEl) return;
      const el = activeEl;
      activeEl = null;
      animatePressTo(el, { sx: 1, sy: 1 }, 380, 14);
    }

    document.addEventListener('pointerup', releaseActive);
    document.addEventListener('pointercancel', releaseActive);
    document.addEventListener('click', (e) => {
      // Keyboard activation or synthetic DOM clicks still deliver crisp "duang" rebound
      const el = e.target && e.target.closest ? e.target.closest(SPRING_SELECTOR) : null;
      if (el && !el.disabled && !pressAnimMap.has(el)) {
        pressCurMap.set(el, { sx: 1.04, sy: 0.935 });
        animatePressTo(el, { sx: 1, sy: 1 }, 380, 14);
      }
    });
  }

  function attachSpringPress(el) {
    if (el) el.classList.add('lg-spring');
  }

  function bindAllSprings() {
    bindDelegatedSprings();
  }

  // Elastic jelly pop-in when opening floating Liquid Glass popovers/pads
  const popMap = new WeakMap();
  function springPop(el) {
    if (!el || reducedMotion) return;
    const prev = popMap.get(el);
    if (prev) prev.cancel();
    metrics.springActivations += 1;
    const anim = runSpring(
      { s: 0.88, y: -8 },
      { s: 1, y: 0 },
      { stiffness: 380, damping: 17 },
      (p) => {
        const os = Math.abs(p.s - 1);
        if (os > metrics.maxOvershoot) metrics.maxOvershoot = os;
        el.style.transform = `translate3d(0, ${p.y.toFixed(2)}px, 0) scale(${p.s.toFixed(4)})`;
      },
      () => {
        el.style.transform = '';
      }
    );
    popMap.set(el, anim);
  }

  // Viscous drag inertia tilt + elastic settle bounce for HUD capsule & virtual pad
  const dragBounceMap = new WeakMap();
  function dragInertia(el, vx, vy) {
    if (!el || reducedMotion) return;
    const clampTilt = Math.max(-2.6, Math.min(2.6, vx * 0.09));
    const stretchX = 1 + Math.min(0.055, Math.abs(vx) * 0.0018);
    const stretchY = 1 + Math.min(0.055, Math.abs(vy) * 0.0018);
    el.style.transform = `rotate(${clampTilt.toFixed(2)}deg) scale(${stretchX.toFixed(4)}, ${stretchY.toFixed(4)})`;
  }

  function dragReleaseBounce(el, lastVx, lastVy) {
    if (!el || reducedMotion) {
      if (el) el.style.transform = '';
      return;
    }
    const prev = dragBounceMap.get(el);
    if (prev) prev.cancel();
    metrics.springActivations += 1;

    const sx = 1 + Math.min(0.07, Math.abs(lastVx || 0) * 0.0022);
    const sy = 1 + Math.min(0.07, Math.abs(lastVy || 0) * 0.0022);
    const anim = runSpring(
      { sx, sy, rot: Math.max(-2.6, Math.min(2.6, (lastVx || 0) * 0.09)) },
      { sx: 1, sy: 1, rot: 0 },
      { stiffness: 340, damping: 15 },
      (p) => {
        const os = Math.max(Math.abs(p.sx - 1), Math.abs(p.sy - 1));
        if (os > metrics.maxOvershoot) metrics.maxOvershoot = os;
        el.style.transform = `rotate(${p.rot.toFixed(2)}deg) scale(${p.sx.toFixed(4)}, ${p.sy.toFixed(4)})`;
      },
      () => {
        el.style.transform = '';
      }
    );
    dragBounceMap.set(el, anim);
  }

  function init() {
    initOpticalFilters();
    bindAllSprings(document);
  }

  if (document.readyState === 'loading') {
    document.addEventListener('DOMContentLoaded', init);
  } else {
    init();
  }

  global.WaterTubeLiquidGlass = {
    init,
    dropletSlider,
    attachSpringPress,
    bindAllSprings,
    springPop,
    dragInertia,
    dragReleaseBounce,
    getMetrics() {
      return Object.assign({}, metrics);
    }
  };
})(window);

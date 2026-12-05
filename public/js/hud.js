(function (global) {
  'use strict';

  function makeDraggable(anchorEl, handleEl, centeredByDefault, getBounceTarget) {
    let dragging = false;
    let startX = 0;
    let startY = 0;
    let origLeft = 0;
    let origTop = 0;
    let prevX = 0;
    let prevY = 0;
    let lastVx = 0;
    let lastVy = 0;

    handleEl.addEventListener('pointerdown', (e) => {
      if (e.button !== 0) return;
      dragging = true;
      const rect = anchorEl.getBoundingClientRect();
      if (centeredByDefault) {
        anchorEl.style.transform = 'none';
        anchorEl.style.left = rect.left + 'px';
        anchorEl.style.top = rect.top + 'px';
        centeredByDefault = false;
      }
      origLeft = rect.left;
      origTop = rect.top;
      startX = e.clientX;
      startY = e.clientY;
      prevX = e.clientX;
      prevY = e.clientY;
      lastVx = 0;
      lastVy = 0;
      handleEl.setPointerCapture(e.pointerId);
    });

    handleEl.addEventListener('pointermove', (e) => {
      if (!dragging) return;
      const dx = e.clientX - startX;
      const dy = e.clientY - startY;
      lastVx = e.clientX - prevX;
      lastVy = e.clientY - prevY;
      prevX = e.clientX;
      prevY = e.clientY;
      const nextLeft = Math.max(8, Math.min(window.innerWidth - 140, origLeft + dx));
      const nextTop = Math.max(8, Math.min(window.innerHeight - 56, origTop + dy));
      anchorEl.style.left = nextLeft + 'px';
      anchorEl.style.top = nextTop + 'px';
      const target = getBounceTarget ? getBounceTarget() : anchorEl;
      if (window.WaterTubeLiquidGlass) {
        window.WaterTubeLiquidGlass.dragInertia(target, lastVx, lastVy);
      }
    });

    function endDrag() {
      if (!dragging) return;
      dragging = false;
      const target = getBounceTarget ? getBounceTarget() : anchorEl;
      if (window.WaterTubeLiquidGlass) {
        window.WaterTubeLiquidGlass.dragReleaseBounce(target, lastVx, lastVy);
      }
    }

    handleEl.addEventListener('pointerup', endDrag);
    handleEl.addEventListener('pointercancel', endDrag);
  }

  function initHud(rtc, opts) {
    const hudAnchor = document.getElementById('hud-anchor');
    const hudDrag = document.getElementById('hud-drag-handle');
    const hudPopover = document.getElementById('hud-popover');
    const hudRelayPopover = document.getElementById('hud-relay-popover');
    const hudExpandBtn = document.getElementById('hud-expand-btn');
    const hudRelayBtn = document.getElementById('hud-relay-btn');
    const virtualPad = document.getElementById('virtual-pad');
    const padDrag = document.getElementById('virtual-pad-drag');
    const stageWrap = document.getElementById('stage-canvas-wrap');
    const streamTransform = document.getElementById('stream-transform');
    const videoEl = document.getElementById('remote-video');
    const nativeCanvasEl = document.getElementById('remote-native-canvas');
    const canvasEl = document.getElementById('annotation-canvas');
    const ctx = canvasEl.getContext('2d');
    const zoomReadout = document.getElementById('zoom-readout');

    function getActiveSurfaceEl() {
      return nativeCanvasEl && !nativeCanvasEl.classList.contains('is-hidden') ? nativeCanvasEl : videoEl;
    }

    const hudPill = document.getElementById('hud-pill');
    makeDraggable(hudAnchor, hudDrag, true, () => hudPill);
    makeDraggable(virtualPad, padDrag, false, () => virtualPad);

    const state = {
      inputMode: 'control', // 'control' | 'view' | 'annotate'
      brush: 'pen',         // 'pen' | 'laser'
      monitorIndex: 0,
      monitors: [],
      privacy: false,
      muted: false,
      touchTrackpad: true,
      zoom: 1,
      panX: 0,
      panY: 0,
      quality: 'native',
      fps: 60,
      bitrateKbps: 'auto',
      strokes: []
    };

    function applyZoomTransform() {
      streamTransform.style.transform = `translate(${state.panX}px, ${state.panY}px) scale(${state.zoom})`;
      zoomReadout.textContent = `${Math.round(state.zoom * 100)}%`;
    }

    function setActiveChip(containerSelector, matchAttr, val) {
      const container = document.querySelector(containerSelector);
      if (!container) return;
      container.querySelectorAll('.glass-chip').forEach((btn) => {
        btn.classList.toggle('is-active', btn.getAttribute(matchAttr) === String(val));
      });
    }

    function setInputMode(mode) {
      state.inputMode = mode;
      setActiveChip('#mode-chips', 'data-input-mode', mode);
      const annRow = document.getElementById('annotate-tools-row');
      annRow.classList.toggle('is-hidden', mode !== 'annotate');
      canvasEl.classList.toggle('is-drawing', mode === 'annotate');
      if (mode !== 'control') {
        rtc.sendEvent({ type: 'releaseAll' });
      }
      if (opts.onToast) {
        const names = { control: '已切换为键鼠控制模式', view: '已进入观看模式（仅看防误触）', annotate: '已开启屏幕画笔批注' };
        opts.onToast(names[mode] || mode);
      }
    }

    function pushStreamConfig() {
      rtc.sendEvent({
        type: 'stream-config',
        quality: state.quality,
        fps: state.fps,
        bitrateKbps: state.bitrateKbps
      });
    }

    hudExpandBtn.addEventListener('click', () => {
      if (hudRelayPopover) hudRelayPopover.classList.add('is-hidden');
      const opening = hudPopover.classList.contains('is-hidden');
      hudPopover.classList.toggle('is-hidden');
      if (opening && window.WaterTubeLiquidGlass) {
        window.WaterTubeLiquidGlass.springPop(hudPopover);
      }
    });

    if (hudRelayBtn && hudRelayPopover) {
      hudRelayBtn.addEventListener('click', () => {
        hudPopover.classList.add('is-hidden');
        const opening = hudRelayPopover.classList.contains('is-hidden');
        hudRelayPopover.classList.toggle('is-hidden');
        if (opening) {
          if (opts.onRelayPopoverOpen) opts.onRelayPopoverOpen();
          if (window.WaterTubeLiquidGlass) window.WaterTubeLiquidGlass.springPop(hudRelayPopover);
        }
      });
    }

    document.getElementById('hud-gamepad-btn').addEventListener('click', () => {
      const opening = virtualPad.classList.contains('is-hidden');
      virtualPad.classList.toggle('is-hidden');
      if (opening && window.WaterTubeLiquidGlass) {
        window.WaterTubeLiquidGlass.springPop(virtualPad);
      }
    });
    document.getElementById('close-pad-btn').addEventListener('click', () => {
      virtualPad.classList.add('is-hidden');
    });
    document.getElementById('hud-disconnect-btn').addEventListener('click', () => {
      rtc.endSession(true);
    });

    // Quality chips (including "不限制")
    document.getElementById('quality-chips').addEventListener('click', (e) => {
      const btn = e.target.closest('[data-quality]');
      if (!btn) return;
      state.quality = btn.dataset.quality;
      setActiveChip('#quality-chips', 'data-quality', state.quality);
      pushStreamConfig();
      if (opts.onToast && state.quality === 'unlimited') {
        opts.onToast('已切换画质：不限制（让画质自己飞，不限制）');
      }
    });

    document.getElementById('fps-chips').addEventListener('click', (e) => {
      const btn = e.target.closest('[data-fps]');
      if (!btn) return;
      state.fps = Number(btn.dataset.fps);
      setActiveChip('#fps-chips', 'data-fps', state.fps);
      pushStreamConfig();
    });

    document.getElementById('bitrate-chips').addEventListener('click', (e) => {
      const btn = e.target.closest('[data-bitrate]');
      if (!btn) return;
      state.bitrateKbps = btn.dataset.bitrate;
      setActiveChip('#bitrate-chips', 'data-bitrate', state.bitrateKbps);
      pushStreamConfig();
    });

    document.getElementById('mode-chips').addEventListener('click', (e) => {
      const btn = e.target.closest('[data-input-mode]');
      if (!btn) return;
      setInputMode(btn.dataset.inputMode);
    });

    document.getElementById('annotate-tools-row').addEventListener('click', (e) => {
      const btn = e.target.closest('[data-brush]');
      if (!btn) return;
      state.brush = btn.dataset.brush;
      setActiveChip('#annotate-tools-row', 'data-brush', state.brush);
    });

    document.getElementById('annotate-clear-btn').addEventListener('click', () => {
      state.strokes = [];
      ctx.clearRect(0, 0, canvasEl.width, canvasEl.height);
      rtc.sendEvent({ type: 'annotate', action: 'clear', monitor: state.monitorIndex });
    });

    document.getElementById('toggle-privacy-btn').addEventListener('click', (e) => {
      state.privacy = !state.privacy;
      e.currentTarget.classList.toggle('is-active', state.privacy);
      rtc.sendEvent({ type: 'privacy', enable: state.privacy, monitor: state.monitorIndex });
    });

    document.getElementById('toggle-mute-btn').addEventListener('click', (e) => {
      state.muted = !state.muted;
      e.currentTarget.classList.toggle('is-active', state.muted);
      rtc.sendEvent({ type: 'mute', enable: state.muted });
    });

    document.getElementById('toggle-touch-mode-btn').addEventListener('click', (e) => {
      state.touchTrackpad = !state.touchTrackpad;
      e.currentTarget.textContent = state.touchTrackpad ? '触控板指针' : '直触点击';
    });

    document.getElementById('toggle-fullscreen-btn').addEventListener('click', () => {
      const stage = document.getElementById('remote-stage');
      if (!document.fullscreenElement) stage.requestFullscreen?.().catch(() => {});
      else document.exitFullscreen?.().catch(() => {});
    });

    document.querySelectorAll('[data-combo]').forEach((btn) => {
      btn.addEventListener('click', () => {
        if (state.inputMode === 'control') {
          rtc.sendEvent({ type: 'combo', name: btn.dataset.combo });
        }
      });
    });

    document.getElementById('sync-clipboard-btn').addEventListener('click', async () => {
      try {
        const text = await navigator.clipboard.readText();
        rtc.sendEvent({ type: 'clipboard-push', text });
        if (opts.onToast) opts.onToast('已推送本机剪贴板至远端');
      } catch {
        rtc.sendEvent({ type: 'clipboard-pull' });
      }
    });

    const mobileKbProxy = document.getElementById('mobile-kb-proxy');
    document.getElementById('mobile-kb-btn').addEventListener('click', () => {
      mobileKbProxy.focus();
    });
    mobileKbProxy.addEventListener('input', () => {
      const val = mobileKbProxy.value;
      mobileKbProxy.value = '';
      if (!val || state.inputMode !== 'control') return;
      for (const ch of val) {
        const code = ch.toUpperCase().charCodeAt(0);
        if (code >= 32 && code <= 126) {
          rtc.sendEvent({ type: 'key', vk: code, action: 'down' });
          rtc.sendEvent({ type: 'key', vk: code, action: 'up' });
        }
      }
    });

    // Mouse / Wheel on Remote Video or Native Desktop Canvas
    function getNormalizedCoords(clientX, clientY) {
      const surface = getActiveSurfaceEl();
      const rect = surface.getBoundingClientRect();
      if (rect.width <= 0 || rect.height <= 0) return { x: 0.5, y: 0.5 };
      const x = Math.max(0, Math.min(1, (clientX - rect.left) / rect.width));
      const y = Math.max(0, Math.min(1, (clientY - rect.top) / rect.height));
      return { x, y };
    }

    let lastMoveSent = 0;
    let touchState = { x: 0.5, y: 0.5, startX: 0, startY: 0, startTime: 0, moved: false, count: 0 };

    function bindSurfaceInput(targetEl) {
      if (!targetEl) return;
      targetEl.addEventListener('pointermove', (e) => {
        if (e.pointerType === 'touch' || state.inputMode !== 'control' || rtc.role !== 'controller') return;
        const now = performance.now();
        if (now - lastMoveSent < 12) return;
        lastMoveSent = now;
        const pt = getNormalizedCoords(e.clientX, e.clientY);
        rtc.sendMouseFast({ type: 'move', x: pt.x, y: pt.y, monitor: state.monitorIndex });
      });

      targetEl.addEventListener('pointerdown', (e) => {
        if (e.pointerType === 'touch' || state.inputMode !== 'control' || rtc.role !== 'controller') return;
        const pt = getNormalizedCoords(e.clientX, e.clientY);
        const button = e.button === 2 ? 'right' : e.button === 1 ? 'middle' : 'left';
        rtc.sendEvent({ type: 'mouse', button, action: 'down', x: pt.x, y: pt.y, monitor: state.monitorIndex });
      });

      targetEl.addEventListener('pointerup', (e) => {
        if (e.pointerType === 'touch' || state.inputMode !== 'control' || rtc.role !== 'controller') return;
        const pt = getNormalizedCoords(e.clientX, e.clientY);
        const button = e.button === 2 ? 'right' : e.button === 1 ? 'middle' : 'left';
        rtc.sendEvent({ type: 'mouse', button, action: 'up', x: pt.x, y: pt.y, monitor: state.monitorIndex });
      });

      targetEl.addEventListener('contextmenu', (e) => e.preventDefault());

      targetEl.addEventListener('touchstart', (e) => {
        if (state.inputMode !== 'control' || rtc.role !== 'controller') return;
        touchState.count = e.touches.length;
        touchState.startX = e.touches[0].clientX;
        touchState.startY = e.touches[0].clientY;
        touchState.lastX = e.touches[0].clientX;
        touchState.lastY = e.touches[0].clientY;
        touchState.startTime = performance.now();
        touchState.moved = false;
        if (!state.touchTrackpad && e.touches.length === 1) {
          const pt = getNormalizedCoords(e.touches[0].clientX, e.touches[0].clientY);
          touchState.x = pt.x;
          touchState.y = pt.y;
          rtc.sendMouseFast({ type: 'move', x: pt.x, y: pt.y, monitor: state.monitorIndex });
        }
      }, { passive: true });

      targetEl.addEventListener('touchmove', (e) => {
        if (state.inputMode !== 'control' || rtc.role !== 'controller') return;
        e.preventDefault();
        const dx = e.touches[0].clientX - touchState.lastX;
        const dy = e.touches[0].clientY - touchState.lastY;
        touchState.lastX = e.touches[0].clientX;
        touchState.lastY = e.touches[0].clientY;
        if (Math.hypot(e.touches[0].clientX - touchState.startX, e.touches[0].clientY - touchState.startY) > 6) {
          touchState.moved = true;
        }
        if (e.touches.length === 2) {
          rtc.sendEvent({ type: 'wheel', dx: Math.round(dx * 2), dy: Math.round(dy * 2) });
        } else if (state.touchTrackpad) {
          touchState.x = Math.max(0, Math.min(1, touchState.x + dx / Math.max(320, targetEl.clientWidth)));
          touchState.y = Math.max(0, Math.min(1, touchState.y + dy / Math.max(240, targetEl.clientHeight)));
          rtc.sendMouseFast({ type: 'move', x: touchState.x, y: touchState.y, monitor: state.monitorIndex });
        }
      }, { passive: false });

      targetEl.addEventListener('touchend', () => {
        if (state.inputMode !== 'control' || rtc.role !== 'controller') return;
        const elapsed = performance.now() - touchState.startTime;
        if (!touchState.moved && elapsed < 280) {
          const btn = touchState.count >= 2 ? 'right' : 'left';
          rtc.sendEvent({ type: 'mouse', button: btn, action: 'click', x: touchState.x, y: touchState.y, monitor: state.monitorIndex });
        }
      });
    }

    bindSurfaceInput(videoEl);
    bindSurfaceInput(nativeCanvasEl);

    stageWrap.addEventListener('wheel', (e) => {
      if (rtc.role !== 'controller') return;
      e.preventDefault();
      if (e.ctrlKey || e.metaKey) {
        const delta = e.deltaY < 0 ? 0.15 : -0.15;
        state.zoom = Math.max(1, Math.min(3, Number((state.zoom + delta).toFixed(2))));
        if (state.zoom === 1) { state.panX = 0; state.panY = 0; }
        applyZoomTransform();
        return;
      }
      if (state.inputMode === 'control') {
        rtc.sendEvent({ type: 'wheel', dx: Math.round(-e.deltaX), dy: Math.round(-e.deltaY) });
      }
    }, { passive: false });

    // Collaborative Annotation Canvas
    let drawing = false;
    let currentStroke = null;
    function syncCanvasSize() {
      const s = getActiveSurfaceEl();
      if (s.clientWidth > 0 && s.clientHeight > 0) {
        canvasEl.width = s.clientWidth;
        canvasEl.height = s.clientHeight;
      }
    }
    window.addEventListener('resize', syncCanvasSize);
    videoEl.addEventListener('loadedmetadata', syncCanvasSize);

    function redrawAnnotations() {
      ctx.clearRect(0, 0, canvasEl.width, canvasEl.height);
      const now = performance.now();
      state.strokes = state.strokes.filter((s) => !s.laser || now - s.ts < 1600);
      for (const st of state.strokes) {
        if (st.points.length < 2) continue;
        ctx.strokeStyle = st.color;
        ctx.lineWidth = st.width;
        ctx.lineCap = 'round';
        ctx.lineJoin = 'round';
        ctx.beginPath();
        st.points.forEach((p, idx) => {
          const px = p.x * canvasEl.width;
          const py = p.y * canvasEl.height;
          if (idx === 0) ctx.moveTo(px, py);
          else ctx.lineTo(px, py);
        });
        ctx.stroke();
      }
    }
    setInterval(() => {
      if (state.strokes.some((s) => s.laser)) redrawAnnotations();
    }, 150);

    canvasEl.addEventListener('pointerdown', (e) => {
      if (state.inputMode !== 'annotate') return;
      syncCanvasSize();
      drawing = true;
      const rect = canvasEl.getBoundingClientRect();
      const pt = { x: (e.clientX - rect.left) / rect.width, y: (e.clientY - rect.top) / rect.height };
      currentStroke = {
        points: [pt],
        color: state.brush === 'laser' ? '#E11D48' : '#007AFF',
        width: state.brush === 'laser' ? 5 : 3.5,
        laser: state.brush === 'laser',
        ts: performance.now()
      };
      state.strokes.push(currentStroke);
    });
    canvasEl.addEventListener('pointermove', (e) => {
      if (!drawing || !currentStroke) return;
      const rect = canvasEl.getBoundingClientRect();
      const pt = {
        x: Math.max(0, Math.min(1, (e.clientX - rect.left) / rect.width)),
        y: Math.max(0, Math.min(1, (e.clientY - rect.top) / rect.height))
      };
      currentStroke.points.push(pt);
      redrawAnnotations();
    });
    canvasEl.addEventListener('pointerup', () => {
      if (!drawing || !currentStroke) return;
      drawing = false;
      rtc.sendEvent({
        type: 'annotate',
        action: 'stroke',
        points: currentStroke.points,
        color: currentStroke.color,
        width: currentStroke.width,
        laser: currentStroke.laser,
        monitor: state.monitorIndex
      });
      currentStroke = null;
    });

    // Keyboard & Local Hotkey Isolation (no leaked Ctrl+Shift+V/F/S/B)
    function mapDomKeyToVk(e) {
      if (e.keyCode && e.keyCode > 0) return e.keyCode;
      return 0;
    }

    window.addEventListener('keydown', (e) => {
      if (rtc.role !== 'controller') return;
      if (document.activeElement && ['INPUT', 'TEXTAREA'].includes(document.activeElement.tagName) && document.activeElement.id !== 'mobile-kb-proxy') {
        return;
      }
      if ((e.ctrlKey || e.metaKey) && e.shiftKey) {
        const code = e.code;
        if (code === 'KeyV') { e.preventDefault(); setInputMode(state.inputMode === 'view' ? 'control' : 'view'); return; }
        if (code === 'KeyF') { e.preventDefault(); document.getElementById('toggle-fullscreen-btn').click(); return; }
        if (code === 'KeyB') { e.preventDefault(); hudPopover.classList.toggle('is-hidden'); return; }
        if (code === 'KeyS') {
          e.preventDefault();
          if (state.monitors.length > 1) {
            setMonitorIndex((state.monitorIndex + 1) % state.monitors.length);
          }
          return;
        }
      }
      if (state.inputMode === 'control') {
        const vk = mapDomKeyToVk(e);
        if (vk) {
          e.preventDefault();
          rtc.sendEvent({ type: 'key', vk, action: 'down' });
        }
      }
    });

    window.addEventListener('keyup', (e) => {
      if (rtc.role !== 'controller' || state.inputMode !== 'control') return;
      if (document.activeElement && ['INPUT', 'TEXTAREA'].includes(document.activeElement.tagName)) return;
      const vk = mapDomKeyToVk(e);
      if (vk) rtc.sendEvent({ type: 'key', vk, action: 'up' });
    });

    // Virtual Gamepad / WASD Multi-Touch
    virtualPad.querySelectorAll('.pad-key[data-vk]').forEach((btn) => {
      const vk = Number(btn.dataset.vk);
      const down = (e) => {
        e.preventDefault();
        btn.classList.add('is-pressed');
        if (state.inputMode === 'control') rtc.sendEvent({ type: 'key', vk, action: 'down' });
      };
      const up = (e) => {
        e.preventDefault();
        btn.classList.remove('is-pressed');
        if (state.inputMode === 'control') rtc.sendEvent({ type: 'key', vk, action: 'up' });
      };
      btn.addEventListener('pointerdown', down);
      btn.addEventListener('pointerup', up);
      btn.addEventListener('pointercancel', up);
    });

    virtualPad.querySelectorAll('.pad-key[data-mouse-hold]').forEach((btn) => {
      const mBtn = btn.dataset.mouseHold;
      btn.addEventListener('pointerdown', (e) => {
        e.preventDefault();
        btn.classList.add('is-pressed');
        if (state.inputMode === 'control') rtc.sendEvent({ type: 'mouse', button: mBtn, action: 'down', x: -1, y: -1 });
      });
      const up = () => {
        btn.classList.remove('is-pressed');
        if (state.inputMode === 'control') rtc.sendEvent({ type: 'mouse', button: mBtn, action: 'up', x: -1, y: -1 });
      };
      btn.addEventListener('pointerup', up);
      btn.addEventListener('pointercancel', up);
    });

    function setMonitorIndex(idx) {
      state.monitorIndex = idx;
      const chips = document.getElementById('monitor-chips');
      chips.querySelectorAll('.glass-chip').forEach((b, i) => b.classList.toggle('is-active', i === idx));
      if (opts.onToast) opts.onToast(`已切换至屏幕 ${idx + 1}`);
    }

    return {
      setMonitors(monitors) {
        state.monitors = Array.isArray(monitors) && monitors.length ? monitors : [{ index: 0, width: 1920, height: 1080 }];
        const chips = document.getElementById('monitor-chips');
        chips.innerHTML = '';
        state.monitors.forEach((m, i) => {
          const btn = document.createElement('button');
          btn.type = 'button';
          btn.className = 'glass-chip' + (i === state.monitorIndex ? ' is-active' : '');
          btn.textContent = `屏幕 ${i + 1} (${m.width}×${m.height})`;
          btn.addEventListener('click', () => setMonitorIndex(i));
          chips.appendChild(btn);
        });
      },
      updateStats(stats) {
        document.getElementById('hud-conn-type').textContent = stats.connMode;
        document.getElementById('hud-telemetry').textContent = `${stats.rttMs}ms · ${stats.fps} FPS · ${stats.mbps} Mbps`;
      }
    };
  }

  global.initWaterTubeHud = initHud;
})(window);

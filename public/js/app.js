(() => {
  'use strict';
  const $ = (id) => document.getElementById(id);
  const text = (id, value) => { $(id).textContent = value; };
  function note(id, message, error = false) {
    text(id, message);
    $(id).classList.toggle('error', error);
  }
  const symbol = (id, name) => $(id).querySelector('use').setAttribute('href', '#' + name);
  const setCaption = (id, value) => { $(id).querySelector('span').textContent = value; };
  const digits = (id) => String(id).replace(/\D/g, '').slice(0, 9);
  const formatted = (id) => digits(id).replace(/(\d{3})(?=\d)/g, '$1 ');
  const endpoint = $('endpoint');
  const preset = document.querySelector('meta[name="watertube-server"]')?.content;
  const localHost = ['localhost', '127.0.0.1', '[::1]'].includes(location.hostname);
  const canvas = $('desktop');
  const context = canvas.getContext('2d', { alpha: false });
  const platform = /Android/i.test(navigator.userAgent) ? 'Android' :
    /Macintosh/.test(navigator.userAgent) ? 'Mac' : 'Web';
  let ws, authenticated = false, serverTimer, session = null, devices = [];
  let quality = 'native', rtt = 0, frames = 0, streamTimer;
  const baseHelp = '请使用受信任的 WSS 地址，令牌仅本次使用。';
  const tlsHelp = '连接失败。请检查网络、端口与证书信任。浏览器也可改用手动配对。';

  function theme(dark) {
    document.documentElement.toggleAttribute('data-dark', dark);
    symbol('theme', dark ? 'sun' : 'moon');
    setCaption('theme', dark ? '浅色模式' : '深色模式');
  }
  try {
    const pref = localStorage.getItem('wt_appearance');
    theme(pref ? pref === 'dark' : matchMedia('(prefers-color-scheme: dark)').matches);
  } catch { theme(false); }
  $('theme').onclick = () => {
    const dark = !document.documentElement.hasAttribute('data-dark');
    theme(dark);
    try { localStorage.setItem('wt_appearance', dark ? 'dark' : 'light'); } catch {}
  };
  text('platform', platform + ' 控制端');
  // Packaged clients block navigation. Show the bundled terms in place.
  $('font-notice').ontoggle = async () => {
    if (!$('font-notice').open) return;
    if (location.protocol === 'file:') {
      $('font-file').hidden = false;
      return;
    }
    try {
      const response = await fetch('./fonts/LICENSE.txt', { redirect: 'error' });
      if (!response.ok) throw new Error();
      // The original file is padded with NULs after the license.
      text('font-license', (await response.text()).replace(/\0+$/, ''));
      $('font-notice').ontoggle = null;
    } catch {
      text('font-license', 'Copyright 2021 Huawei Device Co., Ltd.\n暂时无法读取字体许可，请收起后重试。');
    }
  };
  document.querySelectorAll('nav a').forEach((link) => {
    link.onclick = () => {
      document.querySelector('nav .selected')?.classList.remove('selected');
      link.classList.add('selected');
    };
  });
  if (preset) {
    endpoint.value = preset;
    endpoint.readOnly = true;
  } else if (location.protocol === 'https:' || localHost) {
    // Only infer a same-origin server after confirming it actually speaks rtc-v1.
    fetch('./api/info', { cache: 'no-store', redirect: 'error' })
      .then(r => r.ok ? r.json() : null).then(info => {
        if (info?.transports?.includes('rtc-v1') && !endpoint.value && !ws) {
          endpoint.value = (location.protocol === 'https:' ? 'wss://' : 'ws://') + location.host + '/ws';
        }
      }).catch(() => {});
  }

  function signalUrl() {
    const raw = endpoint.value.trim();
    if (!raw) throw new Error('请填写信令地址，也可以选择手动配对。');
    let url;
    try { url = new URL(raw.includes('://') ? raw : 'wss://' + raw); }
    catch { throw new Error('地址格式应为 wss://主机地址:端口/ws。'); }
    if (url.protocol === 'https:') url.protocol = 'wss:';
    const testServer = localHost && location.protocol === 'http:' && url.host === location.host && url.protocol === 'ws:';
    if (url.protocol !== 'wss:' && !testServer) throw new Error('远程连接需要受信任的 wss:// 地址。');
    if (url.username || url.password || url.search || url.hash) throw new Error('请单独填写令牌，地址中不能包含凭据或参数。');
    if (url.pathname === '/') url.pathname = '/ws';
    return url.href;
  }

  function refreshNetwork(message = baseHelp, error = false) {
    const joining = !!ws && !authenticated;
    $('network-fields').hidden = authenticated;
    $('network-summary').hidden = !authenticated;
    $('network-form').classList.toggle('joined', authenticated);
    endpoint.disabled = $('token').disabled = joining;
    $('join').disabled = !!session;
    $('refresh').disabled = !authenticated || !!session;
    $('status').classList.toggle('online', authenticated);
    setCaption('status', authenticated ? '信令在线' : joining ? '正在连接' : '未连接服务器');
    setCaption('join', authenticated ? '断开服务器' : joining ? '取消连接' : '连接服务器');
    if (authenticated) {
      $('network-summary').querySelector('b').textContent = new URL(ws.url).host;
      document.querySelector('.summary-detail').textContent = '信令在线 · 可请求连接已共享的电脑';
      note('network-note', '优先使用 WebRTC 直连，请保持窗口打开。');
    } else note('network-note', message, error);
  }

  function send(msg) {
    if (ws?.readyState !== WebSocket.OPEN) return false;
    ws.send(JSON.stringify(msg));
    return true;
  }

  function disconnect(message, error = false) {
    const old = ws;
    ws = null;
    authenticated = false;
    clearTimeout(serverTimer);
    if (session && !session.manual) finish('信令断开，会话已结束。', true, false);
    if (old) old.close();
    renderDevices([]);
    refreshNetwork(message, error);
  }

  function join() {
    try {
      const url = signalUrl();
      endpoint.value = url;
      const current = new WebSocket(url);
      ws = current;
      refreshNetwork('正在验证服务器与令牌…');
      serverTimer = setTimeout(() => disconnect('服务器响应超时，请检查地址或使用手动配对。', true), 13000);
      current.onmessage = ({ data }) => {
        if (current !== ws || typeof data !== 'string') return;
        let msg;
        try { msg = JSON.parse(data); } catch { return; }
        if (!msg || typeof msg !== 'object') return;
        if (!authenticated) {
          if (msg.type === 'auth-error') return disconnect('访问令牌无效，请重新填写。', true);
          if (msg.type === 'welcome') {
            if (!msg.transports?.includes('rtc-v1')) return disconnect('请升级服务器，或改用手动配对。', true);
            if (!msg.authenticated) {
              const token = $('token').value.trim();
              if (!token) return disconnect('服务器需要访问令牌。', true);
              send({ type: 'auth', token });
              return;
            }
          } else if (msg.type !== 'auth-ok') return;
          clearTimeout(serverTimer);
          authenticated = true;
          $('token').value = '';
          refreshNetwork();
          send({ type: 'list-peers' });
          if (session?.waiting) requestPairing();
          return;
        }
        if (msg.type === 'peers-list') {
          renderDevices(Array.isArray(msg.peers) ? msg.peers : []);
          return;
        }
        const s = session;
        if (!s || s.manual) return;
        if (s.waiting && ['connect-rejected', 'error'].includes(msg.type)) {
          s.rejected = true;
          finish(msg.reason || msg.error || '连接请求被拒绝。', true);
        } else if (s.waiting && msg.type === 'connect-accepted') {
          if (msg.transport !== 'rtc-v1' || msg.targetId !== s.target ||
            typeof msg.sessionId !== 'string' || !/^[0-9a-f]{32}$/.test(msg.sessionId)) {
            return finish('远程设备不兼容，请使用新版 Windows 客户端。', true);
          }
          clearTimeout(s.timer);
          s.waiting = false;
          s.id = msg.sessionId;
          s.name = String(msg.hostname || formatted(s.target)).slice(0, 60);
          s.monitors = Array.isArray(msg.monitors) ? msg.monitors.slice(0, 16) : [];
          startPeer(s, msg.rtcIceServers);
        } else if (s.id && s.id === msg.sessionId) {
          if (msg.type === 'signal') s.peer?.handleSignal(msg.payload);
          if (msg.type === 'session-ended') finish('对方已结束会话。', false, false);
        }
      };
      current.onclose = current.onerror = () => {
        if (current === ws) disconnect(authenticated ? '连接已中断，请重新连接服务器。' : tlsHelp, true);
      };
    } catch (err) {
      disconnect(err.message, true);
      endpoint.focus();
    }
  }

  $('network-form').onsubmit = (event) => {
    event.preventDefault();
    if (!session) ws ? disconnect() : join();
  };
  $('refresh').onclick = () => send({ type: 'list-peers' });

  function updatePrompt() {
    const item = devices.find(d => d.deviceId === digits($('id').value));
    text('pin-label', item?.pinOptional ? '临时密码 · 对方已免密' : '临时密码');
    $('pin').placeholder = item?.pinOptional ? '留空即可请求连接' : '对方已免密时可留空';
  }
  $('id').oninput = () => {
    const field = $('id');
    const pos = digits(field.value.slice(0, field.selectionStart)).length;
    field.value = formatted(field.value);
    const caret = formatted(digits(field.value).slice(0, pos)).length;
    field.setSelectionRange(caret, caret);
    updatePrompt();
  };

  function renderDevices(list) {
    devices = list.filter(d => d?.transport === 'rtc-v1' && /^\d{9}$/.test(d.deviceId));
    text('count', devices.length);
    $('empty').hidden = !!devices.length;
    text('empty', authenticated ? '暂未发现设备。请在 Windows 端开启共享。' : '连接服务器后，可在这里选择已开启共享的 Windows 电脑。');
    $('list').replaceChildren();
    for (const d of devices) {
      const btn = document.createElement('button');
      btn.className = 'device';
      btn.disabled = !!session;
      const label = document.createElement('span');
      label.textContent = String(d.hostname || 'Windows').slice(0, 64);
      const number = document.createElement('small');
      number.textContent = formatted(d.deviceId);
      label.append(number);
      const hint = document.createElement('span');
      hint.textContent = d.pinOptional ? '免密 · 待确认' : '需要密码';
      btn.append(document.querySelector('a[href="#devices"] svg').cloneNode(true), label, hint,
        $('dial').querySelector('svg').cloneNode(true));
      btn.onclick = () => {
        $('id').value = number.textContent;
        $('pin').value = '';
        updatePrompt();
        (d.pinOptional ? $('dial') : $('pin')).focus();
        $('control-form').scrollIntoView({ block: 'center' });
      };
      $('list').append(btn);
    }
    updatePrompt();
  }

  function busy() {
    for (const id of ['watch', 'id', 'pin', 'manual', 'join']) $(id).disabled = !!session;
    $('refresh').disabled = !!session || !authenticated;
    $('list').querySelectorAll('button').forEach(button => button.disabled = !!session);
    setCaption('dial', session ? '取消连接' : '连接设备');
    symbol('dial', session ? 'close' : 'arrow');
  }
  function requestPairing() {
    const s = session;
    note('pair-note', '正在请求远程设备…');
    s.timer = setTimeout(() => { if (s === session) finish('设备无响应，请重试。', true); }, 12000);
    send({ type: 'connect-request', transport: 'rtc-v1', targetId: s.target,
      passcode: s.pin, mode: 'desktop', ctrlHostname: platform + ' 控制端' });
  }
  $('control-form').onsubmit = (event) => {
    event.preventDefault();
    if (session) return finish('已取消连接。');
    const target = digits($('id').value);
    if (target.length !== 9) return note('pair-note', '请输入完整的 9 位设备码。', true);
    const pin = $('pin').value;
    if (pin && !/^\d{6}$/.test(pin)) return note('pair-note', '临时密码为 6 位数字。', true);
    if (!endpoint.value.trim()) {
      endpoint.focus();
      return note('network-note', '请填写信令地址，也可以选择手动配对。', true);
    }
    session = { target, waiting: true, pin, watch: $('watch').checked };
    busy();
    if (authenticated) requestPairing();
    else {
      note('pair-note', '正在连接服务器…');
      if (!ws) join();
    }
  };

  // WT1 contains only the session identifier and ICE/SDP, never the PIN.
  const pairing = $('pairing');
  function resetManual() {
    $('manual-setup').hidden = false;
    $('manual-codes').hidden = true;
    $('offer').value = $('answer').value = $('manual-pin').value = '';
    $('manual-next').disabled = false;
    text('manual-next', '生成邀请');
    text('copy', '复制邀请');
  }
  $('manual').onclick = () => {
    if (session) return;
    resetManual();
    $('manual-watch').checked = $('watch').checked;
    note('manual-note', '');
    pairing.showModal();
  };
  pairing.oncancel = (event) => { event.preventDefault(); $('close-pair').click(); };
  $('close-pair').onclick = () => {
    if (session?.manual) finish('已取消手动配对。');
    resetManual();
    pairing.close();
  };
  $('copy').onclick = async () => {
    try {
      await navigator.clipboard.writeText($('offer').value);
      text('copy', '邀请已复制');
    } catch {
      $('offer').focus();
      $('offer').select();
      note('manual-note', '已选中邀请，请手动复制。');
    }
  };
  function generateInvitation(s) {
    if (s !== session) return;
    if (!s.signals.some(item => item.type === 'offer')) return finish('无法生成邀请，请重试。', true);
    const bytes = new TextEncoder().encode(JSON.stringify({ id: s.id, signals: s.signals }));
    let binary = '';
    for (const byte of bytes) binary += String.fromCharCode(byte);
    $('offer').value = 'WT1.' + btoa(binary);
    $('manual-setup').hidden = true;
    $('manual-codes').hidden = false;
    $('manual-next').disabled = false;
    text('manual-next', '使用应答连接');
    note('manual-note', '请在 3 分钟内交换配对码。');
  }
  function parseAnswer(value, id) {
    const code = value.replace(/\s/g, '');
    if (!code.startsWith('WT1.') || code.length > 180000) throw new Error();
    const binary = atob(code.slice(4));
    const packet = JSON.parse(new TextDecoder().decode(Uint8Array.from(binary, c => c.charCodeAt(0))));
    const signals = packet.signals;
    if (packet.id !== id || !Array.isArray(signals) || signals.length > 128 ||
        signals.filter(p => p.type === 'answer').length !== 1) throw new Error();
    for (const p of signals) {
      if (p.type === 'answer' && typeof p.sdp === 'string' && p.sdp.startsWith('v=0') && p.sdp.length < 65536) continue;
      if (p.type !== 'candidate' || typeof p.candidate !== 'string' || typeof p.mid !== 'string' ||
          !/^(?:a=)?candidate:[^\r\n\0]{1,2048}$/.test(p.candidate) || p.mid.length > 64) throw new Error();
    }
    return signals;
  }

  $('manual-next').onclick = () => {
    if (session?.manual) {
      let signals;
      try { signals = parseAnswer($('answer').value, session.id); }
      catch { return note('manual-note', '应答格式错误或与此邀请不匹配，请重新粘贴。', true); }
      $('manual-next').disabled = true;
      note('manual-note', '正在建立直连，请等待对方确认…');
      for (const signal of signals) session.peer.handleSignal(signal);
      return;
    }
    if (session) return;
    const pin = $('manual-pin').value.trim();
    if (pin && !/^\d{6}$/.test(pin)) return note('manual-note', '临时密码为 6 位数字。', true);
    const unique = Array.from(crypto.getRandomValues(new Uint8Array(16)), n => n.toString(16).padStart(2, '0')).join('');
    const s = session = { manual: true, id: 'web-' + unique, name: 'Windows 电脑',
      pin, watch: $('manual-watch').checked, monitors: [], signals: [] };
    $('manual-next').disabled = true;
    note('manual-note', '正在收集直连地址，约需 5 秒…');
    busy();
    s.timer = setTimeout(() => generateInvitation(s), 5000);
    startPeer(s, ['stun:stun.cloudflare.com:3478']);
  };

  function startPeer(s, iceServers) {
    if (!window.WaterTubeNativePeer) return finish('缺少 WebRTC 组件，请重新下载完整控制端。', true);
    const targetNote = s.manual ? 'manual-note' : 'pair-note';
    if (!s.manual) note(targetNote, '正在协商 WebRTC 连接…');
    s.peer = new window.WaterTubeNativePeer({
      sessionId: s.id, pin: s.pin, viewOnly: s.watch, iceServers,
      connectTimeoutMs: s.manual ? 180000 : 22000,
      onSignal(payload) {
        if (s !== session) return;
        if (s.manual) s.signals.push(payload);
        else send({ type: 'signal', sessionId: s.id, payload });
      },
      onStatus(state, detail) {
        if (s !== session) return;
        const route = { direct: 'P2P 直连', relay: 'TURN 中继', connected: '已连接' }[state];
        if (route) text('route', route);
        if (state === 'awaiting-approval') note(targetNote, '连接已建立，等待对方确认…');
        if (state === 'closed') finish('对方已断开连接。');
        if (state === 'failed') finish(detail || '连接失败，请重试。', true);
      },
      onApproved({ monitors } = {}) {
        if (s !== session) return;
        if (monitors?.length) s.monitors = monitors;
        showDesktop(s);
      },
      onError(reason) { if (s === session) finish(reason, true); },
      onFrame: (jpeg, width, height) => draw(s, jpeg, width, height),
      onMeta(msg) {
        if (s === session && msg.type === 'pong' && Number.isFinite(msg.ts)) rtt = Math.max(1, Date.now() - msg.ts);
      }
    });
    s.pin = $('pin').value = $('manual-pin').value = '';
    s.peer.start().catch(() => { if (s === session) finish('无法启动 WebRTC 连接。', true); });
  }

  function showDesktop(s) {
    clearTimeout(s.timer);
    if (pairing.open) { pairing.close(); resetManual(); }
    $('workspace').hidden = true;
    $('session').hidden = false;
    syncViewport();
    $('desktop').hidden = true;
    $('frame-note').hidden = false;
    text('peer-name', s.name);
    text('metrics', '');
    if (!s.peer.route) text('route', '已连接');
    $('monitor').replaceChildren();
    s.monitors.forEach((item, i) => {
      const option = document.createElement('option');
      option.textContent = '屏幕 ' + (i + 1) + (item.primary ? '（主屏）' : '') + ' · ' + item.width + ' × ' + item.height;
      option.value = String(i);
      $('monitor').append(option);
    });
    $('monitor-field').hidden = s.monitors.length < 2;
    updateViewOnly();
    applyStream();
    if (s !== session) return;
    rtt = frames = 0;
    let last = performance.now();
    streamTimer = setInterval(() => {
      const now = performance.now();
      const fps = Math.round(frames * 1000 / (now - last));
      text('metrics', (rtt ? rtt + ' ms · ' : '') + fps + ' FPS');
      last = now;
      frames = 0;
    }, 1000);
  }

  async function draw(s, jpeg, width, height) {
    if (s !== session || !s.peer.approved || width * height > 36000000) return;
    // A decoder can finish after several switches, even back to this monitor.
    const epoch = s.monitorEpoch;
    const current = () => s === session && s.peer.approved && epoch === s.monitorEpoch;
    const blob = new Blob([jpeg], { type: 'image/jpeg' });
    let bitmap, url;
    try {
      if (window.createImageBitmap) bitmap = await createImageBitmap(blob);
      else {
        bitmap = new Image();
        bitmap.src = url = URL.createObjectURL(blob);
        await bitmap.decode();
      }
      if (!current()) return;
      if (bitmap.width !== width || bitmap.height !== height) throw new Error('Frame size mismatch');
      if (canvas.width !== width) canvas.width = width;
      if (canvas.height !== height) canvas.height = height;
      context.drawImage(bitmap, 0, 0);
      if (canvas.hidden) {
        canvas.hidden = false;
        $('frame-note').hidden = true;
        updateViewOnly();
        if (document.activeElement !== $('ime') && !options.open) canvas.focus();
      }
      frames++;
    } catch (err) {
      if (current()) throw err;
    } finally {
      bitmap?.close?.();
      if (url) URL.revokeObjectURL(url);
    }
  }

  function finish(message, error = false, notify = true) {
    const s = session;
    if (!s || s.ending) return;
    s.ending = true;
    if (s.peer?.awaitingFileReceipt) message += ' 文件可能已保存，请向对方确认。';
    release();
    showKeyboard(false);
    touch.reset();
    $('file-task').hidden = true;
    resetPicker(s);
    text('file-note', '');
    session = null;
    clearTimeout(s.timer);
    clearInterval(streamTimer);
    if (s.id && notify && !s.manual) send({ type: 'end-session', sessionId: s.id });
    s.peer?.close();
    s.pin = $('pin').value = '';
    canvas.width = 1;
    canvas.height = 1;
    $('session').hidden = true;
    $('workspace').hidden = false;
    $('monitor-field').hidden = true;
    if ($('options').open) $('options').close();
    if (document.fullscreenElement) document.exitFullscreen().catch(() => {});
    if (s.manual && pairing.open) {
      resetManual();
      note('manual-note', message, error);
    } else note('pair-note', message, error);
    busy();
    // A response to a cancelled request must not be confused with a new one.
    if (s.waiting && !s.rejected && ws && !s.id) disconnect();
  }
  window.addEventListener('pagehide', () => {
    finish('已断开连接。');
    disconnect();
    $('pin').value = $('manual-pin').value = $('token').value = '';
  });

  const options = $('options');
  const presets = Array.from(document.querySelectorAll('[data-quality]'));
  let preferredFps = $('fps').value;
  function chooseQuality(name) {
    if (quality !== 'unlimited') preferredFps = $('fps').value;
    quality = name;
    for (const btn of presets) {
      const selected = btn.dataset.quality === name;
      btn.setAttribute('aria-pressed', String(selected));
      if (selected) setCaption('preferences', btn.textContent);
    }
    $('fps').disabled = name === 'unlimited';
    $('fps').value = name === 'unlimited' ? '144' : preferredFps;
    text('quality-note', name === 'unlimited' ? '不缩小画面，使用最高画质，目标 144 FPS。实际帧率取决于网络与设备。' :
      name === 'native' ? '原始屏幕分辨率，兼顾清晰度与流畅度。' : '限制画面高度，在较慢的网络下减少流量。');
  }
  function applyStream() {
    const s = session;
    if (!s?.peer?.approved) return;
    const monitor = Number($('monitor').value);
    const switching = monitor !== (s.monitor ?? 0);
    if (switching) {
      release();
      touch.reset();
      if (s !== session) return;
    }
    if (!s.peer.setStream(quality, Number($('fps').value), monitor) || s !== session || !switching) return;
    s.monitor = monitor;
    s.monitorEpoch = (s.monitorEpoch || 0) + 1;
    canvas.hidden = true;
    canvas.width = canvas.height = 1;
    $('frame-note').hidden = false;
    updateViewOnly();
  }
  presets.forEach(btn => { btn.onclick = () => chooseQuality(btn.dataset.quality); });
  document.querySelectorAll('.settings').forEach(btn => {
    btn.onclick = () => { release(); showKeyboard(false); options.showModal(); };
  });
  options.onclose = () => {
    applyStream();
    if (!$('session').hidden && !canvas.hidden) canvas.focus();
  };
  $('close-options').onclick = $('apply').onclick = () => options.close();
  const full = $('fullscreen');
  full.hidden = !$('session').requestFullscreen || !document.fullscreenEnabled;
  full.onclick = async () => {
    try {
      if (document.fullscreenElement) await document.exitFullscreen();
      else await $('session').requestFullscreen();
      canvas.focus();
    } catch { full.hidden = true; }
  };
  $('end').onclick = () => finish('已断开连接。');

  function canInput() {
    const peer = session?.peer;
    return peer?.approved && peer.canControl && !peer.viewOnly && !canvas.hidden && !document.hidden;
  }
  function input(packet) {
    if (canInput() || (packet.type === 'releaseAll' && session?.peer?.approved && !session.peer.viewOnly)) {
      return session.peer.sendInput(packet);
    }
    return false;
  }
  function key(vk, action) { input({ type: 'key', vk, action }); }
  function chord(keys) {
    for (const vk of keys) key(vk, 'down');
    for (let i = keys.length - 1; i >= 0; i--) key(keys[i], 'up');
  }
  function updateViewOnly() {
    const peer = session.peer;
    $('view').disabled = !peer.canControl;
    $('view').setAttribute('aria-pressed', String(peer.viewOnly));
    $('view').title = peer.canControl ? '切换仅观看模式' : '对方仅允许观看';
    $('view').setAttribute('aria-label', $('view').title);
    $('keyboard').disabled = !canInput();
    $('file-send').disabled = !canInput() || !peer.allowFiles || !!session.sending;
    $('file-send').title = !peer.allowFiles ? '对方未允许传文件' :
      peer.viewOnly ? '仅观看时不能传文件' : '发送文件到对方电脑';
    if (peer.viewOnly) showKeyboard(false);
  }
  $('view').onclick = () => {
    const s = session;
    if (!s?.peer?.approved || !s.peer.canControl) return;
    release();
    if (s !== session) return;
    resetPicker(s);
    s.peer.setViewOnly(!s.peer.viewOnly);
    if (s !== session) return;
    updateViewOnly();
    canvas.focus();
  };

  // The picker is opened only by a user action and tied to this approved peer.
  let picker = $('file-picker');
  function resetPicker(s) {
    s.pendingFile = null;
    picker.onchange = null;
    picker.value = '';
  }
  $('file-send').onclick = () => {
    const s = session;
    if (!canInput() || !s.peer.allowFiles || s.sending) return;
    release();
    if (s !== session) return;
    showKeyboard(false);
    resetPicker(s);
    // Delayed native results must never reach another request or peer.
    const next = picker.cloneNode(false);
    picker.replaceWith(next);
    picker = next;
    next.onchange = () => {
      const file = next.files[0];
      next.value = '';
      next.onchange = null;
      if (!file || next !== picker || s !== session) return;
      // Android can deliver the file before the WebView resumes.
      if (document.hidden) { s.pendingFile = file; return; }
      return sendPickedFile(s, file);
    };
    picker.click();
  };
  async function sendPickedFile(s, file) {
    if (s !== session || !canInput() || !s.peer.allowFiles || s.sending) return;
    const meter = $('file-progress');
    $('file-task').hidden = false;
    meter.hidden = true;
    $('file-close').disabled = false;
    text('file-close', '关闭');
    if (!file.size || file.size > 1024 ** 3) {
      text('file-note', '请选择非空文件，单个文件最大 1 GiB。');
      return;
    }
    s.sending = true;
    updateViewOnly();
    meter.value = 0;
    meter.hidden = false;
    text('file-close', '取消');
    text('file-note', '等待对方接收 · ' + file.name);
    try {
      await s.peer.sendFile(file, (sent, total) => {
        if (s !== session || !s.sending) return;
        meter.value = sent / total;
        if (sent === total) { $('file-close').disabled = true; text('file-close', '等回执'); }
        text('file-note', (sent === total ? '等待保存' : Math.floor(meter.value * 100) + '%') + ' · ' + file.name);
      });
      if (s === session) text('file-note', '对方已保存 · ' + file.name);
    } catch (e) {
      if (s === session) text('file-note', e.message || '发送失败，请重试。');
    } finally {
      s.sending = false;
      if (s === session) {
        meter.hidden = true;
        $('file-close').disabled = false;
        text('file-close', '关闭');
        updateViewOnly();
      }
    }
  }
  $('file-close').onclick = () => {
    if (session?.sending) session.peer.cancelFile();
    else $('file-task').hidden = true;
  };

  const tray = $('keypad'), ime = $('ime');
  const modes = [...document.querySelectorAll('[data-panel]')];
  let keyboardMode = matchMedia('(pointer: coarse)').matches ? 'phone' : 'pc-keys';
  function showKeyboard(on, mode = keyboardMode) {
    const gestures = mode === 'pointer';
    if (on && !gestures && !canInput()) return;
    if (on && !gestures) keyboardMode = mode;
    tray.hidden = !on;
    $('keyboard').setAttribute('aria-expanded', String(on && !gestures));
    $('gestures').setAttribute('aria-expanded', String(on && gestures));
    $('key-modes').hidden = gestures;
    $('touch-heading').hidden = !gestures;
    for (const btn of modes) btn.setAttribute('aria-pressed', String(btn.dataset.panel === mode));
    for (const panel of tray.querySelectorAll('.tray-panel')) panel.hidden = !on || panel.id !== mode;
    if (gameEdit) toggleEdit(false);
    $('game-overlay').hidden = !on || mode !== 'gaming';
    if (on && mode === 'phone') ime.focus({ preventScroll: true });
    else {
      ime.blur();
      if (on || !$('session').hidden) canvas.focus({ preventScroll: true });
    }
  }
  function changeTray(mode) {
    release();
    if (!session?.peer?.approved) return;
    showKeyboard(!!mode, mode);
  }
  $('keyboard').onclick = () => changeTray($('keyboard').getAttribute('aria-expanded') === 'true' ? null : keyboardMode);
  $('gestures').onclick = () => changeTray($('gestures').getAttribute('aria-expanded') === 'true' ? null : 'pointer');
  $('hide-keypad').onclick = () => changeTray(null);
  for (const btn of modes) btn.onclick = () => changeTray(btn.dataset.panel);

  // WebViews can resize the layout viewport or just the visual viewport for the IME.
  function syncViewport() {
    if ($('session').hidden || !window.visualViewport) return;
    const vv = window.visualViewport;
    if (vv.scale !== 1) return;
    $('session').style.height = vv.height + 'px';
    $('session').style.top = vv.offsetTop + 'px';
  }
  window.visualViewport?.addEventListener('resize', syncViewport);
  window.visualViewport?.addEventListener('scroll', syncViewport);

  // Process committed text only. Some IMEs dispatch their final input after
  // compositionend; coalesce the two events using the textarea's actual value.
  let composing = false, commitTimer;
  function resetText() {
    clearTimeout(commitTimer);
    composing = false;
    ime.value = '';
  }
  function commitText() {
    clearTimeout(commitTimer);
    if (document.activeElement !== ime || tray.hidden || !canInput()) return resetText();
    if (composing) return;
    const value = ime.value.replace(/\r\n?/g, '\n').replace(/[\x00-\x08\x0b-\x1f\x7f-\x9f]/g, '');
    ime.value = '';
    let chunk = '';
    for (const c of value) {
      if (chunk.length + c.length > 500) {
        input({ type: 'text', text: chunk });
        chunk = '';
      }
      chunk += c;
    }
    if (chunk) input({ type: 'text', text: chunk });
  }
  ime.addEventListener('compositionstart', () => { composing = true; });
  ime.addEventListener('compositionend', () => { composing = false; commitTimer = setTimeout(commitText, 0); });
  ime.oninput = e => {
    if (!canInput() || tray.hidden || document.activeElement !== ime) return resetText();
    if (!e.isComposing && !composing) commitText();
  };
  ime.onbeforeinput = e => {
    if (composing || e.isComposing || ime.value) return;
    const vk = { deleteContentBackward: 8, deleteContentForward: 46, insertLineBreak: 13, insertParagraph: 13 }[e.inputType];
    if (vk) { e.preventDefault(); chord([vk]); }
  };
  ime.onkeydown = e => {
    if (e.isComposing || composing || e.keyCode === 229 || ime.value) return;
    if (e.key === 'Escape') { changeTray(null); return; }
    const vk = { Backspace: 8, Enter: 13, Delete: 46, ArrowLeft: 37, ArrowUp: 38, ArrowRight: 39, ArrowDown: 40 }[e.key];
    if (vk) { e.preventDefault(); chord([vk]); }
  };
  ime.onblur = resetText;
  for (const btn of $('phone').querySelectorAll('button')) {
    btn.onpointerdown = e => e.preventDefault();
    btn.onclick = () => { ime.focus({ preventScroll: true }); chord([Number(btn.dataset.vk)]); };
  }

  // A 104-key layout. Modifiers latch for a single chord, including combinations.
  const keyRows = [
    ['Esc', ...Array.from({length: 12}, (_, i) => 'F' + (i + 1)), 'PrtSc', 'ScrLk', 'Pause'],
    ['\x60', ...'1234567890-=', '退格', 'Ins', 'Home', 'PgUp', 'Num', 'N/', 'N*', 'N-'],
    ['Tab', ...'QWERTYUIOP[]\\', 'Del', 'End', 'PgDn', 'N7', 'N8', 'N9', 'N+'],
    ['Caps', ..."ASDFGHJKL;'", '回车', 'N4', 'N5', 'N6'],
    ['Shift', ...'ZXCVBNM,./', '右Shift', '↑', 'N1', 'N2', 'N3', 'N回车'],
    ['Ctrl', 'Win', 'Alt', '空格', '右Alt', '右Win', '菜单', '右Ctrl', '←', '↓', '→', 'N0', 'N.']
  ];
  const keys = {
    Esc: 27, PrtSc: 44, ScrLk: 145, Pause: 19, 退格: 8, Ins: 45, Home: 36, PgUp: 33, Num: 144,
    Tab: 9, Del: 46, End: 35, PgDn: 34, Caps: 20, 回车: 13, Shift: 16, 右Shift: 161,
    Ctrl: 17, Win: 91, Alt: 18, 空格: 32, 右Alt: 165, 右Win: 92, 菜单: 93, 右Ctrl: 163,
    '←': 37, '↑': 38, '→': 39, '↓': 40, 'N/': 111, 'N*': 106, 'N-': 109, 'N+': 107,
    'N回车': 13, 'N.': 110, '\x60': 192, '-': 189, '=': 187, '[': 219, ']': 221,
    '\\': 220, ';': 186, "'": 222, ',': 188, '.': 190, '/': 191
  };
  const modifiers = new Map();
  function clearModifiers() {
    for (const btn of modifiers.values()) btn.setAttribute('aria-pressed', 'false');
    modifiers.clear();
  }
  function button(label) {
    const btn = document.createElement('button');
    btn.textContent = label;
    return btn;
  }
  const keyboard = document.createElement('div');
  keyboard.className = 'keyboard-layout';
  // Quarter-key units keep the navigation cluster and numeric keypad aligned.
  const starts = { F1: 8, F5: 26, F9: 44, PrtSc: 62, Ins: 62, Del: 62, '↑': 66, '←': 62,
    Num: 76, N7: 76, N4: 76, N1: 76, N0: 76 };
  const widths = { 退格: 8, Tab: 6, '\\': 6, Caps: 7, 回车: 9, Shift: 9, 右Shift: 11, 空格: 25, N0: 8 };
  for (const [i, row] of keyRows.entries()) {
    let col = 0;
    for (const label of row) {
      const btn = button(label);
      col = starts[label] ?? col;
      const width = widths[label] || (i === 5 && col < 60 ? 5 : 4);
      btn.style.gridColumn = (col + 1) + ' / span ' + width;
      btn.style.gridRow = (i + 1) + ' / span ' + (['N+', 'N回车'].includes(label) ? 2 : 1);
      col += width;
      const vk = keys[label] ||= /^F\d+$/.test(label) ? 111 + Number(label.slice(1)) :
        /^N\d$/.test(label) ? 96 + Number(label[1]) : label.charCodeAt(0);
      $('game-choice').add(new Option(label, label));
      const modifier = /^(右)?(Ctrl|Alt|Shift|Win)$/.test(label);
      if (modifier) btn.setAttribute('aria-pressed', 'false');
      btn.onclick = () => {
        if (modifier) {
          if (modifiers.has(vk)) modifiers.delete(vk);
          else modifiers.set(vk, btn);
          btn.setAttribute('aria-pressed', String(modifiers.has(vk)));
        } else {
          chord([...modifiers.keys(), vk]);
          clearModifiers();
        }
      };
      keyboard.append(btn);
    }
  }
  $('pc-keys').append(keyboard);
  const shortcuts = {
    显示桌面: 'Win D', 文件管理: 'Win E', 切换窗口: 'Alt Tab', 任务视图: 'Win Tab',
    任务管理器: 'Ctrl Shift Esc', 最小化: 'Win ↓', 左分屏: 'Win ←', 右分屏: 'Win →',
    全选: 'Ctrl A', 复制: 'Ctrl C', 粘贴: 'Ctrl V', 剪切: 'Ctrl X', 撤销: 'Ctrl Z', 保存: 'Ctrl S',
    查找: 'Ctrl F', 切换输入法: 'Win 空格'
  };
  for (const [name, combo] of Object.entries(shortcuts)) {
    const btn = button(name);
    const hint = document.createElement('span');
    hint.textContent = combo.replaceAll(' ', '+');
    btn.append(hint);
    btn.onclick = () => chord(combo.split(' ').map(k => keys[k]));
    $('shortcuts').append(btn);
  }

  // Store layout only. During editing the keys can be dragged without
  // forwarding clicks or keypresses. Positions remain relative on rotation.
  const overlay = $('game-overlay'), held = new Map(), physical = new Map();
  function isHeld(vk) {
    return [...held.values(), ...physical.values()].includes(vk);
  }
  const defaults = () => [
    { label: 'W', x: .20, y: .54 }, { label: 'A', x: .07, y: .78 },
    { label: 'S', x: .20, y: .78 }, { label: 'D', x: .33, y: .78 },
    { label: 'E', x: .82, y: .54 }, { label: '空格', x: .89, y: .78 }
  ];
  let gameEdit = false, selected, dragging, layout = defaults();
  const layoutKey = 'wt_keyboard_layout';
  try {
    const data = JSON.parse(localStorage.getItem(layoutKey));
    if (Array.isArray(data) && data.length && data.length <= 20 &&
        data.every(p => typeof p?.label === 'string' && Number.isInteger(keys[p.label]) &&
          Number.isFinite(p.x) && p.x >= 0 && p.x <= 1 && Number.isFinite(p.y) && p.y >= 0 && p.y <= 1)) layout = data;
  } catch {}
  const gameHelp = () => text('game-help', gameEdit ? '拖动按键调整位置，点按选中后可删除。最多 20 个键。' :
    '按住可连续移动，支持同时按下多个键。收起键盘即可隐藏。');
  function saveLayout() {
    try { localStorage.setItem(layoutKey, JSON.stringify(layout)); }
    catch { text('game-help', '当前浏览器未允许保存，布局仅本次生效。'); }
  }
  function position(btn, p) {
    btn.style.left = 'clamp(24px, ' + (p.x * 100) + '%, 100% - 24px)';
    btn.style.top = 'clamp(24px, ' + (p.y * 100) + '%, 100% - 24px)';
  }
  function selectGameKey(item) {
    selected = item;
    [...overlay.children].forEach((btn, i) => btn.classList.toggle('selected', layout[i] === item));
    $('game-delete').disabled = !item || layout.length === 1;
    $('game-add').disabled = layout.length >= 20;
  }
  function paintLayout() {
    overlay.replaceChildren();
    for (const item of layout) {
      const btn = button(item.label);
      const vk = keys[item.label];
      position(btn, item);
      btn.oncontextmenu = e => e.preventDefault();
      btn.onpointerdown = e => {
        e.preventDefault();
        if (!canInput() || e.button !== 0 || dragging != null || held.has(e.pointerId)) return;
        try { btn.setPointerCapture(e.pointerId); } catch { return; }
        if (gameEdit) {
          selectGameKey(item);
          dragging = e.pointerId;
        } else {
          const down = isHeld(vk);
          held.set(e.pointerId, vk);
          btn.setAttribute('aria-pressed', 'true');
          if (!down) key(vk, 'down');
        }
      };
      btn.onpointermove = e => {
        if (!gameEdit || e.pointerId !== dragging) return;
        const rect = overlay.getBoundingClientRect();
        if (!rect.width || !rect.height) return;
        item.x = Math.max(0, Math.min(1, (e.clientX - rect.left) / rect.width));
        item.y = Math.max(0, Math.min(1, (e.clientY - rect.top) / rect.height));
        position(btn, item);
      };
      btn.onlostpointercapture = btn.onpointercancel = btn.onpointerup = e => {
        if (dragging === e.pointerId) { dragging = null; saveLayout(); }
        if (held.delete(e.pointerId)) {
          if (!isHeld(vk)) key(vk, 'up');
          if (![...held.values()].includes(vk)) btn.setAttribute('aria-pressed', 'false');
        }
      };
      overlay.append(btn);
    }
    selectGameKey(null);
  }
  function toggleEdit(on) {
    gameEdit = on;
    overlay.classList.toggle('editing', on);
    text('game-edit', on ? '完成' : '编辑键位');
    for (const id of ['game-add', 'game-delete', 'game-choice', 'game-reset']) $(id).hidden = !on;
    selectGameKey(null);
    gameHelp();
  }
  $('game-edit').onclick = () => { release(); toggleEdit(!gameEdit); };
  $('game-add').onclick = () => {
    const label = $('game-choice').value;
    if (layout.length >= 20 || !Number.isInteger(keys[label])) return;
    const existent = layout.find(p => keys[p.label] === keys[label]);
    if (existent) {
      selectGameKey(existent);
      text('game-help', '已选中相同按键，拖动即可调整位置。');
      return;
    }
    const item = { label, x: .5, y: .35 };
    layout.push(item);
    paintLayout();
    selectGameKey(item);
    gameHelp();
    saveLayout();
  };
  $('game-delete').onclick = () => {
    if (selected && layout.length > 1) {
      layout.splice(layout.indexOf(selected), 1);
      paintLayout();
      gameHelp();
      saveLayout();
    }
  };
  $('game-reset').onclick = () => { layout = defaults(); paintLayout(); gameHelp(); saveLayout(); };
  $('game-choice').value = 'Q';
  paintLayout();
  gameHelp();

  const touch = new window.WaterTubeTouch({
    canvas, stage: $('stage'), isViewOnly: () => !canInput() || gameEdit, onInput: input,
    onZoom: scale => {
      text('zoom-reset', Math.round(scale * 100) + '%');
      $('zoom-out').disabled = scale <= 1;
      $('zoom-in').disabled = scale >= 5;
    }
  });
  function setTouchMode(trackpad) {
    $('direct').setAttribute('aria-pressed', String(!trackpad));
    $('trackpad').setAttribute('aria-pressed', String(trackpad));
    touch.setMode(trackpad ? 'trackpad' : 'touch');
    text('gesture-help', (trackpad ? '单指滑动移动光标，轻点单击。' : '轻点单击，长按松开右击，放大后滑动平移。') +
      '按住再移动可拖拽，双指轻点右击、滑动滚动、捏合缩放。');
  }
  setTouchMode(false);
  $('direct').onclick = () => setTouchMode(false);
  $('trackpad').onclick = () => setTouchMode(true);
  $('zoom-reset').onclick = () => touch.reset();
  $('zoom-in').onclick = () => touch.zoomBy(1.25);
  $('zoom-out').onclick = () => touch.zoomBy(.8);

  function release() {
    physical.clear();
    touch.release();
    input({ type: 'releaseAll' });
    clearModifiers();
    resetText();
    held.clear();
    dragging = null;
    for (const btn of overlay.children) btn.setAttribute('aria-pressed', 'false');
  }
  // Capture physical keys only while the remote picture has keyboard focus.
  function physicalId(e) {
    return e.code && e.code !== 'Unidentified' ? e.code : e.keyCode;
  }
  canvas.addEventListener('keydown', e => {
    if (e.key === 'Escape') { canvas.blur(); return; }
    if (!canInput() || e.metaKey || e.isComposing || e.keyCode === 229 || gameEdit) return;
    const vk = /^Key[A-Z]$/.test(e.code) ? keys[e.code.slice(3)] :
      /^Digit\d$/.test(e.code) ? keys[e.code.slice(5)] : e.keyCode;
    if (!vk || vk > 254) return;
    e.preventDefault();
    physical.set(physicalId(e), vk);
    key(vk, 'down');
  });
  canvas.addEventListener('keyup', e => {
    // Meta/IME can take over between down and up. Release only keys sent here.
    const code = physicalId(e);
    const vk = physical.get(code);
    if (!vk) return;
    physical.delete(code);
    e.preventDefault();
    if (!isHeld(vk)) key(vk, 'up');
  });
  canvas.onblur = release;
  window.addEventListener('blur', release);
  document.addEventListener('visibilitychange', () => {
    if (document.hidden) release();
    else if (session && !$('session').hidden) {
      updateViewOnly();
      const file = session.pendingFile;
      session.pendingFile = null;
      if (file) sendPickedFile(session, file);
    }
  });
})();

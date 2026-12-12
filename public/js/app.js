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
      onApproved() { if (s === session) showDesktop(s); },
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
    if (pairing.open) { pairing.close(); resetManual(); }
    $('workspace').hidden = true;
    $('session').hidden = false;
    $('desktop').hidden = true;
    $('frame-note').hidden = false;
    text('peer-name', s.name);
    text('metrics', '');
    if (!s.peer.route) text('route', '已连接');
    $('monitor').replaceChildren();
    s.monitors.forEach((item, i) => {
      const option = document.createElement('option');
      option.textContent = '屏幕 ' + (i + 1) + ' · ' + item.width + ' × ' + item.height;
      option.value = String(i);
      $('monitor').append(option);
    });
    $('monitor-field').hidden = s.monitors.length < 2;
    updateViewOnly();
    applyStream();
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
    const blob = new Blob([jpeg], { type: 'image/jpeg' });
    let bitmap, url;
    try {
      if (window.createImageBitmap) bitmap = await createImageBitmap(blob);
      else {
        bitmap = new Image();
        bitmap.src = url = URL.createObjectURL(blob);
        await bitmap.decode();
      }
      if (s !== session || !s.peer.approved) return;
      if (bitmap.width !== width || bitmap.height !== height) throw new Error('Frame size mismatch');
      if (canvas.width !== width) canvas.width = width;
      if (canvas.height !== height) canvas.height = height;
      context.drawImage(bitmap, 0, 0);
      if (canvas.hidden) {
        canvas.hidden = false;
        $('frame-note').hidden = true;
        canvas.focus();
      }
      frames++;
    } finally {
      bitmap?.close?.();
      if (url) URL.revokeObjectURL(url);
    }
  }

  function finish(message, error = false, notify = true) {
    const s = session;
    if (!s) return;
    release();
    showKeyboard(false);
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
    $('token').value = '';
  });

  const options = $('options');
  const presets = Array.from(document.querySelectorAll('[data-quality]'));
  function chooseQuality(name) {
    quality = name;
    for (const btn of presets) {
      const selected = btn.dataset.quality === name;
      btn.setAttribute('aria-pressed', String(selected));
      if (selected) setCaption('preferences', btn.textContent);
    }
    $('fps').disabled = name === 'unlimited';
    if (name === 'unlimited') $('fps').value = '144';
    else if (name === 'native') $('fps').value = '60';
    text('quality-note', name === 'unlimited' ? '不缩小画面，使用最高画质，目标 144 FPS。实际帧率取决于网络与设备。' :
      name === 'native' ? '原始屏幕分辨率，兼顾清晰度与流畅度。' : '限制画面高度，在较慢的网络下减少流量。');
  }
  function applyStream() {
    session?.peer?.setStream(quality, Number($('fps').value), Number($('monitor').value));
  }
  presets.forEach(btn => { btn.onclick = () => chooseQuality(btn.dataset.quality); });
  document.querySelectorAll('.settings').forEach(btn => {
    btn.onclick = () => { release(); options.showModal(); };
  });
  options.onclose = () => {
    applyStream();
    if (!$('session').hidden) canvas.focus();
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

  function input(packet) {
    if (session?.peer?.approved && !canvas.hidden) session.peer.sendInput(packet);
  }
  function key(vk, action) { input({ type: 'key', vk, action }); }
  function mouse(point, button, action) { input({ type: 'mouse', ...point, button, action }); }
  function updateViewOnly() {
    const peer = session.peer;
    $('view').disabled = !peer.canControl;
    $('view').setAttribute('aria-pressed', String(peer.viewOnly));
    $('view').title = peer.canControl ? '切换仅观看模式' : '对方仅允许观看';
    $('view').setAttribute('aria-label', $('view').title);
    $('keyboard').disabled = peer.viewOnly;
    if (peer.viewOnly) showKeyboard(false);
  }
  $('view').onclick = () => {
    release();
    session.peer.setViewOnly(!session.peer.viewOnly);
    updateViewOnly();
    canvas.focus();
  };
  function showKeyboard(on) {
    $('keypad').hidden = !on;
    $('keyboard').setAttribute('aria-expanded', String(on));
  }
  $('keyboard').onclick = () => {
    release();
    showKeyboard($('keypad').hidden);
    canvas.focus();
  };

  // Each onscreen modifier applies to the next key only.
  const modifiers = new Map();
  const special = { 'Esc': 27, 'Tab': 9, '空格': 32, '退格': 8, '回车': 13,
    'Ctrl': 17, 'Alt': 18, 'Shift': 16, '↑': 38, '↓': 40, '←': 37, '→': 39, '.': 190 };
  function clearModifiers() {
    for (const btn of modifiers.values()) btn.setAttribute('aria-pressed', 'false');
    modifiers.clear();
  }
  for (const row of ['1234567890', 'QWERTYUIOP', 'ASDFGHJKL', 'ZXCVBNM.',
    ['Esc', 'Ctrl', 'Alt', 'Shift', 'Tab', '空格', '退格', '回车'], ['←', '↑', '↓', '→']]) {
    const group = document.createElement('div');
    for (const label of row) {
      const btn = document.createElement('button');
      btn.textContent = label;
      const vk = special[label] || label.charCodeAt(0);
      btn.onclick = () => {
        if (['Ctrl', 'Alt', 'Shift'].includes(label)) {
          if (modifiers.has(vk)) modifiers.delete(vk);
          else modifiers.set(vk, btn);
          btn.setAttribute('aria-pressed', String(modifiers.has(vk)));
          return;
        }
        for (const mod of modifiers.keys()) key(mod, 'down');
        key(vk, 'down');
        key(vk, 'up');
        for (const mod of modifiers.keys()) key(mod, 'up');
        clearModifiers();
      };
      group.append(btn);
    }
    $('keypad').append(group);
  }

  // Ignore letterboxed areas and normalize coordinates against the actual image.
  function point(e, clip) {
    const bounds = canvas.getBoundingClientRect();
    const ratio = Math.min(bounds.width / canvas.width, bounds.height / canvas.height);
    const w = canvas.width * ratio, h = canvas.height * ratio;
    const x = (e.clientX - bounds.left - (bounds.width - w) / 2) / w;
    const y = (e.clientY - bounds.top - (bounds.height - h) / 2) / h;
    if (!clip && (x < 0 || y < 0 || x > 1 || y > 1)) return;
    return { x: Math.max(0, Math.min(x, 1)), y: Math.max(0, Math.min(y, 1)) };
  }
  let finger, lastMove = 0;
  const touches = new Set();
  const buttons = ['left', 'middle', 'right'];
  function release() {
    input({ type: 'releaseAll' });
    finger = null;
    touches.clear();
    clearModifiers();
  }
  canvas.oncontextmenu = e => e.preventDefault();
  canvas.onpointerdown = (e) => {
    if (session?.peer?.viewOnly) return;
    const p = point(e);
    if (!p) return;
    e.preventDefault();
    canvas.focus();
    canvas.setPointerCapture(e.pointerId);
    if (e.pointerType !== 'touch') return mouse(p, buttons[e.button] || 'left', 'down');
    touches.add(e.pointerId);
    if (touches.size === 1) {
      finger = { id: e.pointerId, p, x: e.clientX, y: e.clientY, start: performance.now() };
    } else if (finger) {
      if (finger.drag) input({ type: 'releaseAll' });
      finger.scroll = true;
      finger.drag = false;
      finger.y = e.clientY;
      finger.id = e.pointerId;
    }
  };
  canvas.onpointermove = (e) => {
    if (session?.peer?.viewOnly) return;
    const p = point(e, !!e.buttons);
    if (!p) return;
    if (e.pointerType === 'touch') {
      if (!finger || finger.id !== e.pointerId) return;
      if (finger.scroll) {
        const delta = e.clientY - finger.y;
        if (Math.abs(delta) > 14) {
          input({ type: 'wheel', dx: 0, dy: 120 * Math.sign(delta) });
          finger.y = e.clientY;
        }
        return;
      }
      if (!finger.drag) {
        if (Math.hypot(e.clientX - finger.x, e.clientY - finger.y) < 7) return;
        mouse(finger.p, 'left', 'down');
        finger.drag = true;
      }
    }
    if (performance.now() - lastMove < 12) return;
    lastMove = performance.now();
    input({ type: 'move', ...p });
  };
  canvas.onpointerup = (e) => {
    const p = point(e, true);
    if (e.pointerType !== 'touch') return mouse(p, buttons[e.button] || 'left', 'up');
    if (!touches.delete(e.pointerId) || !finger) return;
    if (finger.drag) mouse(p, 'left', 'up');
    else if (!finger.scroll) mouse(p, performance.now() - finger.start > 520 ? 'right' : 'left', 'click');
    if (!touches.size) finger = null;
  };
  canvas.onpointercancel = release;
  canvas.addEventListener('wheel', (e) => {
    if (e.ctrlKey || session?.peer?.viewOnly || !point(e)) return;
    e.preventDefault();
    input({ type: 'wheel', dx: 120 * Math.sign(e.deltaX), dy: -120 * Math.sign(e.deltaY) });
  }, { passive: false });
  for (const action of ['down', 'up']) {
    canvas.addEventListener('key' + action, (e) => {
      if (e.key === 'Escape') { canvas.blur(); return; }
      if (session?.peer?.viewOnly || e.metaKey || e.isComposing || !e.keyCode || e.keyCode > 254) return;
      e.preventDefault();
      key(e.keyCode, action);
    });
  }
  canvas.onblur = release;
  window.addEventListener('blur', release);
  document.addEventListener('visibilitychange', () => { if (document.hidden) release(); });
})();

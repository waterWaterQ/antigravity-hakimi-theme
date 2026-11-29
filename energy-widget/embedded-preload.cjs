(() => {
  if (!process.isMainFrame || !['localhost', '127.0.0.1'].includes(location.hostname)) return;
  const { ipcRenderer } = require('electron');
  const channel = 'hakimi:energy-widget';
  const rootId = 'hakimi-embedded-energy';
  const compact = new Intl.NumberFormat('en', { notation: 'compact', maximumFractionDigits: 1 });
  const clock = new Intl.DateTimeFormat('zh-CN', { hour: '2-digit', minute: '2-digit', hourCycle: 'h23' });
  const percent = value => Number.isFinite(value) ? Math.round(value) + '%' : '--';
  const resetLabel = (time, weekly) => {
    if (!time || time <= Date.now()) return '已重置';
    const date = new Date(Math.ceil(time / 60000) * 60000);
    return '↻ ' + (weekly ? (date.getMonth() + 1) + '/' + date.getDate() + ' ' : '') + clock.format(date);
  };

  async function mount(attempt = 0) {
    if (document.getElementById(rootId)) return;
    let data = await ipcRenderer.invoke(channel, 'read').catch(() => null);
    if (!data) {
      if (attempt < 12) setTimeout(() => mount(attempt + 1), 350);
      return;
    }
    if (document.getElementById(rootId)) return;
    let settings = data.settings;
    let details = false;
    let pinned = '';
    let latest = '';
    let gesture;
    let positioning;
    let reading = false;
    const host = document.createElement('div');
    host.id = rootId;
    host.style.cssText = 'position:fixed;z-index:40;pointer-events:none;display:none';
    const shadow = host.attachShadow({ mode: 'open' });
    shadow.innerHTML = `
      <style>
        :host {color-scheme:dark;font:12px/1.4 "Segoe UI","Microsoft YaHei UI",sans-serif}
        [hidden] {display:none!important}
        * {box-sizing:border-box}
        article {pointer-events:auto;width:100%;overflow:auto;max-height:calc(100vh - 16px);user-select:none;-webkit-app-region:no-drag;
          background:radial-gradient(ellipse at 0 0,#2a2450 0,transparent 60%),linear-gradient(140deg,#16132e,#211a39);
          color:#eee9f7;border:1px solid #a292b77a;border-radius:13px;box-shadow:0 4px 13px #0907189e}
        button {font:inherit;color:inherit;background:#ffffff12;border:1px solid #d8b9ee45;border-radius:6px;
          padding:2px 6px;cursor:pointer;text-align:center}
        button:hover,button:focus-visible {background:#ffffff24;border-color:#e1c6ed}
        button[aria-pressed="true"] {background:#575078;color:#fff}
        header {display:flex;align-items:center;gap:5px;cursor:grab;touch-action:none;padding:8px 9px 5px}
        header:active,.capsule:active {cursor:grabbing}
        .pool {max-width:120px;overflow:hidden;text-overflow:ellipsis;white-space:nowrap;color:#ebd9b3;font-weight:650}
        .spacer {flex:1}
        .tracks {padding:0 10px}
        .row {display:flex;align-items:center;justify-content:space-between;gap:5px}
        .row strong {font-variant-numeric:tabular-nums}
        small {color:#c9bdd7;font-size:10px}
        .bar {height:4px;border-radius:9px;background:#5646706b;overflow:hidden;margin:4px 0 7px}
        i {height:100%;display:block;border-radius:inherit;background:var(--gauge,#a38de0)}
        footer {display:flex;justify-content:space-between;align-items:center;padding:3px 10px 8px;color:#e9d6a9}
        .status {padding:0 10px 6px;color:#f6d29f}
        .details {padding:0 10px 9px;color:#e3d8ec}
        .details .row {margin-top:4px}
        .title {overflow:hidden;text-overflow:ellipsis;white-space:nowrap}
        .caps {display:flex;gap:4px;flex-wrap:wrap;margin-top:5px}
        .capsule {width:100%;height:30px;border:0;touch-action:none;color:#eedab2;white-space:nowrap;font-weight:650;
          cursor:grab;background:transparent}
        .capsule:hover {background:#ffffff14}
        .folded {border-radius:100px}
      </style>
      <article aria-label="Antigravity 能量条">
        <div class="expanded">
          <header title="拖动调整位置">
            <button class="pool" type="button" title="切换模型池"></button><span class="spacer"></span>
            <button class="fold" type="button" aria-label="微缩能量条" title="微缩能量条">−</button>
          </header>
          <div class="tracks">
            <div class="row"><span>5 小时</span><small class="five-reset"></small><strong class="five-value"></strong></div>
            <div class="bar" aria-hidden="true"><i class="five-bar"></i></div>
            <div class="row"><span>每周</span><small class="week-reset"></small><strong class="week-value"></strong></div>
            <div class="bar" aria-hidden="true"><i class="week-bar"></i></div>
          </div>
          <div class="status" role="status" hidden></div>
          <footer><span class="context"></span><button class="more" type="button" aria-expanded="false">详情</button></footer>
          <div class="details" hidden>
            <div class="row"><span class="title"></span><button class="older" type="button" title="切换查看最近对话">切换</button></div>
            <div class="row"><small>上下文</small><span class="tokens"></span></div>
            <div class="row"><small>上次回复 / 缓存命中</small><span class="last"></span></div>
            <div class="row"><small>本对话累计</small><span class="total"></span></div>
            <div class="caps">
              <button type="button" data-limit="128000">128k</button><button type="button" data-limit="150000">150k</button>
              <button type="button" data-limit="200000">200k</button><button type="button" data-limit="300000">300k</button>
            </div>
            <div class="caps"><button class="refresh" type="button">刷新额度</button><button class="copy" type="button">复制 /compact</button></div>
          </div>
        </div>
        <button class="capsule" type="button" title="单击展开 · 按住拖动" hidden></button>
      </article>`;
    document.body.append(host);
    const $ = name => shadow.querySelector('.' + name);
    const article = shadow.querySelector('article');
    const header = shadow.querySelector('header');
    const show = (element, value) => { element.hidden = !value; };
    const text = (name, value) => { const node = $(name); if (node.textContent !== value) node.textContent = value; };

    function sidebarRect() {
      const candidates = document.querySelectorAll('[data-hk-surface="sidebar"], aside, nav, [role="navigation"]');
      let best = null;
      for (const candidate of candidates) {
        const rect = candidate.getBoundingClientRect();
        if (rect.left > 42 || rect.right < 90 || rect.width > Math.min(460, innerWidth * 0.65) ||
            rect.height < innerHeight * 0.4) continue;
        if (!best || rect.height > best.height) best = rect;
      }
      return best;
    }

    function place() {
      if (settings.displayMode === 'Hidden') return;
      const rect = sidebarRect();
      const width = Math.max(0, Math.min(settings.displayMode === 'Collapsed' ? 147 : 222,
        (rect?.width || 248) - 16, innerWidth - 16));
      host.style.width = width + 'px';
      const clamp = (value, max) => Math.min(Math.max(8, max), Math.max(8, value));
      const x = gesture?.moved ? gesture.x : settings.offsetX;
      const y = gesture?.moved ? gesture.y : settings.offsetY;
      host.style.left = clamp((rect?.left || 0) + 12 + x, innerWidth - width - 8) + 'px';
      host.style.top = clamp((rect?.bottom || innerHeight) - 46 - article.offsetHeight + y,
        innerHeight - article.offsetHeight - 8) + 'px';
    }

    function arrange() {
      if (positioning) return;
      positioning = requestAnimationFrame(() => { positioning = 0; place(); });
    }

    function render() {
      const group = data.quota.groups.find(g => g.id === settings.activeGroupId) || data.quota.groups[0];
      const current = data.recent.find(item => item.id === pinned) || data.recent[0];
      const usage = current && Math.min(100, Math.max(0, 100 * current.context / settings.contextLimitTokens));
      const contextLabel = '上下文 ' + percent(usage);
      text('pool', '✦ ' + (group?.name || '额度'));
      $('pool').disabled = data.quota.groups.length < 2;
      function track(prefix, kind) {
        const bucket = group?.buckets.find(row => row.window === kind);
        const remaining = bucket ? bucket.remaining * 100 : null;
        text(prefix + '-value', percent(remaining));
        text(prefix + '-reset', bucket ? resetLabel(bucket.reset, kind === 'weekly') : '');
        const bar = $(prefix + '-bar');
        bar.style.width = (remaining || 0) + '%';
        bar.style.setProperty('--gauge', 'hsl(' + (remaining || 0) * 1.15 + ' 58% 57%)');
        return percent(remaining);
      }
      const five = track('five', '5h');
      track('week', 'weekly');
      const error = data.quota.error;
      text('status', error ? (group ? '额度待更新' : '额度不可用') : group ? '' : '读取额度中');
      $('status').title = error ? (group ? '上次更新 ' + clock.format(data.quota.fetchedAt) + ' · ' : '') + error : '';
      show($('status'), Boolean(error) || !group);
      text('context', contextLabel);
      text('capsule', (error && !group ? '额度不可用' : (error ? '↻' : '✦') + ' 5h ' + five) + ' · ' + contextLabel);
      text('title', current ? (pinned ? '已选 · ' : '') + current.title : '等待对话数据');
      text('tokens', current ? compact.format(current.context) + ' / ' + compact.format(settings.contextLimitTokens) : '--');
      text('last', current ? compact.format(current.lastReply) + ' / ' + percent(current.context ? current.cached / current.context * 100 : 0) : '--');
      text('total', current ? compact.format(current.total) + ' · ' + current.turns + ' 轮' : '--');
      $('older').disabled = data.recent.length < 2;
      shadow.querySelectorAll('[data-limit]').forEach(button =>
        button.setAttribute('aria-pressed', String(Number(button.dataset.limit) === settings.contextLimitTokens)));
      $('more').setAttribute('aria-expanded', String(details));
      text('more', details ? '收起详情' : '详情');
      const folded = settings.displayMode === 'Collapsed';
      article.classList.toggle('folded', folded);
      show($('expanded'), !folded);
      show($('capsule'), folded);
      show($('details'), details);
      host.style.display = settings.displayMode === 'Hidden' ? 'none' : 'block';
      place();
    }

    function receive(next) {
      if (!next) return;
      const candidate = next.recent[0];
      const fingerprint = candidate ? candidate.id + ':' + candidate.activity : '';
      if (latest && fingerprint !== latest) pinned = '';
      latest = fingerprint;
      data = next;
      settings = next.settings;
      render();
    }

    async function read(action = 'read') {
      if (action === 'read' && reading) return;
      reading = true;
      try { receive(await ipcRenderer.invoke(channel, action)); }
      catch {} finally { reading = false; }
    }

    async function change(action, value) {
      const saved = await ipcRenderer.invoke(channel, action, value).catch(() => null);
      if (saved) { settings = saved; render(); }
    }
    $('fold').onclick = () => change('fold');
    $('more').onclick = () => { details = !details; render(); };
    $('pool').onclick = () => {
      const index = data.quota.groups.findIndex(group => group.id === settings.activeGroupId);
      const next = data.quota.groups[(index + 1) % data.quota.groups.length];
      if (next) change('pool', next.id);
    };
    $('older').onclick = () => {
      const index = Math.max(0, data.recent.findIndex(item => item.id === pinned));
      const next = (index + 1) % data.recent.length;
      pinned = next ? data.recent[next].id : '';
      render();
    };
    $('refresh').onclick = async () => {
      $('refresh').disabled = true;
      try { await read('refresh'); } finally { $('refresh').disabled = false; }
    };
    $('copy').onclick = async () => {
      if (await ipcRenderer.invoke(channel, 'copy').catch(() => false)) {
        text('copy', '已复制');
        setTimeout(() => text('copy', '复制 /compact'), 1500);
      }
    };
    shadow.querySelectorAll('[data-limit]').forEach(button => {
      button.onclick = () => change('limit', Number(button.dataset.limit));
    });

    function drag(surface, expandOnClick) {
      surface.onpointerdown = event => {
        if (gesture || event.button !== 0 || (!expandOnClick && event.target.closest('button'))) return;
        gesture = { id: event.pointerId, startX: event.clientX, startY: event.clientY, offsetX: settings.offsetX,
          offsetY: settings.offsetY, moved: false, expandOnClick };
        try { surface.setPointerCapture(event.pointerId); } catch {}
      };
    }
    function move(event) {
      if (gesture?.id !== event.pointerId) return;
      const dx = event.clientX - gesture.startX, dy = event.clientY - gesture.startY;
      if (Math.hypot(dx, dy) * devicePixelRatio >= 5) gesture.moved = true;
      if (!gesture.moved) return;
      gesture.x = gesture.offsetX + dx;
      gesture.y = gesture.offsetY + dy;
      place();
    }
    function cancelDrag() {
      if (!gesture) return;
      gesture = undefined;
      arrange();
    }
    drag(header, false);
    drag($('capsule'), true);
    document.addEventListener('pointermove', move, true);
    document.addEventListener('pointerup', event => {
      if (gesture?.id !== event.pointerId) return;
      move(event);
      const finished = gesture;
      gesture = undefined;
      if (finished.moved) change('move', { x: finished.x, y: finished.y });
      else if (finished.expandOnClick) change('fold');
    }, true);
    document.addEventListener('pointercancel', event => { if (gesture?.id === event.pointerId) cancelDrag(); }, true);
    addEventListener('blur', cancelDrag);
    $('capsule').onclick = event => { if (event.detail === 0) change('fold'); };
    ipcRenderer.on(channel + ':settings', (_event, next) => { settings = next; render(); });
    addEventListener('resize', arrange);
    const observer = new MutationObserver(arrange);
    observer.observe(document.body, { subtree: true, childList: true, attributes: true,
      attributeFilter: ['data-hk-surface', 'hidden'] });
    receive(data);
    setInterval(() => { if (settings.displayMode !== 'Hidden' && !document.hidden) read(); }, 1500);
  }
  if (document.readyState === 'loading') addEventListener('DOMContentLoaded', () => mount(), { once: true });
  else mount();
})();

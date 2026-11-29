(() => {
  if (process.platform !== 'win32' || process.env.ELECTRON_OZONE_PLATFORM_HINT === 'headless') return;
  const { app, clipboard, ipcMain } = require('electron');
  if (!app.hasSingleInstanceLock()) return;
  const fs = require('node:fs');
  const io = fs.promises;
  const path = require('node:path');
  const os = require('node:os');
  const readline = require('node:readline');
  const { execFile } = require('node:child_process');
  const { getHubWindows, getHubWebContents } = require('./utils');
  const tray = require('./tray');
  const root = __ENERGY_WIDGET_DIR__;
  const channel = 'hakimi:energy-widget';
  const settingsFile = path.join(root, 'settings.json');
  const dataRoot = path.join(os.homedir(), '.gemini', 'antigravity');
  const limits = [128000, 150000, 200000, 300000];
  const modes = ['Expanded', 'Collapsed', 'Hidden'];
  const clamp = (n, min, max) => Math.min(max, Math.max(min, n));
  let disk = {};
  try {
    const parsed = JSON.parse(fs.readFileSync(settingsFile, 'utf8').replace(/^\uFEFF/, ''));
    if (parsed && typeof parsed === 'object' && !Array.isArray(parsed)) disk = parsed;
  } catch {}
  const initialMode = modes.includes(disk.displayMode) ? disk.displayMode : 'Expanded';
  // The floating window recorded its bottom edge at -34 DIPs for the sidebar anchor.
  const offset = disk.embeddedOffset || (disk.anchor === 'custom'
    ? { x: disk.offsetX, y: Number.isFinite(disk.offsetY) ? disk.offsetY + 34 : 0 } : {});
  const readOffset = value => Number.isFinite(value) ? clamp(value, -4000, 4000) : 0;
  const settings = {
    displayMode: initialMode,
    resumeMode: initialMode === 'Collapsed' || initialMode === 'Hidden' && disk.resumeMode === 'Collapsed' ? 'Collapsed' : 'Expanded',
    activeGroupId: typeof disk.activeGroupId === 'string' ? disk.activeGroupId : 'gemini-models',
    offsetX: readOffset(offset.x),
    offsetY: readOffset(offset.y),
    contextLimitTokens: Number.isSafeInteger(disk.contextLimitTokens) && disk.contextLimitTokens >= 32000 ? disk.contextLimitTokens : 300000
  };
  const interval = clamp(Number(disk.pollIntervalSeconds) || 20, 10, 300) * 1000;
  let saveQueue = Promise.resolve();
  let pendingSaves = 0;
  let child;
  let closing = false;
  let lastQuotaAttempt = 0;
  let quota = { groups: [], fetchedAt: null, error: null };
  let quotaPending;
  let contextPending;
  let recent = [];
  let lastContext = 0;
  let cache = new Map();

  function isHub(web, frame = web.mainFrame) {
    const entry = resolveLocalHubEntryUrl();
    if (!entry || !frame || frame !== web.mainFrame) return false;
    try {
      const url = new URL(frame.url);
      return ['localhost', '127.0.0.1'].includes(url.hostname) && url.origin === new URL(entry).origin &&
        getHubWindows().some(win => getHubWebContents(win) === web);
    } catch { return false; }
  }

  function save() {
    const { offsetX, offsetY, ...preferences } = settings;
    const next = { ...disk, ...preferences, embeddedOffset: { x: offsetX, y: offsetY } };
    pendingSaves++;
    saveQueue = saveQueue.catch(() => {}).then(async () => {
      const temporary = settingsFile + '.embedded.tmp';
      await io.writeFile(temporary, JSON.stringify(next, null, 2) + '\n', 'utf8');
      await io.rename(temporary, settingsFile);
    }).finally(() => { pendingSaves--; });
    return saveQueue;
  }

  function change(action, value) {
    if (closing) return;
    switch (action) {
      case 'visibility':
        settings.displayMode = settings.displayMode === 'Hidden' ? settings.resumeMode : 'Hidden';
        break;
      case 'fold':
        settings.resumeMode = settings.resumeMode === 'Collapsed' ? 'Expanded' : 'Collapsed';
        if (settings.displayMode !== 'Hidden') settings.displayMode = settings.resumeMode;
        break;
      case 'reset':
        settings.offsetX = settings.offsetY = 0;
        break;
      case 'move':
        if (!Number.isFinite(value?.x) || !Number.isFinite(value?.y)) return;
        settings.offsetX = clamp(Math.round(value.x), -4000, 4000);
        settings.offsetY = clamp(Math.round(value.y), -4000, 4000);
        break;
      case 'pool':
        if (!quota.groups.some(group => group.id === value)) return;
        settings.activeGroupId = value;
        break;
      case 'limit':
        if (!limits.includes(value)) return;
        settings.contextLimitTokens = value;
        break;
      default:
        return;
    }
    for (const win of getHubWindows()) {
      const web = getHubWebContents(win);
      if (web && !web.isDestroyed() && isHub(web)) web.send(channel + ':settings', settings);
    }
    return save();
  }

  function readQuota() {
    const locations = [path.join(root, 'tools'), path.join(process.env.LOCALAPPDATA || os.homedir(), 'agy', 'bin'),
      ...(process.env.PATH || '').split(path.delimiter)];
    const exe = locations.map(dir => dir.trim().replace(/^"|"$/g, ''))
      .filter(dir => path.isAbsolute(dir))
      .map(dir => path.join(dir, 'agy.exe')).find(file => fs.existsSync(file));
    if (!exe) return Promise.reject(new Error('未找到 Antigravity CLI（agy）'));
    return new Promise((resolve, reject) => {
      child = execFile(exe, ['--print', '/usage', '--output-format', 'json', '--print-timeout', '10s'],
        { cwd: path.dirname(exe), timeout: 15000, windowsHide: true, maxBuffer: 1024 * 1024 },
        (error, stdout, stderr) => {
          child = undefined;
          if (error) {
            const needsLogin = /sign in|log in|not logged in|not authenticated/i.test(stdout + stderr);
            reject(new Error(needsLogin ? '请先登录 Antigravity CLI' : '额度查询失败'));
            return;
          }
          try {
            const command = JSON.parse(stdout.slice(stdout.indexOf('{'))).command;
            const groups = command?.name === 'usage' && Array.isArray(command.data?.groups) ? command.data.groups : [];
            const result = groups.flatMap(group => {
              if (!Array.isArray(group?.buckets) || typeof group.name !== 'string') return [];
              const buckets = group.buckets.filter(row => ['5h', 'weekly'].includes(row?.window) && Number.isFinite(row.remaining_fraction))
                .map(row => ({ id: String(row.id || ''), window: row.window, remaining: clamp(row.remaining_fraction, 0, 1),
                  reset: Number.isFinite(Date.parse(row.reset_time)) ? Date.parse(row.reset_time) : null }));
              if (!buckets.length) return [];
              if (buckets.some(row => row.id.startsWith('gemini-'))) return [{ id: 'gemini-models', name: 'Gemini', buckets }];
              if (buckets.some(row => row.id.startsWith('3p-'))) return [{ id: 'claude-and-gpt-models', name: 'Claude/GPT', buckets }];
              return [{ id: group.name, name: group.name, buckets }];
            });
            if (!result.length) throw new Error();
            resolve(result);
          } catch { reject(new Error('额度来源未返回可用数据')); }
        });
      child.stdin?.end();
    });
  }

  function refreshQuota(force) {
    if (quotaPending) return quotaPending;
    if (closing || Date.now() - lastQuotaAttempt < (force ? 2000 : interval)) return Promise.resolve();
    lastQuotaAttempt = Date.now();
    quotaPending = readQuota().then(groups => {
      quota = { groups, fetchedAt: Date.now(), error: null };
    }, error => {
      quota = { ...quota, error: error.message };
    }).finally(() => { quotaPending = undefined; });
    return quotaPending;
  }

  async function readTranscript(file, id) {
    let title = '对话 #' + id.slice(0, 6);
    let input = 0, cached = 0, output = 0, total = 0, turns = 0;
    const stream = fs.createReadStream(file, { encoding: 'utf8' });
    const lines = readline.createInterface({ input: stream, crlfDelay: Infinity });
    try {
      for await (const line of lines) {
        if (!line.includes('"input_tokens"') && !line.includes('"USER_INPUT"')) continue;
        let record;
        try { record = JSON.parse(line); } catch { continue; }
        if (line.includes('"USER_INPUT"') && typeof record?.content === 'string') {
          const snippet = (record.content.match(/<USER_REQUEST>([\s\S]*?)(?:<\/USER_REQUEST>|$)/)?.[1] ?? record.content)
            .replace(/\s+/g, ' ').trim();
          if (snippet && !/^\/compact/i.test(snippet)) title = snippet.length > 13 ? snippet.slice(0, 13) + '…' : snippet;
        }
        if (!line.includes('"input_tokens"')) continue;
        const token = value => Number.isSafeInteger(value) ? value : 0;
        const a = token(record?.input_tokens), b = token(record?.cache_read_tokens), c = token(record?.output_tokens);
        if (a + b + c <= 0) continue;
        input = a; cached = b; output = c; total += a + b + c; turns++;
      }
    } finally {
      lines.close();
      stream.destroy();
    }
    return turns ? { id, title, context: input + cached, cached, lastReply: input + output, total, turns } : null;
  }

  async function scanContext() {
    const stat = file => io.stat(file).catch(() => null);
    const brain = path.join(dataRoot, 'brain');
    const dirs = await io.readdir(brain, { withFileTypes: true }).catch(() => []);
    const candidates = await Promise.all(dirs.filter(dir => dir.isDirectory() && dir.name !== 'tempmediaStorage').map(async ({ name: id }) => {
      const file = path.join(brain, id, '.system_generated', 'logs', 'transcript.jsonl');
      const log = await stat(file);
      if (!log?.isFile()) return null;
      const [conversation, annotation] = await Promise.all([
        stat(path.join(dataRoot, 'conversations', id + '.pb')), stat(path.join(dataRoot, 'annotations', id + '.pbtxt'))
      ]);
      return { id, file, version: log.mtimeMs + ':' + log.size,
        activity: Math.max(log.mtimeMs, conversation?.mtimeMs || 0, annotation?.mtimeMs || 0) };
    }));
    const top = candidates.filter(Boolean).sort((a, b) => b.activity - a.activity).slice(0, 6);
    const next = new Map();
    recent = (await Promise.all(top.map(async ({ id, file, version, activity }) => {
      const old = cache.get(file);
      const data = old?.version === version ? old.data : await readTranscript(file, id).catch(() => null);
      next.set(file, { version, data });
      return data && { ...data, activity };
    }))).filter(Boolean);
    cache = next;
  }

  ipcMain.handle(channel, async (event, action, value) => {
    if (!event.senderFrame || !isHub(event.sender, event.senderFrame)) return null;
    if (action === 'copy') {
      clipboard.writeText('/compact');
      return true;
    }
    if (action !== 'read' && action !== 'refresh') {
      await change(action, value);
      return { ...settings };
    }
    if (!contextPending && Date.now() - lastContext >= 1400) {
      lastContext = Date.now();
      contextPending = scanContext().catch(() => {}).finally(() => { contextPending = undefined; });
    }
    const quotaOperation = refreshQuota(action === 'refresh');
    if (action === 'refresh') await Promise.all([quotaOperation, contextPending]);
    return { settings: { ...settings }, recent, quota };
  });

  const createTray = tray.createTray;
  tray.createTray = function (actions, ...args) {
    const item = { label: '能量条', submenu: [
      { label: '显示 / 隐藏', click: () => change('visibility')?.catch(() => {}) },
      { label: '展开 / 微缩', click: () => change('fold')?.catch(() => {}) },
      { label: '重置左下角位置', click: () => change('reset')?.catch(() => {}) }
    ] };
    return createTray.call(this, [...actions, item], ...args);
  };

  app.on('will-quit', event => {
    closing = true;
    if (child) child.kill();
    if (!pendingSaves) return;
    event.preventDefault();
    saveQueue.finally(() => app.quit()).catch(() => {});
  });
})();

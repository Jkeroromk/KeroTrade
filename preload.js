// 讓同一份頁面在桌面版也能用：提供 claude.use('db') 和 claude.use('desktop') 的本機版。
const { contextBridge, ipcRenderer: ipc } = require('electron');

const docs = ipc.sendSync('docs');
const subs = [];
const notify = (p) => { const c = p.split('/')[0]; subs.forEach((s) => { if (s.p === p || s.p === c) s.f(); }); };
const write = async (p, v) => { await ipc.invoke('set', p, v); if (v === null) delete docs[p]; else docs[p] = v; notify(p); };
const sub = (p, make, cb) => { const f = () => cb(make()); subs.push({ p, f }); f(); return () => { const i = subs.findIndex((s) => s.f === f); if (i >= 0) subs.splice(i, 1); }; };

const db = {
  doc: (p) => ({
    set: (v) => write(p, v),
    delete: () => write(p, null),
    onSnapshot: (cb) => sub(p, () => { const v = docs[p]; return { exists: v !== undefined, data: () => v }; }, cb),
  }),
  collection: (c) => ({
    onSnapshot: (cb) => sub(c, () => ({ docs: Object.keys(docs).filter((k) => k.startsWith(c + '/')).map((k) => { const v = docs[k]; return { id: k.slice(c.length + 1), data: () => v }; }) }), cb),
  }),
};

let onKey = null;
ipc.on('key', (_, t) => onKey?.(t));
let onUpdate = null;
let pending = null;
ipc.on('update', (_, v) => { pending = v; onUpdate?.(v); });
const states = () => ({ overlay: 'granted', shortcuts: ipc.sendSync('isKey') ? 'granted' : 'prompt' });

const desktop = {
  app: { dock: { setIcon: async () => ({ written: false }) } },
  permissions: { state: async (n) => (n ? states()[n] : states()), request: async () => ({ overlay: 'granted', shortcuts: 'granted' }), manage: async () => {} },
  window: {
    getOptions: async () => ({ options: { alwaysOnTop: ipc.sendSync('isTop') } }),
    setOptions: async (o) => { await ipc.invoke('top', !!o.alwaysOnTop); return { applied: 'now' }; },
    place: (o) => ipc.invoke('place', o.anchor === 'top_left' ? 'left' : 'right'),
    show: () => ipc.invoke('show'),
    hide: () => ipc.invoke('hide'),
  },
  globalShortcut: {
    register: (_, f) => { onKey = f; return ipc.invoke('key', true); },
    unregister: () => { onKey = null; return ipc.invoke('key', false); },
  },
  updates: { on: (f) => { onUpdate = f; if (pending) f(pending); }, install: () => ipc.invoke('install') },
};

contextBridge.exposeInMainWorld('claude', { use: async (n) => (n === 'db' ? db : n === 'desktop' ? desktop : null) });

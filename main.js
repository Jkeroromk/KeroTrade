// KeroTrade 桌面外殼：視窗、存檔、快捷鍵、自動更新。
// 不讀取遊戲記憶體或檔案，也不呼叫交易所接口。
const { app, BrowserWindow, ipcMain, globalShortcut, clipboard, shell, screen } = require('electron');
const fs = require('fs');
const path = require('path');

const SMOKE = process.argv.includes('--smoke');
if (SMOKE) app.setPath('userData', fs.mkdtempSync(path.join(require('os').tmpdir(), 'kerotrade-')));
if (!SMOKE && !app.requestSingleInstanceLock()) app.quit();

const file = () => path.join(app.getPath('userData'), 'data.json');
let store = { docs: {}, win: {} };
let win;

function load() {
  try {
    const d = JSON.parse(fs.readFileSync(file(), 'utf8'));
    store = { docs: d.docs || {}, win: d.win || {} };
  } catch (e) {
    // 檔案壞掉時留一份，不要直接覆蓋
    if (e.code !== 'ENOENT') try { fs.renameSync(file(), file() + '.bad'); } catch {}
  }
}
function save() {
  const tmp = file() + '.tmp';
  fs.writeFileSync(tmp, JSON.stringify(store));
  fs.renameSync(tmp, file());
}

const okLink = (u) => { try { const x = new URL(u); return x.protocol === 'https:' && x.hostname === 'www.pathofexile.com'; } catch { return false; } };

function create() {
  const b = store.win.bounds;
  const seen = b && screen.getAllDisplays().some(({ workArea: w }) => b.x < w.x + w.width - 40 && b.x + b.width > w.x + 40 && b.y >= w.y - 10 && b.y < w.y + w.height - 40);
  win = new BrowserWindow({
    width: 410, height: 860, minWidth: 340, minHeight: 420, ...(seen ? b : {}),
    show: !SMOKE, backgroundColor: '#1f080d', autoHideMenuBar: true, title: '剔骨市集小幫手',
    webPreferences: { preload: path.join(__dirname, 'preload.js'), contextIsolation: true, nodeIntegration: false, sandbox: true },
  });
  if (store.win.top) win.setAlwaysOnTop(true, 'screen-saver');
  win.webContents.setWindowOpenHandler(({ url }) => { if (okLink(url)) shell.openExternal(url); return { action: 'deny' }; });
  win.webContents.on('will-navigate', (e) => e.preventDefault());
  win.on('close', () => { store.win.bounds = win.getNormalBounds(); try { save(); } catch {} });
  win.on('closed', () => { win = null; });
  win.loadFile(path.join(__dirname, 'app', 'index.html'));
}

ipcMain.on('docs', (e) => { e.returnValue = store.docs; });
ipcMain.handle('set', (_, p, v) => {
  if (!/^(gear|cands|sales|meta)\/[\w-]{1,40}$/.test(p)) throw new Error('EINVAL');
  if (v === null) delete store.docs[p]; else store.docs[p] = v;
  save();
});
ipcMain.handle('top', (_, on) => { store.win.top = !!on; win?.setAlwaysOnTop(!!on, 'screen-saver'); save(); });
ipcMain.on('isTop', (e) => { e.returnValue = !!store.win.top; });
ipcMain.handle('place', (_, side) => {
  const { workArea: w } = screen.getDisplayMatching(win.getBounds());
  win.setBounds({ x: side === 'left' ? w.x : w.x + w.width - 410, y: w.y, width: 410, height: w.height });
});
ipcMain.handle('show', () => { if (!win) return; if (win.isMinimized()) win.restore(); win.show(); win.focus(); });
ipcMain.handle('hide', () => win?.minimize());
ipcMain.handle('key', (_, on) => {
  const k = 'CommandOrControl+Shift+D';
  globalShortcut.unregister(k);
  store.win.key = !!on; save();
  // 每次手動按快捷鍵只讀一次剪貼簿，沒有背景監看
  return on ? globalShortcut.register(k, () => win?.webContents.send('key', clipboard.readText().slice(0, 20000))) : true;
});
ipcMain.on('isKey', (e) => { e.returnValue = store.win.key !== false; });

app.whenReady().then(() => {
  load();
  create();
  if (SMOKE) return smoke();
  if (!app.isPackaged) return;
  const { autoUpdater } = require('electron-updater');
  autoUpdater.on('update-downloaded', (i) => win?.webContents.send('update', i.version));
  autoUpdater.on('error', () => {});
  ipcMain.handle('install', () => autoUpdater.quitAndInstall());
  const check = () => autoUpdater.checkForUpdates().catch(() => {});
  check();
  setInterval(check, 4 * 3600 * 1000);
});
app.on('second-instance', () => { if (win) { if (win.isMinimized()) win.restore(); win.show(); win.focus(); } });
app.on('window-all-closed', () => app.quit());
app.on('will-quit', () => globalShortcut.unregisterAll());

// 打包前的自動檢查：真的開視窗、貼一件裝備、確認有算對也有存檔
function smoke() {
  const fail = setTimeout(() => { console.error('smoke: timeout'); app.exit(1); }, 40000);
  win.webContents.once('did-finish-load', async () => {
    try {
      const item = '物品種類: 手套\n稀有度: 稀有\n測試 手套\n鎧甲護手\n--------\n護甲: 74\n--------\n需求: 等級 52, 32 力量\n--------\n+144最大生命\n+27%火焰抗性';
      const r = await win.webContents.executeJavaScript(`(async()=>{const w=t=>new Promise(r=>setTimeout(r,t));await w(1500);document.querySelector('[data-m=g]').click();const p=document.getElementById('paste');p.value=${JSON.stringify(item)};p.dispatchEvent(new Event('input'));await w(1200);return{res:document.getElementById('res').innerText,pin:!document.getElementById('pin').hidden,st:document.getElementById('st').innerText}})()`);
      const saved = JSON.parse(fs.readFileSync(file(), 'utf8')).docs['gear/gloves'];
      const ok = r.pin && saved?.text.includes('144') && /-?3%/.test(r.res);
      console.log(JSON.stringify({ ok, ...r, saved: !!saved }));
      clearTimeout(fail);
      app.exit(ok ? 0 : 1);
    } catch (e) { console.error('smoke:', e); app.exit(1); }
  });
}

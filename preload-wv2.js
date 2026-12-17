(() => {
  if (window.dockpad) return;
  const wv = window.chrome && window.chrome.webview;
  if (!wv) return;

  let nextId = 1;
  const pending = new Map();
  const listeners = new Map();
  const droppedFiles = new Map();
  let fileSeq = 1;

  wv.addEventListener('message', (ev) => {
    const msg = ev.data;
    if (!msg || typeof msg !== 'object') return;
    if (msg.type === 'reply') {
      const p = pending.get(msg.id);
      if (!p) return;
      pending.delete(msg.id);
      if (msg.error) p.reject(new Error(msg.error));
      else p.resolve(msg.result);
    } else if (msg.type === 'event') {
      const arr = listeners.get(msg.channel);
      if (arr) {
        for (const cb of arr) {
          try { cb(msg.payload); } catch (e) { /* ignore */ }
        }
      }
    }
  });

  function invoke(channel, ...args) {
    const id = nextId++;
    return new Promise((resolve, reject) => {
      pending.set(id, { resolve, reject });
      wv.postMessage({ type: 'invoke', id, channel, args });
    });
  }

  function send(channel, ...args) {
    wv.postMessage({ type: 'send', channel, args });
  }

  function on(channel, cb) {
    if (!listeners.has(channel)) listeners.set(channel, []);
    listeners.get(channel).push(cb);
  }

  // 兼容 Electron 的 -webkit-app-region: drag（WebView2 不会原生处理）
  document.addEventListener('mousedown', (e) => {
    if (e.button !== 0) return;
    let el = e.target;
    while (el && el.nodeType === 1) {
      const tag = el.tagName;
      if (tag === 'INPUT' || tag === 'BUTTON' || tag === 'TEXTAREA' || tag === 'SELECT' || tag === 'A') return;
      const reg = getComputedStyle(el).webkitAppRegion || getComputedStyle(el).getPropertyValue('-webkit-app-region');
      if (reg === 'no-drag') return;
      if (reg === 'drag') {
        e.preventDefault();
        send('_start-drag');
        return;
      }
      el = el.parentElement;
    }
  }, true);

  window.dockpad = {
    getApps: () => invoke('get-apps'),
    getPinned: () => invoke('get-pinned'),
    getGroups: () => invoke('get-groups'),
    renameApp: (targetPath, newName) => invoke('rename-app', targetPath, newName),
    removeApp: (appPath) => invoke('remove-app', appPath),
    setAppPath: (oldPath, newPath) => invoke('set-app-path', oldPath, newPath),
    desktopIcons: (action) => invoke('desktop-icons', action),
    openThisPc: () => send('open-this-pc'),
    saveOrder: (paths) => invoke('save-order', paths),
    saveGroupOrder: (groups) => invoke('save-group-order', groups),
    revealPath: (targetPath) => invoke('reveal-path', targetPath),
    windowThumb: (targetPath) => invoke('window-thumb', targetPath),
    pickIcon: (targetPath) => invoke('pick-icon', targetPath),
    resetIcon: (targetPath) => invoke('reset-icon', targetPath),
    createGroup: (name) => invoke('create-group', name),
    moveToGroup: (targetPath, group) => invoke('move-to-group', targetPath, group),
    getLockedGroups: () => invoke('get-locked-groups'),
    setGroupLocked: (group, locked) => invoke('set-group-locked', group, locked),
    getPasswordGroups: () => invoke('get-password-groups'),
    setGroupPassword: (group, plain) => invoke('set-group-password', group, plain),
    verifyGroupPassword: (group, plain) => invoke('verify-group-password', group, plain),
    renameGroup: (oldName, newName) => invoke('rename-group', oldName, newName),
    removeGroup: (name) => invoke('remove-group', name),
    getDockPaths: () => invoke('get-dock-paths'),
    addToDock: (targetPath) => invoke('add-to-dock', targetPath),
    removeFromDock: (targetPath) => invoke('remove-from-dock', targetPath),
    saveDockOrder: (paths) => invoke('save-dock-order', paths),
    showPreview: (targetPath, appName, anchorX, anchorY, textW) => invoke('show-preview', targetPath, appName, anchorX, anchorY, textW),
    showNameTip: (label, anchorX, anchorY, textW) => invoke('show-name-tip', label, anchorX, anchorY, textW),
    hidePreview: () => send('hide-preview'),
    onPreviewSrc: (cb) => on('preview-src', (p) => cb(p || {})),
    launch: (target) => invoke('launch', target),
    showGrid: (pt) => send('show-grid', pt),
    toggleGrid: (pt) => send('toggle-grid', pt),
    hideGrid: () => send('hide-grid'),
    reportGridAnchor: (rect) => send('grid-anchor', rect),
    onGridOpen: (cb) => on('grid-opening', (anchor) => cb(anchor)),
    onGridClose: (cb) => on('grid-closing', (anchor) => cb(anchor)),
    gridClosed: () => send('grid-closed'),
    gridOpened: () => send('grid-opened'),
    quit: () => send('quit-app'),
    reloadApps: () => send('reload-apps'),
    _pickResult: (res) => send('_pick-result', res),
    onAppsReset: (cb) => on('apps-reset', () => cb()),
    onUsageChanged: (cb) => on('usage-changed', (p) => cb(p || {})),
    onDockOrient: (cb) => on('dock-orient', (orient) => cb(orient)),
    onDockMoved: (cb) => on('dock-moved', () => cb()),
    dockResize: (h, w) => send('dock-resize', h, w),
    getRunningProcs: () => invoke('running-procs'),
    activateApp: (appPath) => invoke('activate-app', appPath),
    getSettings: () => invoke('get-settings'),
    getShortcuts: () => invoke('get-shortcuts'),
    suspendShortcuts: () => invoke('suspend-shortcuts'),
    resumeShortcuts: () => invoke('resume-shortcuts'),
    setSettings: (patch) => invoke('set-settings', patch),
    onSettingsChanged: (cb) => on('settings-changed', (s) => cb(s)),
    getAutoStart: () => invoke('get-autostart'),
    setAutoStart: (onVal) => invoke('set-autostart', onVal),
    openSettings: () => send('open-settings'),
    toggleSettings: () => send('toggle-settings'),
    closeSettings: () => send('close-settings'),
    dockMenu: () => send('dock-menu'),
    resetDockPos: () => invoke('reset-dock-pos'),
    clearIconCache: () => invoke('clear-icon-cache'),
    getLibraryInfo: () => invoke('library-info'),
    importFolder: () => invoke('library-import'),
    pickApp: () => invoke('library-add'),
    scanApps: () => invoke('scan-apps'),
    getPathForFile: (file) => {
      if (!file) return '';
      const token = '__wv2_file_' + (fileSeq++);
      droppedFiles.set(token, file);
      return token;
    },
    importDrop: (paths) => {
      const list = Array.isArray(paths) ? paths : [];
      const objs = [];
      for (const p of list) {
        if (typeof p === 'string' && droppedFiles.has(p)) {
          objs.push(droppedFiles.get(p));
          droppedFiles.delete(p);
        }
      }
      const id = nextId++;
      return new Promise((resolve, reject) => {
        pending.set(id, { resolve, reject });
        if (objs.length && typeof wv.postMessageWithAdditionalObjects === 'function') {
          wv.postMessageWithAdditionalObjects({ type: 'invoke', id, channel: 'import-drop', args: [list] }, objs);
        } else {
          wv.postMessage({ type: 'invoke', id, channel: 'import-drop', args: [list] });
        }
      });
    },
  };
})();

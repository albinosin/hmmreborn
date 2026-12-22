'use strict';
const { contextBridge, ipcRenderer } = require('electron');

contextBridge.exposeInMainWorld('hmm', {
  minimize: () => ipcRenderer.invoke('win:minimize'),
  close: () => ipcRenderer.invoke('win:close'),
  open: (url) => ipcRenderer.invoke('shell:open', url),
  info: () => ipcRenderer.invoke('app:info'),
  getConfig: () => ipcRenderer.invoke('config:get'),
  setConfig: (c) => ipcRenderer.invoke('config:set', c),
  pickFolder: (title, start) => ipcRenderer.invoke('dialog:folder', title, start),
  news: () => ipcRenderer.invoke('launcher:news'),
  check: () => ipcRenderer.invoke('files:check'),
  update: () => ipcRenderer.invoke('files:update'),
  cancel: () => ipcRenderer.invoke('files:cancel'),
  updateLauncher: (url) => ipcRenderer.invoke('launcher:update', url),
  play: () => ipcRenderer.invoke('game:play'),
  onProgress: (fn) => ipcRenderer.on('progress', (_e, p) => fn(p)),
  onGame: (fn) => ipcRenderer.on('game', (_e, g) => fn(g)),
});

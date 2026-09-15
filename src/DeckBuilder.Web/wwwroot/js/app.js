// Small browser helpers for DeckBuilder: IndexedDB key/value store, clipboard, theme, online state.

const DB_NAME = 'deckbuilder';
const STORE = 'kv';

function openDb() {
    return new Promise((resolve, reject) => {
        const request = indexedDB.open(DB_NAME, 1);
        request.onupgradeneeded = () => request.result.createObjectStore(STORE);
        request.onsuccess = () => resolve(request.result);
        request.onerror = () => reject(request.error);
    });
}

function withStore(mode, action) {
    return openDb().then(db => new Promise((resolve, reject) => {
        const tx = db.transaction(STORE, mode);
        const store = tx.objectStore(STORE);
        const request = action(store);
        tx.oncomplete = () => { db.close(); resolve(request ? request.result : undefined); };
        tx.onerror = () => { db.close(); reject(tx.error); };
        tx.onabort = () => { db.close(); reject(tx.error); };
    }));
}

export async function storageGet(key) {
    const value = await withStore('readonly', store => store.get(key));
    return value === undefined ? null : value;
}

export async function storageSet(key, value) {
    await withStore('readwrite', store => store.put(value, key));
    try {
        if (navigator.storage && navigator.storage.persist) await navigator.storage.persist();
    } catch (e) { /* not supported */ }
}

export async function storageRemove(key) {
    await withStore('readwrite', store => store.delete(key));
}

export async function storageClear() {
    await withStore('readwrite', store => store.clear());
    try { localStorage.removeItem('deckbuilder.theme'); } catch (e) { /* ignore */ }
    try {
        const keys = await caches.keys();
        await Promise.all(keys.filter(k => k.startsWith('data-') || k === 'images').map(k => caches.delete(k)));
    } catch (e) { /* ignore */ }
}

export async function copyText(text) {
    try {
        await navigator.clipboard.writeText(text);
        return true;
    } catch (e) {
        return false;
    }
}

export function getTheme() {
    try { return localStorage.getItem('deckbuilder.theme'); } catch (e) { return null; }
}

export function setTheme(theme) {
    try {
        if (theme === 'system') localStorage.removeItem('deckbuilder.theme');
        else localStorage.setItem('deckbuilder.theme', theme);
    } catch (e) { /* ignore */ }
}

export function isOnline() {
    return navigator.onLine !== false;
}

export function pruneDataCache(keepVersion) {
    try {
        if (navigator.serviceWorker && navigator.serviceWorker.controller) {
            navigator.serviceWorker.controller.postMessage({ type: 'PRUNE_DATA', keep: keepVersion });
        }
    } catch (e) { /* ignore */ }
}

// DeckBuilder service worker (published build): caches the app shell and, opportunistically, card images.
// API calls (/api, /auth) always go to the network.

self.importScripts('./service-worker-assets.js');
self.addEventListener('install', event => event.waitUntil(onInstall(event)));
self.addEventListener('activate', event => event.waitUntil(onActivate(event)));
self.addEventListener('fetch', event => event.respondWith(onFetch(event)));
self.addEventListener('message', event => { if (event.data && event.data.type === 'SKIP_WAITING') self.skipWaiting(); });

const cacheNamePrefix = 'offline-cache-';
const cacheName = `${cacheNamePrefix}${self.assetsManifest.version}`;
const imageCache = 'images';
const maxImages = 600;
const offlineAssetsInclude = [ /\.dll$/, /\.pdb$/, /\.wasm/, /\.html/, /\.js$/, /\.json$/, /\.css$/, /\.woff2?$/, /\.png$/, /\.jpe?g$/, /\.gif$/, /\.ico$/, /\.blat$/, /\.dat$/, /\.webmanifest$/, /\.csv$/ ];
const offlineAssetsExclude = [ /^service-worker\.js$/ ];

const base = "/";
const baseUrl = new URL(base, self.origin);
const manifestUrlList = self.assetsManifest.assets.map(asset => new URL(asset.url, baseUrl).href);

async function onInstall(event) {
    const assetsRequests = self.assetsManifest.assets
        .filter(asset => offlineAssetsInclude.some(pattern => pattern.test(asset.url)))
        .filter(asset => !offlineAssetsExclude.some(pattern => pattern.test(asset.url)))
        .map(asset => new Request(asset.url, { integrity: asset.hash, cache: 'no-cache' }));
    await caches.open(cacheName).then(cache => cache.addAll(assetsRequests));
}

async function onActivate(event) {
    const cacheKeys = await caches.keys();
    await Promise.all(cacheKeys
        .filter(key => key.startsWith(cacheNamePrefix) && key !== cacheName)
        .map(key => caches.delete(key)));
    await self.clients.claim();
}

async function onFetch(event) {
    const request = event.request;
    if (request.method !== 'GET') return fetch(request);
    const url = new URL(request.url);

    if (url.origin === self.origin && (url.pathname.startsWith('/api/') || url.pathname.startsWith('/auth/'))) return fetch(request);
    if (url.hostname === 'cards.scryfall.io') return onImageFetch(request);

    const shouldServeIndexHtml = request.mode === 'navigate' && !manifestUrlList.some(u => u === request.url);
    const cache = await caches.open(cacheName);
    const cached = await cache.match(shouldServeIndexHtml ? 'index.html' : request);
    return cached || fetch(request);
}

async function onImageFetch(request) {
    const cache = await caches.open(imageCache);
    const cached = await cache.match(request);
    if (cached) return cached;
    const response = await fetch(request);
    if (response.ok) {
        cache.put(request, response.clone());
        trimImages(cache);
    }
    return response;
}

async function trimImages(cache) {
    const keys = await cache.keys();
    if (keys.length <= maxImages) return;
    const excess = keys.length - maxImages;
    for (let i = 0; i < excess; i++) await cache.delete(keys[i]);
}

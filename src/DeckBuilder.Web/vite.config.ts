import { defineConfig } from 'vitest/config';
import react from '@vitejs/plugin-react';
import { VitePWA } from 'vite-plugin-pwa';

// The API (src/DeckBuilder.Api) serves the built app from its wwwroot; during `npm run dev` the API is proxied.
const api = 'http://localhost:5300';

export default defineConfig({
  plugins: [
    react(),
    VitePWA({
      registerType: 'autoUpdate',
      includeAssets: ['favicon.png', 'icon-192.png', 'icon-512.png', 'sample/collection-sample.csv'],
      manifest: {
        name: 'DeckBuilder',
        short_name: 'DeckBuilder',
        description: 'Which 60-card Magic decks can you build from the cards you own?',
        id: '/',
        start_url: '/',
        display: 'standalone',
        background_color: '#12121a',
        theme_color: '#1e1b4b',
        icons: [
          { src: 'icon-192.png', sizes: '192x192', type: 'image/png' },
          { src: 'icon-512.png', sizes: '512x512', type: 'image/png' },
        ],
      },
      workbox: {
        navigateFallbackDenylist: [/^\/api\//, /^\/auth\//, /^\/signin-google/],
        runtimeCaching: [
          {
            urlPattern: /^https:\/\/cards\.scryfall\.io\//,
            handler: 'CacheFirst',
            options: {
              cacheName: 'card-images',
              expiration: { maxEntries: 600, maxAgeSeconds: 30 * 24 * 60 * 60 },
              // Card images are asked for with CORS (crossOrigin="anonymous"). An opaque copy, from a request without it, cannot
              // answer one and the image breaks, so only CORS copies are cached, and an opaque copy cached before is fetched again.
              cacheableResponse: { statuses: [200] },
              plugins: [
                {
                  cachedResponseWillBeUsed: async ({ request, cachedResponse }) =>
                    cachedResponse?.type === 'opaque' && request.mode !== 'no-cors' ? null : cachedResponse,
                },
              ],
            },
          },
        ],
      },
    }),
  ],
  server: {
    port: 5173,
    proxy: {
      '/api': api,
      '/auth': api,
      '/signin-google': api,
    },
  },
  build: {
    outDir: 'dist',
    target: 'es2022',
    sourcemap: false,
  },
  test: {
    environment: 'node',
    include: ['src/**/*.test.ts'],
  },
});

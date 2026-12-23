// Service Worker PWA КПП: кеширует оболочку приложения, чтобы после установки
// список открывался даже без центрального сервера. Данные снимка хранит
// приложение в IndexedDB; API-запросы Service Worker не кеширует.
const CACHE_NAME = 'kpp-shell-v11';
const APP_SHELL = [
    '/kpp/',
    '/kpp/index.html',
    '/kpp/app.css?v=11',
    '/kpp/app.js?v=9',
    '/kpp/manifest.webmanifest',
    '/kpp/icons/icon-192.png',
    '/kpp/icons/icon-512.png'
];

self.addEventListener('install', (event) => {
    event.waitUntil(
        caches.open(CACHE_NAME)
            .then((cache) => cache.addAll(APP_SHELL))
            .then(() => self.skipWaiting())
    );
});

self.addEventListener('activate', (event) => {
    event.waitUntil(
        caches.keys()
            .then((keys) => Promise.all(
                keys.filter((key) => key !== CACHE_NAME).map((key) => caches.delete(key))
            ))
            .then(() => self.clients.claim())
    );
});

self.addEventListener('fetch', (event) => {
    const request = event.request;

    if (request.method !== 'GET') {
        return;
    }

    const url = new URL(request.url);

    if (url.origin !== self.location.origin) {
        return;
    }

    // Данные снимка идут только через сеть; офлайн-снимок читает само приложение.
    if (url.pathname.startsWith('/api/')) {
        return;
    }

    if (request.mode === 'navigate') {
        event.respondWith(
            fetch(request)
                .catch(() => caches.match('/kpp/index.html'))
        );
        return;
    }

    if (url.pathname.startsWith('/kpp/')) {
        event.respondWith(
            caches.match(request).then((cached) => cached || fetch(request))
        );
    }
});

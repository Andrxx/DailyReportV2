(function () {
    'use strict';

    const API_URL = '/api/kpp/visit-sheet';
    const STREAM_URL = '/api/kpp/visit-sheet/stream';
    const VIEW_STORAGE_KEY = 'kpp.view';
    const SORT_STORAGE_KEY = 'kpp.alphaSort';
    const LOGIN_URL = '/api/kpp/auth/login';
    const LOGOUT_URL = '/api/kpp/auth/logout';
    const DB_NAME = 'kpp-visit-sheet';
    const AUTH_DB_VERSION = 2;
    const STORE_NAME = 'snapshots';
    const VERIFIER_STORE_NAME = 'authVerifiers';
    const SESSION_STORE_NAME = 'authSession';
    const SNAPSHOT_KEY = 'current';
    const SESSION_KEY = 'current';
    const LAST_LOGIN_KEY = 'kpp.auth.lastLogin';
    const PENDING_LOGOUT_KEY = 'kpp.auth.pendingLogout';
    const PBKDF2_ITERATIONS = 600000;
    const PBKDF2_HASH = 'SHA-256';
    const VERIFIER_VERSION = 1;
    const SESSION_VERSION = 1;

    const TIME_FORMATTER = new Intl.DateTimeFormat('ru-RU', {
        timeZone: 'Europe/Moscow',
        day: '2-digit',
        month: '2-digit',
        year: 'numeric',
        hour: '2-digit',
        minute: '2-digit',
        hour12: false
    });
    const NAME_COLLATOR = new Intl.Collator('ru', { sensitivity: 'base' });

    const els = {
        dataTime: document.getElementById('data-time'),
        connectionStatus: document.getElementById('connection-status'),
        connectionBanner: document.getElementById('connection-banner'),
        connectionBannerText: document.getElementById('connection-banner-text'),
        printBtn: document.getElementById('print-btn'),
        refreshBtn: document.getElementById('refresh-btn'),
        installBtn: document.getElementById('install-btn'),
        printSheet: document.getElementById('print-sheet'),
        themeLight: document.getElementById('theme-light'),
        themeDark: document.getElementById('theme-dark'),
        stickyTop: document.getElementById('sticky-top'),
        searchInput: document.getElementById('search-input'),
        searchClear: document.getElementById('search-clear'),
        searchInfo: document.getElementById('search-info'),
        viewDepartments: document.getElementById('view-departments'),
        viewAlpha: document.getElementById('view-alpha'),
        deptNav: document.getElementById('dept-nav'),
        content: document.getElementById('content'),
        authScreen: document.getElementById('auth-screen'),
        authForm: document.getElementById('auth-form'),
        authLogin: document.getElementById('auth-login'),
        authPassword: document.getElementById('auth-password'),
        authPasswordToggle: document.getElementById('auth-password-toggle'),
        authError: document.getElementById('auth-error'),
        authSubmit: document.getElementById('auth-submit'),
        authOfflineNote: document.getElementById('auth-offline-note'),
        headerUser: document.getElementById('header-user'),
        currentUser: document.getElementById('current-user'),
        logoutBtn: document.getElementById('logout-btn')
    };

    const state = {
        snapshot: null,
        syncedAt: null,
        view: 'departments',
        alphaSort: 'asc',
        search: '',
        online: false,
        loading: false,
        hasRendered: false,
        printKey: null,
        user: null,
        authBusy: false,
        authOffline: false
    };

    let deferredInstallPrompt = null;
    let scrollFrame = null;
    let eventSource = null;

    function escapeHtml(value) {
        return String(value == null ? '' : value).replace(/[&<>"']/g, (ch) => ({
            '&': '&amp;',
            '<': '&lt;',
            '>': '&gt;',
            '"': '&quot;',
            "'": '&#39;'
        }[ch]));
    }

    function normalizeText(value) {
        return String(value == null ? '' : value)
            .toLocaleLowerCase('ru')
            .replace(/ё/g, 'е')
            .replace(/\s+/g, ' ')
            .trim();
    }

    function searchTokens() {
        const normalized = normalizeText(state.search);
        return normalized.length ? normalized.split(' ') : [];
    }

    function matchesPatient(name, tokens) {
        if (tokens.length === 0) {
            return true;
        }

        const normalizedName = normalizeText(name);
        return tokens.every((token) => normalizedName.includes(token));
    }

    function formatDataTime(value) {
        if (!value) {
            return '—';
        }

        const date = new Date(value);
        if (Number.isNaN(date.getTime())) {
            return String(value);
        }

        return TIME_FORMATTER.format(date).replace(',', '');
    }

    function countsHtml(counts) {
        const value = counts || {};
        return [
            `<span>Всего человек: <strong>${Number(value.totalPeople) || 0}</strong></span>`,
            `<span>Пациентов: <strong>${Number(value.patientCount) || 0}</strong></span>`,
            `<span>Ухаживающих: <strong>${Number(value.caregiverCount) || 0}</strong></span>`
        ].join('');
    }

    function visitTag(patient) {
        const raw = String(patient.visit || '').trim().toLowerCase();
        if (!raw) {
            return '<span class="access-tag access-tag--deny">Запрещены</span>';
        }
        if (raw === 'разрешены') {
            return '<span class="access-tag access-tag--allow">Разрешены</span>';
        }
        if (raw === 'смена ухаживающего') {
            return '<span class="access-tag access-tag--warn">Смена ухаживающего</span>';
        }
        return `<span class="access-tag access-tag--neutral">${escapeHtml(patient.visit)}</span>`;
    }

    function leaveTag(patient) {
        const raw = String(patient.leave || '').trim().toLowerCase();
        if (!raw) {
            return '<span class="access-tag access-tag--allow">Разрешено</span>';
        }
        if (raw === 'запрещено') {
            return '<span class="access-tag access-tag--deny">Запрещено</span>';
        }
        return `<span class="access-tag access-tag--neutral">${escapeHtml(patient.leave)}</span>`;
    }

    function isValidSnapshot(value) {
        return !!value
            && typeof value === 'object'
            && typeof value.version === 'string'
            && value.version.length > 0
            && typeof value.dataAt === 'string'
            && typeof value.title === 'string'
            && !!value.counts
            && typeof value.counts.totalPeople === 'number'
            && typeof value.counts.patientCount === 'number'
            && typeof value.counts.caregiverCount === 'number'
            && Array.isArray(value.departments);
    }

    function safeStorageGet(key) {
        try {
            return window.localStorage.getItem(key);
        } catch (error) {
            return null;
        }
    }

    function safeStorageSet(key, value) {
        try {
            window.localStorage.setItem(key, value);
        } catch (error) {
            // localStorage может быть недоступен — текущая сессия продолжит работать.
        }
    }

    let dbPromise = null;

    function openDb() {
        if (!('indexedDB' in window)) {
            return Promise.reject(new Error('IndexedDB недоступен'));
        }

        if (!dbPromise) {
            dbPromise = new Promise((resolve, reject) => {
                const request = window.indexedDB.open(DB_NAME, AUTH_DB_VERSION);
                request.onupgradeneeded = () => {
                    const db = request.result;
                    if (!db.objectStoreNames.contains(STORE_NAME)) {
                        db.createObjectStore(STORE_NAME);
                    }
                    if (!db.objectStoreNames.contains(VERIFIER_STORE_NAME)) {
                        db.createObjectStore(VERIFIER_STORE_NAME);
                    }
                    if (!db.objectStoreNames.contains(SESSION_STORE_NAME)) {
                        db.createObjectStore(SESSION_STORE_NAME);
                    }
                };
                request.onsuccess = () => resolve(request.result);
                request.onerror = () => reject(request.error);
            });
        }

        return dbPromise;
    }

    function dbGet(storeName, key) {
        return openDb().then((db) => new Promise((resolve, reject) => {
            const tx = db.transaction(storeName, 'readonly');
            const request = tx.objectStore(storeName).get(key);
            request.onsuccess = () => resolve(request.result || null);
            request.onerror = () => reject(request.error);
        }));
    }

    function dbPut(storeName, key, value) {
        return openDb().then((db) => new Promise((resolve, reject) => {
            const tx = db.transaction(storeName, 'readwrite');
            tx.objectStore(storeName).put(value, key);
            tx.oncomplete = () => resolve(value);
            tx.onerror = () => reject(tx.error);
            tx.onabort = () => reject(tx.error);
        }));
    }

    function dbDelete(storeName, key) {
        return openDb().then((db) => new Promise((resolve, reject) => {
            const tx = db.transaction(storeName, 'readwrite');
            tx.objectStore(storeName).delete(key);
            tx.oncomplete = () => resolve();
            tx.onerror = () => reject(tx.error);
            tx.onabort = () => reject(tx.error);
        }));
    }

    function normalizeLogin(value) {
        return String(value == null ? '' : value).trim().toLowerCase();
    }

    function bytesToBase64(bytes) {
        let binary = '';
        for (let i = 0; i < bytes.length; i += 1) {
            binary += String.fromCharCode(bytes[i]);
        }
        return window.btoa(binary);
    }

    function base64ToBytes(value) {
        const binary = window.atob(String(value || ''));
        const bytes = new Uint8Array(binary.length);
        for (let i = 0; i < binary.length; i += 1) {
            bytes[i] = binary.charCodeAt(i);
        }
        return bytes;
    }

    function constantTimeEqual(left, right) {
        if (!left || !right || left.length !== right.length) {
            return false;
        }
        let diff = 0;
        for (let i = 0; i < left.length; i += 1) {
            diff |= left[i] ^ right[i];
        }
        return diff === 0;
    }

    function hasPasswordCrypto() {
        return !!(window.crypto && window.crypto.subtle && window.TextEncoder);
    }

    function derivePasswordBits(password, saltBytes, iterations) {
        const encoder = new TextEncoder();
        return window.crypto.subtle.importKey(
            'raw',
            encoder.encode(password),
            'PBKDF2',
            false,
            ['deriveBits']
        ).then((key) => window.crypto.subtle.deriveBits(
            {
                name: 'PBKDF2',
                salt: saltBytes,
                iterations: iterations,
                hash: PBKDF2_HASH
            },
            key,
            256
        )).then((bits) => new Uint8Array(bits));
    }

    function createLocalVerifier(login, password, user) {
        if (!hasPasswordCrypto()) {
            return Promise.reject(new Error('WebCrypto недоступен'));
        }

        const salt = window.crypto.getRandomValues(new Uint8Array(16));
        return derivePasswordBits(password, salt, PBKDF2_ITERATIONS).then((hash) => ({
            version: VERIFIER_VERSION,
            login: normalizeLogin(login),
            userId: user.id,
            displayName: user.displayName,
            role: user.role,
            salt: bytesToBase64(salt),
            iterations: PBKDF2_ITERATIONS,
            hashAlgorithm: PBKDF2_HASH,
            hash: bytesToBase64(hash),
            updatedAt: new Date().toISOString()
        }));
    }

    function verifyLocalPassword(verifier, password) {
        if (!verifier || !verifier.salt || !verifier.hash || !hasPasswordCrypto()) {
            return Promise.resolve(false);
        }

        let salt;
        let expected;
        try {
            salt = base64ToBytes(verifier.salt);
            expected = base64ToBytes(verifier.hash);
        } catch (error) {
            return Promise.resolve(false);
        }

        const iterations = Number(verifier.iterations) || PBKDF2_ITERATIONS;
        return derivePasswordBits(password, salt, iterations)
            .then((actual) => constantTimeEqual(actual, expected))
            .catch(() => false);
    }

    function loadActiveSession() {
        return dbGet(SESSION_STORE_NAME, SESSION_KEY)
            .then((record) => record && record.user ? record : null)
            .catch((error) => {
                console.warn('Не удалось прочитать локальную сессию КПП:', error);
                return null;
            });
    }

    function saveActiveSession(user) {
        const record = {
            version: SESSION_VERSION,
            user: user,
            loggedInAt: new Date().toISOString()
        };
        return dbPut(SESSION_STORE_NAME, SESSION_KEY, record);
    }

    function clearActiveSession() {
        return dbDelete(SESSION_STORE_NAME, SESSION_KEY);
    }

    function loadLocalVerifier(login) {
        return dbGet(VERIFIER_STORE_NAME, normalizeLogin(login));
    }

    function saveLocalVerifier(verifier) {
        return dbPut(VERIFIER_STORE_NAME, verifier.login, verifier);
    }

    function roleLabel(role) {
        if (role === 'Guard') {
            return 'Охрана';
        }
        if (role === 'Admin') {
            return 'Администратор';
        }
        return role ? String(role) : '';
    }

    function setAuthError(message) {
        els.authError.textContent = message || '';
        els.authError.hidden = !message;
    }

    function setAuthBusy(busy) {
        state.authBusy = busy;
        els.authSubmit.disabled = busy;
        els.authSubmit.textContent = busy ? 'Проверка…' : 'Войти';
        els.authLogin.disabled = busy;
        els.authPassword.disabled = busy;
        els.authPasswordToggle.disabled = busy;
    }

    function updateUserUi() {
        const user = state.user;
        els.headerUser.hidden = !user;
        els.currentUser.textContent = user ? (user.displayName || user.login || '') : '';
        els.currentUser.title = user
            ? `${user.login || ''}${user.role ? ' · ' + roleLabel(user.role) : ''}`
            : '';
    }

    function showAuthScreen() {
        document.body.classList.add('auth-locked');
        els.authScreen.hidden = false;
        setAuthError('');
        if (!els.authLogin.value) {
            const lastLogin = safeStorageGet(LAST_LOGIN_KEY);
            if (lastLogin) {
                els.authLogin.value = lastLogin;
            }
        }
        els.authOfflineNote.hidden = navigator.onLine !== false;
        if (els.authLogin.value) {
            els.authPassword.focus();
        } else {
            els.authLogin.focus();
        }
    }

    function hideAuthScreen() {
        els.authScreen.hidden = true;
        document.body.classList.remove('auth-locked');
        els.authPassword.value = '';
        setAuthError('');
    }

    function processPendingLogout() {
        if (safeStorageGet(PENDING_LOGOUT_KEY) !== '1' || navigator.onLine === false) {
            return Promise.resolve();
        }

        return fetch(LOGOUT_URL, {
            method: 'POST',
            credentials: 'same-origin',
            cache: 'no-store'
        }).then(() => {
            safeStorageSet(PENDING_LOGOUT_KEY, '');
        }).catch(() => {
            // Повторим при следующем запуске/появлении сети.
        });
    }

    async function loginOnline(login, password) {
        let response;
        try {
            response = await fetch(LOGIN_URL, {
                method: 'POST',
                credentials: 'same-origin',
                cache: 'no-store',
                headers: {
                    'Content-Type': 'application/json',
                    Accept: 'application/json'
                },
                body: JSON.stringify({ login: login, password: password })
            });
        } catch (error) {
            const networkError = new Error('Сервер недоступен');
            networkError.isNetworkError = true;
            throw networkError;
        }

        let data = null;
        try {
            data = await response.json();
        } catch (error) {
            data = null;
        }

        if (!response.ok) {
            const message = data && data.error
                ? data.error
                : (response.status === 401 ? 'Неверный логин или пароль.' : `Ошибка сервера (${response.status}).`);
            const authError = new Error(message);
            authError.isAuthError = true;
            throw authError;
        }

        if (!data || !data.user || !data.user.login) {
            const authError = new Error('Некорректный ответ сервера.');
            authError.isAuthError = true;
            throw authError;
        }

        const user = data.user;
        if (!user.displayName) {
            user.displayName = user.login;
        }
        return user;
    }

    function enterApp(session) {
        const user = session && session.user;
        if (!user) {
            return Promise.resolve();
        }

        state.user = user;
        state.authOffline = !!(session && session.offline);
        state.loading = false;
        updateUserUi();
        hideAuthScreen();

        return loadStoredSnapshot().then((stored) => {
            if (stored && isValidSnapshot(stored)) {
                state.snapshot = stored;
                state.syncedAt = stored.syncedAt || null;
                state.hasRendered = true;
            } else {
                state.snapshot = null;
                state.syncedAt = null;
                state.hasRendered = false;
            }

            if (state.authOffline || navigator.onLine === false) {
                setStatus('offline');
                render({ preserveScroll: false });
                return;
            }

            setStatus('loading');
            render({ preserveScroll: false });
            fetchSnapshot();
            connectStream();
        });
    }

    async function handleAuthSubmit(event) {
        event.preventDefault();
        if (state.authBusy) {
            return;
        }

        const normalizedLogin = normalizeLogin(els.authLogin.value);
        const password = els.authPassword.value;

        setAuthError('');
        if (!normalizedLogin || !password) {
            setAuthError('Введите логин и пароль.');
            return;
        }

        setAuthBusy(true);

        try {
            let onlineError = null;

            if (navigator.onLine !== false) {
                await processPendingLogout();
                try {
                    const user = await loginOnline(normalizedLogin, password);
                    safeStorageSet(LAST_LOGIN_KEY, normalizedLogin);
                    safeStorageSet(PENDING_LOGOUT_KEY, '');
                    try {
                        const verifier = await createLocalVerifier(normalizedLogin, password, user);
                        await saveLocalVerifier(verifier);
                    } catch (verifierError) {
                        console.warn('Не удалось сохранить локальный верификатор входа КПП:', verifierError);
                    }
                    await saveActiveSession(user);
                    await enterApp({ user: user, offline: false });
                    return;
                } catch (error) {
                    if (error && error.isNetworkError) {
                        onlineError = error;
                    } else {
                        setAuthError(error && error.message ? error.message : 'Не удалось войти.');
                        return;
                    }
                }
            }

            // Офлайн-вход по ранее сохранённому локальному верификатору.
            if (onlineError) {
                els.authOfflineNote.hidden = false;
            }

            const verifier = await loadLocalVerifier(normalizedLogin);
            if (!verifier) {
                setAuthError(
                    onlineError
                        ? 'Сервер недоступен, а локальный вход для этого логина на этом компьютере не сохранён.'
                        : 'Локальный вход для этого логина не сохранён. Войдите при наличии связи с сервером.'
                );
                return;
            }

            const passwordOk = await verifyLocalPassword(verifier, password);
            if (!passwordOk) {
                setAuthError('Неверный логин или пароль.');
                return;
            }

            const user = {
                id: verifier.userId,
                login: verifier.login,
                displayName: verifier.displayName || verifier.login,
                role: verifier.role
            };
            await saveActiveSession(user);
            safeStorageSet(LAST_LOGIN_KEY, normalizedLogin);
            await enterApp({ user: user, offline: true });
        } catch (error) {
            console.warn('Ошибка входа в модуль КПП:', error);
            setAuthError('Не удалось выполнить вход. Попробуйте ещё раз.');
        } finally {
            setAuthBusy(false);
        }
    }

    async function handleLogout() {
        if (!state.user || state.authBusy) {
            return;
        }

        if (!window.confirm('Выйти из аккаунта? Для повторного входа потребуется пароль.')) {
            return;
        }

        try {
            await clearActiveSession();
        } catch (error) {
            window.alert('Не удалось завершить локальный сеанс: ' + (error && error.message ? error.message : 'ошибка хранилища'));
            return;
        }

        if (eventSource) {
            eventSource.close();
            eventSource = null;
        }

        state.user = null;
        state.authOffline = false;
        state.snapshot = null;
        state.syncedAt = null;
        state.loading = false;
        state.hasRendered = false;
        state.printKey = null;
        state.search = '';

        els.content.innerHTML = '';
        els.deptNav.innerHTML = '';
        els.deptNav.hidden = true;
        els.searchInfo.hidden = true;
        els.searchInfo.textContent = '';
        els.searchInput.value = '';
        els.searchClear.hidden = true;
        els.printSheet.innerHTML = '';
        setStatus('loading');
        updateUserUi();
        showAuthScreen();

        if (navigator.onLine === false) {
            safeStorageSet(PENDING_LOGOUT_KEY, '1');
            return;
        }

        try {
            const response = await fetch(LOGOUT_URL, {
                method: 'POST',
                credentials: 'same-origin',
                cache: 'no-store'
            });
            if (!response.ok) {
                throw new Error(`HTTP ${response.status}`);
            }
            safeStorageSet(PENDING_LOGOUT_KEY, '');
        } catch (error) {
            safeStorageSet(PENDING_LOGOUT_KEY, '1');
        }
    }

    function loadStoredSnapshot() {
        return openDb()
            .then((db) => new Promise((resolve, reject) => {
                const tx = db.transaction(STORE_NAME, 'readonly');
                const request = tx.objectStore(STORE_NAME).get(SNAPSHOT_KEY);
                request.onsuccess = () => resolve(request.result || null);
                request.onerror = () => reject(request.error);
            }))
            .catch((error) => {
                console.warn('Не удалось прочитать локальный снимок КПП:', error);
                return null;
            });
    }

    function saveStoredSnapshot(snapshot) {
        const record = Object.assign({}, snapshot, {
            syncedAt: new Date().toISOString()
        });

        return openDb()
            .then((db) => new Promise((resolve, reject) => {
                const tx = db.transaction(STORE_NAME, 'readwrite');
                tx.objectStore(STORE_NAME).put(record, SNAPSHOT_KEY);
                tx.oncomplete = () => resolve(record);
                tx.onerror = () => reject(tx.error);
                tx.onabort = () => reject(tx.error);
            }))
            .catch((error) => {
                console.warn('Не удалось сохранить локальный снимок КПП:', error);
                return record;
            });
    }

    function requestPersistentStorage() {
        if (navigator.storage && typeof navigator.storage.persist === 'function') {
            navigator.storage.persist().catch(() => {
                // Не критично: браузер сам решит, вытеснять ли хранилище.
            });
        }
    }

    function registerServiceWorker() {
        if (!('serviceWorker' in navigator)) {
            return;
        }

        window.addEventListener('load', () => {
            navigator.serviceWorker.register('/kpp/sw.js', { scope: '/kpp/' })
                .catch((error) => {
                    console.warn('Service Worker КПП не зарегистрирован:', error);
                });
        });
    }

    function setStatus(status) {
        state.status = status;
        const badge = els.connectionStatus;
        badge.classList.remove('status--online', 'status--offline', 'status--loading');
        badge.classList.add(`status--${status}`);

        if (status === 'online') {
            badge.textContent = 'Онлайн';
        } else if (status === 'offline') {
            badge.textContent = 'Нет связи с сервером';
        } else {
            badge.textContent = 'Загрузка…';
        }

        const offline = status === 'offline';
        els.connectionBanner.hidden = !offline;
        document.body.classList.toggle('connection-offline', offline);

        if (offline) {
            els.connectionBannerText.textContent = state.snapshot
                ? `Показаны данные на ${formatDataTime(state.snapshot.dataAt)}. Проверьте подключение к внутренней сети.`
                : 'Локального снимка ещё нет. Проверьте подключение к внутренней сети и повторите попытку.';
        }
    }

    function renderHeader() {
        els.dataTime.textContent = state.snapshot
            ? `Данные на ${formatDataTime(state.snapshot.dataAt)}`
            : 'Данные: —';
        els.dataTime.title = state.syncedAt
            ? `Локально сохранено: ${formatDataTime(state.syncedAt)}`
            : '';

        els.refreshBtn.disabled = !state.user || state.loading;
        els.refreshBtn.textContent = state.loading ? 'Обновление…' : 'Обновить';
        els.printBtn.disabled = !state.user || !state.snapshot;
    }

    function updateViewButtons() {
        els.viewDepartments.classList.toggle('active', state.view === 'departments');
        els.viewAlpha.classList.toggle('active', state.view === 'alpha');
        els.viewDepartments.setAttribute('aria-pressed', state.view === 'departments' ? 'true' : 'false');
        els.viewAlpha.setAttribute('aria-pressed', state.view === 'alpha' ? 'true' : 'false');
    }

    function updateStickyOffset() {
        const height = els.stickyTop ? els.stickyTop.getBoundingClientRect().height : 0;
        document.documentElement.style.setProperty('--sticky-offset', `${Math.ceil(height)}px`);
    }

    function renderDeptNav(departments) {
        if (state.view !== 'departments' || !departments || departments.length === 0) {
            els.deptNav.hidden = true;
            els.deptNav.innerHTML = '';
            return;
        }

        els.deptNav.hidden = false;
        els.deptNav.innerHTML = departments.map((department) => (
            `<a class="dept-nav-link" href="#dept-${department.departmentId}" data-dept-id="${department.departmentId}">` +
            `${escapeHtml(department.departmentName)}</a>`
        )).join('');
    }

    function updateActiveDeptLink() {
        if (state.view !== 'departments' || els.deptNav.hidden) {
            return;
        }

        const cards = Array.from(els.content.querySelectorAll('.department-card'));
        if (cards.length === 0) {
            return;
        }

        const stickyBottom = els.stickyTop.getBoundingClientRect().bottom + 18;
        let activeId = cards[0].dataset.deptId;

        for (const card of cards) {
            if (card.getBoundingClientRect().top <= stickyBottom) {
                activeId = card.dataset.deptId;
            } else {
                break;
            }
        }

        els.deptNav.querySelectorAll('.dept-nav-link').forEach((link) => {
            link.classList.toggle('active', link.dataset.deptId === activeId);
        });
    }

    function renderEmptyState() {
        els.deptNav.hidden = true;
        els.deptNav.innerHTML = '';
        els.searchInfo.hidden = true;
        updateStickyOffset();

        if (state.loading) {
            els.content.innerHTML =
                '<div class="empty-state">' +
                '<h2>Загрузка данных…</h2>' +
                '<p>Получаем снимок списка пациентов с сервера.</p>' +
                '</div>';
            return;
        }

        els.content.innerHTML =
            '<div class="empty-state">' +
            '<h2>Данные ещё не загружены</h2>' +
            '<p>Центральный сервер недоступен, а локального снимка на этом компьютере ещё нет. ' +
            'Проверьте соединение с внутренней сетью и повторите попытку.</p>' +
            '<button type="button" class="btn btn-primary" data-action="retry">Повторить подключение</button>' +
            '</div>';
    }

    function renderHospitalSummary() {
        const counts = state.snapshot.counts || {};
        return (
            '<section class="hospital-summary">' +
            '<h2>Данные по всей больнице</h2>' +
            '<div class="stat-grid">' +
            `<div class="stat-card"><span>Всего человек</span><strong>${Number(counts.totalPeople) || 0}</strong></div>` +
            `<div class="stat-card"><span>Пациентов</span><strong>${Number(counts.patientCount) || 0}</strong></div>` +
            `<div class="stat-card"><span>Ухаживающих</span><strong>${Number(counts.caregiverCount) || 0}</strong></div>` +
            '</div>' +
            '</section>'
        );
    }

    function renderCaregiversBlock(caregivers) {
        const list = caregivers.length
            ? `<ul class="caregiver-list">${caregivers.map((caregiver) => `<li>${escapeHtml(caregiver.name)}</li>`).join('')}</ul>`
            : '<p class="muted">Нет ухаживающих</p>';

        return (
            '<div class="ward-part ward-part--caregivers">' +
            `<div class="part-title">Ухаживающие <span class="part-count">${caregivers.length}</span></div>` +
            list +
            '</div>'
        );
    }

    function renderDepartmentsView(tokens) {
        const searching = tokens.length > 0;
        let foundPatients = 0;
        const visibleDepartments = [];
        const parts = [];

        for (const department of state.snapshot.departments || []) {
            const wardParts = [];

            for (const ward of department.wards || []) {
                let rows = ward.patients || [];

                if (searching) {
                    rows = rows.filter((patient) => patient.name && matchesPatient(patient.name, tokens));
                }

                if (searching && rows.length === 0) {
                    continue;
                }

                foundPatients += searching
                    ? rows.length
                    : rows.filter((patient) => patient.name).length;

                const patientRows = rows.map((patient) => {
                    if (!patient.name) {
                        return '<tr class="empty-row"><td></td><td></td><td></td><td></td><td></td><td></td></tr>';
                    }

                    return (
                        '<tr>' +
                        `<td class="cell-center">${escapeHtml(patient.bed)}</td>` +
                        `<td class="patient-name">${escapeHtml(patient.name)}</td>` +
                        `<td class="cell-center">${escapeHtml(patient.age)}</td>` +
                        `<td>${escapeHtml(patient.transportability)}</td>` +
                        `<td class="cell-center">${visitTag(patient)}</td>` +
                        `<td class="cell-center">${leaveTag(patient)}</td>` +
                        '</tr>'
                    );
                }).join('');

                const caregivers = !searching ? (ward.caregivers || []) : [];

                wardParts.push(
                    '<article class="ward-card">' +
                    '<div class="ward-header">' +
                    `<h3>Бокс ${escapeHtml(ward.ward)}</h3>` +
                    `<div class="counts-line counts-line--small">${countsHtml(ward.counts)}</div>` +
                    '</div>' +
                    '<div class="ward-part ward-part--patients">' +
                    '<div class="part-title">Пациенты</div>' +
                    '<div class="table-wrap">' +
                    '<table class="data-table">' +
                    '<thead><tr>' +
                    '<th>Койка</th><th>ФИО</th><th>Возраст</th><th>Транспортабельность</th>' +
                    '<th>Посещение</th><th>Выход за территорию</th>' +
                    '</tr></thead>' +
                    `<tbody>${patientRows}</tbody>` +
                    '</table>' +
                    '</div>' +
                    '</div>' +
                    (!searching ? renderCaregiversBlock(caregivers) : '') +
                    '</article>'
                );
            }

            if (searching && wardParts.length === 0) {
                continue;
            }

            visibleDepartments.push({
                departmentId: department.departmentId,
                departmentName: department.departmentName
            });

            parts.push(
                `<section class="department-card" id="dept-${department.departmentId}" data-dept-id="${department.departmentId}">` +
                '<div class="department-header">' +
                `<h2>${escapeHtml(department.departmentName)}</h2>` +
                `<div class="counts-line">${countsHtml(department.counts)}</div>` +
                '</div>' +
                (wardParts.length ? wardParts.join('') : '<p class="muted" style="padding:12px 16px;">Нет боксов</p>') +
                '</section>'
            );
        }

        if (searching) {
            els.searchInfo.hidden = false;
            els.searchInfo.textContent = `Найдено пациентов: ${foundPatients}`;
        } else {
            els.searchInfo.hidden = true;
        }

        renderDeptNav(visibleDepartments);

        const summaryHtml = renderHospitalSummary();

        if (searching && parts.length === 0) {
            els.content.innerHTML = summaryHtml + '<div class="no-results">Пациенты с таким ФИО не найдены</div>';
            return;
        }

        els.content.innerHTML = summaryHtml + parts.join('');
    }

    function renderAlphaView(tokens) {
        const searching = tokens.length > 0;
        const collator = NAME_COLLATOR;
        const allPatients = [];

        for (const department of state.snapshot.departments || []) {
            for (const ward of department.wards || []) {
                for (const patient of ward.patients || []) {
                    if (!patient.name) {
                        continue;
                    }

                    if (searching && !matchesPatient(patient.name, tokens)) {
                        continue;
                    }

                    allPatients.push({
                        departmentId: department.departmentId,
                        departmentName: department.departmentName,
                        ward: ward.ward,
                        bed: patient.bed,
                        name: patient.name,
                        age: patient.age,
                        transportability: patient.transportability,
                        visit: patient.visit,
                        leave: patient.leave
                    });
                }
            }
        }

        const direction = state.alphaSort === 'desc' ? -1 : 1;
        allPatients.sort((left, right) => collator.compare(left.name, right.name) * direction);

        if (searching) {
            els.searchInfo.hidden = false;
            els.searchInfo.textContent = `Найдено пациентов: ${allPatients.length}`;
        } else {
            els.searchInfo.hidden = true;
        }

        const summaryHtml = renderHospitalSummary();

        const arrow = state.alphaSort === 'desc' ? '▼' : '▲';
        const patientRows = allPatients.map((patient) => (
            '<tr>' +
            `<td>${escapeHtml(patient.departmentName)}</td>` +
            `<td class="cell-center">${escapeHtml(patient.ward)}</td>` +
            `<td class="cell-center">${escapeHtml(patient.bed)}</td>` +
            `<td class="patient-name">${escapeHtml(patient.name)}</td>` +
            `<td class="cell-center">${escapeHtml(patient.age)}</td>` +
            `<td>${escapeHtml(patient.transportability)}</td>` +
            `<td class="cell-center">${visitTag(patient)}</td>` +
            `<td class="cell-center">${leaveTag(patient)}</td>` +
            '</tr>'
        )).join('');

        const tableHtml = allPatients.length
            ? '<div class="table-wrap alpha-table-wrap">' +
              '<table class="data-table alpha-table">' +
              '<thead><tr>' +
              '<th>Отделение</th><th>Бокс</th><th>Койка</th>' +
              `<th><button type="button" class="sort-btn" data-action="toggle-alpha-sort" aria-label="Сортировать по ФИО">` +
              `ФИО <span class="sort-indicator">${arrow}</span></button></th>` +
              '<th>Возраст</th><th>Транспортабельность</th><th>Посещение</th><th>Выход за территорию</th>' +
              '</tr></thead>' +
              `<tbody>${patientRows}</tbody>` +
              '</table>' +
              '</div>'
            : '<div class="no-results">Пациенты с таким ФИО не найдены</div>';

        const patientSection =
            '<section class="alpha-section">' +
            '<div class="alpha-section-header">' +
            `<h2>Пациенты</h2><span class="muted">Показано: ${allPatients.length}</span>` +
            '</div>' +
            tableHtml +
            '</section>';

        let caregiversSection = '';
        if (!searching) {
            const allCaregivers = [];
            for (const department of state.snapshot.departments || []) {
                for (const ward of department.wards || []) {
                    for (const caregiver of ward.caregivers || []) {
                        allCaregivers.push({
                            departmentName: department.departmentName,
                            ward: ward.ward,
                            name: caregiver.name
                        });
                    }
                }
            }

            allCaregivers.sort((left, right) => collator.compare(left.name, right.name));

            const caregiverRows = allCaregivers.map((caregiver) => (
                '<tr>' +
                `<td>${escapeHtml(caregiver.departmentName)}</td>` +
                `<td class="cell-center">${escapeHtml(caregiver.ward)}</td>` +
                `<td>${escapeHtml(caregiver.name)}</td>` +
                '</tr>'
            )).join('');

            caregiversSection =
                '<section class="alpha-caregivers">' +
                '<div class="alpha-section-header">' +
                '<h2>Ухаживающие</h2>' +
                `<span class="muted">Всего: ${allCaregivers.length}</span>` +
                '</div>' +
                (allCaregivers.length
                    ? '<div class="table-wrap"><table class="data-table">' +
                      '<thead><tr><th>Отделение</th><th>Бокс</th><th>ФИО ухаживающего</th></tr></thead>' +
                      `<tbody>${caregiverRows}</tbody>` +
                      '</table></div>'
                    : '<p class="muted" style="padding:12px 16px;">Нет ухаживающих</p>') +
                '</section>';
        }

        els.content.innerHTML = summaryHtml + patientSection + caregiversSection;
    }

    function shortTransportLabel(fullText) {
        const text = String(fullText || '').trim();
        if (!text) {
            return '';
        }

        const known = {
            'Амбулаторный': 'Амб.',
            'Транспортабельный': 'Трансп.',
            'Не транспортабельный': 'НТ',
            'не задано': '—'
        };

        if (known[text]) {
            return known[text];
        }

        return text.length > 8 ? `${text.slice(0, 7).trim()}.` : text;
    }

    function renderPrintSheet() {
        const snapshot = state.snapshot;
        const departmentsHtml = (snapshot.departments || []).map((department) => {
            const wardsHtml = (department.wards || []).map((ward) => {
                const rowsHtml = (ward.patients || []).map((patient) => {
                    if (!patient.name) {
                        return (
                            '<tr class="print-empty-row">' +
                            '<td></td><td></td><td></td><td></td><td></td><td></td>' +
                            '</tr>'
                        );
                    }

                    const transportFull = String(patient.transportability || '').trim();
                    const transportShort = shortTransportLabel(transportFull);

                    return (
                        '<tr>' +
                        `<td class="print-cell-center">${escapeHtml(patient.bed)}</td>` +
                        `<td>${escapeHtml(patient.name)}</td>` +
                        `<td class="print-cell-center">${escapeHtml(patient.age)}</td>` +
                        '<td class="print-transport-cell">' +
                        `<span class="print-transport-text" data-full="${escapeHtml(transportFull)}" ` +
                        `data-short="${escapeHtml(transportShort)}">${escapeHtml(transportFull)}</span>` +
                        '</td>' +
                        `<td class="print-cell-center">${escapeHtml(patient.visit)}</td>` +
                        `<td class="print-cell-center">${escapeHtml(patient.leave)}</td>` +
                        '</tr>'
                    );
                }).join('');

                const caregiverNames = (ward.caregivers || [])
                    .map((caregiver) => escapeHtml(caregiver.name))
                    .join(', ');

                const caregiversHtml = caregiverNames.length
                    ? '<div class="print-caregivers">' +
                      `<span class="print-caregivers-title">Ухаживающие:</span> ${caregiverNames}` +
                      '</div>'
                    : '';

                return (
                    '<section class="print-ward">' +
                    `<div class="print-ward-title">Бокс ${escapeHtml(ward.ward)}</div>` +
                    '<table class="print-table">' +
                    '<colgroup>' +
                    '<col style="width: 12mm;" />' +
                    '<col />' +
                    '<col style="width: 16mm;" />' +
                    '<col style="width: 36mm;" />' +
                    '<col style="width: 28mm;" />' +
                    '<col style="width: 25mm;" />' +
                    '</colgroup>' +
                    '<thead><tr>' +
                    '<th>Койка</th><th>ФИО</th><th>Возраст</th>' +
                    '<th>Транспортабельность</th><th>Посещение</th><th>Выход за территорию</th>' +
                    '</tr></thead>' +
                    `<tbody>${rowsHtml}</tbody>` +
                    '</table>' +
                    caregiversHtml +
                    '</section>'
                );
            }).join('');

            return (
                `<section class="print-department print-department--${department.departmentId}">` +
                `<h2 class="print-department-title">${escapeHtml(department.departmentName)}</h2>` +
                wardsHtml +
                '</section>'
            );
        }).join('');

        els.printSheet.innerHTML =
            '<div class="print-header">' +
            '<div class="print-title">Список пациентов</div>' +
            `<div class="print-meta">Данные на ${escapeHtml(formatDataTime(snapshot.dataAt))}</div>` +
            `<div class="print-counts">${countsHtml(snapshot.counts)}</div>` +
            '</div>' +
            departmentsHtml;

        fitPrintTransportLabels();
    }

    function fitPrintTransportLabels() {
        const cells = Array.from(els.printSheet.querySelectorAll('.print-transport-cell'));
        if (cells.length === 0) {
            return;
        }

        // Сначала пробуем полное слово, затем проверяем, помещается ли оно в колонку.
        const texts = cells.map((cell) => cell.querySelector('.print-transport-text'));
        texts.forEach((text) => {
            if (text) {
                text.textContent = text.dataset.full || '';
            }
        });

        // Принудительно вычисляем ширины один раз.
        void els.printSheet.offsetWidth;

        cells.forEach((cell, index) => {
            const text = texts[index];
            if (!text) {
                return;
            }
            const style = window.getComputedStyle(cell);
            const padding = (parseFloat(style.paddingLeft) || 0) + (parseFloat(style.paddingRight) || 0);
            const available = cell.clientWidth - padding;
            if (text.getBoundingClientRect().width > available + 0.5) {
                text.textContent = text.dataset.short || '';
            }
        });
    }

    function renderPrintSheetIfNeeded() {
        if (!state.snapshot) {
            if (els.printSheet.innerHTML) {
                els.printSheet.innerHTML = '';
            }
            state.printKey = null;
            return;
        }

        const key = `${state.snapshot.version}|${state.snapshot.dataAt}`;
        if (state.printKey === key) {
            return;
        }

        state.printKey = key;
        renderPrintSheet();
    }

    function render(options) {
        if (!state.user) {
            return;
        }

        const opts = options || {};
        const preserveScroll = opts.preserveScroll === true;
        const scrollY = window.scrollY;

        renderHeader();
        updateViewButtons();
        els.searchClear.hidden = state.search.length === 0;

        if (!state.snapshot) {
            renderPrintSheetIfNeeded();
            renderEmptyState();
            return;
        }

        const tokens = searchTokens();

        if (state.view === 'alpha') {
            renderDeptNav([]);
            renderAlphaView(tokens);
        } else {
            renderDepartmentsView(tokens);
        }

        renderPrintSheetIfNeeded();
        updateStickyOffset();
        updateActiveDeptLink();

        if (preserveScroll) {
            window.requestAnimationFrame(() => window.scrollTo(0, scrollY));
        }
    }

    function applyIncomingSnapshot(data, options) {
        if (!state.user || !isValidSnapshot(data)) {
            return Promise.resolve(false);
        }

        const opts = options || {};

        return saveStoredSnapshot(data).then((record) => {
            const hadSnapshot = !!state.snapshot;
            const sameSnapshot = hadSnapshot
                && state.snapshot.version === record.version
                && state.snapshot.dataAt === record.dataAt;

            state.snapshot = record;
            state.syncedAt = record.syncedAt;
            state.online = true;
            state.loading = false;
            setStatus('online');
            state.hasRendered = true;

            if (!sameSnapshot) {
                render({ preserveScroll: hadSnapshot && opts.preserveScroll !== false });
            } else {
                renderHeader();
            }

            return true;
        });
    }

    function fetchSnapshot() {
        if (!state.user || state.loading) {
            return Promise.resolve();
        }

        state.loading = true;
        renderHeader();
        if (!state.snapshot) {
            setStatus('loading');
            render({ preserveScroll: false });
        }

        return fetch(API_URL, {
            method: 'GET',
            cache: 'no-store',
            headers: { Accept: 'application/json' }
        })
            .then((response) => {
                if (!response.ok) {
                    throw new Error(`HTTP ${response.status}`);
                }
                return response.json();
            })
            .then((data) => {
                if (!isValidSnapshot(data)) {
                    throw new Error('Некорректный формат снимка');
                }
                return applyIncomingSnapshot(data, { preserveScroll: true });
            })
            .catch((error) => {
                console.warn('Не удалось получить снимок КПП:', error);
                state.online = false;
                state.loading = false;
                setStatus('offline');
                renderHeader();
                if (!state.snapshot) {
                    render({ preserveScroll: false });
                }
            });
    }

    function connectStream() {
        if (!state.user || !('EventSource' in window)) {
            return;
        }

        if (eventSource && eventSource.readyState !== EventSource.CLOSED) {
            return;
        }

        const source = new EventSource(STREAM_URL);
        eventSource = source;

        source.addEventListener('snapshot', (event) => {
            try {
                const data = JSON.parse(event.data);
                if (!isValidSnapshot(data)) {
                    console.warn('Поток КПП прислал снимок неверного формата.');
                    return;
                }
                applyIncomingSnapshot(data, { preserveScroll: true });
            } catch (error) {
                console.warn('Не удалось разобрать снимок из потока КПП:', error);
            }
        });

        source.onerror = () => {
            // EventSource переподключается автоматически; сохранённый снимок
            // не трогаем, только показываем, что связи с сервером нет.
            if (state.snapshot) {
                state.online = false;
                setStatus('offline');
                renderHeader();
            }
        };
    }

    function savePreferences() {
        safeStorageSet(VIEW_STORAGE_KEY, state.view);
        safeStorageSet(SORT_STORAGE_KEY, state.alphaSort);
    }

    function updateThemeButtons() {
        const dark = document.documentElement.classList.contains('dark');
        els.themeLight.classList.toggle('active', !dark);
        els.themeDark.classList.toggle('active', dark);
        els.themeLight.setAttribute('aria-pressed', dark ? 'false' : 'true');
        els.themeDark.setAttribute('aria-pressed', dark ? 'true' : 'false');
    }

    function setTheme(dark) {
        document.documentElement.classList.toggle('dark', dark);
        safeStorageSet('dr-theme', dark ? 'dark' : 'light');
        updateThemeButtons();
    }

    function loadPreferences() {
        const storedView = safeStorageGet(VIEW_STORAGE_KEY);
        if (storedView === 'alpha' || storedView === 'departments') {
            state.view = storedView;
        }

        const storedSort = safeStorageGet(SORT_STORAGE_KEY);
        if (storedSort === 'asc' || storedSort === 'desc') {
            state.alphaSort = storedSort;
        }
    }

    function setupEvents() {
        els.authForm.addEventListener('submit', handleAuthSubmit);

        els.authPasswordToggle.addEventListener('click', () => {
            const show = els.authPassword.type === 'password';
            els.authPassword.type = show ? 'text' : 'password';
            els.authPasswordToggle.textContent = show ? 'Скрыть' : 'Показать';
            els.authPasswordToggle.setAttribute('aria-label', show ? 'Скрыть пароль' : 'Показать пароль');
            els.authPasswordToggle.setAttribute('aria-pressed', show ? 'true' : 'false');
            els.authPassword.focus();
        });

        els.logoutBtn.addEventListener('click', handleLogout);

        els.themeLight.addEventListener('click', () => {
            if (document.documentElement.classList.contains('dark')) {
                setTheme(false);
            }
        });

        els.themeDark.addEventListener('click', () => {
            if (!document.documentElement.classList.contains('dark')) {
                setTheme(true);
            }
        });

        els.printBtn.addEventListener('click', () => {
            if (!state.snapshot) {
                return;
            }
            renderPrintSheetIfNeeded();
            fitPrintTransportLabels();
            window.print();
        });

        els.refreshBtn.addEventListener('click', () => {
            fetchSnapshot();
        });

        els.searchInput.addEventListener('input', () => {
            state.search = els.searchInput.value;
            render({ preserveScroll: true });
        });

        els.searchClear.addEventListener('click', () => {
            els.searchInput.value = '';
            state.search = '';
            render({ preserveScroll: true });
            els.searchInput.focus();
        });

        [els.viewDepartments, els.viewAlpha].forEach((button) => {
            button.addEventListener('click', () => {
                const nextView = button.dataset.view;
                if (state.view === nextView) {
                    return;
                }
                state.view = nextView;
                savePreferences();
                render({ preserveScroll: false });
                window.scrollTo(0, 0);
            });
        });

        els.deptNav.addEventListener('click', (event) => {
            const link = event.target.closest('.dept-nav-link');
            if (!link) {
                return;
            }
            event.preventDefault();
            const target = document.getElementById(`dept-${link.dataset.deptId}`);
            if (!target) {
                return;
            }
            target.scrollIntoView({ behavior: 'smooth', block: 'start' });
            els.deptNav.querySelectorAll('.dept-nav-link').forEach((item) => {
                item.classList.toggle('active', item === link);
            });
        });

        els.content.addEventListener('click', (event) => {
            const actionElement = event.target.closest('[data-action]');
            if (!actionElement) {
                return;
            }

            const action = actionElement.dataset.action;
            if (action === 'retry') {
                fetchSnapshot();
            } else if (action === 'toggle-alpha-sort') {
                state.alphaSort = state.alphaSort === 'asc' ? 'desc' : 'asc';
                savePreferences();
                render({ preserveScroll: true });
            }
        });

        window.addEventListener('scroll', () => {
            if (scrollFrame !== null) {
                return;
            }
            scrollFrame = window.requestAnimationFrame(() => {
                scrollFrame = null;
                updateActiveDeptLink();
            });
        }, { passive: true });

        window.addEventListener('resize', () => {
            updateStickyOffset();
        });

        window.addEventListener('online', () => {
            if (!state.user) {
                processPendingLogout();
                return;
            }
            connectStream();
            fetchSnapshot();
        });

        document.addEventListener('visibilitychange', () => {
            if (document.visibilityState === 'visible' && state.user) {
                fetchSnapshot();
            }
        });

        window.addEventListener('beforeinstallprompt', (event) => {
            event.preventDefault();
            deferredInstallPrompt = event;
            els.installBtn.hidden = false;
        });

        els.installBtn.addEventListener('click', () => {
            if (!deferredInstallPrompt) {
                return;
            }
            deferredInstallPrompt.prompt();
            deferredInstallPrompt.userChoice.then(() => {
                deferredInstallPrompt = null;
                els.installBtn.hidden = true;
            });
        });

        window.addEventListener('appinstalled', () => {
            deferredInstallPrompt = null;
            els.installBtn.hidden = true;
        });

        if (window.matchMedia && window.matchMedia('(display-mode: standalone)').matches) {
            els.installBtn.hidden = true;
        }
    }

    async function init() {
        loadPreferences();
        updateThemeButtons();
        setupEvents();
        registerServiceWorker();
        requestPersistentStorage();
        updateUserUi();

        let session = null;
        try {
            session = await loadActiveSession();
        } catch (error) {
            console.warn('Не удалось проверить локальную сессию КПП:', error);
        }

        if (session && session.user) {
            await enterApp({ user: session.user, offline: false });
            return;
        }

        await processPendingLogout();
        setStatus('loading');
        showAuthScreen();
    }

    if (document.readyState === 'loading') {
        document.addEventListener('DOMContentLoaded', init);
    } else {
        init();
    }
})();

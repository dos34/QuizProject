// Общие функции фронта: HTTP-клиент, SignalR, таймер.
const Api = {
  async request(method, url, body, token) {
    const headers = { 'Content-Type': 'application/json' };
    if (token) headers.Authorization = `Bearer ${token}`;
    let res;
    try {
      res = await fetch(url, { method, headers, body: body ? JSON.stringify(body) : undefined });
    } catch {
      throw new Error('Не удалось связаться с сервером. Проверьте подключение и попробуйте ещё раз.');
    }
    const text = await res.text();
    let data = null;
    if (text) {
      try {
        data = JSON.parse(text);
      } catch {
        if (res.ok) {
          const err = new Error('Сервер вернул ответ в неподдерживаемом формате.');
          err.status = res.status;
          throw err;
        }
      }
    }
    if (!res.ok) {
      const msg = data?.detail || data?.title || `Не удалось выполнить запрос (код ${res.status}).`;
      const errors = data?.errors ? Object.values(data.errors).flat().join(' ') : '';
      const err = new Error(errors ? `${msg} ${errors}` : msg);
      err.status = res.status;
      throw err;
    }
    return data;
  },
  get: (url, token) => Api.request('GET', url, null, token),
  post: (url, body, token) => Api.request('POST', url, body, token),
  put: (url, body, token) => Api.request('PUT', url, body, token),
  del: (url, token) => Api.request('DELETE', url, null, token),
};

const $ = (sel) => document.querySelector(sel);
const esc = (s) => String(s ?? '').replace(/[&<>"']/g, (c) => ({ '&': '&amp;', '<': '&lt;', '>': '&gt;', '"': '&quot;', "'": '&#39;' }[c]));
function show(id) { document.querySelectorAll('[data-screen]').forEach((el) => el.classList.toggle('hidden', el.id !== id)); }

let signalRClientPromise;
function getSignalRClient() {
  if (window.signalR) return Promise.resolve(window.signalR);
  if (!signalRClientPromise) {
    signalRClientPromise = new Promise((resolve, reject) => {
      const script = document.createElement('script');
      script.src = 'https://unpkg.com/@microsoft/signalr@8.0.7/dist/browser/signalr.min.js';
      script.onload = () => {
        if (window.signalR) resolve(window.signalR);
        else reject(new Error('The SignalR client loaded without exposing its API.'));
      };
      script.onerror = () => reject(new Error('Unable to load the SignalR client from either CDN.'));
      document.head.append(script);
    });
  }
  return signalRClientPromise;
}

// Подключение к хабу. onState вызывается после (пере)подключения — клиент забирает актуальное состояние по REST.
async function connectHub(gameId, token, handlers, onState) {
  const signalRClient = await getSignalRClient();
  const conn = new signalRClient.HubConnectionBuilder()
    .withUrl('/hubs/game', { accessTokenFactory: () => token })
    .withAutomaticReconnect()
    .build();
  for (const [name, fn] of Object.entries(handlers)) conn.on(name, fn);
  conn.onreconnected(async () => { await conn.invoke('JoinGame', gameId); onState && onState(); });
  await conn.start();
  await conn.invoke('JoinGame', gameId);
  return conn;
}

// Таймер по серверному времени: offset = serverTime - локальное время.
let clockOffset = 0;
function syncClock(serverTime) { clockOffset = new Date(serverTime).getTime() - Date.now(); }
let timerHandle = null;
function runTimer(el, deadline) {
  clearInterval(timerHandle);
  const end = new Date(deadline).getTime();
  const tick = () => {
    const left = Math.max(0, Math.ceil((end - (Date.now() + clockOffset)) / 1000));
    el.textContent = left;
    if (left <= 0) clearInterval(timerHandle);
  };
  tick();
  timerHandle = setInterval(tick, 250);
}
function stopTimer() { clearInterval(timerHandle); }

function leaderboardTable(entries, meId) {
  if (!entries?.length) return '<p class="muted">Пока никого</p>';
  return `<table><tr><th>#</th><th>Игрок</th><th>Очки</th></tr>${entries
    .map((e) => `<tr class="${e.playerId === meId ? 'me' : ''}"><td>${e.rank}</td><td>${esc(e.nickname)}</td><td>${e.score}</td></tr>`)
    .join('')}</table>`;
}

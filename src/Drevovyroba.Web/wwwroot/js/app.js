// IS Dřevovýroba – společný JavaScript e-shopu: volání API, hlavička, košík v localStorage.
const Api = {
  token: null,
  async csrf() {
    if (!this.token) this.token = (await (await fetch('/api/antiforgery', { credentials: 'same-origin' })).json()).token;
    return this.token;
  },
  async call(method, url, body) {
    const headers = { 'Content-Type': 'application/json' };
    if (method !== 'GET') headers['X-CSRF-TOKEN'] = await this.csrf();
    const res = await fetch(url, { method, headers, credentials: 'same-origin', body: body ? JSON.stringify(body) : undefined });
    const text = await res.text();
    const data = text ? JSON.parse(text) : null;
    if (!res.ok) {
      const err = new Error((data && data.error) || (res.status === 401 ? 'Nejste přihlášen.' : 'Chyba ' + res.status));
      err.status = res.status;
      throw err;
    }
    return data;
  },
  get(url) { return this.call('GET', url); },
  async post(url, body) { const r = await this.call('POST', url, body || {}); if (url.startsWith('/api/auth/')) this.token = null; return r; },
  put(url, body) { return this.call('PUT', url, body); }
};

// Košík (UC-28) – jen na straně prohlížeče
const Cart = {
  items() { return JSON.parse(localStorage.getItem('cart') || '[]'); },
  save(items) { localStorage.setItem('cart', JSON.stringify(items)); renderCartCount(); },
  add(product, quantity) {
    const items = this.items();
    const existing = items.find(i => i.productId === product.id);
    if (existing) existing.quantity += quantity;
    else items.push({ productId: product.id, name: product.name, type: product.type, saleUnit: product.saleUnit, price: product.price,
                      unitWeightKg: product.unitWeightKg, quantity, logLengthCm: product.type === 'Logs' ? 33 : null, packaging: 'Volne' });
    this.save(items);
  },
  clear() { localStorage.removeItem('cart'); renderCartCount(); },
  count() { return this.items().reduce((s, i) => s + i.quantity, 0); }
};

const fmt = {
  czk: v => new Intl.NumberFormat('cs-CZ', { maximumFractionDigits: 0 }).format(v) + ' Kč',
  kg: v => new Intl.NumberFormat('cs-CZ', { maximumFractionDigits: 0 }).format(v) + ' kg',
  date: d => new Date(d).toLocaleDateString('cs-CZ', { weekday: 'short', day: 'numeric', month: 'numeric', year: 'numeric' }),
  dateTime: d => new Date(d).toLocaleString('cs-CZ', { day: 'numeric', month: 'numeric', hour: '2-digit', minute: '2-digit' })
};

function esc(s) { return String(s ?? '').replace(/[&<>"']/g, c => ({ '&': '&amp;', '<': '&lt;', '>': '&gt;', '"': '&quot;', "'": '&#39;' }[c])); }
function qs(name) { return new URLSearchParams(location.search).get(name); }
function showMessage(el, text, kind = 'error') { el.innerHTML = text ? `<div class="msg ${kind}">${esc(text)}</div>` : ''; }

let currentUser = null;

async function renderHeader(active) {
  const me = await Api.get('/api/auth/me');
  currentUser = me.login ? me : null;
  const link = (href, text, key) => `<a href="${href}" class="${active === key ? 'active' : ''}">${text}</a>`;
  document.querySelector('header').innerHTML = `
    <div class="bar">
      <a class="logo" href="index.html">🪵 Dřevovýroba</a>
      <nav>
        ${link('index.html', 'Katalog', 'catalog')}
        ${link('kosik.html', 'Košík <span class="badge" id="cart-count">0</span>', 'cart')}
        ${currentUser ? link('objednavky.html', 'Moje objednávky', 'orders') : ''}
        ${currentUser ? link('profil.html', 'Profil', 'profile') : ''}
      </nav>
      <div class="user">${currentUser
        ? `${esc(currentUser.displayName)} · <a href="#" id="logout">Odhlásit</a>`
        : `<a href="prihlaseni.html">Přihlásit</a> · <a href="registrace.html">Registrace</a>`}</div>
    </div>`;
  renderCartCount();
  const lo = document.getElementById('logout');
  if (lo) lo.onclick = async e => { e.preventDefault(); await Api.post('/api/auth/logout'); location.href = 'index.html'; };
  const info = await Api.get('/api/info');
  const footer = document.querySelector('footer');
  if (footer) footer.textContent = `IS Dřevovýroba · e-shop · úložiště ${info.storage} · externí služby ${info.external} · platba při převzetí`;
  return currentUser;
}

function renderCartCount() {
  const el = document.getElementById('cart-count');
  if (el) el.textContent = Cart.count();
}

/// Stránka vyžaduje přihlášení – jinak přesměruje na přihlášení s návratem zpět.
function requireLogin() {
  if (!currentUser) { location.href = 'prihlaseni.html?next=' + encodeURIComponent(location.pathname.substring(1) + location.search); return false; }
  return true;
}

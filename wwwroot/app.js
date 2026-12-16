const $ = id => document.getElementById(id);
const state = { page: 1, pageSize: 9, category: '' };   // category = name shown in the top menu
const categoryIds = {};                                  // name -> id, filled from /api/products/filters
const wishIds = new Set();                               // ids of the products on the logged-in user's wishlist

const money = n => new Intl.NumberFormat('en-US', { maximumFractionDigits: 2 }).format(n) + ' $';
const esc = s => String(s ?? '').replace(/[&<>"']/g, c =>
  ({ '&': '&amp;', '<': '&lt;', '>': '&gt;', '"': '&quot;', "'": '&#39;' }[c]));

// ================= CATALOG =================
async function loadFilters() {
  const res = await fetch('/api/products/filters');
  if (!res.ok) return;
  const f = await res.json();
  for (const c of f.categories) categoryIds[c.name] = c.id;
  $('calibers').innerHTML = f.calibers.map(c =>
    `<label><input type="checkbox" name="caliber" value="${esc(c)}"> ${esc(c)}</label>`).join('');
}

function buildQuery() {
  const p = new URLSearchParams();
  const q = $('q').value.trim();
  if (q) p.set('q', q);
  if (state.category && categoryIds[state.category]) p.set('categoryId', categoryIds[state.category]);

  const price = document.querySelector('input[name=price]:checked');
  if (price) {
    const [min, max] = price.value.split('-');
    p.set('minPrice', min);
    p.set('maxPrice', max);
  }
  document.querySelectorAll('input[name=caliber]:checked').forEach(c => p.append('caliber', c.value));
  if ($('inStockOnly').checked) p.set('inStockOnly', 'true');
  p.set('sort', $('sort').value);
  p.set('page', state.page);
  p.set('pageSize', state.pageSize);
  return p.toString();
}

async function loadProducts() {
  const res = await fetch('/api/products?' + buildQuery());
  if (!res.ok) { $('grid').innerHTML = '<p class="empty">Could not load products.</p>'; return; }
  render(await res.json());
}

function render(data) {
  $('count').textContent = `${data.totalCount} product${data.totalCount === 1 ? '' : 's'}`;

  $('grid').innerHTML = data.items.length === 0
    ? '<p class="empty">No products match your search.</p>'
    : data.items.map(p => `
      <article class="card" data-id="${p.id}">
        <button type="button" class="heart ${wishIds.has(p.id) ? 'on' : ''}" data-wish="${p.id}"
                aria-pressed="${wishIds.has(p.id)}" aria-label="Wishlist: ${esc(p.name)}"
                title="${wishIds.has(p.id) ? 'Remove from wishlist' : 'Add to wishlist'}">${wishIds.has(p.id) ? '♥' : '♡'}</button>
        <div class="pic"><img src="${esc(p.imageUrl)}" alt="${esc(p.name)}" loading="lazy"></div>
        <span class="brand">${esc(p.brand)}</span>
        <span class="name">${esc(p.name)}</span>
        <div class="chips">
          ${p.caliber ? `<span class="chip">${esc(p.caliber)}</span>` : ''}
          <span class="chip ${p.inStock ? '' : 'out'}">${p.inStock ? 'in stock' : 'out of stock'}</span>
        </div>
        <div class="buy">
          <span class="price">${money(p.price)}</span>
          <button class="add" data-add="${p.id}" ${p.inStock ? '' : 'disabled'}>ADD</button>
        </div>
      </article>`).join('');

  const totalPages = Math.max(1, data.totalPages);
  $('pager').innerHTML = totalPages <= 1 ? '' : `
    <button id="prev" ${data.page <= 1 ? 'disabled' : ''}>‹ Prev</button>
    <span>${data.page} / ${totalPages}</span>
    <button id="next" ${data.page >= totalPages ? 'disabled' : ''}>Next ›</button>`;
  if (totalPages > 1) {
    $('prev').onclick = () => { state.page--; loadProducts(); window.scrollTo(0, 0); };
    $('next').onclick = () => { state.page++; loadProducts(); window.scrollTo(0, 0); };
  }
}

async function showDetail(id) {
  const res = await fetch('/api/products/' + id);
  if (!res.ok) return;
  const p = await res.json();
  const d = $('detail');
  d.innerHTML = `
    <img class="big" src="${esc(p.imageUrl)}" alt="${esc(p.name)}">
    <h2>${esc(p.name)}</h2>
    <p><span class="chip">${esc(p.brand)}</span> <span class="chip">${esc(p.category)}</span>
       ${p.caliber ? `<span class="chip">${esc(p.caliber)}</span>` : ''}
       <span class="chip ${p.inStock ? '' : 'out'}">${p.inStock ? p.stockQuantity + ' in stock' : 'out of stock'}</span></p>
    <p>${esc(p.description)}</p>
    <p class="detail-price">${money(p.price)}</p>
    ${p.requiresLicence ? '<p class="notice">⚠ A valid firearms licence is required to buy this item.</p>' : ''}
    <div class="actions">
      <button id="closeDetail" class="btn plain">Close</button>
      <button id="wishDetail" class="btn plain" data-wish="${p.id}" aria-pressed="${wishIds.has(p.id)}">${wishIds.has(p.id) ? '♥ On wishlist' : '♡ Wishlist'}</button>
      <button id="addDetail" class="btn" ${p.inStock ? '' : 'disabled'}>ADD</button>
    </div>
    <div id="recs"></div>`;
  d.dataset.pid = p.id;
  $('closeDetail').onclick = () => d.close();
  $('addDetail').onclick = () => addToCart(p.id);
  $('wishDetail').onclick = () => toggleWish(p.id);
  if (!d.open) d.showModal();
  d.scrollTop = 0;
  loadRecommendations(p.id);
}

// ---- recommendations (B2): similar products + frequently bought together ----
async function loadRecommendations(id) {
  try {
    const res = await fetch(`/api/products/${id}/recommendations`);
    if (!res.ok || $('detail').dataset.pid !== String(id)) return;   // closed or another product opened meanwhile
    const r = await res.json();
    const block = (title, items) => items.length === 0 ? '' : `
      <h3 class="rec-title">${title}</h3>
      <div class="recs">${items.map(x => `
        <button type="button" class="rec" data-rec="${x.id}">
          <img src="${esc(x.imageUrl)}" alt="" loading="lazy">
          <span class="rec-name">${esc(x.name)}</span>
          <span class="rec-price">${money(x.price)}${x.inStock ? '' : ' · out'}</span>
        </button>`).join('')}</div>`;
    $('recs').innerHTML = block('Frequently bought together', r.boughtTogether) + block('Similar products', r.similar);
  } catch { /* recommendations are optional, the product page works without them */ }
}

// ---- events ----
function refresh() { state.page = 1; loadProducts(); }

$('nav').addEventListener('click', e => {
  const b = e.target.closest('button[data-cat]');
  if (!b) return;
  state.category = b.dataset.cat;
  document.querySelectorAll('#nav button').forEach(x => x.classList.toggle('active', x === b));
  refresh();
});

// price ranges behave like radio buttons (the API takes one min and one max)
document.querySelectorAll('input[name=price]').forEach(box =>
  box.addEventListener('change', () => {
    if (box.checked) document.querySelectorAll('input[name=price]').forEach(o => { if (o !== box) o.checked = false; });
    refresh();
  }));
$('calibers').addEventListener('change', refresh);
$('inStockOnly').addEventListener('change', refresh);
$('sort').addEventListener('change', refresh);

let searchTimer;
$('q').addEventListener('input', () => { clearTimeout(searchTimer); searchTimer = setTimeout(refresh, 300); });

$('grid').addEventListener('click', e => {
  const heart = e.target.closest('[data-wish]');
  if (heart) { toggleWish(Number(heart.dataset.wish)); return; }
  const addBtn = e.target.closest('[data-add]');
  if (addBtn) { addToCart(Number(addBtn.dataset.add)); return; }
  const card = e.target.closest('.card');
  if (card) showDetail(card.dataset.id);
});
$('detail').addEventListener('click', e => {
  const rec = e.target.closest('[data-rec]');
  if (rec) { showDetail(Number(rec.dataset.rec)); return; }
  if (e.target === $('detail')) $('detail').close();
});

// ================= ACCOUNT (login, register, logout) =================
const SESSION_KEY = 'gunslop.session';
let session = null;   // { token, expiresAt, user }

function readSession() {
  try {
    const s = JSON.parse(localStorage.getItem(SESSION_KEY) || 'null');
    if (s && s.token && new Date(s.expiresAt) > new Date()) return s;
    localStorage.removeItem(SESSION_KEY);
  } catch { /* storage not available */ }
  return null;
}
function saveSession(s) {
  session = s;
  try { s ? localStorage.setItem(SESSION_KEY, JSON.stringify(s)) : localStorage.removeItem(SESSION_KEY); } catch { /* ignore */ }
  $('loginBtn').textContent = s ? 'Account' : 'Login';
  $('loginBtn').title = s ? 'Signed in as ' + s.user.fullName + ' (profile and log out)' : 'Log in or register';
  $('adminLink').hidden = !(s && s.user.role === 'Admin');
}

// The API answers with { message } or, for invalid input, with { errors: { Field: [text] } }.
function errorText(data, fallback) {
  if (data?.message) return data.message;
  if (data?.errors) return Object.values(data.errors).flat().join(' ');
  return fallback;
}

async function authFetch(path, body) {
  const res = await fetch('/api/auth/' + path, {
    method: 'POST',
    headers: { 'Content-Type': 'application/json' },
    body: JSON.stringify(body)
  });
  const data = await res.json().catch(() => null);
  if (!res.ok) throw new Error(errorText(data, 'Could not reach the server.'));
  return data;
}

function renderAuth(mode, message = '') {
  const d = $('auth');
  if (mode === 'account') {
    const u = session.user;
    d.innerHTML = `
      <h2>Your account</h2>
      <p><b>${esc(u.fullName)}</b><br>${esc(u.email)}<br><small>${esc(u.role)}${u.licenceNumber ? ' · licence ' + esc(u.licenceNumber) + (u.licenceCountry ? ' (' + esc(u.licenceCountry) + ')' : '') : ''}</small></p>
      <div class="actions">
        <button class="btn plain" data-close>Close</button>
        <button class="btn" data-orders>My orders</button>
        <button class="btn danger" data-logout>Log out</button>
      </div>`;
    return;
  }
  const reg = mode === 'register';
  d.innerHTML = `
    <div class="tabs">
      <button type="button" data-mode="login" class="${reg ? '' : 'on'}">Login</button>
      <button type="button" data-mode="register" class="${reg ? 'on' : ''}">Register</button>
    </div>
    <form id="authForm" data-mode="${mode}" novalidate>
      ${message ? `<p class="notice">${esc(message)}</p>` : ''}
      ${reg ? '<label>Full name<input name="fullName" autocomplete="name" required maxlength="100"></label>' : ''}
      <label>E-mail<input name="email" type="email" autocomplete="email" required maxlength="254"></label>
      <label>Password${reg ? ' (at least 8 characters)' : ''}<input name="password" type="password" autocomplete="${reg ? 'new-password' : 'current-password'}" required minlength="${reg ? 8 : 1}" maxlength="100"></label>
      ${reg ? `<label>Licence number (optional)<input name="licenceNumber" maxlength="50"></label>
               <label>Licence country (optional)<input name="licenceCountry" maxlength="56"></label>` : ''}
      <p id="authError" class="auth-error" role="alert"></p>
      ${reg ? '' : '<p class="notice">Demo account: customer@gunslop.test / Customer123!<br>Demo admin: admin@gunslop.test / Admin123!</p>'}
      <div class="actions">
        <button type="button" class="btn plain" data-close>Cancel</button>
        <button type="submit" class="btn">${reg ? 'Create account' : 'Log in'}</button>
      </div>
    </form>`;
}

function openAuth(mode = 'login', message = '') {
  renderAuth(session ? 'account' : mode, message);
  if (!$('auth').open) $('auth').showModal();
}

$('loginBtn').addEventListener('click', () => openAuth('login'));

$('auth').addEventListener('click', e => {
  if (e.target === $('auth') || e.target.closest('[data-close]')) { $('auth').close(); return; }
  const tab = e.target.closest('[data-mode]');
  if (tab && tab.tagName === 'BUTTON') { renderAuth(tab.dataset.mode); return; }
  if (e.target.closest('[data-orders]')) { $('auth').close(); openOrders(); return; }
  if (e.target.closest('[data-logout]')) { logout(); $('auth').close(); toast('Logged out'); }
});

$('auth').addEventListener('submit', async e => {
  e.preventDefault();
  const form = e.target;
  const reg = form.dataset.mode === 'register';
  const f = Object.fromEntries(new FormData(form));
  const err = $('authError');
  err.textContent = '';
  if (!f.email || !f.password || (reg && !f.fullName)) { err.textContent = 'Please fill in all required fields.'; return; }
  if (reg && f.password.length < 8) { err.textContent = 'The password must have at least 8 characters.'; return; }
  try {
    const data = await authFetch(reg ? 'register' : 'login', f);
    saveSession(data);
    $('auth').close();
    toast(reg ? 'Account created' : 'Welcome, ' + data.user.fullName.split(' ')[0]);
    loadCart();
    loadWishlist();
  } catch (ex) { err.textContent = ex.message; }
});

function logout() {
  saveSession(null);
  setCart({ items: [], itemCount: 0, subtotal: 0, requiresLicence: false });
  wishIds.clear();
  syncWishlist();
}

// ================= WISHLIST =================
// The heart on a product adds / removes it (PUT / DELETE /api/wishlist/{id}). The list itself is on wishlist.html.
async function wishFetch(path = '', method = 'GET') {
  const res = await fetch('/api/wishlist' + path, {
    method, headers: { 'Authorization': 'Bearer ' + session.token }
  });
  if (res.status === 401) {                      // token expired or not valid any more
    logout();
    openAuth('login', 'Your session has expired. Please log in again.');
    throw new Error('Please log in again.');
  }
  if (res.status === 204) return null;
  const data = await res.json().catch(() => null);
  if (!res.ok) throw new Error(errorText(data, 'Something went wrong with the wishlist.'));
  return data;
}

// redraw every heart and the counter in the header from wishIds
function syncWishlist() {
  $('wishCount').textContent = wishIds.size;
  document.querySelectorAll('.heart[data-wish]').forEach(b => {
    const on = wishIds.has(Number(b.dataset.wish));
    b.classList.toggle('on', on);
    b.textContent = on ? '♥' : '♡';
    b.setAttribute('aria-pressed', on);
    b.title = on ? 'Remove from wishlist' : 'Add to wishlist';
  });
  const dw = $('wishDetail');
  if (dw) {
    const on = wishIds.has(Number(dw.dataset.wish));
    dw.textContent = on ? '♥ On wishlist' : '♡ Wishlist';
    dw.setAttribute('aria-pressed', on);
  }
}

async function loadWishlist() {
  if (!session) return;
  try {
    const items = await wishFetch();
    wishIds.clear();
    items.forEach(i => wishIds.add(i.productId));
    syncWishlist();
  } catch { /* ignore on startup */ }
}

async function toggleWish(productId) {
  if (!session) { openAuth('login', 'Please log in to use your wishlist.'); return; }
  const adding = !wishIds.has(productId);
  try {
    await wishFetch('/' + productId, adding ? 'PUT' : 'DELETE');
    adding ? wishIds.add(productId) : wishIds.delete(productId);
    syncWishlist();
    toast(adding ? 'Added to wishlist' : 'Removed from wishlist');
  } catch (err) { toastUnlessLogin(err); }
}


// ================= CART =================
let cart = { items: [], itemCount: 0, subtotal: 0, requiresLicence: false };

async function cartFetch(path, method = 'GET', body) {
  if (!session) { openAuth('login', 'Please log in to use the cart.'); throw new Error('Please log in first.'); }
  const res = await fetch('/api/cart' + path, {
    method,
    headers: { 'Content-Type': 'application/json', 'Authorization': 'Bearer ' + session.token },
    body: body ? JSON.stringify(body) : undefined
  });
  if (res.status === 401) {                      // token expired or not valid any more
    logout();
    openAuth('login', 'Your session has expired. Please log in again.');
    throw new Error('Please log in again.');
  }
  const data = await res.json().catch(() => null);
  if (!res.ok) throw new Error(errorText(data, 'Something went wrong with the cart.'));
  return data;
}

// the login dialog already explains these cases
function toastUnlessLogin(err) { if (!err.message.startsWith('Please log in')) toast(err.message, true); }

let toastTimer;
function toast(msg, isError = false) {
  const t = $('toast');
  t.textContent = msg;
  t.className = 'toast show' + (isError ? ' error' : '');
  clearTimeout(toastTimer);
  toastTimer = setTimeout(() => t.className = 'toast', 2500);
}

function setCart(c) {
  cart = c;
  $('cartCount').textContent = c.itemCount;
  if ($('cart').open) renderCart();
}

async function loadCart() { if (!session) return; try { setCart(await cartFetch('')); } catch { /* ignore on startup */ } }

async function addToCart(productId, quantity = 1) {
  try { setCart(await cartFetch('/items', 'POST', { productId, quantity })); toast('Added to cart'); }
  catch (err) { toastUnlessLogin(err); }
}
async function setQuantity(productId, quantity) {
  try { setCart(await cartFetch('/items/' + productId, 'PUT', { quantity })); }
  catch (err) { toastUnlessLogin(err); }
}
async function removeItem(productId) {
  try { setCart(await cartFetch('/items/' + productId, 'DELETE')); }
  catch (err) { toastUnlessLogin(err); }
}
async function clearCart() {
  try { setCart(await cartFetch('', 'DELETE')); }
  catch (err) { toastUnlessLogin(err); }
}

function renderCart() {
  const d = $('cart');
  if (cart.items.length === 0) {
    d.innerHTML = `<h2>Your cart</h2><p>Your cart is empty.</p>
      <div class="actions"><button class="btn" data-close>Continue shopping</button></div>`;
    return;
  }
  d.innerHTML = `
    <h2>Your cart (${cart.itemCount} item${cart.itemCount === 1 ? '' : 's'})</h2>
    ${cart.items.map(i => `
      <div class="line" data-pid="${i.productId}">
        <img src="${esc(i.imageUrl)}" alt="">
        <div>${esc(i.name)}<br><small>${esc(i.brand)} · ${money(i.unitPrice)} each</small></div>
        <div class="qty">
          <button data-dec aria-label="Decrease">−</button>
          <span>${i.quantity}</span>
          <button data-inc aria-label="Increase" ${i.quantity >= i.stockQuantity ? 'disabled' : ''}>+</button>
        </div>
        <div class="total">${money(i.lineTotal)}</div>
        <button class="btn danger" data-remove aria-label="Remove">✕</button>
      </div>`).join('')}
    <div class="cart-sub"><span>Subtotal</span><b>${money(cart.subtotal)}</b></div>
    ${cart.requiresLicence ? '<p class="notice">⚠ A valid firearms licence is required for firearms and ammunition in your cart.</p>' : ''}
    <div class="actions">
      <button class="btn danger" data-clear>Empty cart</button>
      <button class="btn plain" data-close>Continue shopping</button>
      <button class="btn" data-checkout>Checkout</button>
    </div>`;
}

$('cartBtn').addEventListener('click', () => {
  if (!session) { openAuth('login', 'Please log in to use the cart.'); return; }
  renderCart(); $('cart').showModal();
});
$('cart').addEventListener('click', e => {
  if (e.target === $('cart') || e.target.closest('[data-close]')) { $('cart').close(); return; }
  if (e.target.closest('[data-clear]')) { clearCart(); return; }
  if (e.target.closest('[data-checkout]')) { $('cart').close(); openCheckout(); return; }
  const line = e.target.closest('.line');
  if (!line) return;
  const pid = Number(line.dataset.pid);
  const item = cart.items.find(i => i.productId === pid);
  if (!item) return;
  if (e.target.closest('[data-inc]')) setQuantity(pid, item.quantity + 1);
  else if (e.target.closest('[data-dec]')) setQuantity(pid, item.quantity - 1);
  else if (e.target.closest('[data-remove]')) removeItem(pid);
});

// ================= CHECKOUT =================
// Step 1: POST /api/checkout makes a Pending order from the cart. Step 2: POST /api/orders/{id}/pay pays it.
// Sandbox payment: only the Stripe test card 4242 4242 4242 4242 works (4000 0000 0000 0002 is declined).
async function orderFetch(path, method = 'GET', body) {
  if (!session) throw new Error('Please log in first.');
  const res = await fetch('/api' + path, {
    method,
    headers: { 'Content-Type': 'application/json', 'Authorization': 'Bearer ' + session.token },
    body: body ? JSON.stringify(body) : undefined
  });
  if (res.status === 401) {
    logout();
    $('checkout').close();
    openAuth('login', 'Your session has expired. Please log in again.');
    throw new Error('Please log in again.');
  }
  const data = await res.json().catch(() => null);
  if (!res.ok) throw new Error(errorText(data, 'Something went wrong with the order.'));
  return data;
}

function openCheckout() {
  if (!session) { openAuth('login', 'Please log in to check out.'); return; }
  if (cart.items.length === 0) { toast('Your cart is empty', true); return; }
  renderCheckout();
  $('checkout').showModal();
}

function renderCheckout() {
  const d = $('checkout');
  d.innerHTML = `
    <h2>Checkout</h2>
    <div class="summary">
      ${cart.items.map(i => `<div><span>${i.quantity} × ${esc(i.name)}</span><span>${money(i.lineTotal)}</span></div>`).join('')}
      <div class="cart-sub"><span>Total</span><b>${money(cart.subtotal)}</b></div>
    </div>
    <form id="checkoutForm" novalidate>
      <h3>Shipping</h3>
      <label>Full name<input name="shippingName" autocomplete="name" required maxlength="100" value="${esc(session.user.fullName)}"></label>
      <label>Address<input name="shippingAddress" autocomplete="street-address" required maxlength="200"></label>
      <div class="two">
        <label>City<input name="shippingCity" autocomplete="address-level2" required maxlength="100"></label>
        <label>Country<input name="shippingCountry" autocomplete="country-name" required maxlength="56" value="${esc(session.user.licenceCountry || '')}"></label>
      </div>
      ${cart.requiresLicence ? `<label class="check"><input type="checkbox" name="licenceConfirmed">
        I confirm that I hold a valid firearms licence${session.user.licenceNumber ? ' (' + esc(session.user.licenceNumber) + ')' : ''}.</label>` : ''}
      <h3>Payment (sandbox)</h3>
      <p class="notice">Test mode, no real money. Use card <b>4242 4242 4242 4242</b>, any future date, any CVC.
        <small>(4000 0000 0000 0002 is declined.)</small></p>
      <label>Card number<input name="cardNumber" inputmode="numeric" autocomplete="off" required maxlength="23" placeholder="4242 4242 4242 4242"></label>
      <div class="two">
        <label>Expiry (MM/YY)<input name="expiry" autocomplete="off" required maxlength="5" placeholder="12/30"></label>
        <label>CVC<input name="cvc" inputmode="numeric" autocomplete="off" required maxlength="4" placeholder="123"></label>
      </div>
      <p id="checkoutError" class="auth-error" role="alert"></p>
      <div class="actions">
        <button type="button" class="btn plain" data-close>Back</button>
        <button type="submit" class="btn" id="payBtn">Pay ${money(cart.subtotal)}</button>
      </div>
    </form>`;
}

function renderConfirmation(order) {
  $('checkout').innerHTML = `
    <h2>Thank you! Order #${order.id}</h2>
    <p>Your payment was received (sandbox). Status: <b>${esc(order.status)}</b>.</p>
    <div class="summary">
      ${order.items.map(i => `<div><span>${i.quantity} × ${esc(i.name)}</span><span>${money(i.lineTotal)}</span></div>`).join('')}
      <div class="cart-sub"><span>Total</span><b>${money(order.total)}</b></div>
    </div>
    <p>Shipping to:<br>${esc(order.shippingName)}<br>${esc(order.shippingAddress)}<br>${esc(order.shippingCity)}, ${esc(order.shippingCountry)}</p>
    <div class="actions"><button class="btn" data-close>Continue shopping</button></div>`;
}

$('checkout').addEventListener('click', e => {
  if (e.target === $('checkout') || e.target.closest('[data-close]')) $('checkout').close();
});

$('checkout').addEventListener('submit', async e => {
  e.preventDefault();
  const f = Object.fromEntries(new FormData(e.target));
  const err = $('checkoutError');
  err.textContent = '';

  for (const k of ['shippingName', 'shippingAddress', 'shippingCity', 'shippingCountry'])
    if (!String(f[k] || '').trim()) { err.textContent = 'Please fill in all shipping fields.'; return; }
  if (cart.requiresLicence && !f.licenceConfirmed) { err.textContent = 'Please confirm that you hold a valid firearms licence.'; return; }
  if (!/^\d{13,19}$/.test(String(f.cardNumber || '').replace(/\s+/g, ''))) { err.textContent = 'Please enter a valid card number.'; return; }
  const m = /^(\d{2})\/(\d{2})$/.exec(String(f.expiry || '').trim());
  if (!m || +m[1] < 1 || +m[1] > 12 || new Date(2000 + +m[2], +m[1], 1) <= new Date()) { err.textContent = 'Please enter a valid expiry date (MM/YY).'; return; }
  if (!/^\d{3,4}$/.test(String(f.cvc || '').trim())) { err.textContent = 'Please enter the 3 or 4 digit CVC.'; return; }

  const btn = $('payBtn');
  btn.disabled = true;
  try {
    const order = await orderFetch('/checkout', 'POST', {
      shippingName: f.shippingName, shippingAddress: f.shippingAddress,
      shippingCity: f.shippingCity, shippingCountry: f.shippingCountry,
      licenceConfirmed: !!f.licenceConfirmed
    });
    // only the card number is sent, and the server never stores it; expiry and CVC stay in this form
    const paid = await orderFetch(`/orders/${order.id}/pay`, 'POST', { cardNumber: f.cardNumber });
    setCart({ items: [], itemCount: 0, subtotal: 0, requiresLicence: false });
    renderConfirmation(paid);
    loadProducts();            // stock changed
  } catch (ex) {
    if (!ex.message.startsWith('Please log in')) err.textContent = ex.message;
    btn.disabled = false;
    loadCart();                // the cart may have changed (e.g. sold out)
  }
});

// ================= ORDER HISTORY =================
// GET /api/orders returns only the logged-in user's orders, newest first (the user id comes from the token).
const orderDate = s => new Date(/Z|[+-]\d\d:\d\d$/.test(s) ? s : s + 'Z')   // the server sends UTC without "Z"
  .toLocaleString('en-GB', { dateStyle: 'medium', timeStyle: 'short' });

const STATUS_HELP = {
  Pending: 'Not paid yet. Add the items to your cart and check out again to pay.',
  Paid: 'Paid. We are preparing your order.',
  Shipped: 'Shipped.',
  Cancelled: 'Cancelled.'
};

async function openOrders() {
  if (!session) { openAuth('login', 'Please log in to see your orders.'); return; }
  const d = $('orders');
  d.innerHTML = '<h2>My orders</h2><p>Loading...</p>';
  d.showModal();
  try {
    const orders = await orderFetch('/orders');
    const paid = orders.filter(o => o.status === 'Paid' || o.status === 'Shipped');
    const spent = paid.reduce((sum, o) => sum + o.total, 0);
    d.innerHTML = `
      <h2>My orders</h2>
      ${orders.length === 0 ? '<p>You have no orders yet.</p>' : `
        <p>${orders.length} order${orders.length === 1 ? '' : 's'} · ${money(spent)} paid in total</p>
        <div class="order-list">
          ${orders.map(o => `
            <details class="order">
              <summary>
                <b>#${o.id}</b> <span>${orderDate(o.createdAt)}</span>
                <span class="chip st-${esc(o.status)}">${esc(o.status)}</span>
                <b class="sum-total">${money(o.total)}</b>
              </summary>
              <div class="summary">
                ${o.items.map(i => `<div><span>${i.quantity} × ${esc(i.name)} <small>(${money(i.unitPrice)} each)</small></span><span>${money(i.lineTotal)}</span></div>`).join('')}
                <div class="cart-sub"><span>Total</span><b>${money(o.total)}</b></div>
              </div>
              <p><small>${esc(STATUS_HELP[o.status] || '')}</small></p>
              <p>Ship to: ${esc(o.shippingName)}, ${esc(o.shippingAddress)}, ${esc(o.shippingCity)}, ${esc(o.shippingCountry)}</p>
            </details>`).join('')}
        </div>`}
      <div class="actions"><button class="btn" data-close>Close</button></div>`;
  } catch (ex) {
    if (!ex.message.startsWith('Please log in')) d.innerHTML = `<h2>My orders</h2><p class="auth-error">${esc(ex.message)}</p><div class="actions"><button class="btn" data-close>Close</button></div>`;
  }
}

$('orders').addEventListener('click', e => {
  if (e.target === $('orders') || e.target.closest('[data-close]')) $('orders').close();
});

saveSession(readSession());
loadCart();
loadWishlist();
loadFilters().then(loadProducts);

const $ = id => document.getElementById(id);
let LOW = 5;   // "low stock" threshold (the server sends the real value with the dashboard)
const esc = s => String(s ?? '').replace(/[&<>"']/g, c =>
  ({ '&': '&amp;', '<': '&lt;', '>': '&gt;', '"': '&quot;', "'": '&#39;' }[c]));
const money = n => new Intl.NumberFormat('en-US', { maximumFractionDigits: 2 }).format(n) + ' $';
// the server sends UTC times without a "Z"
const when = s => new Date(/Z|[+-]\d\d:\d\d$/.test(s) ? s : s + 'Z')
  .toLocaleString('en-GB', { dateStyle: 'short', timeStyle: 'short' });

let toastTimer;
function toast(msg, isError = false) {
  const t = $('toast');
  t.textContent = msg;
  t.className = 'toast show' + (isError ? ' error' : '');
  clearTimeout(toastTimer);
  toastTimer = setTimeout(() => t.className = 'toast', 2800);
}

// the shop page stores the login here (same key as app.js)
function readSession() {
  try {
    const s = JSON.parse(localStorage.getItem('gunslop.session') || 'null');
    return s && s.token && new Date(s.expiresAt) > new Date() ? s : null;
  } catch { return null; }
}
const session = readSession();

async function api(path, method = 'GET', body) {
  const res = await fetch('/api/admin' + path, {
    method,
    headers: { 'Content-Type': 'application/json', 'Authorization': 'Bearer ' + session.token },
    body: body !== undefined ? JSON.stringify(body) : undefined
  });
  if (res.status === 401 || res.status === 403) throw new Error('denied');
  if (res.status === 204) return null;
  const data = await res.json().catch(() => null);
  if (!res.ok) throw new Error(data?.message || (data?.errors && Object.values(data.errors).flat().join(' ')) || 'Request failed.');
  return data;
}

function deny(msg) {
  $('denied').hidden = false;
  $('denied').innerHTML = esc(msg) + ' <a href="/">Back to the shop</a>';
  $('tabs').hidden = true;
  document.querySelectorAll('main.admin > section').forEach(s => s.hidden = true);
}

// run an action; show errors as a toast; log the user out of the panel when the server says "denied"
async function run(fn) {
  try { return await fn(); }
  catch (err) {
    if (err.message === 'denied') deny('Your session has no admin access any more. Log in again as an admin.');
    else toast(err.message, true);
  }
}

const statusChip = s => `<span class="chip st-${esc(s)}">${esc(s)}</span>`;

// ================= tabs =================
const loaders = { dashboard: loadDashboard, products: loadProducts, orders: loadOrders, log: () => loadLog(null) };
let currentTab = 'dashboard';

function showTab(name) {
  currentTab = name;
  document.querySelectorAll('#tabs button').forEach(b => b.classList.toggle('active', b.dataset.tab === name));
  for (const t of Object.keys(loaders)) $('tab-' + t).hidden = t !== name;
  run(loaders[name]);
}
$('tabs').addEventListener('click', e => {
  const b = e.target.closest('button[data-tab]');
  if (b) showTab(b.dataset.tab);
});

// ================= dashboard =================
async function loadDashboard() {
  const d = await api('/dashboard');
  LOW = d.lowThreshold;
  const tile = (label, value, cls = '') => `<div class="tile ${cls}"><b>${value}</b><span>${label}</span></div>`;
  $('tiles').innerHTML =
    tile('revenue (paid + shipped)', money(d.revenue)) +
    tile('units sold', d.unitsSold) +
    tile('orders to ship', d.ordersByStatus.Paid, d.ordersByStatus.Paid ? 'hot' : '') +
    tile('unpaid orders', d.ordersByStatus.Pending) +
    tile('shipped', d.ordersByStatus.Shipped) +
    tile('cancelled', d.ordersByStatus.Cancelled) +
    tile('active products', `${d.activeProductCount} / ${d.productCount}`) +
    tile('low stock', d.lowStockCount, d.lowStockCount ? 'hot' : '') +
    tile('out of stock', d.outOfStockCount, d.outOfStockCount ? 'hot' : '');

  $('lowRows').innerHTML = d.lowStock.length ? d.lowStock.map(p => `
    <tr><td>${esc(p.name)}</td><td>${stockChip(p.stockQuantity)} ${p.stockQuantity}</td>
        <td><button class="btn" data-stock-id="${p.id}">Stock</button></td></tr>`).join('')
    : '<tr><td>Everything is well stocked.</td></tr>';

  $('recentRows').innerHTML = d.recentOrders.length ? d.recentOrders.map(o => `
    <tr><td><a href="#" data-order="${o.id}">#${o.id}</a> ${esc(o.customerName)}<br><small>${when(o.createdAt)}</small></td>
        <td>${money(o.total)}</td><td>${statusChip(o.status)}</td></tr>`).join('')
    : '<tr><td>No orders yet.</td></tr>';
}

$('tab-dashboard').addEventListener('click', e => {
  const s = e.target.closest('[data-stock-id]');
  if (s) { e.preventDefault(); run(() => openStock(Number(s.dataset.stockId))); return; }
  const o = e.target.closest('[data-order]');
  if (o) { e.preventDefault(); run(() => openOrder(Number(o.dataset.order))); }
});

// ================= products + stock =================
let products = [];
let categories = [];   // from the public filters endpoint

function stockChip(q) {
  if (q === 0) return '<span class="chip out">OUT</span>';
  if (q <= LOW) return '<span class="chip low">LOW</span>';
  return '<span class="chip">OK</span>';
}

async function loadProducts() {
  [products, categories] = await Promise.all([
    api('/products'),
    categories.length ? categories : fetch('/api/products/filters').then(r => r.json()).then(f => f.categories)
  ]);
  renderProducts();
}

function renderProducts() {
  const q = $('filter').value.trim().toLowerCase();
  const rows = products.filter(p =>
    (!q || (p.name + ' ' + p.brand + ' ' + p.category).toLowerCase().includes(q)) &&
    (!$('lowOnly').checked || p.stockQuantity <= LOW) &&
    (!$('hiddenOnly').checked || !p.isActive));
  $('rows').innerHTML = rows.length ? rows.map(p => `
    <tr data-id="${p.id}" class="${p.isActive ? '' : 'is-hidden'}">
      <td>${esc(p.name)}<br><small>${esc(p.brand)}${p.requiresLicence ? ' · licence' : ''}${p.isActive ? '' : ' · hidden'}</small></td>
      <td>${esc(p.category)}</td>
      <td>${money(p.price)}</td>
      <td><b>${p.stockQuantity}</b></td>
      <td>${stockChip(p.stockQuantity)}</td>
      <td class="row-actions">
        <button class="btn" data-stock>Stock</button>
        <button class="btn plain" data-edit>Edit</button>
        <button class="btn plain" data-toggle>${p.isActive ? 'Hide' : 'Show'}</button>
      </td>
    </tr>`).join('') : '<tr><td colspan="6">No products.</td></tr>';
}

$('filter').addEventListener('input', renderProducts);
$('lowOnly').addEventListener('change', renderProducts);
$('hiddenOnly').addEventListener('change', renderProducts);
$('newProduct').addEventListener('click', () => openProductForm(null));

$('rows').addEventListener('click', e => {
  const tr = e.target.closest('tr[data-id]');
  if (!tr) return;
  const id = Number(tr.dataset.id);
  if (e.target.closest('[data-stock]')) run(() => openStock(id));
  else if (e.target.closest('[data-edit]')) openProductForm(products.find(p => p.id === id));
  else if (e.target.closest('[data-toggle]')) run(async () => {
    const p = products.find(x => x.id === id);
    const u = await api(`/products/${id}/active`, 'PUT', { isActive: !p.isActive });
    products[products.findIndex(x => x.id === id)] = u;
    renderProducts();
    toast(u.name + (u.isActive ? ' is visible in the shop' : ' is hidden from the shop'));
  });
});

function replaceProduct(u) {
  const i = products.findIndex(p => p.id === u.id);
  if (i >= 0) products[i] = u; else products.push(u);
  products.sort((a, b) => a.name.localeCompare(b.name));
  if (!$('tab-products').hidden) renderProducts();
}

// ---- product form (create / edit) ----
function categoryLabel(c) {
  const parent = categories.find(x => x.id === c.parentId);
  return parent ? `${parent.name} › ${c.name}` : c.name;
}

function openProductForm(p) {
  const d = $('pdlg');
  const isNew = !p;
  p = p || { name: '', brand: '', caliber: '', description: '', imageUrl: '', price: 0, categoryId: '', stockQuantity: 0, requiresLicence: false, isActive: true };
  const cats = [...categories].sort((a, b) => categoryLabel(a).localeCompare(categoryLabel(b)));
  d.innerHTML = `
    <h2>${isNew ? 'New product' : 'Edit product'}</h2>
    <form id="pform" data-id="${isNew ? '' : p.id}" novalidate>
      <label>Name<input name="name" required maxlength="150" value="${esc(p.name)}"></label>
      <div class="two">
        <label>Brand<input name="brand" maxlength="80" value="${esc(p.brand)}"></label>
        <label>Caliber<input name="caliber" maxlength="40" value="${esc(p.caliber)}"></label>
      </div>
      <div class="two">
        <label>Category<select name="categoryId" required>
          <option value="">choose...</option>
          ${cats.map(c => `<option value="${c.id}" ${c.id === p.categoryId ? 'selected' : ''}>${esc(categoryLabel(c))}</option>`).join('')}
        </select></label>
        <label>Price ($)<input name="price" type="number" min="0" max="1000000" step="0.01" required value="${p.price}"></label>
      </div>
      <label>Description<textarea name="description" rows="3" maxlength="2000">${esc(p.description)}</textarea></label>
      <label>Image address (https://...)<input name="imageUrl" maxlength="500" value="${esc(p.imageUrl)}"></label>
      ${isNew
        ? `<label>Starting stock<input name="stockQuantity" type="number" min="0" max="100000" step="1" value="0"></label>`
        : `<p class="hint">Stock: <b>${p.stockQuantity}</b>. Change it with the Stock button so it is written to the stock log.</p>`}
      <label class="check"><input type="checkbox" name="requiresLicence" ${p.requiresLicence ? 'checked' : ''}> A firearms licence is required to buy this</label>
      <label class="check"><input type="checkbox" name="isActive" ${p.isActive ? 'checked' : ''}> Visible in the shop</label>
      <p id="pformError" class="auth-error" role="alert"></p>
      <div class="actions">
        ${isNew ? '' : '<button type="button" class="btn danger" data-delete style="margin-right:auto">Delete</button>'}
        <button type="button" class="btn plain" data-close>Cancel</button>
        <button type="submit" class="btn">Save</button>
      </div>
    </form>`;
  d.showModal();
}

$('pdlg').addEventListener('click', e => {
  if (e.target === $('pdlg') || e.target.closest('[data-close]')) { $('pdlg').close(); return; }
  if (e.target.closest('[data-delete]')) {
    const id = Number($('pform').dataset.id);
    const p = products.find(x => x.id === id);
    if (!confirm(`Delete "${p.name}" for good? (A product that was ordered can only be hidden.)`)) return;
    run(async () => {
      try {
        await api('/products/' + id, 'DELETE');
        products = products.filter(x => x.id !== id);
        renderProducts();
        $('pdlg').close();
        toast('Product deleted');
      } catch (err) { if (err.message === 'denied') throw err; $('pformError').textContent = err.message; }
    });
  }
});

$('pdlg').addEventListener('submit', e => {
  e.preventDefault();
  const f = Object.fromEntries(new FormData(e.target));
  const err = $('pformError');
  err.textContent = '';
  if (!String(f.name || '').trim()) { err.textContent = 'The name is required.'; return; }
  if (!f.categoryId) { err.textContent = 'Please choose a category.'; return; }
  const price = Number(f.price);
  if (f.price === '' || !(price >= 0 && price <= 1000000)) { err.textContent = 'Enter a price from 0 to 1000000.'; return; }
  const id = e.target.dataset.id;
  const body = {
    name: f.name, brand: f.brand, caliber: f.caliber, description: f.description, imageUrl: f.imageUrl,
    categoryId: Number(f.categoryId), price,
    stockQuantity: id ? 0 : Number(f.stockQuantity || 0),
    requiresLicence: !!f.requiresLicence, isActive: !!f.isActive
  };
  if (!id && !(Number.isInteger(body.stockQuantity) && body.stockQuantity >= 0 && body.stockQuantity <= 100000)) {
    err.textContent = 'Starting stock must be a whole number from 0 to 100000.'; return;
  }
  run(async () => {
    try {
      const saved = await api(id ? '/products/' + id : '/products', id ? 'PUT' : 'POST', body);
      replaceProduct(saved);
      $('pdlg').close();
      toast('Saved: ' + saved.name);
    } catch (ex) { if (ex.message === 'denied') throw ex; err.textContent = ex.message; }
  });
});

// ---- stock dialog (add / remove / set exact + history of this product) ----
async function openStock(id) {
  let p = products.find(x => x.id === id);
  if (!p) { products = await api('/products'); p = products.find(x => x.id === id); }
  const moves = await api(`/stock-movements?productId=${id}&take=8`);
  const d = $('sdlg');
  d.innerHTML = `
    <h2>Stock: ${esc(p.name)}</h2>
    <p>In stock now: <b id="curStock">${p.stockQuantity}</b> ${stockChip(p.stockQuantity)}</p>
    <form id="sform" data-id="${id}" novalidate>
      <label>Reason (optional)<input name="reason" maxlength="200" placeholder="e.g. Delivery, stock count, damaged"></label>
      <div class="two">
        <div>
          <label>Add or remove<input name="delta" type="number" step="1" min="-100000" max="100000" placeholder="+10 or -3"></label>
          <button type="button" class="btn" data-apply="adjust">Apply change</button>
        </div>
        <div>
          <label>Set exact number<input name="quantity" type="number" step="1" min="0" max="100000" placeholder="${p.stockQuantity}"></label>
          <button type="button" class="btn plain" data-apply="set">Set</button>
        </div>
      </div>
      <p id="sformError" class="auth-error" role="alert"></p>
    </form>
    <h3 class="sub">Recent changes</h3>
    <div id="sHistory">${historyHtml(moves)}</div>
    <div class="actions">
      <button type="button" class="btn plain" data-full-log>Full log</button>
      <button type="button" class="btn" data-close>Close</button>
    </div>`;
  if (!d.open) d.showModal();
}

function historyHtml(moves) {
  if (!moves.length) return '<p class="hint">No changes recorded yet.</p>';
  return `<table class="admin-table small"><tbody>${moves.map(m => `
    <tr><td>${when(m.createdAt)}</td><td class="${m.delta > 0 ? 'plus' : 'minus'}">${m.delta > 0 ? '+' : ''}${m.delta}</td>
        <td>→ ${m.newQuantity}</td><td>${esc(m.reason)}</td></tr>`).join('')}</tbody></table>`;
}

$('sdlg').addEventListener('click', e => {
  if (e.target === $('sdlg') || e.target.closest('[data-close]')) { $('sdlg').close(); return; }
  const full = e.target.closest('[data-full-log]');
  if (full) { const id = Number($('sform').dataset.id); $('sdlg').close(); showTab('log'); run(() => loadLog(id)); return; }
  const btn = e.target.closest('[data-apply]');
  if (!btn) return;
  const form = $('sform'), id = Number(form.dataset.id), err = $('sformError');
  err.textContent = '';
  const reason = form.reason.value.trim();
  let call;
  if (btn.dataset.apply === 'adjust') {
    const delta = Number(form.delta.value);
    if (form.delta.value === '' || !Number.isInteger(delta) || delta === 0 || Math.abs(delta) > 100000) {
      err.textContent = 'Enter a whole number that is not 0 (for example 10 or -3).'; return;
    }
    call = () => api(`/products/${id}/stock/adjust`, 'POST', { delta, reason });
  } else {
    const quantity = Number(form.quantity.value);
    if (form.quantity.value === '' || !Number.isInteger(quantity) || quantity < 0 || quantity > 100000) {
      err.textContent = 'Enter a whole number from 0 to 100000.'; return;
    }
    call = () => api(`/products/${id}/stock`, 'PUT', { quantity, reason });
  }
  run(async () => {
    try {
      const u = await call();
      replaceProduct(u);
      toast(`Stock saved: ${u.name} = ${u.stockQuantity}`);
      if (currentTab === 'dashboard') loadDashboard().catch(() => {});
      await openStock(id);          // redraw with the new number and history
    } catch (ex) { if (ex.message === 'denied') throw ex; err.textContent = ex.message; }
  });
});

// ================= orders =================
let orders = [];

async function loadOrders() {
  const st = $('orderStatus').value;
  orders = await api('/orders' + (st ? '?status=' + st : ''));
  $('orderRows').innerHTML = orders.length ? orders.map(o => `
    <tr data-id="${o.id}">
      <td>#${o.id}</td><td>${when(o.createdAt)}</td>
      <td>${esc(o.customerName)}<br><small>${esc(o.customerEmail)}</small></td>
      <td>${money(o.total)}</td><td>${statusChip(o.status)}</td>
      <td><button class="btn plain" data-open>Details</button></td>
    </tr>`).join('') : '<tr><td colspan="6">No orders.</td></tr>';
}
$('orderStatus').addEventListener('change', () => run(loadOrders));
$('orderRows').addEventListener('click', e => {
  const tr = e.target.closest('tr[data-id]');
  if (tr && e.target.closest('[data-open]')) run(() => openOrder(Number(tr.dataset.id), orders.find(o => o.id === Number(tr.dataset.id))));
});

async function openOrder(id, known) {
  let o = known;
  if (!o) o = (await api('/orders')).find(x => x.id === id);
  if (!o) { toast('Order not found', true); return; }
  renderOrder(o);
  if (!$('odlg').open) $('odlg').showModal();
}

function renderOrder(o) {
  $('odlg').innerHTML = `
    <h2>Order #${o.id} ${statusChip(o.status)}</h2>
    <p><small>${when(o.createdAt)} · payment: ${esc(o.paymentStatus)}</small></p>
    <div class="summary">
      ${o.items.map(i => `<div><span>${i.quantity} × ${esc(i.name)} <small>(${money(i.unitPrice)} each)</small></span><span>${money(i.lineTotal)}</span></div>`).join('')}
      <div class="cart-sub"><span>Total</span><b>${money(o.total)}</b></div>
    </div>
    <p><b>Customer</b><br>${esc(o.customerName)} · ${esc(o.customerEmail)}${o.customerLicence ? '<br>Licence on account: ' + esc(o.customerLicence) : ''}</p>
    <p><b>Ship to</b><br>${esc(o.shippingName)}<br>${esc(o.shippingAddress)}<br>${esc(o.shippingCity)}, ${esc(o.shippingCountry)}</p>
    <p>Licence confirmed by the buyer: <b>${o.licenceConfirmed ? 'yes' : 'no'}</b></p>
    <p id="oError" class="auth-error" role="alert"></p>
    <div class="actions">
      <button class="btn plain" data-close>Close</button>
      ${o.status === 'Pending' ? '<button class="btn danger" data-act="cancel">Cancel order</button>' : ''}
      ${o.status === 'Paid' ? '<button class="btn" data-act="ship">Mark as shipped</button>' : ''}
    </div>`;
  $('odlg').dataset.id = o.id;
}

$('odlg').addEventListener('click', e => {
  if (e.target === $('odlg') || e.target.closest('[data-close]')) { $('odlg').close(); return; }
  const b = e.target.closest('[data-act]');
  if (!b) return;
  const id = Number($('odlg').dataset.id);
  if (b.dataset.act === 'cancel' && !confirm('Cancel this unpaid order?')) return;
  run(async () => {
    try {
      const o = await api(`/orders/${id}/${b.dataset.act}`, 'POST');
      renderOrder(o);
      toast(`Order #${id} is now ${o.status}`);
      if (currentTab === 'orders') loadOrders(); else if (currentTab === 'dashboard') loadDashboard();
    } catch (ex) { if (ex.message === 'denied') throw ex; $('oError').textContent = ex.message; }
  });
});

// ================= stock log =================
async function loadLog(productId) {
  const rows = await api('/stock-movements?take=200' + (productId ? '&productId=' + productId : ''));
  $('logScope').textContent = productId && rows.length ? 'Only: ' + rows[0].productName : (productId ? 'Only one product' : 'Last 200 changes');
  $('logAll').hidden = !productId;
  $('logRows').innerHTML = rows.length ? rows.map(m => `
    <tr><td>${when(m.createdAt)}</td><td>${esc(m.productName)}</td>
        <td class="${m.delta > 0 ? 'plus' : 'minus'}">${m.delta > 0 ? '+' : ''}${m.delta}</td>
        <td>${m.newQuantity}</td><td>${esc(m.reason)}</td><td>${esc(m.byUser)}</td></tr>`).join('')
    : '<tr><td colspan="6">No stock changes yet.</td></tr>';
}
$('logAll').addEventListener('click', () => run(() => loadLog(null)));

// ================= start =================
(async function start() {
  if (!session) return deny('Please log in as an admin on the shop page first (admin@gunslop.test).');
  if (session.user.role !== 'Admin') return deny('This page is only for the Admin role.');
  $('tabs').hidden = false;
  showTab('dashboard');
})();

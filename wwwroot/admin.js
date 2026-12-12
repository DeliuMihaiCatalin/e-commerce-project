const $ = id => document.getElementById(id);
const LOW = 5;   // "low stock" threshold
const esc = s => String(s ?? '').replace(/[&<>"']/g, c =>
  ({ '&': '&amp;', '<': '&lt;', '>': '&gt;', '"': '&quot;', "'": '&#39;' }[c]));
const money = n => new Intl.NumberFormat('en-US', { maximumFractionDigits: 2 }).format(n) + ' $';

let toastTimer;
function toast(msg, isError = false) {
  const t = $('toast');
  t.textContent = msg;
  t.className = 'toast show' + (isError ? ' error' : '');
  clearTimeout(toastTimer);
  toastTimer = setTimeout(() => t.className = 'toast', 2500);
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
    body: body ? JSON.stringify(body) : undefined
  });
  if (res.status === 401 || res.status === 403) throw new Error('denied');
  const data = await res.json().catch(() => null);
  if (!res.ok) throw new Error(data?.message || (data?.errors && Object.values(data.errors).flat().join(' ')) || 'Request failed.');
  return data;
}

function deny(msg) {
  $('denied').hidden = false;
  $('denied').innerHTML = esc(msg) + ' <a href="/">Back to the shop</a>';
  $('stock').hidden = true;
}

let products = [];

function status(p) {
  if (p.stockQuantity === 0) return '<span class="chip out">OUT</span>';
  if (p.stockQuantity <= LOW) return '<span class="chip low">LOW</span>';
  return '<span class="chip">OK</span>';
}

function render() {
  const q = $('filter').value.trim().toLowerCase();
  const low = $('lowOnly').checked;
  const rows = products.filter(p =>
    (!q || (p.name + ' ' + p.brand + ' ' + p.category).toLowerCase().includes(q)) &&
    (!low || p.stockQuantity <= LOW));
  $('rows').innerHTML = rows.length ? rows.map(p => `
    <tr data-id="${p.id}">
      <td>${esc(p.name)}<br><small>${esc(p.brand)}${p.isActive ? '' : ' · hidden'}</small></td>
      <td>${esc(p.category)}</td>
      <td>${money(p.price)}</td>
      <td><input type="number" min="0" max="100000" step="1" value="${p.stockQuantity}" aria-label="Stock of ${esc(p.name)}"></td>
      <td data-status>${status(p)}</td>
      <td><button class="btn" data-save>SAVE</button></td>
    </tr>`).join('') : '<tr><td colspan="6">No products.</td></tr>';
}

$('rows').addEventListener('click', async e => {
  const btn = e.target.closest('[data-save]');
  if (!btn) return;
  const tr = btn.closest('tr');
  const input = tr.querySelector('input');
  const qty = Number(input.value);
  if (!Number.isInteger(qty) || qty < 0 || qty > 100000) { toast('Enter a whole number from 0 to 100000.', true); return; }
  try {
    const updated = await api('/products/' + tr.dataset.id + '/stock', 'PUT', { quantity: qty });
    const i = products.findIndex(p => p.id === updated.id);
    products[i] = updated;
    tr.querySelector('[data-status]').innerHTML = status(updated);
    toast('Stock saved: ' + updated.name + ' = ' + updated.stockQuantity);
  } catch (err) {
    if (err.message === 'denied') deny('Your session has no admin access any more. Log in again as an admin.');
    else toast(err.message, true);
  }
});
$('filter').addEventListener('input', render);
$('lowOnly').addEventListener('change', render);

(async function start() {
  if (!session) return deny('Please log in as an admin on the shop page first (admin@gunslop.test).');
  if (session.user.role !== 'Admin') return deny('This page is only for the Admin role.');
  try {
    products = await api('/products');
    $('stock').hidden = false;
    render();
  } catch (err) {
    deny(err.message === 'denied' ? 'The server did not accept your login. Log in again as an admin.' : err.message);
  }
})();

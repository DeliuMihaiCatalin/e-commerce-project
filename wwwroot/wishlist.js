const $ = id => document.getElementById(id);
const money = n => new Intl.NumberFormat('en-US', { maximumFractionDigits: 2 }).format(n) + ' $';
const esc = s => String(s ?? '').replace(/[&<>"']/g, c =>
  ({ '&': '&amp;', '<': '&lt;', '>': '&gt;', '"': '&quot;', "'": '&#39;' }[c]));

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
let items = [];

async function api(url, method = 'GET', body) {
  const res = await fetch(url, {
    method,
    headers: { 'Content-Type': 'application/json', 'Authorization': 'Bearer ' + session.token },
    body: body ? JSON.stringify(body) : undefined
  });
  if (res.status === 401) { showMessage('Your session has expired.'); throw new Error('Please log in again.'); }
  if (res.status === 204) return null;
  const data = await res.json().catch(() => null);
  if (!res.ok) throw new Error(data?.message || (data?.errors && Object.values(data.errors).flat().join(' ')) || 'Something went wrong.');
  return data;
}

function showMessage(text) {
  $('message').hidden = false;
  $('message').innerHTML = `${esc(text)} <a href="/">Go to the shop to log in</a>`;
  $('grid').innerHTML = '';
  $('count').textContent = '';
}

function render() {
  $('count').textContent = `${items.length} product${items.length === 1 ? '' : 's'} saved`;
  $('message').hidden = items.length > 0;
  if (items.length === 0) {
    $('message').innerHTML = 'Your wishlist is empty. Tap the ♡ on any product in the <a href="/">shop</a> to save it here.';
    $('grid').innerHTML = '';
    return;
  }
  $('grid').innerHTML = items.map(p => `
    <article class="card wcard" data-id="${p.productId}">
      <div class="pic"><img src="${esc(p.imageUrl)}" alt="${esc(p.name)}" loading="lazy"></div>
      <span class="brand">${esc(p.brand)}</span>
      <span class="name">${esc(p.name)}</span>
      <div class="chips">
        ${p.caliber ? `<span class="chip">${esc(p.caliber)}</span>` : ''}
        <span class="chip ${p.inStock ? '' : 'out'}">${p.inStock ? 'in stock' : 'out of stock'}</span>
        ${p.requiresLicence ? '<span class="chip">licence required</span>' : ''}
      </div>
      <div class="buy">
        <span class="price">${money(p.price)}</span>
        <button class="add" data-cart ${p.inStock ? '' : 'disabled'}>ADD</button>
      </div>
      <button type="button" class="remove" data-remove>♥ Remove from wishlist</button>
    </article>`).join('');
}

$('grid').addEventListener('click', async e => {
  const card = e.target.closest('.wcard');
  if (!card) return;
  const id = Number(card.dataset.id);
  try {
    if (e.target.closest('[data-remove]')) {
      await api('/api/wishlist/' + id, 'DELETE');
      items = items.filter(i => i.productId !== id);
      render();
      toast('Removed from wishlist');
    } else if (e.target.closest('[data-cart]')) {
      const cart = await api('/api/cart/items', 'POST', { productId: id, quantity: 1 });
      $('cartCount').textContent = cart.itemCount;
      toast('Added to cart');
    }
  } catch (err) { if (session) toast(err.message, true); }
});

(async function start() {
  if (!session) { showMessage('Please log in to see your wishlist.'); return; }
  try {
    items = await api('/api/wishlist');
    render();
    const cart = await api('/api/cart');
    $('cartCount').textContent = cart.itemCount;
  } catch (err) { if (!$('message').textContent) showMessage(err.message); }
})();

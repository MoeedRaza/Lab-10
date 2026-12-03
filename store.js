const storeHost = location.hostname === '127.0.0.1' ? '127.0.0.1' : 'localhost';
const STORE_API = `http://${storeHost}:3000`;

async function storeRequest(path, options = {}) {
  const response = await fetch(`${STORE_API}${path}`, {
    credentials: /^\/(auth|cart|orders)(\/|$)/.test(path) ? 'include' : 'omit',
    ...options,
    headers: { 'Content-Type': 'application/json', ...(options.headers || {}) },
  });
  if (!response.ok) {
    const body = await response.json().catch(() => null);
    const error = new Error(body?.error || (response.status === 429
      ? 'Too many attempts. Wait a minute and try again.'
      : `Store API returned ${response.status}`));
    error.status = response.status;
    throw error;
  }
  if (response.status === 204) return;
  return response.json();
}

function showStoreMessage(message, isError = false) {
  let notice = document.querySelector('#store-notice');
  if (!notice) {
    notice = document.createElement('div');
    notice.id = 'store-notice';
    notice.className = 'container section-copy py-2';
    document.body.prepend(notice);
  }
  notice.textContent = message;
  notice.style.color = isError ? '#ff5f68' : '#16e0ff';
}

function accountRequest(action, options = {}) {
  return storeRequest(`/auth/${action}`, options);
}

let cartSession;
function addCartItem(productId, quantity) {
  cartSession ??= storeRequest('/cart').catch(error => {
    cartSession = null;
    throw error;
  });
  return cartSession.then(() => storeRequest('/cart', {
    method: 'POST',
    body: JSON.stringify({ productId, quantity }),
  }));
}

function formatPrice(amount) {
  return `PKR ${amount.toLocaleString()}`;
}

function accountError(error) {
  return error.status ? error.message : 'Could not reach the account service. Try again.';
}

const accountForm = document.querySelector('[data-account-form]');
if (accountForm) {
  const feedback = accountForm.querySelector('[role="alert"]');
  const submit = accountForm.querySelector('button[type="submit"]');
  accountForm.addEventListener('submit', async (event) => {
    event.preventDefault();
    const { username, email, password, confirmPassword } = Object.fromEntries(new FormData(accountForm));
    if (confirmPassword !== undefined && password !== confirmPassword) {
      feedback.textContent = 'Passwords do not match.';
      return;
    }
    feedback.textContent = '';
    submit.disabled = true;
    try {
      await accountRequest(accountForm.dataset.accountForm, {
        method: 'POST',
        body: JSON.stringify({ username, email, password }),
      });
      location.assign('index.html');
    } catch (error) {
      feedback.textContent = accountError(error);
      submit.disabled = false;
    }
  });
  feedback.textContent = '';
  submit.disabled = false;
}

async function showSignedInAccount() {
  const login = document.querySelector('.site-navbar a[href="login.html"]');
  const signUp = document.querySelector('.site-navbar a[href="signup.html"]');
  if (!login || !signUp) return;
  const cartLink = document.querySelector('.site-navbar a[href="cart.html"]');
  if (cartLink && !document.querySelector('.site-navbar a[href="orders.html"]')) {
    const ordersLink = document.createElement('a');
    ordersLink.className = 'nav-link';
    ordersLink.href = 'orders.html';
    ordersLink.textContent = 'Orders';
    cartLink.after(ordersLink);
  }

  let account;
  try {
    account = await accountRequest('me');
  } catch {
    return;
  }

  const username = document.createElement('span');
  username.className = 'nav-link ms-md-2';
  username.textContent = account.username;
  login.replaceWith(username);

  const signOut = document.createElement('button');
  signOut.type = 'button';
  signOut.className = 'btn btn-darkline btn-sm ms-1';
  signOut.textContent = 'Sign Out';
  signUp.replaceWith(signOut);
  signOut.addEventListener('click', async () => {
    signOut.disabled = true;
    try {
      await accountRequest('logout', { method: 'POST', body: '{}' });
      location.assign('index.html');
    } catch (error) {
      showStoreMessage(accountError(error), true);
      signOut.disabled = false;
    }
  });
}

showSignedInAccount();

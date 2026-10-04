// The Carrom Guys admin dashboard, served from Firebase Hosting
// (carrom-guys-admin.web.app) and talking to the server's /carrom/v1/admin/*
// with the x-admin-token header. The server answers it only from the origins in
// CARROM_ADMIN_ORIGINS (CORS), and the page's CSP lets it talk to nothing but
// the production API, so this file holds no inline handlers: every button says
// what it does in data-action and one listener dispatches.
//
// ?api=<base> points it elsewhere for testing (a host, a .../carrom/v1 root, or
// the .../admin base itself). The deployed page's CSP still allows only
// https://api.vickyapp.in; serve public/ locally to test against a local server.
'use strict';

const DEFAULT_API = 'https://api.vickyapp.in/carrom/v1';

function apiBase() {
  const given = new URLSearchParams(location.search).get('api');
  let base = (given || DEFAULT_API).trim().replace(/\/+$/, '');
  if (!/\/admin$/.test(base)) {
    if (!/\/carrom\/v1$/.test(base)) base += '/carrom/v1';
    base += '/admin';
  }
  return base;
}

const API = apiBase();
const OVERRIDDEN = API !== DEFAULT_API + '/admin';
// One token per server, so a test server's token never goes to production.
const TOKEN_KEY = 'carrom-admin:' + API;
let token = sessionStorage.getItem(TOKEN_KEY) || '';
const tabs = { overview: 'Overview', players: 'Players', rooms: 'Rooms', matches: 'Live matches', reports: 'Reports', config: 'Server config', audit: 'Audit log' };
let current = 'overview', timer = null;
// The config document as loaded, so a save sends back every field the form
// does not show and the config_version it was edited from.
let configDoc = null;

const $ = id => document.getElementById(id);
const esc = s => String(s ?? '').replace(/[&<>"']/g, c => ({ '&': '&amp;', '<': '&lt;', '>': '&gt;', '"': '&quot;', "'": '&#39;' }[c]));
const when = t => t ? new Date(t).toLocaleString() : '';
const num = v => Number(v ?? 0).toLocaleString();

function toast(msg) {
  const t = $('toast');
  t.textContent = msg;
  t.hidden = false;
  clearTimeout(t._h);
  t._h = setTimeout(() => { t.hidden = true; }, 2600);
}

async function api(path, opts = {}) {
  let res;
  try {
    res = await fetch(API + path, { ...opts, headers: { 'x-admin-token': token, 'content-type': 'application/json', ...(opts.headers || {}) } });
  } catch (e) {
    // A refused CORS preflight looks exactly like no network from here.
    throw new Error('Could not reach ' + API + ' (offline, or this origin is not in CARROM_ADMIN_ORIGINS)');
  }
  if (res.status === 401) { signOut(); throw new Error('Wrong admin token'); }
  if (res.status === 204) return null;
  const body = await res.json().catch(() => ({}));
  if (res.status === 404 && body.error === 'not_enabled') throw new Error('Admin is not enabled on this server (no ADMIN_TOKEN)');
  if (!res.ok) throw new Error(body.message || body.error || res.statusText);
  return body;
}

async function signIn(e) {
  e.preventDefault();
  token = $('token').value.trim();
  try {
    await api('/overview');
    sessionStorage.setItem(TOKEN_KEY, token);
    show();
  } catch (err) {
    $('loginError').textContent = err.message;
  }
}

function signOut() {
  sessionStorage.removeItem(TOKEN_KEY);
  token = '';
  clearInterval(timer);
  $('app').hidden = true;
  $('login').hidden = false;
}

function show() {
  $('login').hidden = true;
  $('app').hidden = false;
  $('tabs').innerHTML = Object.entries(tabs)
    .map(([k, v]) => `<button type="button" class="${k === current ? 'on' : ''}" data-action="go" data-arg="${k}">${esc(v)}</button>`).join('');
  go(current);
}

function go(tab) {
  if (!views[tab]) return;
  current = tab;
  clearInterval(timer);
  document.querySelectorAll('#tabs button').forEach(b => b.classList.toggle('on', b.dataset.arg === tab));
  run(views[tab]);
  if (tab === 'matches' || tab === 'overview') timer = setInterval(() => run(views[tab]), 5000);
}

function run(f, ...args) {
  Promise.resolve(f(...args)).catch(e => toast(e.message));
}

const view = html => { $('view').innerHTML = html; };
const table = html => `<div class="table-wrap"><table>${html}</table></div>`;

async function overview() {
  const o = await api('/overview');
  const card = (v, l) => `<div class="card"><b>${num(v)}</b><span>${esc(l)}</span></div>`;
  view(`<div class="cards">${card(o.users, 'players')}${card(o.users_today, 'new in 24 h')}${card(o.online_now, 'online now')}${card(o.live_matches, 'live matches')}${card(o.matches_today, 'matches in 24 h')}${card(o.open_rooms, 'open rooms')}${card(o.open_reports, 'open reports')}${card(o.coins_held, 'coins held')}${card(o.room_cards_held, 'room cards held')}</div>`);
}

async function players(q = '') {
  const { users } = await api('/users?q=' + encodeURIComponent(q));
  view(`<form class="row" data-submit="search"><input id="q" placeholder="Name, public id or account id" value="${esc(q)}" class="w-320"><button class="act" type="submit">Search</button></form>
  ${table(`<tr><th>Player</th><th>Public id</th><th>Joined</th><th>Coins</th><th>Cards</th><th>XP</th><th>Won / played</th></tr>
  ${users.map(u => `<tr class="click" data-action="player" data-arg="${esc(u.id)}"><td>${esc(u.name)} ${u.guest ? '<span class="pill">guest</span>' : ''} ${u.age_bracket === 'under_13' ? '<span class="pill">under 13</span>' : ''}</td><td>${esc(u.public_id)}</td><td class="muted">${esc(when(u.created_at))}</td><td>${num(u.coins)}</td><td>${num(u.room_cards)}</td><td>${num(u.xp)}</td><td>${num(u.wins)} / ${num(u.games)}</td></tr>`).join('') || '<tr><td colspan="7" class="muted">No players found</td></tr>'}`)}`);
}

async function player(id) {
  const d = await api('/users/' + encodeURIComponent(id));
  const p = d.progress || {}, w = d.wallet || {}, c = p.counters || {};
  const level = p.level || {}, ranked = p.ranked || {}, career = p.career || {};
  const shared = d.shares_device_with || [];
  view(`<div class="row"><button class="ghost" type="button" data-action="players">← Players</button><span class="muted">${esc(id)}</span></div>
  <div class="cards"><div class="card"><b>${num(w.coins)}</b><span>coins</span></div><div class="card"><b>${num(w.room_cards)}</b><span>room cards${w.next_card_at ? ' · refill ' + esc(when(w.next_card_at)) : ''}</span></div><div class="card"><b>${esc(level.level)}</b><span>level · ${esc(level.rank)}</span></div><div class="card"><b>${esc(ranked.rating)}</b><span>${esc(ranked.division)} rating</span></div><div class="card"><b>${num(c.wins)} / ${num(c.games)}</b><span>won / played</span></div><div class="card"><b>${(career.won || []).length}</b><span>career events won</span></div></div>
  ${shared.length ? `<p class="bad">Shares a device with: ${shared.map(u => `<button class="link" type="button" data-action="player" data-arg="${esc(u)}">${esc(String(u).slice(0, 8))}</button>`).join(', ')}</p>` : ''}
  <h2>Give coins or room cards</h2>
  <div class="row"><input id="gc" type="number" placeholder="Coins" class="w-120"><input id="gr" type="number" placeholder="Room cards" class="w-120"><input id="why" placeholder="Reason (kept in the audit log)" class="w-300"><button class="act" type="button" data-action="give" data-arg="${esc(id)}">Give</button></div>
  <h2>Recent ledger</h2>
  ${table(`<tr><th>When</th><th>Reason</th><th>Coins</th><th>Cards</th></tr>${(d.ledger || []).map(l => `<tr><td class="muted">${esc(when(l.at))}</td><td>${esc(l.reason)}</td><td>${esc(l.delta_coins)}</td><td>${esc(l.delta_room_cards)}</td></tr>`).join('') || '<tr><td colspan="4" class="muted">Nothing yet</td></tr>'}`)}
  <h2>Reports</h2>
  ${table(`<tr><th>When</th><th>Category</th><th>Message</th><th>Status</th></tr>${(d.reports || []).map(r => `<tr><td class="muted">${esc(when(r.created_at))}</td><td>${esc(r.category)}</td><td>${esc(r.message)}</td><td>${esc(r.status)}</td></tr>`).join('') || '<tr><td colspan="4" class="muted">None</td></tr>'}`)}`);
}

async function give(id) {
  const coins = parseInt($('gc').value || '0', 10) || 0, room_cards = parseInt($('gr').value || '0', 10) || 0;
  const reason = $('why').value.trim();
  if (!coins && !room_cards) { toast('Nothing to give'); return; }
  if (!confirm(`Give ${coins} coins and ${room_cards} room cards?`)) return;
  // One key per click: a double-submit pays once.
  await api(`/users/${encodeURIComponent(id)}/grant`, { method: 'POST', body: JSON.stringify({ coins, room_cards, reason, idempotency_key: crypto.randomUUID() }) });
  toast('Given');
  await player(id);
}

async function rooms() {
  const { rooms } = await api('/rooms');
  view(table(`<tr><th>Code</th><th>Mode</th><th>Players</th><th>State</th><th>Opened</th><th></th></tr>${rooms.map(r => `<tr><td><b>${esc(r.code)}</b></td><td>${esc(r.mode)}</td><td>${esc(r.members)} / ${esc(r.seats)}</td><td>${r.in_play ? '<span class="ok">playing</span>' : '<span class="muted">lobby</span>'}</td><td class="muted">${esc(when(r.created_at))}</td><td><button class="danger" type="button" data-action="closeRoom" data-arg="${esc(r.id)}">Close</button></td></tr>`).join('') || '<tr><td colspan="6" class="muted">No open rooms</td></tr>'}`));
}

async function closeRoom(id) {
  if (!confirm('Close this room for everyone in it?')) return;
  await api(`/rooms/${encodeURIComponent(id)}/close`, { method: 'POST' });
  toast('Room closed');
  await rooms();
}

async function matches() {
  const { matches } = await api('/matches');
  view(`<p class="muted">Refreshes every 5 seconds.</p>${table(`<tr><th>Started</th><th>Mode</th><th>Room</th><th>Players (score)</th><th>Shots</th></tr>${matches.map(m => `<tr><td class="muted">${esc(new Date(m.started_at_ms).toLocaleTimeString())}</td><td>${esc(m.mode)}</td><td>${esc(m.room_code || 'quick match')}</td><td>${(m.players || []).map(p => `${esc(p.name)} <b>${esc(p.score)}</b>${p.connected ? '' : ' <span class="bad">offline</span>'}${p.out ? ' <span class="pill">out</span>' : ''}`).join('<br>')}</td><td>${esc(m.shots)}</td></tr>`).join('') || '<tr><td colspan="5" class="muted">No live matches</td></tr>'}`)}`);
}

async function reports(status = 'open') {
  const { reports } = await api('/reports?status=' + encodeURIComponent(status));
  view(`<div class="row"><select data-change="reports"><option value="open" ${status === 'open' ? 'selected' : ''}>Open</option><option value="closed" ${status === 'closed' ? 'selected' : ''}>Closed</option></select></div>
  ${reports.map(r => `<div class="card report"><div class="row"><span class="pill">${esc(r.category)}</span><span class="muted">${esc(when(r.created_at))} · ${esc(r.public_id)} · ${esc(r.app_version || '')} ${esc(r.device || '')}</span><span class="grow"></span>${r.status === 'open' ? `<button class="ghost" type="button" data-action="closeReport" data-arg="${esc(r.id)}">Close</button>` : ''}</div><p>${esc(r.message)}</p>${r.log ? `<details><summary class="muted">Game log</summary><pre>${esc(r.log)}</pre></details>` : ''}</div>`).join('') || '<p class="muted">No reports</p>'}`);
}

async function closeReport(id) {
  await api(`/reports/${encodeURIComponent(id)}/close`, { method: 'POST' });
  toast('Closed');
  await reports();
}

// The rules the server plays by (room cards, prices, payouts, timers, switches),
// rendered from the document itself so a field the server adds shows up here
// without a dashboard change. A section of plain values becomes inputs; anything
// nested deeper, or null, is edited as JSON.
const label = key => key.replace(/_/g, ' ');
const plain = v => v === null || typeof v !== 'object';

function field(path, value) {
  const name = esc(label(path.split('.').pop())), p = esc(path);
  if (typeof value === 'boolean') return `<label class="field check"><input type="checkbox" data-path="${p}" data-kind="bool" ${value ? 'checked' : ''}><span>${name}</span></label>`;
  if (typeof value === 'number') return `<label class="field"><span>${name}</span><input type="number" step="1" data-path="${p}" data-kind="number" value="${esc(value)}"></label>`;
  if (typeof value === 'string') return `<label class="field"><span>${name}</span><input data-path="${p}" data-kind="text" value="${esc(value)}"></label>`;
  return `<label class="field wide"><span>${name} (JSON)</span><textarea rows="3" data-path="${p}" data-kind="json">${esc(JSON.stringify(value, null, 2))}</textarea></label>`;
}

async function config() {
  configDoc = await api('/config');
  const entries = Object.entries(configDoc).filter(([k]) => k !== 'config_version');
  const general = entries.filter(([, v]) => typeof v !== 'object' || v === null || Array.isArray(v));
  const sections = entries.filter(([, v]) => v && typeof v === 'object' && !Array.isArray(v));
  const fieldset = (title, html) => `<fieldset><legend>${esc(title)}</legend><div class="fields">${html}</div></fieldset>`;
  view(`<p class="muted">What the server plays by. Players get a saved change within a minute. The app's own settings are in Firebase Remote Config, not here.</p>
  <form data-submit="saveConfig">
  ${fieldset('general', general.map(([k, v]) => field(k, v)).join(''))}
  ${sections.map(([k, v]) => fieldset(label(k), Object.values(v).every(plain)
    ? Object.entries(v).map(([f, x]) => field(k + '.' + f, x)).join('')
    : field(k, v))).join('')}
  <div class="row"><span class="muted">Version ${esc(configDoc.config_version)}</span><span class="grow"></span><button class="ghost" type="button" data-action="go" data-arg="config">Discard changes</button><button class="act" type="submit">Save</button></div>
  </form>`);
}

function formValue(el) {
  const path = el.dataset.path;
  switch (el.dataset.kind) {
    case 'bool': return el.checked;
    case 'number': {
      const n = Number(el.value);
      if (el.value.trim() === '' || !Number.isInteger(n)) throw new Error(label(path) + ' must be a whole number');
      return n;
    }
    case 'json':
      try { return JSON.parse(el.value); } catch (e) { throw new Error(label(path) + ' is not valid JSON'); }
    default: return el.value;
  }
}

async function saveConfig() {
  const doc = JSON.parse(JSON.stringify(configDoc));
  const changed = [];
  document.querySelectorAll('[data-path]').forEach(el => {
    const keys = el.dataset.path.split('.'), last = keys.pop();
    const parent = keys.reduce((o, k) => o[k], doc);
    const value = formValue(el);
    if (JSON.stringify(parent[last]) !== JSON.stringify(value)) changed.push(el.dataset.path);
    parent[last] = value;
  });
  if (!changed.length) { toast('Nothing changed'); return; }
  if (!confirm('Save these changes to the server config?\n\n' + changed.map(label).join('\n'))) return;
  // The server refuses a save edited from an older version (someone else saved
  // first); its message says to reload.
  const saved = await api('/config', { method: 'PUT', body: JSON.stringify(doc) });
  toast('Saved as version ' + saved.config_version);
  await config();
}

async function audit() {
  const { actions } = await api('/actions');
  view(table(`<tr><th>When</th><th>Action</th><th>Target</th><th>Detail</th></tr>${actions.map(a => `<tr><td class="muted">${esc(when(a.created_at))}</td><td>${esc(a.action)}</td><td>${esc(a.target)}</td><td><code>${esc(JSON.stringify(a.detail))}</code></td></tr>`).join('') || '<tr><td colspan="4" class="muted">Nothing yet</td></tr>'}`));
}

const views = { overview, players, rooms, matches, reports, config, audit };
const actions = {
  go, signOut,
  players: () => run(players),
  player: id => { clearInterval(timer); run(player, id); },
  give: id => run(give, id),
  closeRoom: id => run(closeRoom, id),
  closeReport: id => run(closeReport, id),
};

document.addEventListener('click', e => {
  const el = e.target.closest('[data-action]');
  if (!el || !actions[el.dataset.action]) return;
  e.preventDefault();
  actions[el.dataset.action](el.dataset.arg);
});

document.addEventListener('submit', e => {
  if (e.target.id === 'loginForm') { signIn(e); return; }
  if (e.target.dataset.submit === 'search') { e.preventDefault(); run(players, $('q').value); }
  if (e.target.dataset.submit === 'saveConfig') { e.preventDefault(); run(saveConfig); }
});

document.addEventListener('change', e => {
  if (e.target.dataset.change === 'reports') run(reports, e.target.value);
});

document.addEventListener('DOMContentLoaded', () => {
  const server = OVERRIDDEN ? 'Server: ' + API : '';
  $('loginServer').textContent = server;
  $('server').textContent = OVERRIDDEN ? API : 'production';
  $('server').classList.toggle('warn', OVERRIDDEN);
  if (token) api('/overview').then(show).catch(() => {});
});

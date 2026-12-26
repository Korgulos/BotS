const {test} = require('node:test');
const assert = require('node:assert/strict');
const fs = require('node:fs');
const path = require('node:path');
const vm = require('node:vm');

const panel = path.join(__dirname, '../swgoh_cloud/panel');
const source = fs.readFileSync(path.join(panel, 'app.js'), 'utf8');
const html = fs.readFileSync(path.join(panel, 'index.html'), 'utf8');
const syncCode = source.slice(source.indexOf('const panelReads'), source.indexOf('function freshness('));

function setup({control = true, online = false, direct = true, get = async () => [],
 post = async () => ({})} = {}) {
 const purchases = {
  can_purchase: control,
  direct: {available: direct},
  bridges: online ? [{online: true, last_seen: new Date().toISOString()}] : [],
 };
 const state = {snapshots: [], events: [], battles: [], members: [], purchases};
 const elements = new Map();
 const element = selector => {
  if (!elements.has(selector)) elements.set(selector, {});
  return elements.get(selector);
 };
 const calls = [];
 const context = vm.createContext({
  state, token: 'test-key', busy: false, generation: 0,
  lastRefreshAt: 0, eventOffset: 17, eventsMore: true,
  document: {addEventListener() {}},
  $: element, render() {}, scheduleAutoRefresh() {},
  latest: topic => state.snapshots.find(row => row.topic === topic),
  esc: value => String(value ?? '—').replaceAll('<', '&lt;').replaceAll('>', '&gt;'),
  num: value => String(value),
  inventorySnap: () => state.snapshots.find(row => row.topic === 'inventory'),
  api: async url => {
   calls.push(['GET', url]);
   return url === '/v1/purchases' ? purchases : get(url);
  },
  purchasePost: async url => {
   calls.push(['POST', url]);
   return post(url);
  },
 });
 vm.runInContext(syncCode, context);
 return {state, element, calls, run: () => vm.runInContext("refresh('sync')", context),
  filter: filters => {
   context.filters = filters;
   return vm.runInContext("rosterRows(latestRoster, {...rosterFilters, ...filters}).map(unit => unit.id)", context);
  },
  setRoster: units => { context.latestRoster = units; },
  renderRoster: baseline => {
   context.baseline = baseline;
   vm.runInContext('rosterComparison = baseline; renderRosterRows()', context);
  },
  sources: () => Object.fromEntries(vm.runInContext('moduleSources()', context))};
}

test('the main button reloads saved modules without server actions for read access or a live bridge', async () => {
 assert.match(html, /id="refresh"[^>]*>Sinhronizuj<\/button>/);
 for (const access of [{control: false}, {online: true}]) {
  const panel = setup(access);
  await panel.run();
  assert.equal(panel.calls.length, 9);
  assert.ok(panel.calls.every(([method]) => method === 'GET'));
  assert.equal(panel.element('#refresh').disabled, false);
 }
});

test('offline control sync uses inventory from the shipment response and reads TB', async () => {
 const panel = setup({post: async url => url.startsWith('/v1/shipments')
  ? {inventory_refreshed: true} : {status: {state: 'ok'}}});
 await panel.run();
 assert.deepEqual(panel.calls.filter(([method]) => method === 'POST'), [
  ['POST', '/v1/shipments/refresh'], ['POST', '/v1/territory/collect'],
 ]);
 assert.match(panel.element('#sync-result').textContent, /Prodavnice, Inventar, Territory Battles/);
});

test('a dedicated TB session can be used independently of the store session', async () => {
 const panel = setup({direct: false, post: async () => ({status: {state: 'ok'}})});
 await panel.run();
 assert.deepEqual(panel.calls.filter(([method]) => method === 'POST'), [
  ['POST', '/v1/territory/collect'],
 ]);
});

test('sync keeps saved timestamps after a failed read and still refreshes other modules', async () => {
 const oldShipments = '2026-09-20T12:00:00Z';
 const newBattle = '2026-09-21T13:00:00Z';
 const panel = setup({
  post: async url => {
   if (url.startsWith('/v1/shipments')) throw Error('Sesija nije dostupna.');
   return {status: {state: 'failed'}};
  },
  get: async url => {
   if (url === '/v1/snapshots') throw Error('Snimci nisu dostupni.');
   if (url === '/v1/battles') return [{observed_at: newBattle}];
   return [];
  },
 });
 panel.state.snapshots = [{topic: 'shipments', observed_at: oldShipments, payload: {available: true}}];
 await panel.run();
 assert.ok(panel.calls.some(([, url]) => url === '/v1/inventory/refresh'));
 assert.equal(panel.sources().Prodavnice, oldShipments);
 assert.equal(panel.sources().Borbe, Date.parse(newBattle));
 assert.equal(panel.sources().Inbox, undefined);
 assert.match(panel.element('#error').textContent, /Prodavnice.*Territory Battles.*Snimci modula/);
});

test('roster combines search, faction and numeric filters and handles ship-only fields', () => {
 const panel = setup();
 assert.match(html, /data-view="roster"/);
 panel.setRoster([
  {id: 'FALCON', name: 'Millennium Falcon', kind: 'ship', stars: 7, power: 80000, speed: 180,
   gear: null, relic: null, categories: [{id: 'rebel', name: 'Rebel'}]},
  {id: 'HAN', name: 'Han Solo', kind: 'character', stars: 7, power: 40000, speed: 173,
   gear: 13, relic: 7, categories: [{id: 'rebel', name: 'Rebel'}]},
  {id: 'VADER', name: 'Darth Vader', kind: 'character', stars: 7, power: 31000, speed: null,
   gear: 13, relic: 3, categories: [{id: 'empire', name: 'Empire'}]},
 ]);
 assert.deepEqual(Array.from(panel.filter({category: 'rebel', speed: '170'})), ['FALCON', 'HAN']);
 assert.deepEqual(Array.from(panel.filter({kind: 'ship', search: 'falcon'})), ['FALCON']);
 assert.deepEqual(Array.from(panel.filter({relic: '0'})), ['HAN', 'VADER']);
 assert.deepEqual(Array.from(panel.filter({search: 'vader', speed: '1'})), []);
});

test('roster comparison reports gains, marks new ships and escapes unit names', () => {
 const panel = setup();
 panel.state.snapshots = [{topic: 'roster', payload: {units: [
  {id: 'HAN', name: '<Han>', kind: 'character', relic: 8, power: 40500},
  {id: 'FALCON', name: 'Falcon', kind: 'ship', relic: null},
 ]}}];
 panel.renderRoster({units: [{id: 'HAN', kind: 'character', relic: 7, power: 40000}]});
 const rows = panel.element('#roster-rows').innerHTML;
 assert.match(rows, /&lt;Han&gt;/);
 assert.match(rows, /\(\+1\)/);
 assert.match(rows, /\(\+500\)/);
 assert.match(rows, /Falcon<\/strong> <small>Nova/);
 assert.match(rows, /<td>Brod<\/td>/);
});

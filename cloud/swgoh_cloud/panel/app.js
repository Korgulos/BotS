import {availableGearOffers, canAddToCart, cartKey, cartSummary, favoriteKey, fixedPrice, loadFavorites, matchesSearch} from './shop.mjs?v=3';
import {planningPanel} from './planning-panel.mjs?v=4';
const $=s=>document.querySelector(s), esc=x=>String(x??'—').replace(/[&<>"']/g,c=>({'&':'&amp;','<':'&lt;','>':'&gt;','"':'&quot;',"'":'&#39;'}[c]));
const num=x=>new Intl.NumberFormat('sr-Latn').format(x??0), time=x=>x?new Date(x).toLocaleString('sr-Latn',{dateStyle:'short',timeStyle:'short'}):'Nije snimljeno';
const labels={overview:'Pregled naloga',roster:'Roster',planning:'Planiranje',shipments:'Prodavnice',inventory:'Inventar',inbox:'Inbox i energija',rpc:'RPC aktivnosti',guild:'Gild i borbe'};
const shops={SHIPMENTPVE:'Osnovna prodavnica',SHIPMENTPVP:'Arena',SHIPMENTCANTINA:'Cantina',SHIPMENTPREMIUM:'Premium',SHIPMENTSHIPPVP:'Fleet arena',SHIPMENTSHIPWAR:'Galactic War',SHIPMENTMOD:'Modovi',SHIPMENTGUILD:'Gild',SHIPMENTEVENT:'Event',SHIPMENTSHARD:'Shard Shop',SHIPMENTTERRITORY:'Territory Battles',SHIPMENTSEASONS:'Grand Arena',SHIPMENTCONQUEST:'Conquest',SHIPMENTDATACRON:'Datacrons',SHIPMENTGALACTICLEGENDS:'Galactic Legends',SHIPMENTEPISODE:'Episode',SHIPMENTERA:'Era'};
const currencies={GRIND:'Credits',PREMIUM:'Crystals',SHIP_GRIND:'Fleet credits',PVP_CURRENCY:'Arena tokeni',PVP_SHIP_CURRENCY:'Fleet tokeni',SHARD_CURRENCY:'Shard Shop tokeni',GUILD_CURRENCY:'Guild tokeni',WAR_SHIP_CURRENCY:'Galactic War tokeni',TERRITORY_BATTLE_CURRENCY:'Guild Event tokeni',TERRITORY_BATTLE_CURRENCY_02:'Guild Event tokeni II',TERRITORY_BATTLE_CURRENCY_03:'Guild Event tokeni III',SEASONS_CURRENCY:'Grand Arena tokeni',CONQUEST_CURRENCY:'Conquest tokeni'};
let token='',view='overview',state={snapshots:[],events:[],battles:[],members:[],purchases:{can_purchase:false,commands:[],bridges:[]}},busy=false,generation=0,shopPage=0,eventOffset=0,eventsMore=false;
const AUTO_REFRESH_MS=3*60*60*1000;
let lastRefreshAt=0,autoRefreshTimer=null;
let filters={shop:'',currency:'',search:'',available:true,favorites:false,gearOffer:null,rpc:''};
const latest=topic=>state.snapshots.find(s=>s.topic===topic);
const planning = planningPanel({
 snapshots: () => state.snapshots,
 rerender: () => { if(view==='planning')render(); },
 shopCatalog: () => {
  const snapshot = latest('shipments');
  return snapshot?.payload?.available !== false && boards().length
   ? {offers: displayOffers(), observedAt: time(snapshot.payload.observedAt || snapshot.observed_at)}
   : null;
 },
 shopLabel: id => shops[id] || id,
 currencyLabel: id => currencies[id] || id,
 cart: all => {
  loadShopPlan();
  return cartSummary(shopCart, all);
 },
 gearAutomation: () => state.purchases.can_purchase ? state.purchases.gear_auto : null,
 saveGearAutomation: async policy => {
  const id = generation;
  const saved = await purchasePost('/v1/gear/automation', policy);
  if (id !== generation) return false;
  state.purchases.gear_auto = saved;
  return true;
 },
});
const boards=()=>latest('shipments')?.payload?.offers?.shipments||[];
const offers=()=>boards().flatMap(b=>(b.items||[]).map(i=>({...i,shop:b.type,refresh:b.nextRefresh}))).map((i,ordinal)=>({...i,ordinal,event_id:latest('shipments')?.event_id,source_id:latest('shipments')?.source_id}));
const isMod=i=>i.shop==='SHIPMENTMOD'||String(i.reward?.type||'').replaceAll('_','')==='STATMOD'||String(i.reward?.definition||'').includes(':STATMOD_');
const goodMod=i=>i.reward?.mod?.verified===true&&i.reward.mod.stars===5&&Array.isArray(i.reward.mod.secondaries)&&i.reward.mod.secondaries.length<=4&&i.reward.mod.secondaries.some(s=>s.stat==='SPEED'&&typeof s.value==='number'&&Number.isFinite(s.value)&&s.value>0);
const displayOffers=()=>offers().filter(i=>!isMod(i)||goodMod(i));
const offerName=i=>isMod(i)&&goodMod(i)?'5★ mod · Speed +'+num(i.reward.mod.secondaries.find(s=>s.stat==='SPEED'&&s.value>0).value):(i.reward?.definition||'Nepoznat predmet');
const messages=()=>latest('inbox')?.payload?.inbox?.messages||[];
const energy=()=>latest('energy')?.payload?.rewards||[];
function clear(){filters.gearOffer=null;resetShopPlan();planning.reset();rosterComparison=null;rosterComparisonId='';rosterFilters.search='';rosterFilters.category='';$('#sync-result').hidden=true;clearTimeout(autoRefreshTimer);lastRefreshAt=0;token='';generation++;state={snapshots:[],events:[],battles:[],members:[],purchases:{can_purchase:false,commands:[],bridges:[]}};$('#app').hidden=true;$('#login').hidden=false;$('#content').replaceChildren();$('#detail-body').textContent='';$('#detail').close();closePurchase();$('#key').value='';$('#key-file').value='';$('#error').hidden=true;}
async function api(path){const id=generation;const r=await fetch(path,{headers:{Authorization:'Bearer '+token},cache:'no-store',credentials:'omit',redirect:'error'});if(r.status===401||r.status===403){if(id===generation)clear();throw Error('Ključ nije važeći ili nema dozvolu za pregled. Unesi read token.');}if(!r.ok)throw Error('API trenutno nije dostupan ('+r.status+'). Pokušaj ponovo.');return r.json();}
const panelReads = [
 ['snapshots', '/v1/snapshots', 'Snimci modula'],
 ['events', '/v1/events?limit=100', 'RPC aktivnosti'],
 ['battles', '/v1/battles', 'Borbe'],
 ['members', '/v1/guild/members', 'Članovi gilda'],
 ['purchases', '/v1/purchases', 'Status pristupa i kupovine'],
 ['territory', '/v1/territory/phases', 'TB faze'],
 ['territoryCollection', '/v1/territory/collection', 'Status TB očitavanja'],
 ['maintenance', '/v1/maintenance/status', 'Status satnog servisa'],
 ['rosterHistory', '/v1/roster/history', 'Istorija rostera'],
];
const serverReads = {
 shipments: ['/v1/shipments/refresh', 'Prodavnice', '#shipments-refresh'],
 inventory: ['/v1/inventory/refresh', 'Inventar', '#inventory-refresh'],
 territory: ['/v1/territory/collect', 'Territory Battles', '#tb-server-read'],
};

async function refreshServerModules(mode, id, errors) {
 const updated = [];
 const read = async key => {
  const [path, label] = serverReads[key];
  try {
   const data = await purchasePost(path);
   if (key === 'territory' && data.status?.state !== 'ok') {
    throw Error('Serversko TB očitavanje nije uspelo (' + (data.status?.state || 'bez potvrde') + ').');
   }
   updated.push(label);
   if (key === 'shipments' && data.inventory_refreshed) updated.push(serverReads.inventory[1]);
  } catch (error) {
   errors.push(label + ' — ' + error.message);
  }
 };
 if (mode !== 'sync') {
  await read(mode);
  return updated;
 }
 const access = state.purchases;
 if (!access.can_purchase) return updated;
 const online = access.bridges.some(b => b.online && Date.now() - Date.parse(b.last_seen) < 60000);
 if (online) return updated;
 if (access.direct?.available) {
  await read('shipments');
  if (id !== generation) return updated;
  if (!updated.includes(serverReads.inventory[1])) await read('inventory');
 }
 // TB can use its own configured session independently of the store session.
 if (id === generation) await read('territory');
 return updated;
}

async function refresh(mode = 'panel') {
 if (!token || busy) return;
 busy = true;
 const id = generation;
 const button = $('#refresh'), result = $('#sync-result');
 const moduleButton = serverReads[mode] && $(serverReads[mode][2]);
 const originalLabel = moduleButton?.textContent;
 const errors = [];
 let updated = [];
 button.disabled = true;
 if (moduleButton) {
  moduleButton.disabled = true;
  moduleButton.textContent = 'Učitavanje…';
 }
 if (mode === 'sync') {
  button.textContent = 'Sinhronizujem…';
  result.hidden = false;
  result.textContent = 'Učitavanje podataka…';
 }
 try {
  if (mode !== 'panel') updated = await refreshServerModules(mode, id, errors);
  if (id !== generation) return;
  const reads = await Promise.allSettled(panelReads.map(([, path]) => api(path)));
  if (id !== generation) return;
  reads.forEach((read, index) => {
   const [key, , label] = panelReads[index];
   if (read.status === 'rejected') {
    errors.push(label + ' — ' + read.reason.message);
    return;
   }
   state[key] = read.value;
   if (key === 'events') {
    eventOffset = 0;
    eventsMore = read.value.length === 100;
   }
  });
  if (reads.every(read => read.status === 'rejected')) throw Error(errors.join(' · '));
  lastRefreshAt = Date.now();
  scheduleAutoRefresh();
  $('#app').hidden = false;
  $('#login').hidden = true;
  render();
  $('#error').textContent = errors.join(' · ');
  $('#error').hidden = !errors.length;
  if (mode === 'sync') {
   result.textContent = updated.length
    ? 'Serverski očitano · ' + updated.join(', ')
    : 'Učitani sačuvani podaci panela.';
   if (errors.length) result.textContent += ' Neka očitavanja nisu uspela.';
  }
 } catch (error) {
  if (id !== generation) return;
  const target = $('#app').hidden ? $('#login-error') : $('#error');
  target.textContent = error.message;
  target.hidden = false;
  if (mode === 'sync') result.textContent = 'Osvežavanje panela nije uspelo.';
 } finally {
  busy = false;
  button.disabled = false;
  button.textContent = 'Sinhronizuj';
  if (moduleButton) {
   moduleButton.disabled = false;
   moduleButton.textContent = originalLabel;
  }
 }
}
function moduleSources() {
 const stamp = topic => {
  const row = state.snapshots.find(s => s.topic === topic && s.payload?.available !== false &&
   (topic !== 'inbox' || s.payload?.captured !== false));
  return row?.payload?.observedAt || row?.observed_at;
 };
 const mostRecent = values => Math.max(0, ...values.map(value => Date.parse(value)).filter(Number.isFinite));
 const territory = mostRecent([stamp('territory'), state.territoryCollection?.last_success,
  ...(state.territory || []).map(row => row.observed_at)]);
 return [
  ['Prodavnice', stamp('shipments')],
  ['Inventar', stamp('inventory'), inventorySnap()?.payload?.needsRefresh],
  ['Roster', stamp('roster')],
  ['Gear podaci', stamp('gear')],
  ['Inbox', stamp('inbox')],
  ['Bonus energija', stamp('energy')],
  ['Gild', stamp('guild')],
  ['Territory Battles', territory],
  ['Borbe', mostRecent(state.battles.map(row => row.observed_at))],
  ['RPC aktivnosti', mostRecent(state.events.filter(row => row.metadata?.state !== 'reading').map(row => row.observed_at))],
 ];
}
function sourceRows() {
 return moduleSources().map(([label, at, stale]) => {
  const recorded = Boolean(at && Number.isFinite(new Date(at).getTime()));
  return `<div class="source-row"><div>${label}<small>${esc(recorded ? time(at) : 'Nije očitano')}</small></div>${badge(stale ? 'Potrebno osvežiti' : recorded ? 'Snimljeno' : 'Čeka se', stale || !recorded ? 'gray' : '')}</div>`;
 }).join('');
}

const rosterFilters = {search:'', kind:'', category:'', stars:'', gear:'', relic:'', speed:'', sort:'power'};
let rosterComparison = null, rosterComparisonId = '';
const rosterKey = unit => unit.kind + ':' + unit.id;

function rosterRows(units, filters) {
 const query = filters.search.trim().toLocaleLowerCase('sr-Latn');
 const minimums = ['stars', 'gear', 'relic', 'speed'];
 return units.filter(unit =>
  (!query || [unit.name, unit.id].some(value => value?.toLocaleLowerCase('sr-Latn').includes(query))) &&
  (!filters.kind || unit.kind === filters.kind) &&
  (!filters.category || unit.categories?.some(category => category.id === filters.category)) &&
  minimums.every(key => filters[key] === '' || (Number.isFinite(unit[key]) && unit[key] >= Number(filters[key])))
 ).sort((a, b) => {
  const byName = () => (a.name || a.id).localeCompare(b.name || b.id, 'sr-Latn');
  if (filters.sort === 'name') return byName();
  return (b[filters.sort] ?? -Infinity) - (a[filters.sort] ?? -Infinity) || byName();
 });
}

function rosterView() {
 const current = latest('roster');
 const units = current?.payload?.units || [];
 if (!units.length) return empty('Roster još nije očitan', 'Pokreni igru sa ažuriranim inspectorom i bridge-om, zatim izaberi Sinhronizuj.');
 const options = (entries, value) => entries.map(([key, name]) =>
  `<option value="${esc(key)}" ${key === value ? 'selected' : ''}>${esc(name)}</option>`).join('');
 const categories = new Map();
 units.forEach(unit => unit.categories?.forEach(category => categories.set(category.id, category.name)));
 const categoryOptions = [...categories].sort((a, b) => a[1].localeCompare(b[1], 'sr-Latn'));
 const history = (state.rosterHistory || []).filter(row => row.id !== current.event_id)
  .map(row => [row.id, time(row.observed_at)]);
 return `<div class="card"><div class="card-head"><h2>Likovi i brodovi</h2>
 <small>Poslednji snimak · ${esc(time(current.observed_at))}</small></div>
 <div class="card-body">
 <div class="toolbar roster-filters">
 <label>Pretraga<input id="roster-search" type="search" placeholder="Naziv ili ID jedinice" value="${esc(rosterFilters.search)}"></label>
 <label>Tip<select data-roster-filter="kind">${options([['','Sve jedinice'],['character','Likovi'],['ship','Brodovi']], rosterFilters.kind)}</select></label>
 <label>Frakcija ili oznaka<select data-roster-filter="category">${options([['','Sve'],...categoryOptions], rosterFilters.category)}</select></label>
 <label>Redosled<select data-roster-filter="sort">${options([['power','Najveći GP'],['speed','Najveća brzina'],['stars','Najviše zvezdica'],['name','Naziv']], rosterFilters.sort)}</select></label>
 </div><div class="toolbar roster-filters">
 ${[['stars','Zvezdice od',1,7],['gear','Gear od',1,13],['relic','Relic od',0,50],['speed','Brzina od',1,9999]].map(([key,label,min,max]) =>
  `<label>${label}<input type="number" data-roster-filter="${key}" min="${min}" max="${max}" value="${esc(rosterFilters[key])}"></label>`).join('')}
 <label>Uporedi sa snimkom<select id="roster-compare">${options([['','Bez poređenja'],...history], rosterComparisonId)}</select></label>
 </div><p id="roster-count" class="results" aria-live="polite"></p><p id="roster-error" class="error" role="alert" hidden></p>
 </div></div><div class="card"><div class="table-wrap"><table><thead><tr>
 <th>Jedinica</th><th>Tip</th><th>Nivo</th><th>★</th><th>Gear</th><th>Relic</th><th>GP</th><th>Brzina</th><th>Modovi</th><th>Frakcije i oznake</th>
 </tr></thead><tbody id="roster-rows"></tbody></table></div></div>`;
}

function renderRosterRows() {
 const target = $('#roster-rows');
 if (!target) return;
 const units = latest('roster')?.payload?.units || [];
 const rows = rosterRows(units, rosterFilters);
 const old = new Map((rosterComparison?.units || []).map(unit => [rosterKey(unit), unit]));
 const cell = (unit, key) => {
  if (!Number.isFinite(unit[key])) return '—';
  const before = old.get(rosterKey(unit))?.[key];
  const delta = unit[key] - before;
  return num(unit[key]) + (Number.isFinite(before) && delta !== 0
   ? `<small> (${delta > 0 ? '+' : ''}${num(delta)})</small>` : '');
 };
 $('#roster-count').textContent = num(rows.length) + ' od ' + num(units.length) + ' jedinica';
 target.innerHTML = rows.map(unit => `<tr>
 <td><strong>${esc(unit.name || unit.id)}</strong>${rosterComparison && !old.has(rosterKey(unit)) ? ' <small>Nova</small>' : ''}</td>
 <td>${unit.kind === 'ship' ? 'Brod' : 'Lik'}</td>
 ${['level','stars','gear','relic','power','speed','modCount'].map(key => `<td>${cell(unit, key)}</td>`).join('')}
 <td>${esc(unit.categories?.map(category => category.name).join(', ') || '—')}</td>
 </tr>`).join('') || '<tr><td colspan="10">Nema jedinica za odabrane filtere.</td></tr>';
}

document.addEventListener('input', event => {
 const field = event.target;
 const key = field.id === 'roster-search' ? 'search' : field.dataset.rosterFilter;
 if (!key) return;
 rosterFilters[key] = field.value;
 renderRosterRows();
});

document.addEventListener('change', async event => {
 if (event.target.id !== 'roster-compare') return;
 const id = rosterComparisonId = event.target.value;
 const account = generation;
 rosterComparison = null;
 $('#roster-error').hidden = true;
 renderRosterRows();
 if (!id) return;
 try {
  const row = await api('/v1/events/' + encodeURIComponent(id));
  if (generation !== account || rosterComparisonId !== id || row.topic !== 'roster') return;
  rosterComparison = row.payload;
  renderRosterRows();
 } catch (error) {
  if (generation !== account || rosterComparisonId !== id) return;
  const status = $('#roster-error');
  if (status) {
   status.textContent = error.message;
   status.hidden = false;
  }
 }
});
function freshness(){const times=[...state.snapshots.map(s=>s.observed_at),...state.events.map(s=>s.received_at||s.observed_at)].filter(Boolean);const last=times.length?Math.max(...times.map(x=>new Date(x).getTime())):0;const stale=!last||Date.now()-last>90000;$('#sync-status').textContent=last?(stale?'● Sačuvani snimak':'● Nedavno primljeni podaci'):'● Čekam inspector';$('#sync-status').classList.toggle('stale',stale);$('#sync-time').textContent=last?'Poslednji prijem · '+time(last):'Pokreni igru i lokalni bridge';}
function empty(title,text){return `<div class="empty"><span>◇</span><strong>${esc(title)}</strong><p>${esc(text)}</p></div>`;}
function stat(label,value,sub,icon){return `<div class="stat"><div class="stat-top">${label}<span class="stat-icon">${icon}</span></div><strong>${value}</strong><small>${sub}</small></div>`;}
function badge(text,kind=''){return `<span class="badge ${kind}">${esc(text)}</span>`;}
function eventRows(rows){return rows.map(e=>`<tr><td><strong>${esc(e.operation)}</strong><span class="shop-name">${esc(e.service)}</span></td><td>${e.metadata?.status===200?badge('200 · OK'):badge(e.metadata?.state||'Snimak','gray')}</td><td class="mono">${num(e.metadata?.responseBytes||0)} B</td><td>${esc(time(e.observed_at))}</td><td><button class="detail-button" data-event="${esc(e.id)}">Detalji ↗</button></td></tr>`).join('');}
function eventTable(rows){return rows.length?`<div class="table-wrap"><table><thead><tr><th>RPC OPERACIJA</th><th>STANJE</th><th>ODGOVOR</th><th>UOČENO</th><th></th></tr></thead><tbody>${eventRows(rows)}</tbody></table></div>`:empty('Još nema RPC aktivnosti','Pokreni igru i bridge. Ovde će se pojaviti podržani pozivi koje inspector uoči.');}
function overview(){const all=displayOffers(),inb=latest('inbox'),ship=latest('shipments');return `<div class="welcome"><div><p class="eyebrow">DOBRO DOŠAO NAZAD</p><h2>Tvoj nalog, pod kontrolom.</h2><p>Pregledaj ponude i prati šta igra razmenjuje sa serverom.</p></div><span class="emblem">✧</span></div><div class="stats">${stat('Ponude u snimku',num(all.length),num(boards().length)+' prodavnica','▦')}${stat('Poruke u inboxu',inb?num(messages().length):'—',inb?'Sačuvani inbox snimak':'Čeka se početni snimak','▤')}${stat('RPC zapisi',num(state.events.length)+(eventsMore?'+':''),'Poslednji učitani zapisi','⇄')}${stat('Članovi gilda',latest('guild')?num(state.members.length):'—',latest('guild')?'Iz odgovora GetGuild':'Otvori gild u igri','♧')}</div><div class="grid"><div><div class="card"><div class="card-head"><h2>Poslednje aktivnosti</h2><button class="text-button" data-go="rpc">Sve aktivnosti ↗</button></div>${eventTable(state.events.slice(0,7))}</div></div><div><div class="card"><div class="card-head"><h2>Izvori podataka</h2>${badge('SQL')}</div><div class="card-body">${sourceRows()}</div><div class="note">Vreme pokazuje poslednji uspešno sačuvan podatak za svaki modul. Inbox, bonus energija i gild koriste sačuvane snimke iz svojih izvora. Serversko očitavanje prodavnica, inventara i TB koristi control ključ i dostupnu sesiju dok je igra ugašena.</div></div><div class="card"><div class="card-head"><h2>Kontrola akcija</h2>${badge('Pregled','gray')}</div><div class="card-body"><p class="muted">Kupovina zahteva control ključ i tvoju potvrdu cene. Sve podržane prodavnice i valute osim kristala podržavaju direktnu sesiju dok je igra ugašena. Inbox Claim je dostupan uz potvrdu; plaćeni refresh je blokiran. Crystals su blokirani.</p><button class="text-button" data-go="shipments">Pogledaj prodavnice ↗</button></div></div></div></div>`;}
function shopView(){const all=offers();if(!latest('shipments'))return `<div class="card"><div class="card-body"><button class="secondary" id="shipments-refresh" ${state.purchases.can_purchase?'':'disabled'}>Osveži ponude sa servera</button></div></div>`+empty('Čekamo listu prodavnica','Učitaj ponude sa servera uz povezanu EA sesiju i ugašenu igru.');return `<div class="card"><div class="card-head"><h2>Kupovine</h2><button class="secondary" id="shipments-refresh" ${state.purchases.can_purchase?'':'disabled'}>Osveži ponude sa servera</button>${badge(state.purchases.can_purchase?'Control pristup':'Samo pregled',state.purchases.can_purchase?'':'gray')}</div><div id="purchase-history"></div></div><div class="toolbar"><input id="offer-search" type="search" placeholder="Pretraži predmet, prodavnicu ili valutu…" aria-label="Pretraga ponuda" value="${esc(filters.search)}"><select id="shop-filter" aria-label="Prodavnica"><option value="">Sve prodavnice (${boards().length})</option>${boards().map(b=>`<option value="${esc(b.type)}" ${b.type===filters.shop?'selected':''}>${esc(shops[b.type]||b.type)}</option>`).join('')}</select><select id="currency-filter" aria-label="Valuta"><option value="">Sve valute</option>${[...new Set(all.map(i=>i.cost?.definition).filter(Boolean))].sort().map(c=>`<option value="${esc(c)}" ${c===filters.currency?'selected':''}>${esc(currencies[c]||c)}</option>`).join('')}</select><label class="filter-check"><input id="available-filter" type="checkbox" ${filters.available?'checked':''}> Samo nekupljeno</label><label class="filter-check"><input id="favorites-filter" type="checkbox" ${filters.favorites?'checked':''}> Samo favoriti</label></div>${filters.gearOffer ? `<div class="note">Gear Tracker · ${esc(filters.gearOffer.name)}
 <button type="button" class="text-button" data-clear-gear-offer>Prikaži sve predmete</button></div>` : ''}<section class="card" id="shop-cart" aria-label="Korpa"></section><p id="offer-count" class="results"></p><div class="card"><div class="table-wrap"><table><thead><tr><th>PREDMET / PRODAVNICA</th><th>KOLIČINA</th><th>CENA</th><th>U INVENTARU</th><th>OSVEŽAVANJE</th><th>STANJE</th><th></th></tr></thead><tbody id="offer-rows"></tbody></table></div><div id="shop-pages" class="paginator"></div></div><p class="tiny">Cene i dostupnost su iz sačuvanog snimka. Vreme osvežavanja je serverski timestamp prikazan u lokalnoj zoni. Kupovina je moguća samo nakon provere i tvoje posebne potvrde.</p>`;}
let shopAccount = '';
let favorites = new Set();
const shopCart = new Map();

function resetShopPlan(){
 shopAccount = '';
 favorites.clear();
 shopCart.clear();
 filters.favorites = false;
}

function loadShopPlan(){
 const snapshot = latest('shipments');
 const account = snapshot?.account_id || snapshot?.source_id || '';
 if (account === shopAccount) return;
 resetShopPlan();
 shopAccount = account;
 try { favorites = loadFavorites(localStorage, account); } catch {}
}

function renderCart(all){
 const {rows, totals} = cartSummary(shopCart, all);
 const cost = Array.from(totals, ([currency, value]) => num(value)+' '+(currencies[currency]||currency));
 $('#shop-cart').innerHTML = `<div class="card-head"><h2>Korpa</h2><span role="status">${esc(cost.join(' · ')||'—')}</span></div>` +
  (rows.length ? `<div class="purchase-history">${rows.map(({key, saved, offer}) => `
   <div class="purchase-row">
    <div><strong>${esc(offerName(saved))}</strong><small>${esc(shops[saved.shop]||saved.shop)} ·
     ${offer ? esc(num(fixedPrice(offer))+' '+(currencies[offer.cost.definition]||offer.cost.definition)) : 'Ponuda se promenila ili je istekla'}</small></div>
    <div class="shop-actions">${offer && canBuy(offer) ? `<button class="secondary" data-buy="${offer.ordinal}">Proveri cenu</button>` : ''}
     <button class="text-button" data-cart-remove="${esc(key)}" aria-label="${esc('Ukloni iz korpe: '+offerName(saved))}">Ukloni</button></div>
   </div>`).join('')}</div>` : '<div class="note">Korpa je prazna.</div>');
}

function offerActions(offer){
 const name = offerName(offer);
 const favorite = favorites.has(favoriteKey(offer));
 const inCart = shopCart.has(cartKey(offer));
 return `<div class="shop-actions">
  ${offer.reward?.definition ? `<button class="secondary" data-favorite="${offer.ordinal}" aria-label="${esc('Favorit: '+name)}" aria-pressed="${favorite}">${favorite?'★':'☆'}</button>` : ''}
  ${inCart || canAddToCart(offer) ? `<button class="secondary" data-cart-add="${offer.ordinal}" aria-pressed="${inCart}" aria-label="${esc('U korpi: '+name)}">${inCart?'U korpi':'+ Korpa'}</button>` : ''}
  ${canBuy(offer) ? `<button class="secondary buy-button" data-buy="${offer.ordinal}">${directBuy(offer)&&!liveBridge(offer.source_id)?'Direktno · proveri cenu':'Proveri cenu'} ↗</button>` : ''}
 </div>`;
}

function renderOffers(){
 loadShopPlan();
 const all = displayOffers();
 const candidates = filters.gearOffer ? availableGearOffers(all).get(filters.gearOffer.key) || [] : all;
 const rows = candidates.filter(i=>
  (!filters.shop || i.shop===filters.shop) &&
  (!filters.currency || i.cost?.definition===filters.currency) &&
  (!filters.available || !i.purchased) &&
  (!filters.favorites || favorites.has(favoriteKey(i))) &&
  matchesSearch(filters.search, offerName(i), i.reward?.definition, i.itemId, shops[i.shop], i.shop, currencies[i.cost?.definition], i.cost?.definition)
 );
 const pages = Math.max(1, Math.ceil(rows.length/40));
 shopPage = Math.min(shopPage, pages-1);
 $('#favorites-filter').checked = filters.favorites;
 $('#offer-count').textContent=num(rows.length)+' ponuda · Modovi: samo 5★ + Speed sekundarni · '+num(offers().filter(i=>isMod(i)&&!goodMod(i)).length)+' skrivenih/nepotvrđenih · Snimak: '+time(latest('shipments')?.payload?.observedAt||latest('shipments')?.observed_at);
 $('#offer-rows').innerHTML=rows.slice(shopPage*40,(shopPage+1)*40).map(i=>`<tr><td><strong>${esc(offerName(i))}</strong><span class="shop-name">${esc(shops[i.shop]||i.shop)} ${isMod(i)?esc(i.reward.definition)+' · ':''}<span class="shop-id">· ${esc(i.itemId)}</span></span></td><td>${esc(num(i.reward?.minQuantity))}</td><td><strong class="${i.cost?.definition==='PREMIUM'?'highlight':''}">${esc(num(i.cost?.minQuantity))}</strong> ${esc(currencies[i.cost?.definition]||i.cost?.definition)} ${i.cost?.definition==='PREMIUM'?badge('Crystals','danger'):''}</td><td title="${esc(inventoryStamp(i.source_id))}"><strong>${esc(ownedText(i))}</strong></td><td>${esc(Number(i.refresh)>0?time(Number(i.refresh)*1000):'—')}</td><td>${badge(i.purchased?'Kupljeno':'U ponudi',i.purchased?'gray':'')}</td><td>${offerActions(i)}</td></tr>`).join('')||'<tr><td colspan="7">Nema ponuda za odabrane filtere.</td></tr>';
 $('#shop-pages').innerHTML=`<button class="secondary" data-page="-1" ${shopPage===0?'disabled':''}>← Prethodna</button><span>${shopPage+1} / ${pages}</span><button class="secondary" data-page="1" ${shopPage>=pages-1?'disabled':''}>Sledeća →</button>`;
 renderCart(all);
}

document.addEventListener('click', e=>{
 const button = e.target.closest('[data-gear-offer], [data-clear-gear-offer]');
 if (!button) return;
 const {gearOffer, gearShop, gearName} = button.dataset;
 const fromTracker = gearOffer !== undefined;
 filters.gearOffer = fromTracker ? {key:gearOffer, name:gearName} : null;
 filters.shop = fromTracker ? gearShop : '';
 filters.currency = '';
 filters.search = '';
 filters.available = true;
 filters.favorites = false;
 shopPage = 0;
 view = 'shipments';
 render();
 $('#offer-search')?.focus();
});

document.addEventListener('click', e=>{
 const button = e.target.closest('[data-favorite], [data-cart-add], [data-cart-remove]');
 const fromPlanning = view === 'planning' && button?.dataset.cartAdd !== undefined;
 if (!button || (view !== 'shipments' && !fromPlanning)) return;
 loadShopPlan();
 const {favorite, cartAdd, cartRemove} = button.dataset;
 if (cartRemove !== undefined) {
  shopCart.delete(cartRemove);
 } else {
  const offer = displayOffers().find(i=>i.ordinal===Number(favorite ?? cartAdd));
  if (!offer) return;
  if (favorite !== undefined) {
   const key = favoriteKey(offer);
   if (!favorites.delete(key)) favorites.add(key);
   try { if (shopAccount) localStorage.setItem('bots.shop.favorites.'+shopAccount, JSON.stringify([...favorites])); } catch {}
  } else {
   const key = cartKey(offer);
   if (!shopCart.delete(key) && canAddToCart(offer)) shopCart.set(key, offer);
  }
 }
 if (fromPlanning) {
  const scrollLeft = $('#gear-tracker-table')?.scrollLeft ?? 0;
  render();
  $('#gear-tracker-table').scrollLeft = scrollLeft;
  $(`[data-cart-add="${cartAdd}"]`)?.focus({preventScroll:true});
  return;
 }
 renderOffers();
 if (cartRemove === undefined) {
  $(favorite !== undefined ? `[data-favorite="${favorite}"]` : `[data-cart-add="${cartAdd}"]`)?.focus();
 }
});
function energyTime(r,key){const raw=r[key];if(!raw)return '—';return r.TimeKind==='Utc'?time(raw.replace(' ','T')+'Z'):raw+' (zona nije potvrđena)';}
function inboxView(){const snap=latest('inbox');return `${maintenanceMarkup()}<div class="card"><div class="card-head"><h2>Automatsko preuzimanje kroz igru</h2><label class="filter-check"><input id="inbox-auto" type="checkbox" ${state.purchases.inbox_auto?.enabled?'checked':''} ${!state.purchases.can_purchase?'disabled':''}> Podržane inbox nagrade</label></div><div class="note">${state.purchases.inbox_auto?.enabled?'Uključeno':'Isključeno'} · Preuzimaju se samo mapirane nagrade sa potvrđenim prilozima. Potrebni su pokrenuta igra i bridge. Posebne poruke i nejasni ishodi se ne ponavljaju. Kupovine i dalje traže tvoju potvrdu.</div></div><div class="card"><div class="card-head"><h2>Poruke u inboxu</h2>${badge(snap?num(messages().length)+' poruka':'Čeka se','gray')}</div>${!snap?empty('Inbox još nije snimljen','Potreban je odgovor GetInitialData nakon pokretanja igre.'):!messages().length?empty('Inbox je prazan','U poslednjem snimku nema poruka. Novi podaci stižu kroz inspector ili satni servis.'):messages().map((m,i)=>`<div class="message"><h3>${esc(m.subjectKey||m.SubjectKey||m.type||'Poruka '+(i+1))}</h3><p>${esc(m.type)} · ${(m.attachments||[]).length} priloga</p><button class="detail-button" data-message="${i}">Pregled priloga ↗</button> ${state.purchases.can_purchase&&liveBridge(snap.source_id)&&supportedInbox(m)?`<button class="secondary" data-inbox-claim="${i}">Proveri Claim ↗</button>`:'<small>Claim nije dostupan za ovaj tip poruke ili bez povezanog control pristupa.</small>'}</div>`).join('')}<div class="note">Inbox snimljen: ${esc(time(snap?.payload?.observedAt||snap?.observed_at))}. Ručno preuzimanje preko igre traži proveru i potvrdu; lokalni satni servis automatski preuzima mapirane nagrade. Dismiss nije dostupan.</div></div><div class="card"><div class="card-head"><h2>Bonus energija</h2><small>Prozori iz kontrolera igre</small></div>${energy().length?`<div class="energy-grid">${energy().map(r=>`<div class="energy-card">${badge(r.Type)}<strong>+${esc(r.Amount)}</strong>${badge(r.Claimable?'Dostupno u snimku':'Nije dostupno u snimku',r.Claimable?'':'gray')}<p>Od ${esc(energyTime(r,'Start'))}<br>Do ${esc(energyTime(r,'End'))}</p></div>`).join('')}</div>`:latest('energy')?.payload?.availabilityKnown===false?empty('Provera preko servera','Satni servis šalje ClaimAllEnergyRewards. Server proverava dostupnost besplatne energije; sledeći prozor nije poznat iz ovog odgovora.'):empty('Nema zabeleženih prozora','Inspector još nema podatke o bonus energiji.')}<div class="note">Prozori su stanje u trenutku snimanja. Lokalni satni servis preuzima dostupnu besplatnu energiju dok je igra ugašena.</div></div>`;}
function rpcView(){return `<div class="toolbar"><input id="rpc-search" type="search" placeholder="Filtriraj servis ili operaciju…" aria-label="Pretraga RPC poziva" value="${esc(filters.rpc)}"></div><p class="results">${state.events.length} učitanih zapisa · od najnovijeg ka starijem</p><div class="card" id="rpc-table">${eventTable(state.events.filter(e=>(e.service+'.'+e.operation).toLowerCase().includes(filters.rpc.toLowerCase())))}</div>${eventsMore?'<button class="secondary" id="more-events">Učitaj starije zapise</button>':''}<p class="tiny">Prikaz sadrži podržane pozive koje je inspector uočio. Brzi ili odsečeni zahtevi mogu nedostajati.</p>`;}
function guildView(){return `${tbCollectionMarkup()}<div class="card"><div class="card-body" id="tb-report">${tbMarkup(state.territory||[],tbSelectedRun,tbSelectedPhase,tbAllColumns)}</div></div><div class="card"><div class="card-head"><h2>Članovi gilda</h2>${badge(state.members.length+' snimljeno','gray')}</div>${state.members.length?`<div class="table-wrap"><table><thead><tr><th>ČLAN</th><th>ULOGA</th><th>NIVO</th><th>GALAKTIČKA SNAGA</th></tr></thead><tbody>${state.members.map(m=>`<tr><td><strong>${esc(m.name)}</strong></td><td>${esc(m.role)}</td><td>${esc(m.level)}</td><td>${esc(m.galactic_power?num(m.galactic_power):'—')}</td></tr>`).join('')}</tbody></table></div>`:empty('Čekamo podatke o gildu','Otvori gild u igri da inspector uhvati odgovor GuildRpc.GetGuild.')}</div><div class="card"><div class="card-head"><h2>Zabeležene borbe</h2><small>Start / Finish zapisi</small></div>${state.battles.length?`<div class="table-wrap"><table><thead><tr><th>TIP / FAZA</th><th>ISHOD</th><th>ZAPISI</th><th>VREME</th><th></th></tr></thead><tbody>${state.battles.map(b=>`<tr><td>${esc(b.battle_type)}<span class="shop-name">${esc(b.phase)}</span></td><td>${badge(b.outcome||'—')}</td><td>${num(b.records_shown)} / ${num(b.record_count)} ${b.truncated?badge('Skraćeno','warn'):''}</td><td>${esc(time(b.observed_at))}</td><td><button class="detail-button" data-event="${esc(b.event_id)}">Detalji ↗</button></td></tr>`).join('')}</tbody></table></div>`:empty('Još nema snimljenih borbi','BattleStart i BattleFinish će se pojaviti kada ih inspector uhvati.')}<div class="note">Start i Finish prikazani su kao pojedinačni zapisi. Panel ne pretpostavlja da isti seed znači istu borbu.</div></div>`;}
function render(){freshness();$('#page-title').textContent=labels[view];$('#nav-offers').textContent=num(displayOffers().length);document.querySelectorAll('nav button').forEach(b=>b.classList.toggle('active',b.dataset.view===view));$('#content').innerHTML=({overview,roster:rosterView,planning:planning.view,shipments:shopView,inventory:inventoryView,inbox:inboxView,rpc:rpcView,guild:guildView})[view]();if(view==='shipments'&&latest('shipments')){renderOffers();renderPurchaseHistory();}if(view==='inbox')renderInboxHistory();if(view==='inventory')renderInventoryRows();if(view==='roster')renderRosterRows();}
async function showEvent(id){$('#detail-title').textContent='RPC zapis';$('#detail-body').textContent='Učitavanje…';$('#detail').showModal();const g=generation;try{const e=await api('/v1/events/'+encodeURIComponent(id));if(g!==generation)return;$('#detail-title').textContent=e.service+'.'+e.operation;$('#detail-body').textContent=JSON.stringify({operation:e.service+'.'+e.operation,observedAt:e.observed_at,receivedAt:e.received_at,revision:e.revision,metadata:e.metadata,payload:e.payload},null,2);}catch(e){if(g===generation)$('#detail-body').textContent=e.message;}}
$('#login-form').addEventListener('submit',async e=>{e.preventDefault();if(busy)return;token=$('#key').value.trim();$('#key').value='';$('#login-error').textContent='';$('#connect').disabled=true;await refresh();$('#connect').disabled=false;});
$('#key-file').addEventListener('change',async e=>{try{const file=e.target.files[0];if(!file)return;if(file.size>16384)throw Error('Fajl je prevelik. Izaberi reader.local.json.');const data=JSON.parse(await file.text());if(typeof (data.control_token||data.read_token)!=='string'||(data.control_token||data.read_token).length<32)throw Error('Fajl ne sadrži read ili control token.');$('#key').value=data.control_token||data.read_token;$('#login-form').requestSubmit();}catch(e){$('#login-error').textContent=e.message;}finally{$('#key-file').value='';}});
$('#logout').addEventListener('click',clear);$('#logout-top').addEventListener('click',clear);$('#refresh').addEventListener('click',()=>refresh('sync'));$('#close-detail').addEventListener('click',()=>{$('#detail').close();$('#detail-body').textContent='';});
document.addEventListener('click',async e=>{const b=e.target.closest('button');if(!b)return;const next=b.dataset.view||b.dataset.go;if(next){view=next;render();if(next==='guild')refresh();}if(b.dataset.page){shopPage+=Number(b.dataset.page);renderOffers();}if(b.dataset.event)showEvent(b.dataset.event);if(b.dataset.message!==undefined){$('#detail-title').textContent='Inbox poruka';$('#detail-body').textContent=JSON.stringify(messages()[Number(b.dataset.message)],null,2);$('#detail').showModal();}if(b.id==='more-events'){b.disabled=true;const g=generation;try{const rows=await api('/v1/events?limit=100&offset='+(eventOffset+100));if(g!==generation)return;eventOffset+=100;state.events.push(...rows);eventsMore=rows.length===100;render();}catch(e){$('#error').textContent=e.message;$('#error').hidden=false;}finally{b.disabled=false;}}});
document.addEventListener('input',e=>{if(e.target.id==='offer-search'){filters.search=e.target.value;shopPage=0;renderOffers();}if(e.target.id==='rpc-search'){filters.rpc=e.target.value;$('#rpc-table').innerHTML=eventTable(state.events.filter(r=>(r.service+'.'+r.operation).toLowerCase().includes(filters.rpc.toLowerCase())));}});
document.addEventListener('change',e=>{const t=e.target;if(t.id==='shop-filter')filters.shop=t.value;else if(t.id==='currency-filter')filters.currency=t.value;else if(t.id==='available-filter')filters.available=t.checked;else if(t.id==='favorites-filter')filters.favorites=t.checked;else return;shopPage=0;renderOffers();});
$('#timezone').textContent=Intl.DateTimeFormat().resolvedOptions().timeZone;
function scheduleAutoRefresh(delay=AUTO_REFRESH_MS){clearTimeout(autoRefreshTimer);autoRefreshTimer=setTimeout(autoRefresh,delay);}
function autoRefresh(){if(!token)return;const remaining=AUTO_REFRESH_MS-(Date.now()-lastRefreshAt);if(remaining>0){scheduleAutoRefresh(remaining);return;}if(!$('#auto').checked||document.hidden||busy||$('#detail').open||$('#purchase-dialog').open||(['offer-search','rpc-search','roster-search'].includes(document.activeElement?.id)||document.activeElement?.dataset?.rosterFilter)){scheduleAutoRefresh(60000);return;}scheduleAutoRefresh();refresh();}
document.addEventListener('visibilitychange',()=>{if(!document.hidden)autoRefresh();});

let activePurchase=null,purchaseBusy=false,purchaseCloseTimer=null,closeOnSuccess=null;
function closePurchase(){if(purchaseCloseTimer)clearTimeout(purchaseCloseTimer);purchaseCloseTimer=null;closeOnSuccess=null;$('#purchase-dialog').close();activePurchase=null;}
function closeSuccessfulPurchase(c){
 if(c.state!=='succeeded'||closeOnSuccess!==c.id||!$('#purchase-dialog').open||purchaseCloseTimer)return;
 const id=c.id,g=generation;
 purchaseCloseTimer=setTimeout(()=>{purchaseCloseTimer=null;if(g===generation&&activePurchase===id&&state.purchases.commands.find(c=>c.id===id)?.state==='succeeded'&&$('#purchase-dialog').open){closePurchase();refresh();}},1400);
}

const purchaseLabels={queued_prepare:'Čeka proveru u igri',preparing:'Provera cene i salda',prepared:'Spremno za tvoju potvrdu',queued_commit:'Potvrđeno · čeka slanje',sending:'Kupovina poslata · čeka rezultat',succeeded:'Transakcija uspela',failed:'Kupovina nije uspela',expired:'Potvrda je istekla',cancelled:'Kupovina otkazana',uncertain:'Ishod nije potvrđen · ne ponavljaj kupovinu'};
function liveBridge(source){return state.purchases.bridges.some(b=>b.source_id===source&&b.online&&b.purchases_enabled&&Date.now()-new Date(b.last_seen).getTime()<20000);}
function directBuy(i){const d=state.purchases.direct;return d?.available&&d.source_id===i.source_id&&(d.renewable||new Date(d.expires_at).getTime()>Date.now())&&d.currencies?.includes(i.cost?.definition)&&(!isMod(i)||goodMod(i));}
function canBuy(i){return (!isMod(i)||goodMod(i))&&state.purchases.can_purchase&&(liveBridge(i.source_id)||directBuy(i))&&!i.purchased&&i.cost?.type==='CURRENCY'&&i.cost?.definition!=='PREMIUM'&&Number(i.cost?.minQuantity)>0&&Number(i.refresh)*1000>Date.now();}
async function purchasePost(path,data={}){const r=await fetch(path,{method:'POST',headers:{Authorization:'Bearer '+token,'Content-Type':'application/json'},body:JSON.stringify(data),cache:'no-store',credentials:'omit',redirect:'error'});const d=await r.json();if(!r.ok)throw Error(typeof d.detail==='string'?d.detail:'Zahtev nije prihvaćen ('+r.status+').');return d;}
function renderPurchaseHistory(){const holder=$('#purchase-history');if(!holder)return;holder.innerHTML=`<div class="note">${state.purchases.can_purchase?'Proveri cenu odabranog predmeta, pa potvrdi kupovinu u roku od 30 sekundi.':'Za kupovine se prijavi control ključem. Postojeći read ključ i dalje omogućava samo pregled.'} ${state.purchases.bridges.some(b=>liveBridge(b.source_id))?'Igra i bridge su povezani.':state.purchases.direct?.available?'Direktna sesija · sve podržane valute osim kristala · bez igre. '+(state.purchases.direct.renewable?'Obnavlja se pre provere cene.':'Važi do '+esc(time(state.purchases.direct.expires_at))+'.'):'Direktno nije dostupno: '+esc(state.purchases.direct?.reason||'Sesija nije povezana')+'. Za kupovinu kroz igru pokreni SWGoH i bridge.'}</div>`+(state.purchases.commands.length?`<div class="purchase-history">${state.purchases.commands.filter(c=>c.expected.kind!=='inbox').slice(0,8).map(c=>`<div class="purchase-row"><div><strong>${esc(c.expected.reward)}</strong><small>${c.code?.startsWith('AUTO_GEAR_')?'Auto · ':''}${num(c.expected.quantity)} kom. · ${num(c.expected.price)} ${esc(currencies[c.expected.currency]||c.expected.currency)}</small></div><button class="text-button" data-purchase="${esc(c.id)}">${esc(purchaseLabels[c.state]||c.state)} ↗</button></div>`).join('')}</div>`:'');}
function purchaseView(){const c=state.purchases.commands.find(c=>c.id===activePurchase);if(!c)return;if(c.expected.kind==='inbox'){inboxClaimView(c);return;}const direct=c.expected.transport==='direct';const q=c.quote||c.expected;$('#purchase-title').textContent=purchaseLabels[c.state]||c.state;$('#purchase-message').textContent=c.state==='prepared'?(direct?'Direktno sa servera: proverena cena i saldo. Igra ostaje ugašena. Potvrđuješ tačno ovaj predmet i ovu potrošnju.':'Proverena cena i saldo iz igre. Potvrđuješ tačno ovaj predmet i ovu potrošnju.'):c.state==='uncertain'?'Rezultat slanja nije potvrđen. Novi pokušaji su blokirani dok igra ne potvrdi ishod. Proveri predmet i potrošnju u igri.':c.state==='failed'?'Provera ili kupovina nije uspela. Osveži ponude u igri i proveri saldo. Kod: '+c.code:c.state==='succeeded'?(direct?'Server je potvrdio kupovinu. Kupljena ponuda je uklonjena iz dostupnih artikala.':'Igra je potvrdila uspešnu kupovinu. Lista ponuda će se uskladiti sledećim prenosom.'):'Ovaj prozor prati jednu kupovinu. Zatvaranje prozora ne ponavlja zahtev.';$('#purchase-quote').innerHTML=`<div><small>Predmet</small><strong>${esc(offers().find(i=>i.itemId===q.itemId&&i.shop===q.shop)?offerName(offers().find(i=>i.itemId===q.itemId&&i.shop===q.shop)):q.reward)}</strong></div><div><small>Količina</small><strong>${num(q.quantity)}</strong></div><div><small>Potrošnja</small><strong>${num(q.price)} ${esc(currencies[q.currency]||q.currency)}</strong></div><div><small>Saldo posle kupovine</small><strong>${q.balanceAfter===undefined?'Čeka proveru':num(q.balanceAfter)}</strong></div>`;const seconds=Math.max(0,Math.floor((new Date(c.expires_at).getTime()-Date.now())/1000));$('#purchase-expiry').textContent=c.state==='prepared'?'Potvrda važi još '+seconds+' s. Trenutni saldo: '+num(q.balance):'';$('#purchase-confirm').hidden=c.state!=='prepared'||!state.purchases.can_purchase;$('#purchase-confirm').disabled=purchaseBusy||seconds<=0;$('#purchase-confirm').textContent='Potvrdi kupovinu · '+num(q.price)+' '+(currencies[q.currency]||q.currency);$('#purchase-cancel').hidden=!state.purchases.can_purchase||!['queued_prepare','preparing','prepared'].includes(c.state);$('#purchase-cancel').disabled=purchaseBusy;closeSuccessfulPurchase(c);}
async function purchaseRefresh(){if(!token)return;const g=generation;const p=await api('/v1/purchases');if(g!==generation)return;state.purchases=p;renderPurchaseHistory();renderInboxHistory();if(view==='shipments'&&latest('shipments'))renderOffers();if($('#purchase-dialog').open)purchaseView();}
function openPurchase(id){if(purchaseCloseTimer)clearTimeout(purchaseCloseTimer);purchaseCloseTimer=null;closeOnSuccess=state.purchases.commands.find(c=>c.id===id)?.state==='succeeded'?null:id;activePurchase=id;$('#purchase-error').textContent='';purchaseView();if(!$('#purchase-dialog').open)$('#purchase-dialog').showModal();}
document.addEventListener('click',async e=>{const b=e.target.closest('button');if(!b)return;if(b.dataset.purchase){openPurchase(b.dataset.purchase);return;}if(b.dataset.buy!==undefined){const i=offers().find(i=>i.ordinal===Number(b.dataset.buy));if(!i||!canBuy(i)||purchaseBusy)return;b.disabled=true;purchaseBusy=true;try{const c=await purchasePost(directBuy(i)&&!liveBridge(i.source_id)?'/v1/direct/purchases/prepare':'/v1/purchases/prepare',{request_id:crypto.randomUUID(),event_id:i.event_id,ordinal:i.ordinal});await purchaseRefresh();openPurchase(c.id);}catch(e){$('#error').textContent=e.message;$('#error').hidden=false;await purchaseRefresh().catch(()=>{});}finally{purchaseBusy=false;b.disabled=false;}}});
$('#purchase-close').addEventListener('click',closePurchase);
$('#purchase-dialog').addEventListener('cancel',()=>{if(purchaseCloseTimer)clearTimeout(purchaseCloseTimer);purchaseCloseTimer=null;closeOnSuccess=null;activePurchase=null;});
$('#purchase-confirm').addEventListener('click',async()=>{const c=state.purchases.commands.find(c=>c.id===activePurchase);if(!c||c.state!=='prepared'||purchaseBusy)return;purchaseBusy=true;purchaseView();try{await purchasePost((c.expected.transport==='direct'?'/v1/direct/purchases/':'/v1/purchases/')+c.id+'/confirm',{quote_hash:c.quote_hash,confirmed:true});await purchaseRefresh();await refresh();}catch(e){$('#purchase-error').textContent=e.message;await purchaseRefresh().catch(()=>{});}finally{purchaseBusy=false;purchaseView();}});
$('#purchase-cancel').addEventListener('click',async()=>{if(!activePurchase||purchaseBusy)return;purchaseBusy=true;try{await purchasePost('/v1/purchases/'+activePurchase+'/cancel');await purchaseRefresh();}catch(e){$('#purchase-error').textContent=e.message;}finally{purchaseBusy=false;purchaseView();}});
setInterval(()=>{if(token&&$('#purchase-dialog').open)purchaseRefresh().catch(e=>{$('#purchase-error').textContent=e.message;});},2000);
setInterval(()=>{if($('#purchase-dialog').open)purchaseView();},1000);

function renderInboxHistory(){if(view!=='inbox')return;let h=$('#inbox-history');if(!h){h=document.createElement('div');h.id='inbox-history';$('#content').prepend(h);}h.innerHTML=state.purchases.commands.filter(c=>c.expected.kind==='inbox').map(c=>`<div class="note"><button class="text-button" data-purchase="${esc(c.id)}">${c.expected.automatic?'Auto Claim':'Inbox Claim'} · ${esc(c.state==='succeeded'?'Nagrada preuzeta':c.state)} ↗</button></div>`).join('');}
function inboxClaimView(c){const q=c.quote||c.expected.preview;const seconds=Math.max(0,Math.floor((new Date(c.expires_at).getTime()-Date.now())/1000));$('#purchase-title').textContent=c.state==='succeeded'?'Nagrada preuzeta':'Inbox Claim · '+c.state;$('#purchase-message').textContent=c.state==='prepared'?'Provereni prilozi iz igre. Potvrđuješ preuzimanje jedne poruke.':c.state==='uncertain'?'Ishod nije potvrđen. Ne ponavljaj Claim; proveri inbox u igri.':'Prati se jedna inbox akcija. Kod: '+(c.code||'Čeka proveru');$('#purchase-quote').innerHTML=`<div><small>Poruka</small><strong>${esc(q.subjectKey||q.type)}</strong></div>`+q.rewards.map(r=>`<div><small>${esc(r.type)}</small><strong>${num(r.quantity)} ${esc(currencies[r.definition]||r.definition)}</strong></div>`).join('');$('#purchase-expiry').textContent=c.state==='prepared'?'Potvrda važi još '+seconds+' s.':'';$('#purchase-confirm').hidden=c.state!=='prepared'||!state.purchases.can_purchase;$('#purchase-confirm').disabled=purchaseBusy||seconds<=0;$('#purchase-confirm').textContent='Potvrdi Claim ove poruke';$('#purchase-cancel').hidden=!state.purchases.can_purchase||!['queued_prepare','preparing','prepared'].includes(c.state);$('#purchase-cancel').disabled=purchaseBusy;closeSuccessfulPurchase(c);}
document.addEventListener('click',async e=>{const b=e.target.closest('[data-inbox-claim]');if(!b||purchaseBusy)return;const snap=latest('inbox');if(!snap||!state.purchases.can_purchase)return;purchaseBusy=true;b.disabled=true;try{const c=await purchasePost('/v1/inbox/prepare',{request_id:crypto.randomUUID(),event_id:snap.event_id,ordinal:Number(b.dataset.inboxClaim)});await purchaseRefresh();openPurchase(c.id);}catch(e){$('#error').textContent=e.message;$('#error').hidden=false;}finally{purchaseBusy=false;b.disabled=false;}});

function supportedInbox(m){const t=String(m.type).replaceAll("_","");return ["RANKREWARD","RANKREWARDS","TERRITORYTOURNAMENTDAILYRANKREWARD"].includes(t)||({TERRITORYTOURNAMENTMATCHREWARD:"TERRITORYTOURNAMENT_REWARD_NO_CHANGE_FIRST_SUBJECT_KEY",PARAMETERIZED:"RAID_REWARD_SUBJECT_KEY",GUILDRANKEDREWARD:"GUILD_CHALLENGE_REWARD_SUBJECT_KEY",TERRITORYWARCOMPLETEREWARD:"TERRITORY_WAR_SECOND_PLACE_SUBJECT_KEY"})[t]===m.subjectKey&&typeof m.subjectKey==="string";}

const inventoryTypes={CURRENCY:'Valute',MATERIAL:'Materijali i fragmenti',EQUIPMENT:'Oprema',UNIT:'Jedinice',STATMOD:'Modovi'};
let inventoryPage=0,inventorySearch='',inventoryType='';
function inventorySnap(source){return state.snapshots.find(s=>s.topic==='inventory'&&(!source||s.source_id===source));}
function inventoryStamp(source){const s=inventorySnap(source);return s?'Inventar očitan: '+time(s.payload.observedAt||s.observed_at)+(s.payload.needsRefresh?' · Potrebno novo očitavanje':''):'Inventar nije očitan';}
function resourceKey(kind,definition){kind=String(kind||'').replaceAll('_','');definition=String(definition||'');if(kind==='STATMOD')definition=definition.split(':STATMOD_')[0];if(kind==='UNIT')definition=definition.split(':')[0];return kind+'|'+definition;}
function ownedText(i){const s=inventorySnap(i.source_id),p=s?.payload,kind=String(i.reward?.type||'').replaceAll('_','');if(!p?.available||!p.completeTypes?.includes(kind))return '—';const key=resourceKey(kind,i.reward?.definition),row=p.items?.find(r=>resourceKey(r.type,r.definition)===key);const quantity=row?.quantity||'0';return (p.needsRefresh?'~ ':'')+inventoryNumber(quantity);}
function inventoryNumber(q){try{return new Intl.NumberFormat('sr-Latn').format(BigInt(q));}catch{return '—';}}
function resourceName(r){if(r.type==='CURRENCY')return currencies[r.definition]||r.definition;if(r.type==='MATERIAL'&&r.definition.startsWith('unitshard_'))return 'Fragmenti · '+r.definition.slice(10);return r.definition;}
function inventoryView(){const s=inventorySnap(),p=s?.payload;return `<div class="card"><div class="card-head"><h2>Resursi naloga</h2><button class="secondary" id="inventory-refresh" ${!state.purchases.can_purchase||!state.purchases.direct?.available?'disabled':''}>Osveži inventar sa servera</button></div><div class="note">${p?esc(inventoryStamp()):'Inventar još nije očitan. Za prvo očitavanje koristi povezanu direktnu sesiju ili pokreni igru sa inspectorom 0.26.0.'} Količine su stanje iz snimka. Oprema i materijali prikazuju raspoložive zalihe; jedinice i modovi su grupisani po definiciji, a modovi uključuju opremljene i neopremljene.</div></div><div class="toolbar"><input id="inventory-search" type="search" aria-label="Pretraga inventara" placeholder="Pretraži resurs ili definiciju…" value="${esc(inventorySearch)}"><select id="inventory-type" aria-label="Kategorija inventara"><option value="">Sve kategorije</option>${Object.entries(inventoryTypes).map(([k,v])=>`<option value="${k}" ${inventoryType===k?'selected':''}>${v}</option>`).join('')}</select></div><p id="inventory-count" class="results"></p><div class="card"><div class="table-wrap"><table><thead><tr><th>RESURS / DEFINICIJA</th><th>KATEGORIJA</th><th>KOLIČINA</th><th>BONUS</th></tr></thead><tbody id="inventory-rows"></tbody></table></div><div id="inventory-pages" class="paginator"></div></div><p class="tiny">Isti resursi povezani su sa kolonom „U inventaru“ u prodavnicama. Crtica znači da taj tip resursa nije očitan; nula je prikazana samo za potpuno očitanu kategoriju.</p>`;}
function renderInventoryRows(){const p=inventorySnap()?.payload;const rows=(p?.items||[]).filter(r=>(!inventoryType||r.type===inventoryType)&&(!inventorySearch||(r.definition+' '+resourceName(r)).toLowerCase().includes(inventorySearch.toLowerCase())));const pages=Math.max(1,Math.ceil(rows.length/50));inventoryPage=Math.min(inventoryPage,pages-1);$('#inventory-count').textContent=num(rows.length)+' resursa'+(p?.needsRefresh?' · Potrebno osvežavanje':'');$('#inventory-rows').innerHTML=rows.slice(inventoryPage*50,(inventoryPage+1)*50).map(r=>`<tr><td><strong>${esc(resourceName(r))}</strong><span class="shop-name">${esc(r.definition)}</span></td><td>${esc(inventoryTypes[r.type]||r.type)}</td><td><strong>${esc(inventoryNumber(r.quantity))}</strong></td><td>${esc(inventoryNumber(r.bonus||'0'))}</td></tr>`).join('')||'<tr><td colspan="4">Nema očitanih resursa za ovaj filter.</td></tr>';$('#inventory-pages').innerHTML=`<button class="secondary" data-inventory-page="-1" ${inventoryPage===0?'disabled':''}>← Prethodna</button><span>${inventoryPage+1} / ${pages}</span><button class="secondary" data-inventory-page="1" ${inventoryPage>=pages-1?'disabled':''}>Sledeća →</button>`;}
document.addEventListener('input',e=>{if(e.target.id==='inventory-search'){inventorySearch=e.target.value;inventoryPage=0;renderInventoryRows();}});
document.addEventListener('change',e=>{if(e.target.id==='inventory-type'){inventoryType=e.target.value;inventoryPage=0;renderInventoryRows();}});
document.addEventListener('click', e=>{const b=e.target.closest('button');if(!b)return;if(b.dataset.inventoryPage){inventoryPage+=Number(b.dataset.inventoryPage);renderInventoryRows();}if(b.id==='inventory-refresh') refresh('inventory');});

document.addEventListener('change',async e=>{if(e.target.id!=='inbox-auto')return;const input=e.target;input.disabled=true;try{await purchasePost('/v1/inbox/automation',{enabled:input.checked});await refresh();}catch(e){input.checked=!input.checked;$('#error').textContent=e.message;$('#error').hidden=false;}finally{input.disabled=!state.purchases.can_purchase;}});

const tbOpenMembers=new Set();
let tbDeployAscending=false;
function tbRunLabel(p){const name=p.definition==='t05D'?'Rise of the Empire':p.definition;let start=p.battleStart,estimated=false;if(!start&&p.phaseEnd&&p.phase){start=Number(p.phaseEnd)-Number(p.phase)*86400000;estimated=true}const date=start?new Date(Number(start)):null;return name+' · početak: '+(date&&!Number.isNaN(date.getTime())?date.toLocaleDateString('sr-Latn')+(estimated?' (procena)':''):'nije zabeležen')+' · '+p.battleKey.slice(0,8)}
function tbSortedRows(rows){return [...rows].sort((a,b)=>{const av=a.deployedGP,bv=b.deployedGP;if(av==null)return bv==null?0:(tbDeployAscending?-1:1);if(bv==null)return tbDeployAscending?1:-1;const x=BigInt(av),y=BigInt(bv);return (x<y?-1:x>y?1:0)*(tbDeployAscending?1:-1)})}
function tbEsc(x){return String(x??'').replace(/[&<>"']/g,c=>({'&':'&amp;','<':'&lt;','>':'&gt;','"':'&quot;',"'":'&#39;'}[c]))}
function tbNum(x){try{return x===null||x===undefined?'—':new Intl.NumberFormat('sr-Latn').format(BigInt(x))}catch{return '—'}}
function tbBool(x){return x===true?'Da':x===false?'Ne':'—'}
function tbMarkup(records,runKey,phase,all){
 const runs=[...new Map(records.map(r=>[r.payload.battleKey,{key:r.payload.battleKey,definition:r.payload.definition,label:tbRunLabel(r.payload)}])).values()];
 if(!runs.length)return '<p class="hint">Još nema TB snimka. Otvori gild i TB statistike u igri.</p>';
 runs.sort((a,b)=>{const start=k=>Math.max(0,...records.filter(r=>r.payload.battleKey===k).map(r=>Number(r.payload.battleStart)||Number(r.payload.phaseEnd)-r.payload.phase*86400000||0));return start(b.key)-start(a.key)||b.key.localeCompare(a.key)});
 const key=runs.some(r=>r.key===runKey)?runKey:runs[0].key;
 const selected=records.filter(r=>r.payload.battleKey===key);const active=phase||Math.max(...selected.map(r=>r.payload.phase));
 const p=selected.find(r=>r.payload.phase===active)?.payload;const phases=Array.from({length:6},(_,i)=>i+1);
 const states={live:'U toku',final:'Završni odgovor',closed_last_seen:'Zatvorena · poslednji snimak'};
 let html='<h2>Territory Battle · učinak članova</h2><label>TB događaj <select id="tb-run">'+runs.map(r=>'<option value="'+tbEsc(r.key)+'" '+(key===r.key?'selected':'')+'>'+tbEsc(r.label)+'</option>').join('')+'</select></label><div class="toolbar">'+phases.map(n=>{let rec=selected.find(r=>r.payload.phase===n)?.payload;return '<button data-tb-phase="'+n+'" '+(active===n?'class="chosen active"':'')+'>Faza '+n+' · '+(rec?tbEsc(states[rec.state]||rec.state):'Nema snimka')+'</button>'}).join('')+'</div>';
 if(!p)return html+'<p class="hint">Za ovu fazu nema sačuvanog odgovora. Buduće faze se ne popunjavaju nulama.</p>';
 html+='<p><strong>'+tbEsc(tbRunLabel(p))+'</strong></p><p>'+tbEsc(states[p.state]||p.state)+' · Statistike: '+tbEsc(p.statsObservedAt?new Date(p.statsObservedAt).toLocaleString():'nisu očitane')+' · '+p.rows.length+' članova</p><label><input type="checkbox" id="tb-all" '+(all?'checked':'')+'> Sve statističke kolone faze ('+p.columns.length+')</label>';
 if(p.truncated)html+='<p class="error">Odgovor je skraćen. Nedostajuće vrednosti nisu nule.</p>';
 const columns=all?['deployedGP',...p.columns]:['deployedGP','undeployedGP','territoryPoints','waves','combatAttempts','donatedUnits','played','deployed','donated'];
 const labels={territoryPoints:'Territory points',deployedGP:'Deployed GP',undeployedGP:'Undeployed GP*',waves:'Talasi',combatAttempts:'Borbeni pokušaji',donatedUnits:'Donirane jedinice',played:'Igrao misiju',deployed:'Rasporedio GP',donated:'Donirao'};
 html+='<div class="table-wrap" data-tb-scroll style="overflow:auto"><table><thead><tr><th>Član</th>'+columns.map(c=>'<th'+(c==='deployedGP'?' aria-sort="'+(tbDeployAscending?'ascending':'descending')+'"':'')+'>'+(c==='deployedGP'?'<button class="text-button" data-tb-sort="deployedGP">Deployed GP '+(tbDeployAscending?'↑':'↓')+'</button>':tbEsc(labels[c]||c))+'</th>').join('')+'<th>Svi podaci / misije</th></tr></thead><tbody>';
 for(const [rank,row] of tbSortedRows(p.rows).entries()){html+='<tr><td><strong>'+String(rank+1).padStart(2,'0')+' · '+tbEsc(row.name||'Član bez imena')+'</strong></td>'+columns.map(c=>'<td>'+tbEsc(['played','deployed','donated'].includes(c)?tbBool(row[c]):tbNum(all&&c!=='deployedGP'?row.values[c]:row[c]))+'</td>').join('');
 html+='<td><details data-tb-member="'+tbEsc(row.memberKey)+'" '+(tbOpenMembers.has(row.memberKey)?'open':'')+'><summary>Statistike i statusi ('+Object.keys(row.values).length+')</summary><p>GP u snimku: '+tbNum(row.galacticPower)+'</p><table><tr><th>Misija / zona</th><th>Server rezultat</th><th>Pokušano</th><th>Pređeno</th></tr>'+row.missions.map(m=>'<tr><td>'+tbEsc(m.zone)+'</td><td>'+tbEsc(m.result)+'</td><td>'+tbBool(m.attempted)+'</td><td>'+tbBool(m.completed)+'</td></tr>').join('')+'</table><table>'+p.columns.map(c=>'<tr><td>'+tbEsc(c)+'</td><td>'+tbNum(row.values[c])+'</td></tr>').join('')+'</table></details></td></tr>';}
 return html+'</tbody></table></div><p class="hint">— znači da podatak nije dostupan. Pređeno/Ne koristi eksplicitni rezultat specijalne misije; broj talasa ne dokazuje da je svaka borba završena. *Undeployed GP je izveden iz GP-a sačuvanog uz ovu fazu i deployed GP-a; može odstupati od zaključanog TB rostera. Završni odgovor označava istorijske podatke dobijene u sledećoj fazi ili rezultatu TB-a. Ako je kraj propušten, ostaje oznaka poslednjeg snimka.</p>';
}
document.addEventListener('toggle',e=>{const key=e.target?.dataset?.tbMember;if(key){if(e.target.open)tbOpenMembers.add(key);else tbOpenMembers.delete(key)}},true);

let tbSelectedRun='',tbSelectedPhase=0,tbAllColumns=false;
document.addEventListener('click',e=>{const b=e.target.closest('[data-tb-phase]');if(b){tbSelectedPhase=Number(b.dataset.tbPhase);render();}});
document.addEventListener('change',e=>{if(e.target.id==='tb-run'){tbSelectedRun=e.target.value;tbSelectedPhase=0;render();}if(e.target.id==='tb-all'){tbAllColumns=e.target.checked;render();}});



// Keep the TB horizontal scrollbar reachable while its table is on screen.
(()=>{
 const bar=document.createElement('div');bar.className='tb-bottom-scroll';bar.hidden=true;
 bar.setAttribute('role','region');bar.setAttribute('aria-label','Horizontalno pomeranje TB tabele');bar.tabIndex=0;
 const track=document.createElement('div');bar.append(track);document.body.append(bar);
 let table=null,frame=0,savedLeft=0;
 const observer=new ResizeObserver(schedule);
 function schedule(){if(!frame)frame=requestAnimationFrame(update)}
 function update(){
  frame=0;const next=document.querySelector('[data-tb-scroll]');
  if(next!==table){if(table){savedLeft=table.scrollLeft;table.removeEventListener('scroll',fromTable);observer.disconnect()}table=next;if(table){table.scrollLeft=savedLeft;table.addEventListener('scroll',fromTable,{passive:true});observer.observe(table);observer.observe(table.firstElementChild)}}
  if(!table){bar.hidden=true;return}
  const r=table.getBoundingClientRect(),width=Math.min(r.right,document.documentElement.clientWidth)-Math.max(0,r.left);
  bar.hidden=!(r.top<innerHeight-28&&r.bottom>28&&width>0&&table.scrollWidth>table.clientWidth+1);
  if(bar.hidden)return;
  bar.style.left=Math.max(0,r.left)+'px';bar.style.width=width+'px';track.style.width=(table.scrollWidth-table.clientWidth+width)+'px';bar.scrollLeft=table.scrollLeft;
 }
 function fromTable(){savedLeft=table.scrollLeft;bar.scrollLeft=savedLeft}
 bar.addEventListener('scroll',()=>{if(table&&Math.abs(table.scrollLeft-bar.scrollLeft)>1){table.scrollLeft=bar.scrollLeft;savedLeft=table.scrollLeft}},{passive:true});
 new MutationObserver(schedule).observe(document.querySelector('main')||document.body,{childList:true,subtree:true});
 addEventListener('scroll',schedule,{passive:true,capture:true});addEventListener('resize',schedule);schedule();
})();

document.addEventListener('click',e=>{if(e.target.closest('[data-tb-sort]')){tbDeployAscending=!tbDeployAscending;render();}});

function tbCollectionMarkup(){const c=state.territoryCollection||{};const names={ok:'Uspešno',ready:'Spremno',running:'Prikupljanje je u toku',disabled:'Isključeno',not_configured:'Nije podešeno',session_rejected:'Sesija je odbijena · potrebna nova prijava',session_unavailable:'Sesija je istekla ili nije dostupna',failed:'Poslednje očitavanje nije uspelo',waiting_for_game_or_transaction:'Čeka ugašenu igru / završetak transakcije'};return '<div class="card"><div class="card-body"><h2>Serversko TB očitavanje</h2><button class="secondary" id="tb-server-read" '+(state.purchases.can_purchase?'':'disabled')+'>Učitaj TB sa servera</button><p>'+esc(names[c.state]||'Nije podešeno')+' · '+(c.enabled?'Uključeno':'Isključeno')+'</p><p>Poslednje uspešno: '+esc(time(c.last_success))+' · Automatski raspored: '+(c.enabled?'jednom na sat':'isključen')+'</p><small>Direktno očitavanje zahteva ugašenu igru. Sesija se obnavlja po potrebi. Ako EA zatraži PIN, <a href="/ea-login">otvori stranicu za EA prijavu</a>. Čuvani rezultati ostaju dostupni.</small></div></div>'}

document.addEventListener('click', e=>{if(e.target.id==='tb-server-read') refresh('territory');});

function maintenanceMarkup(){const r=state.maintenance||{},p=r.payload||{};const names={ok:'Uspešno',running:'U toku',failed:'Nije uspelo',uncertain:'Ishod nije potvrđen · Claim se ne ponavlja',session_unavailable:'Potrebna nova sesija',not_run:'Još nije pokrenuto'};return '<div class="card"><div class="card-body"><h2>Satni servis na računaru</h2><p>'+esc(names[p.state]||p.state||'Još nije pokrenuto')+' · '+esc(time(r.received_at))+'</p><p>Inbox preuzeto: '+num(p.inbox?.claimed||0)+' · Preskočeno: '+num(p.inbox?.skipped||0)+' · Energy: '+esc(p.energy?.bonus_changed?'Preuzeta nova energija':p.energy?.state||'Nema novog rezultata')+'</p><small>Računar pokreće osvežavanje jednom na sat i pri paljenju. Igra mora biti ugašena; sesija mora važiti. Kupovine i trošenje valuta nisu uključeni.</small></div></div>'}

document.addEventListener('click', e=>{if(e.target.id==='shipments-refresh') refresh('shipments');});

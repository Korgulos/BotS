const test = require('node:test');
const assert = require('node:assert/strict');
const planning = import('../swgoh_cloud/panel/planning.mjs');

const equipment = (id, quantity = 1) => ({type:'EQUIPMENT', id, quantity});
const material = (id, quantity = 1) => ({type:'MATERIAL', id, quantity});
const inventory = items => ({
 available:true,
 completeTypes:['EQUIPMENT', 'MATERIAL'],
 items: items.map(({type, id, quantity}) => ({type, definition:id, quantity:String(quantity)})),
});

test('highest goal wins per unit and partially known tiers do not enter the total', async () => {
 const {gearTargets, gearDemand} = await planning;
 const targets = gearTargets({gear:{VADER:12, HAN:10}, journeys:['jkl'], teams:[]});
 assert.equal(targets.get('VADER'), 13);
 const catalog = {units:{
  VADER:{gear:11, tiers:[{gear:11,equipment:['plate']},{gear:12,equipment:['plate']}]},
  HAN:{gear:8, tiers:[{gear:8,equipment:['plate']}]},
 }};
 const {demand, goals} = gearDemand(catalog, new Map([['VADER', targets.get('VADER')], ['HAN', 10]]));
 assert.deepEqual([...demand], [['EQUIPMENT:plate', 2n]]);
 assert.equal(goals.find(goal => goal.id === 'HAN').complete, false);
});

test('one supply of shared salvage covers all goals and completed gear consumes no salvage', async () => {
 const {allocateGear} = await planning;
 const catalog = {equipment:{
  a:{name:'First piece',output:1,ingredients:[material('salvage', 3)]},
  b:{name:'Second piece',output:1,ingredients:[material('salvage', 5)]},
 }};
 const plan = allocateGear(catalog, inventory([equipment('a'),material('salvage', 4)]),
  new Map([['EQUIPMENT:a', 2n],['EQUIPMENT:b', 1n]]));
 const rows = new Map(plan.rows.map(row => [row.key, row]));
 assert.equal(rows.get('EQUIPMENT:a').crafts, 1n);
 assert.equal(rows.get('MATERIAL:salvage').required, 8n);
 assert.equal(rows.get('MATERIAL:salvage').used, 4n);
 assert.equal(rows.get('MATERIAL:salvage').shortage, 4n);
});

test('nested gear uses stock before expanding recipes and rounds a shared batch once', async () => {
 const {allocateGear} = await planning;
 const catalog = {equipment:{
  parent:{output:1,ingredients:[equipment('part')]},
  part:{output:2,ingredients:[material('salvage', 5)]},
 }};
 const plan = allocateGear(catalog, inventory([equipment('part')]),
  new Map([['EQUIPMENT:part', 2n],['EQUIPMENT:parent', 1n]]));
 const rows = new Map(plan.rows.map(row => [row.key, row]));
 assert.equal(rows.get('EQUIPMENT:part').required, 3n);
 assert.equal(rows.get('EQUIPMENT:part').crafts, 1n);
 assert.equal(rows.get('MATERIAL:salvage').shortage, 5n);
});

test('a missing or incomplete inventory cannot produce a confirmed shortage', async () => {
 const {allocateGear} = await planning;
 for (const data of [null, {available:true,completeTypes:['MATERIAL'],items:[]}]) {
  const plan = allocateGear({equipment:{}}, data, new Map([['EQUIPMENT:piece', 2n]]));
  assert.equal(plan.ready, false);
  assert.equal(plan.rows[0].required, 2n);
  assert.equal(plan.rows[0].shortage, null);
 }
});

test('Journey distinguishes unowned units, unmet relics and eligible capital ships', async () => {
 const {journeyProgress, journeyCatalog} = await planning;
 const goal = journeyCatalog.find(item => item.id === 'jkl');
 const roster = {available:true,units:[
  {id:'VADER',kind:'character',stars:7,gear:13,relic:2},
  {id:'capital',kind:'ship',stars:7,categories:[{id:'role_capital'}]},
  {id:'other',kind:'ship',stars:7,categories:[{id:'attacker'}]},
 ]};
 const progress = journeyProgress(roster, goal);
 assert.equal(journeyProgress(null, goal), null);
 assert.deepEqual(progress.find(row => row.requirement.id === 'VADER').missing, ['Relic 2/3']);
 assert.deepEqual(progress.find(row => row.requirement.id === 'WAMPA').missing, ['Jedinica nije u rosteru']);
 assert.equal(progress.find(row => row.requirement.category).unit?.id, 'capital');
});

test('plans preserve squad and fleet order and are isolated by account keys', async () => {
 const {loadPlan, savePlan} = await planning;
 const values = new Map();
 const storage = {getItem:key => values.get(key), setItem:(key,value) => values.set(key,value)};
 const plan = {gear:{VADER:13},teams:[
  {id:'gac',mode:'GAC',kind:'character',units:['VADER','PALPATINE']},
  {id:'tb',mode:'TB',kind:'ship',units:['capital','ship']},
 ],journeys:['jkl']};
 savePlan(storage, 'first', plan);
 assert.deepEqual(loadPlan(storage, 'first'), plan);
 assert.deepEqual(loadPlan(storage, 'second'), {gear:{},teams:[],journeys:[]});
});

test('panel saves squads and fleets, plans gear for a team, and tracks a Journey', async () => {
 const {planningPanel} = await import('../swgoh_cloud/panel/planning-panel.mjs');
 const {loadPlan} = await planning;
 const originalDocument = Object.getOwnPropertyDescriptor(globalThis, 'document');
 const originalStorage = Object.getOwnPropertyDescriptor(globalThis, 'localStorage');
 const listeners = new Map();
 const values = new Map();
 Object.defineProperty(globalThis, 'document', {configurable:true, value:{addEventListener:(name, cb) => listeners.set(name, cb)}});
 Object.defineProperty(globalThis, 'localStorage', {configurable:true,
  value:{getItem:key => values.get(key), setItem:(key,value) => values.set(key,value)}});
 try {
  const roster = [{id:'VADER', name:'Darth Vader', kind:'character', stars:7, gear:12, relic:0},
   {id:'CAPITALEXECUTOR', name:'Executor', kind:'ship', stars:7, categories:[{id:'role_capital'}]}];
  let stock = inventory([equipment('plate', 1)]);
  let shop = null;
  let cartRows = [];
  let gearStock = new Map();
  let html = '';
  const panel = planningPanel({
   snapshots:() => [
    {account_id:'test',topic:'roster',payload:{available:true,units:roster}},
    {account_id:'test',topic:'gear',payload:{available:true,units:{VADER:{gear:12,tiers:[{gear:12,equipment:['plate']}]}},
     equipment:{plate:{name:'Armor plate',ingredients:[material('salvage', 3)],output:1}}}},
    {account_id:'test',topic:'inventory',payload:stock},
   ],
   rerender:() => { html = panel.view(); },
   shopCatalog:() => shop,
   cart:() => ({rows:cartRows, gearStock}),
   shopLabel:id => id === 'SHIPMENTSHARD' ? 'Shard Shop' : id,
   currencyLabel:id => id === 'SHARD_CURRENCY' ? 'Shard tokeni' : id,
  });
  const form = (id, values) => ({id,elements:Object.fromEntries(Object.entries(values).map(([key,value]) => [key,{value}]))});
  const click = (key, value, form) => listeners.get('click')({target:{closest:()=>({dataset:{[key]:value},form})}});
  const submit = target => listeners.get('submit')({target,preventDefault() {}});
  html = panel.view();
  const squad = form('team-plan',{name:'Empire',mode:'GAC',member:'VADER'});
  click('planAddUnit','',squad);
  submit(squad);
  const fleet = form('team-plan',{name:'Bounty Fleet',mode:'TB',member:'CAPITALEXECUTOR'});
  listeners.get('change')({target:{form:fleet,name:'kind',value:'ship'}});
  click('planAddUnit','',fleet);
  submit(fleet);
  const [team, savedFleet] = loadPlan(localStorage, 'test').teams;
  assert.deepEqual(team.units,['VADER']);
  assert.deepEqual(savedFleet.units,['CAPITALEXECUTOR']);
  submit(form('gear-goal',{target:'team:'+team.id,gear:'13'}));
  click('planJourney','jkl');
  assert.equal(loadPlan(localStorage, 'test').gear.VADER,13);
  assert.deepEqual(loadPlan(localStorage, 'test').journeys,['jkl']);
  assert.match(html,/Empire/);
  assert.match(html,/Bounty Fleet/);
  assert.match(html,/Relic 0\/3/);
  assert.match(html,/0<\/td><td class="gear-after-cart">—<\/td><td>—<\/td>\s*<\/tr>/);
  stock = inventory([]);
  assert.match(panel.view(), /Čeka se snimak ponuda/);
  const offer = {
   shop:'SHIPMENTSHARD', refresh:Math.floor(Date.now()/1000)+3600, purchased:false,
   cost:{type:'CURRENCY', definition:'SHARD_CURRENCY', minQuantity:200, maxQuantity:200},
  };
  shop = {observedAt:'29. 12. 2026.', offers:[
   {...offer, reward:{type:'EQUIPMENT', definition:'plate', minQuantity:1}},
   {...offer, ordinal:1, reward:{type:'MATERIAL', definition:'salvage', minQuantity:5}},
   {...offer, shop:'Wrong item type', reward:{type:'EQUIPMENT', definition:'salvage', minQuantity:1}},
   {...offer, shop:'Purchased', purchased:true, reward:{type:'MATERIAL', definition:'salvage', minQuantity:5}},
   {...offer, shop:'Expired', refresh:1, reward:{type:'MATERIAL', definition:'salvage', minQuantity:5}},
  ]};
  html = panel.view();
  assert.match(html,/Gotov deo.*data-gear-offer="EQUIPMENT:plate"/s);
  assert.match(html,/data-gear-offer="MATERIAL:salvage" data-gear-shop="SHIPMENTSHARD"/);
  assert.match(html,/5 kom\. · 200 Shard tokeni/);
  assert.match(html,/data-cart-add="1"/);
  assert.doesNotMatch(html,/Wrong item type|Purchased|Expired/);
  const {cartKey, cartSummary} = await import('../swgoh_cloud/panel/shop.mjs');
  const salvage = {...shop.offers[1], itemId:'salvage'};
  const plate = {...shop.offers[0], itemId:'plate'};
  const cart = new Map([[cartKey(salvage), salvage]]);
  ({rows:cartRows, gearStock} = cartSummary(cart, [salvage, plate]));
  assert.match(panel.view(), /3<\/td><td class="gear-after-cart">0<\/td>/);
  cart.set(cartKey(plate), plate);
  ({rows:cartRows, gearStock} = cartSummary(cart, [salvage, plate]));
  assert.match(panel.view(), /Korpa \(2\)/);
  cart.delete(cartKey(salvage));
  ({rows:cartRows, gearStock} = cartSummary(cart, [plate]));
  assert.match(panel.view(), /3<\/td><td class="gear-after-cart">0<\/td>/);
  cart.clear();
  ({rows:cartRows, gearStock} = cartSummary(cart, [plate]));
  assert.match(panel.view(), /3<\/td><td class="gear-after-cart">—<\/td>/);
  stock = inventory([equipment('plate', 1)]);
  assert.doesNotMatch(panel.view(),/data-gear-offer=/);
 } finally {
  if (originalDocument) Object.defineProperty(globalThis, 'document', originalDocument);
  else delete globalThis.document;
  if (originalStorage) Object.defineProperty(globalThis, 'localStorage', originalStorage);
  else delete globalThis.localStorage;
 }
});

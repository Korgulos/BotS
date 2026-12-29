export const teamModes = ['GAC', 'TB', 'Raid', 'Conquest'];

function requirements(entries, gear, relic) {
 return entries.map(([id, name]) => ({id, name, stars: 7, gear, relic}));
}

export const journeyCatalog = [
 {
  id: 'cls',
  name: 'Commander Luke Skywalker',
  source: 'https://swgohevents.com/event/luke-skywalker-heros-journey',
  requirements: requirements([
   ['LUKESKYWALKER', 'Luke Skywalker (Farmboy)'],
   ['PRINCESSLEIA', 'Princess Leia'],
   ['OLDBENKENOBI', 'Obi-Wan Kenobi (Old Ben)'],
   ['STORMTROOPERHAN', 'Stormtrooper Han'],
   ['R2D2_LEGENDARY', 'R2-D2'],
  ]),
 },
 {
  id: 'jkr',
  name: 'Jedi Knight Revan',
  source: 'https://swgoh.gg/events/EVENT_HERO_JEDIKNIGHTREVAN/',
  requirements: requirements([
   ['BASTILASHAN', 'Bastila Shan'],
   ['JOLEEBINDO', 'Jolee Bindo'],
   ['MISSIONVAO', 'Mission Vao'],
   ['T3_M4', 'T3-M4'],
   ['ZAALBAR', 'Zaalbar'],
  ]),
 },
 {
  id: 'jkl',
  name: 'Jedi Knight Luke Skywalker',
  source: 'https://swgoh.wiki/wiki/Luke_Skywalker_The_Journey_Continues',
  requirements: [
   ...requirements([
    ['COMMANDERLUKESKYWALKER', 'Commander Luke Skywalker'],
    ['HOTHLEIA', 'Rebel Officer Leia Organa'],
    ['HOTHHAN', 'Captain Han Solo'],
    ['CHEWBACCALEGENDARY', 'Chewbacca'],
    ['C3POLEGENDARY', 'C-3PO'],
    ['ADMINISTRATORLANDO', 'Lando Calrissian'],
    ['HERMITYODA', 'Hermit Yoda'],
    ['WAMPA', 'Wampa'],
    ['VADER', 'Darth Vader'],
   ], 13, 3),
   ...requirements([
    ['MILLENNIUMFALCON', "Han's Millennium Falcon"],
    ['XWINGRED2', "Wedge Antilles's X-wing"],
   ]),
   {name: 'Bilo koji Capital Ship', category: 'role_capital', stars: 7},
  ],
 },
];

export function loadPlan(storage, account) {
 const empty = {gear: {}, teams: [], journeys: []};
 if (!account) return empty;
 try {
  const data = JSON.parse(storage.getItem('bots.plan.v1.' + account));
  return data && typeof data.gear === 'object' && data.gear && Array.isArray(data.teams) &&
   Array.isArray(data.journeys) ? data : empty;
 } catch {
  return empty;
 }
}

export function savePlan(storage, account, plan) {
 if (!account) throw Error('Sačekaj prvi snimak naloga.');
 storage.setItem('bots.plan.v1.' + account, JSON.stringify(plan));
}

export function journeyProgress(roster, journey) {
 if (!roster?.available) return null;
 return journey.requirements.map(requirement => {
  const unit = requirement.id
   ? roster.units.find(unit => unit.id === requirement.id)
   : roster.units.filter(unit => unit.kind === 'ship' && unit.categories.some(category =>
    category.id === requirement.category || category.name === 'Capital Ship'))
    .sort((a, b) => b.stars - a.stars)[0];
  const missing = [];
  if (!unit) missing.push('Jedinica nije u rosteru');
  else {
   if (unit.stars < requirement.stars) missing.push(`Zvezdice ${unit.stars}/${requirement.stars}`);
   if (requirement.gear && (unit.gear ?? 0) < requirement.gear) missing.push(`Gear ${unit.gear ?? '—'}/${requirement.gear}`);
   if (requirement.relic && (unit.relic ?? 0) < requirement.relic) missing.push(`Relic ${unit.relic ?? '—'}/${requirement.relic}`);
  }
  return {requirement, unit, missing};
 });
}

export function gearTargets(plan) {
 const targets = new Map(Object.entries(plan.gear));
 for (const journey of journeyCatalog.filter(item => plan.journeys.includes(item.id))) {
  for (const {id, gear} of journey.requirements) {
   if (id && gear) targets.set(id, Math.max(gear, targets.get(id) || 0));
  }
 }
 return targets;
}

export function gearDemand(catalog, targets) {
 const demand = new Map();
 const goals = [];
 for (const [id, goal] of targets) {
  const unit = catalog?.units?.[id];
  const tiers = unit ? new Map(unit.tiers.map(tier => [tier.gear, tier.equipment])) : new Map();
  const required = [];
  const current = unit?.gear;
  let complete = Number.isInteger(current) && Number.isInteger(goal);
  for (let tier = current; complete && tier < goal; tier++) {
   const slots = tiers.get(tier);
   if (!slots) complete = false;
   else required.push(...slots);
  }
  if (complete) {
   for (const item of required) {
    const key = 'EQUIPMENT:' + item;
    demand.set(key, (demand.get(key) || 0n) + 1n);
   }
  }
  goals.push({id, goal, current, complete});
 }
 return {demand, goals};
}

export function allocateGear(catalog, inventory, demand, extraStock = new Map()) {
 const ready = inventory?.available === true && ['EQUIPMENT', 'MATERIAL'].every(type => inventory.completeTypes?.includes(type));
 const stock = new Map((inventory?.items || []).map(item => [item.type + ':' + item.definition, item.quantity]));
 const nodes = new Map();
 const incoming = new Map();
 function visit(key) {
  if (nodes.has(key)) return;
  const id = key.slice(key.indexOf(':') + 1);
  const isGear = key.startsWith('EQUIPMENT:');
  const recipe = isGear ? catalog.equipment?.[id] : null;
  const node = {key, id, name: (recipe?.name || (!isGear && catalog.materials?.[id])) || id, recipe};
  nodes.set(key, node);
  const parts = ready ? recipe?.ingredients || [] : [];
  for (const part of parts) {
   const child = part.type + ':' + part.id;
   incoming.set(child, (incoming.get(child) || 0) + 1);
   visit(child);
  }
 }
 for (const key of demand.keys()) visit(key);
 const queue = [...nodes.keys()].filter(key => !incoming.get(key));
 const needs = new Map(demand);
 const rows = [];
 for (let i = 0; i < queue.length; i++) {
  const key = queue[i];
  const node = nodes.get(key);
  const required = needs.get(key) || 0n;
  const type = key.slice(0, key.indexOf(':'));
  const available = ready && inventory.completeTypes.includes(type)
   ? BigInt(stock.get(key) || 0) + (extraStock.get(key) ?? 0n)
   : null;
  const used = available === null ? null : available < required ? available : required;
  const remaining = used === null ? null : required - used;
  const parts = ready ? node.recipe?.ingredients || [] : [];
  const output = BigInt(node.recipe?.output || 1);
  const crafts = remaining && parts.length ? (remaining + output - 1n) / output : 0n;
  if (required > 0n) rows.push({...node, required, available, used, crafts,
   shortage: parts.length ? 0n : remaining});
  for (const part of parts) {
   const child = part.type + ':' + part.id;
   needs.set(child, (needs.get(child) || 0n) + crafts * BigInt(part.quantity));
   incoming.set(child, incoming.get(child) - 1);
   if (incoming.get(child) === 0) queue.push(child);
  }
 }
 return {rows, ready, cyclic: queue.length !== nodes.size};
}

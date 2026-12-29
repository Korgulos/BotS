import {allocateGear, gearDemand, gearTargets, journeyCatalog, journeyProgress, loadPlan, savePlan, teamModes} from './planning.mjs';
import {availableGearOffers, fixedPrice} from './shop.mjs?v=2';

const esc = value => String(value ?? '—').replace(/[&<>"']/g, character =>
 ({'&':'&amp;', '<':'&lt;', '>':'&gt;', '"':'&quot;', "'":'&#39;'})[character]);
const format = new Intl.NumberFormat('sr-Latn');
const count = value => value == null ? '—' : format.format(value);
const options = (rows, selected) => rows.map(([id, name]) =>
 `<option value="${esc(id)}" ${id === selected ? 'selected' : ''}>${esc(name)}</option>`).join('');
const blankTeam = () => ({name:'', mode:'GAC', kind:'character', units:[]});

export function planningPanel({snapshots, rerender, shopCatalog = () => null, shopLabel = value => value,
 currencyLabel = value => value}) {
 let draft = blankTeam();
 let message = '';
 let account = '';
 const reset = () => { draft = blankTeam(); message = ''; account = ''; };

 function read() {
  const all = snapshots();
  const roster = all.find(row => row.topic === 'roster');
  const inventory = all.find(row => row.topic === 'inventory');
  const gear = all.find(row => row.topic === 'gear');
  const active = roster?.account_id || gear?.account_id || inventory?.account_id || '';
  if (active !== account) {
   reset();
   account = active;
  }
  const plan = loadPlan(localStorage, account);
  const units = [...(roster?.payload?.units || [])].sort((a, b) => a.name.localeCompare(b.name));
  return {roster: roster?.payload, inventory: inventory?.payload, catalog: gear?.payload, plan, units};
 }

 function view() {
  const {roster, inventory, catalog, plan, units} = read();
  const names = new Map(units.map(unit => [unit.id, unit.name]));
  const name = id => names.get(id) || id;
  const targets = gearTargets(plan);
  const {demand, goals} = gearDemand(catalog, targets);
  const allocation = allocateGear(catalog, inventory, demand);
  const gearChoices = [
   ...units.filter(unit => unit.kind === 'character').map(unit => ['unit:' + unit.id, unit.name]),
   ...plan.teams.filter(team => team.kind === 'character').map(team => ['team:' + team.id, 'Tim · ' + team.name]),
  ];
  const teamChoices = units.filter(unit => unit.kind === draft.kind && !draft.units.includes(unit.id))
   .map(unit => [unit.id, unit.name]);
  const incomplete = goals.some(goal => !goal.complete);
  const shipments = shopCatalog();
  const shopMatches = availableGearOffers(shipments?.offers || []);

  function gearSources(row) {
   if (row.used === null || row.used >= row.required) return '—';
   if (!shipments) return '<span class="muted">Čeka se snimak ponuda</span>';
   const matches = shopMatches.get(row.key);
   if (!matches?.length) return '<span class="muted">Nema ponude u snimku</span>';
   return `${row.crafts ? '<small>Gotov deo</small>' : ''}<ul class="gear-offers">${matches.map(offer => `<li>
    <button type="button" class="text-button" data-gear-offer="${esc(row.key)}" data-gear-shop="${esc(offer.shop)}"
     data-gear-name="${esc(row.name)}">${esc(shopLabel(offer.shop))} ↗</button>
    <small>${count(offer.reward.minQuantity)} kom. · ${count(fixedPrice(offer))} ${esc(currencyLabel(offer.cost.definition))}</small>
   </li>`).join('')}</ul>`;
  }

  return `<p class="note">Planovi se čuvaju u ovom pregledaču za tvoj nalog.</p>
  <p id="plan-notice" role="status" ${message ? '' : 'hidden'}>${esc(message)}</p>
  <div class="plan-grid">
   <section class="card"><div class="card-head"><h2>Gear Tracker</h2></div><div class="card-body">
    <form id="gear-goal" class="toolbar roster-filters">
     <label>Lik ili tim<select name="target" required><option value="">Izaberi</option>${options(gearChoices)}</select></label>
     <label>Ciljni Gear<input name="gear" type="number" min="2" max="13" value="13" required></label>
     <button class="primary" ${gearChoices.length ? '' : 'disabled'}>Sačuvaj Gear cilj</button>
    </form>
    ${goals.length ? `<ul class="plan-list">${goals.map(goal => `<li>
     <span>${esc(name(goal.id))} · G${count(goal.current)} → G${count(goal.goal)}
     ${!goal.complete ? (roster?.available && !names.has(goal.id) ? ' · Jedinica nije u rosteru' : ' · Potreban Gear snimak') : goal.current >= goal.goal ? ' · Dostignuto' : ''}
     ${plan.gear[goal.id] != null && plan.gear[goal.id] !== goal.goal ? ' · Lični cilj G' + count(plan.gear[goal.id]) : ''}</span>
     ${plan.gear[goal.id] != null ? `<button type="button" class="text-button" data-plan-remove-gear="${esc(goal.id)}">Ukloni lični cilj</button>` : ''}
    </li>`).join('')}</ul>` : '<p class="muted">Dodaj Gear cilj za lika, tim ili prati Journey sa Gear uslovima.</p>'}
    ${catalog ? '' : '<p class="note">Čeka se Gear snimak iz inspektora. Sačuvani ciljevi ostaju dostupni.</p>'}
    ${allocation.ready ? '' : '<p class="note">Čeka se kompletan inventar opreme i materijala. Manjak se još ne računa.</p>'}
    ${inventory?.needsRefresh ? '<p class="note">Količine su iz prethodnog snimka inventara.</p>' : ''}
    ${incomplete && catalog ? '<p class="note">Zbir obuhvata samo ciljeve sa dostupnim Gear podacima.</p>' : ''}
    ${allocation.cyclic ? '<p class="note">Neke recepte nije bilo moguće izračunati.</p>' : ''}
    ${allocation.rows.length ? `<div class="table-wrap"><table><thead><tr>
    <th>Materijal ili oprema</th><th>Potrebno</th><th>U inventaru</th><th>Iz inventara</th><th>Za izradu</th><th>Nedostaje</th><th>Gde kupiti</th>
    </tr></thead><tbody>${allocation.rows.map(row => `<tr><td>${esc(row.name)}</td><td>${count(row.required)}</td>
    <td>${count(row.available)}</td><td>${count(row.used)}</td><td>${row.crafts ? count(row.crafts) : '—'}</td><td>${count(row.shortage)}</td><td>${gearSources(row)}</td></tr>`).join('')}</tbody></table>
    ${shipments ? `<p class="tiny">Ponude iz snimka · ${esc(shipments.observedAt)}</p>` : ''}</div>` : ''}
   </div></section>
   <section class="card"><div class="card-head"><h2>Timovi i flote</h2></div><div class="card-body">
    <form id="team-plan">
     <div class="toolbar roster-filters">
      <label>Naziv tima<input name="name" maxlength="60" value="${esc(draft.name)}" required></label>
      <label>Režim<select name="mode">${options(teamModes.map(mode => [mode, mode]), draft.mode)}</select></label>
      <label>Sastav<select name="kind">${options([['character','Tim likova'],['ship','Flota']], draft.kind)}</select></label>
     </div>
     ${draft.units.length ? `<ol class="plan-list">${draft.units.map(id => `<li><span>${esc(name(id))}</span><button
     type="button" class="text-button" data-plan-drop-unit="${esc(id)}">Izostavi</button></li>`).join('')}</ol>` : ''}
     <div class="toolbar roster-filters"><label>Jedinica<select name="member"><option value="">Izaberi</option>${options(teamChoices)}</select></label>
     <button type="button" class="secondary" data-plan-add-unit ${teamChoices.length ? '' : 'disabled'}>Dodaj jedinicu</button></div>
     <button class="primary" ${draft.units.length ? '' : 'disabled'}>Sačuvaj ${draft.kind === 'ship' ? 'flotu' : 'tim'}</button>
     ${draft.id ? '<button type="button" class="text-button" data-plan-cancel-team>Otkaži izmene</button>' : ''}
    </form>
    ${plan.teams.length ? `<div class="plan-saved">${plan.teams.map(team => `<article><strong>${esc(team.name)}</strong>
     <small>${esc(team.mode)} · ${team.kind === 'ship' ? 'Flota' : 'Tim'}</small>
     <p>${esc(team.units.map(name).join(', '))}</p>
     <button type="button" class="text-button" data-plan-edit-team="${esc(team.id)}">Uredi</button>
     <button type="button" class="text-button" data-plan-delete-team="${esc(team.id)}">Ukloni</button>
    </article>`).join('')}</div>` : ''}
   </div></section>
   <section class="card"><div class="card-head"><h2>Journey ciljevi</h2></div><div class="card-body">
    <p class="muted">Prati uslove za jedinice. Gear ciljevi praćenih događaja ulaze u zajednički Gear plan.</p>
    ${journeyCatalog.map(journey => {
     const progress = journeyProgress(roster, journey);
     const tracked = plan.journeys.includes(journey.id);
     return `<article class="plan-journey"><div class="plan-journey-heading"><strong>${esc(journey.name)}</strong>
      <button type="button" class="secondary" data-plan-journey="${journey.id}" aria-pressed="${tracked}">${tracked ? 'Prekini praćenje' : 'Prati cilj'}</button></div>
      <p>${progress ? count(progress.filter(entry => !entry.missing.length).length) + ' od ' + count(progress.length) + ' uslova za jedinice' : 'Čeka se Roster.'}
      · <a href="${esc(journey.source)}" target="_blank" rel="noopener">Uslovi događaja</a></p>
      ${progress ? `<details ${tracked ? 'open' : ''}><summary>Uslovi po jedinici</summary><ul class="plan-list">${progress.map(entry => `<li>
      <span>${esc(entry.requirement.category ? entry.requirement.name : (entry.unit?.name || entry.requirement.name))}
      · ${entry.requirement.stars}★${entry.requirement.gear ? ' · G' + entry.requirement.gear : ''}${entry.requirement.relic ? ' · R' + entry.requirement.relic : ''}</span>
      <small>${esc(entry.missing.length ? entry.missing.join(' · ') : 'Ispunjeno')}</small></li>`).join('')}</ul></details>` : ''}
     </article>`;
    }).join('')}
   </div></section>
  </div>`;
 }

 function save(plan, note) {
  try {
   savePlan(localStorage, account, plan);
   message = note;
  } catch (error) {
   message = error.message;
  }
  rerender();
 }

 function rememberDraft(form) {
  draft.name = form.elements.name.value;
  draft.mode = form.elements.mode.value;
 }

 document.addEventListener('input', event => {
  if (event.target.form?.id === 'team-plan' && event.target.name === 'name')
   draft.name = event.target.value;
 });

 document.addEventListener('change', event => {
  const field = event.target;
  if (field.form?.id !== 'team-plan' || field.name !== 'kind') return;
  rememberDraft(field.form);
  draft.kind = field.value;
  draft.units = [];
  rerender();
 });

 document.addEventListener('submit', event => {
  const form = event.target;
  if (form.id !== 'gear-goal' && form.id !== 'team-plan') return;
  event.preventDefault();
  const {plan, units} = read();
  if (form.id === 'gear-goal') {
   const [kind, id] = form.elements.target.value.split(':');
   const gear = Number(form.elements.gear.value);
   const selected = kind === 'unit' ? [id] : plan.teams.find(team => team.id === id)?.units || [];
   if (!Number.isInteger(gear) || gear < 2 || gear > 13 || !selected.length) return;
   for (const unit of selected) plan.gear[unit] = gear;
   save(plan, 'Gear cilj je sačuvan.');
  } else {
   rememberDraft(form);
   const team = {...draft, id: draft.id || crypto.randomUUID(), name: draft.name.trim()};
   if (!team.name || !team.units.length || team.units.length > (team.kind === 'ship' ? 8 : 5) ||
       !teamModes.includes(team.mode) || team.units.some(id => !units.some(unit => unit.id === id && unit.kind === team.kind))) {
    message = 'Unesi naziv i izaberi jedinice iz rostera.';
    rerender();
    return;
   }
   const index = plan.teams.findIndex(existing => existing.id === team.id);
   if (index < 0) plan.teams.push(team);
   else plan.teams[index] = team;
   draft = blankTeam();
   save(plan, 'Sastav je sačuvan.');
  }
 });

 document.addEventListener('click', event => {
  const button = event.target.closest('button');
  if (!button) return;
  const action = Object.keys(button.dataset).find(key => key.startsWith('plan'));
  if (!action) return;
  const id = button.dataset[action];
  const {plan, units} = read();
  switch (action) {
   case 'planRemoveGear':
    delete plan.gear[id];
    return save(plan, 'Lični Gear cilj je uklonjen.');
   case 'planJourney':
    plan.journeys = plan.journeys.includes(id) ? plan.journeys.filter(goal => goal !== id) : [...plan.journeys, id];
    return save(plan, 'Journey ciljevi su sačuvani.');
   case 'planDeleteTeam':
    plan.teams = plan.teams.filter(team => team.id !== id);
    if (draft.id === id) draft = blankTeam();
    return save(plan, 'Sastav je uklonjen.');
   case 'planEditTeam': {
    const team = plan.teams.find(team => team.id === id);
    if (team) draft = {...team, units:[...team.units]};
    break;
   }
   case 'planCancelTeam':
    draft = blankTeam();
    break;
   case 'planDropUnit':
    rememberDraft(button.form);
    draft.units = draft.units.filter(unit => unit !== id);
    break;
   case 'planAddUnit': {
    rememberDraft(button.form);
    const selected = button.form.elements.member.value;
    if (!selected || draft.units.includes(selected) || !units.some(unit => unit.id === selected && unit.kind === draft.kind)) return;
    const limit = draft.kind === 'ship' ? 8 : 5;
    if (draft.units.length === limit) message = 'Najviše ' + limit + ' jedinica u sastavu.';
    else { draft.units.push(selected); message = ''; }
    break;
   }
  }
  rerender();
 });
 return {view, reset};
}

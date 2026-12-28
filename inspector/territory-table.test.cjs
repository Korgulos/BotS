const assert = require('node:assert/strict');
const fs = require('node:fs');
const test = require('node:test');
const vm = require('node:vm');

const html = fs.readFileSync(require('node:path').join(__dirname, 'index.html'), 'utf8');
const start = html.indexOf('const tbOpenMembers=');
const end = html.indexOf('async function tbNativeLoad()', start);
const context = vm.createContext({ document: { addEventListener() {} } });
vm.runInContext(html.slice(start, end), context);

const snapshot = {
  members: [
    { memberKey: 'inactive', name: 'Neaktivan', galacticPower: '1000000' },
    { memberKey: 'second', name: 'Drugi', galacticPower: '15059369' },
    { memberKey: 'first', name: 'Prvi', galacticPower: '15692295' },
  ],
};
const mission = { zone: 'tb3_mixed_phase03_conflict03_covert01', result: 'ATTEMPTEDSUCCEEDED' };
const stat = (statId, scores, truncated = false) => ({
  statId,
  players: { truncated, items: Object.entries(scores).map(([memberKey, score]) => ({
    memberKey, score, covert: { items: memberKey === 'second' && statId === 'covert_results_round_4' ? [mission] : [] },
  })) },
});
const run = {
  battleKey: 'battle',
  currentRound: 4,
  statsRound: 4,
  phases: { items: [{}, {}, { missions: 13, waves: 21 }, { missions: 14, waves: 23 }] },
  stats: { items: [
    stat('summary_round_4', { first: '20866515', second: '19476498' }),
    stat('power_round_4', { first: '15692295', second: '15045872' }),
    stat('strike_attempt_round_4', { first: '13', second: '11' }),
    stat('strike_encounter_round_4', { first: '20', second: '16' }),
    stat('covert_results_round_4', { first: '0', second: '0', inactive: '0' }),
  ] },
};

test('Phase Info ranks by territory points and displays the phase totals and mission results', () => {
  const phase = context.tbNativePhaseView(snapshot, run, 4);
  const markup = context.tbMarkup([{ payload: phase }], '', 0, false);
  assert.deepEqual(Array.from(phase.rows, row => row.memberKey), ['first', 'second', 'inactive']);
  assert.equal(phase.totalUndeployedGP, '1013497');
  assert.match(markup, /13 \/ 14/);
  assert.match(markup, /20 \/ 23 \(86%\)/);
  assert.match(markup, /16 \/ 23 \(69%\)/);
  assert.match(markup, /0 \/ 14/);
  assert.match(markup, /Specijalne misije/);
  assert.match(markup, /Uspešna/);
  assert.equal(phase.rows[2].undeployedGP, '1000000');
});

test('A missing or truncated statistic does not imply zero deployment or a guild total', () => {
  const incomplete = { ...run, stats: { items: run.stats.items.map(s =>
    s.statId === 'power_round_4' ? { ...s, players: { ...s.players, truncated: true } } : s
  ) } };
  const phase = context.tbNativePhaseView(snapshot, incomplete, 4);
  assert.equal(phase.rows.find(row => row.memberKey === 'inactive').undeployedGP, null);
  assert.equal(phase.totalUndeployedGP, null);
  const earlier = context.tbNativePhaseView(snapshot, run, 3);
  assert.equal(earlier.availableMissions, 13);
  assert.equal(earlier.availableWaves, 21);
  assert.equal(earlier.rows[0].territoryPoints, null);
});

test('Territory orders keep edits local until Save and target only the selected mission', async () => {
  class Element {
    constructor(tag, value) {
      this.tag = tag;
      this.textContent = value;
      this.children = [];
    }
    append(...children) { this.children.push(...children); }
    replaceChildren(...children) { this.children = children; }
    setAttribute() {}
  }
  const panel = new Element('section');
  const board = {
    available: true, canEdit: true, battleKey: 'battle', phase: 4, messageLimit: 100,
    planets: [{
      key: 'planet', name: 'Lothal', message: 'Do 235 mil', state: 'IGNORED', editable: true,
      missions: [
        { key: 'mission', name: '', kind: 'combat', state: 'FOCUSED', editable: true },
        { key: 'locked', name: '', kind: 'special', state: 'NONE', editable: false },
      ],
    }],
  };
  const submissions = [];
  const controls = vm.createContext({
    el: (tag, value) => new Element(tag, value),
    $: () => panel,
    api: async () => structuredClone(board),
    apiPost: async (path, values) => {
      submissions.push([path, { ...values }]);
      if (values.missionKey) board.planets[0].missions[0].state = values.value;
      else Object.assign(board.planets[0], { state: values.desiredState, message: values.value });
      return { state: 'saved' };
    },
  });
  vm.runInContext(html.slice(html.indexOf('const tbOrders='), end), controls);
  await controls.tbOrdersLoad();
  const card = panel.children.at(-1).children[0];
  const textForm = card.children.find(child => child.tag === 'form');
  const [deploy] = textForm.children[0].children;
  const message = textForm.children.find(child => child.tag === 'textarea');
  assert.equal(message.value, 'Do 235 mil');
  assert.equal(deploy.value, 'IGNORED');
  assert.deepEqual(deploy.children.map(option => option.textContent),
    ['Bez komande', 'Focus Engagement', 'Prohibit Engagement']);
  const missionForm = card.children.filter(child => child.tag === 'form')[1];
  const [selector] = missionForm.children[0].children;
  const lockedForm = card.children.filter(child => child.tag === 'form')[2];
  assert.equal(lockedForm.children[0].children[0].disabled, true);
  assert.equal(selector.value, 'FOCUSED');
  selector.value = 'IGNORED';
  selector.oninput();
  await controls.tbOrdersLoad();
  assert.equal(submissions.length, 0);
  assert.equal(selector.value, 'IGNORED');
  await missionForm.onsubmit({ preventDefault() {} });
  assert.deepEqual(submissions, [['/api/territory/command', {
    battleKey: 'battle', phase: 4, planetKey: 'planet', missionKey: 'mission',
    expected: 'FOCUSED', value: 'IGNORED',
  }]]);
  assert.equal(missionForm.children[1].textContent, 'Sačuvano u igri.');
  deploy.value = 'NONE';
  deploy.oninput();
  assert.equal(submissions.length, 1);
  await textForm.onsubmit({ preventDefault() {} });
  assert.deepEqual(submissions[1], ['/api/territory/command', {
    battleKey: 'battle', phase: 4, planetKey: 'planet', missionKey: null,
    expected: 'Do 235 mil', value: 'Do 235 mil', expectedState: 'IGNORED', desiredState: 'NONE',
  }]);
  assert.equal(board.planets[0].missions[0].state, 'IGNORED');
});

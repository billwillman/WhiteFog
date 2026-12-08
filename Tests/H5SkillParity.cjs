// Run with node Tests/H5SkillParity.cjs after a Unity local battle package export.
const assert = require('node:assert/strict');
const fs = require('node:fs');
const path = require('node:path');
const vm = require('node:vm');
const demo = path.join(__dirname, '../QingyunSect/LoginDemo');
global.window = global;
function load(file) {
  vm.runInThisContext(fs.readFileSync(path.join(demo, file), 'utf8'), {filename: file});
}
for (const file of ['battle-art/skills/index.js', 'local-skill-runtime.js', 'battle-art/skill-icons.js',
  'battle-art/skill-tables.js', 'skill-rules.js']) load(file);
for (const id of localBattleSkillIds) load('battle-art/skills/' + id + '.js');

function actor(uid, x, z, id = uid) {
  const unit = localBattleTagLibrary.units.find(template => template.uid === uid);
  const stats = Object.fromEntries(unit.attributes.map(a => [a.uid, a.value]));
  return {id, stats, maxHp: stats.chp, tags: [...unit.tags], layer: 0, position: [x,0,z],
    forward: [0,0,z < 0 ? 1 : -1], hurtCenter: [0,1,0], hurtSize: [1.15,1.4,1.25]};
}
const hero = () => actor('player', 0, -4);
const eagle = () => actor('EnemyBot01', 0, 4);
const expectedHp = new Map([[24010,40],[24020,51],[24110,54],[24120,51],[25110,36]]);
for (const id of localBattleSkillIds) {
  const pkg = localBattlePackages[id], player = hero();
  const model = localBattleTagLibrary.units.find(unit => pkg.enemyModel && unit.models.includes(pkg.enemyModel));
  const enemy = actor(model?.uid || 'EnemyBot01', 0, 4);
  const [caster, target] = pkg.opponent ? [enemy, player] : [player, enemy];
  const events = [], runtime = LocalSkillRuntime.create(pkg, [player, enemy], e => events.push(e));
  assert.ok(runtime.cast(caster, target), pkg.name);
  const advanceTo = pkg.graphs.some(g => g.nodes.some(n => n.op === 'AreaWarning')) ? 10.5 : 3.4;
  runtime.advance(advanceTo);
  assert.ok(events.some(e => e.kind === 'animation' && e.motion), pkg.name);
  assert.ok(events.some(e => e.kind === 'hit' || e.kind === 'evade' || (pkg.castWithoutTarget && (e.kind === 'statusStart' || e.kind === 'statusTick'))), pkg.name);
  if (expectedHp.has(id)) assert.equal(target.stats.chp, expectedHp.get(id), pkg.name);
  const icon = fs.readFileSync(path.join(demo, skillRules.combatIcon(id)));
  assert.equal(icon.readUInt32BE(0), 0x89504e47, pkg.name);
}

// Dodge a projectile that made physical contact. Its success branch must stay silent.
for (const id of expectedHp.keys()) {
  if (!localBattlePackages[id].graphs.some(g => g.nodes.some(n => n.stages?.some(s => s.kind === 'HitChance')))) continue;
  const player = hero(), enemy = eagle(), events = [];
  enemy.stats.agi = 10000;
  const runtime = LocalSkillRuntime.create(localBattlePackages[id], [player, enemy], e => events.push(e));
  runtime.cast(player, enemy);
  runtime.advance(4);
  assert.ok(events.some(e => e.kind === 'evade'), 'missing evade ' + id);
  assert.equal(enemy.stats.chp, 80);
  assert.ok(!events.some(e => ['hit','modifier','statusStart'].includes(e.kind)), 'miss triggered a hit action ' + id);
}

// Two packages share each actual recipient's burn. The delayed strikes keep the original Snap.
{
  const player = hero(), a = actor('EnemyBot01', -1.5, 4, 'A'), b = actor('EnemyBot01', 1.5, 4, 'B');
  const actors = [player,a,b], hits = [];
  const runtime = id => LocalSkillRuntime.create(localBattlePackages[id], actors, event => {
    if (event.kind === 'hit') hits.push([event.target,event.loss]);
  });
  const burn = runtime(24010), fist = runtime(24020);
  burn.cast(player, a, 1, [b]);
  burn.advance(1); fist.advance(1);
  fist.cast(player, a, 1, [b]);
  player.stats.atk = 1000;
  for (let t = 1.01; t <= 4; t += .01) { burn.advance(t); fist.advance(t); }
  for (const enemy of [a,b]) {
    assert.deepEqual(hits.filter(([id]) => id === enemy.id).map(([,loss]) => loss).sort((x,y) => x-y), [7,7,9,26,29]);
    assert.equal(enemy.stats.chp, 2);
  }
}
// Verify the graph's actual event recipient and argument against the exported Unity catalog.
{
  const player = hero(), enemy = eagle(), ledger = LocalSkillRuntime.createCooldowns(localBattleCooldowns);
  for (const id of [24110,24120,24010]) {
    ledger.start(player,id,0);
    ledger.start(enemy,id,0);
  }
  const runtime = LocalSkillRuntime.create(localBattlePackages[24120], [player,enemy], e => {
    if (e.kind === 'signal') {
      assert.equal(e.target, player.id);
      ledger.apply(player,e.name,e.value,e.time);
    }
  });
  runtime.advance(1); runtime.cast(player,enemy); runtime.advance(1.1);
  assert.equal(ledger.remaining(player,24110,1), 7);
  assert.equal(ledger.remaining(player,24120,1), 8);
  assert.equal(ledger.remaining(player,24010,1), 8);
  assert.equal(ledger.remaining(enemy,24110,1), 8);
}
// The next cast sees the temporary critical-rating modifier, then the original value after expiry.
{
  const player = hero(), enemy = eagle();
  const wind = LocalSkillRuntime.create(localBattlePackages[25110], [player,enemy]);
  const probe = LocalSkillRuntime.create(localBattlePackages[21020], [player,enemy]);
  wind.cast(player,enemy); wind.advance(1.5); probe.advance(1.5);
  assert.equal(probe.cast(enemy,player).snap.crit, -5);
  wind.advance(5.7); probe.advance(5.7);
  assert.equal(probe.cast(enemy,player).snap.crit, 5);
}

// H5 parity: target-centered 5m bounce (projectileHitNumber=1), bidirectional multi-priority sorting,
// unlimitedTargets, PassOrderedList + N-th person, CountTargets + distance variables, and external target provider.
{
  const makeUnit = (id, camp, x, z, hp, atk) => ({
    id, stats: { hp: 1000, chp: hp, atk, def: 0, speed: 100 }, maxHp: 1000,
    tags: [camp], layer: 0, position: [x, 0, z], forward: [0, 0, 1],
    hurtCenter: [0, 1, 0], hurtSize: [1.1, 1.4, 1.1]
  });

  // 1) Target-centered 5m bounce with projectileHitNumber=1 & selectedListIndex=1 + external target provider isolation.
  const bouncePkg = {
    version: 1, id: 99001, targetLimit: 1, name: 'H5目标中心5米弹射校验', entry: 'main', randomId: '99001',
    castRule: {
      sceneEnemies: true, candidatePool: 1, maxTargets: 1, unlimitedTargets: false,
      filters: [{ kind: 'TargetAlive' }],
      priorities: ['TargetNearest'],
      priorityEntries: [{ kind: 'TargetNearest', descending: false, attributeUid: '' }]
    },
    graphs: [{
      key: 'main', root: 'N0', output: '',
      nodes: [
        { id: 'N0', op: 'Root', inputs: [{ type: 'RootIn', links: [] }], outputs: [{ type: 'RootOut', links: ['P1'] }] },
        { id: 'E_Dealer', op: 'Entity', type: 1, inputs: [], outputs: [{ type: 'EntityOut', links: ['P1'] }] },
        { id: 'E_Target', op: 'Entity', type: 2, inputs: [], outputs: [{ type: 'EntityOut', links: ['P1', 'DMG'] }] },
        { id: 'E_Sel1', op: 'Entity', type: 6, selectedListIndex: 1, rosterShortfall: 0, inputs: [], outputs: [{ type: 'EntityOut', links: ['RED'] }] },
        { id: 'V_Dmg', op: 'Variable', type: 0, value: -50, inputs: [], outputs: [{ type: 'Variable', links: ['DMG'] }] },
        {
          id: 'P1', op: 'Projectile', at: 0, type: 0, count: 1, interval: 0, duration: 0,
          inputs: [{ type: 'ActionIn', links: ['N0'] }, { type: 'EntityIn', links: ['E_Dealer'] }, { type: 'EntityIn', links: ['E_Target'] }],
          outputs: [{ type: 'BranchOutAction', links: ['DMG', 'SEL'] }],
          followTarget: true, trackingTimeout: 5, trajectory: 0, progressMode: 0, speed: 30, acceleration: 0,
          from: { x: 0, y: 1, z: 0 }, to: { x: 0, y: 1, z: 0 }, size: { x: 1.2, y: 1.2, z: 1.2 }, offset: { x: 0, y: 0, z: 0 },
          open: 0, window: 0, mask: 1, recipients: 1, tags: ['hostile'], hitTagMode: 0, hitRelation: 0, hitTagConditions: []
        },
        {
          id: 'DMG', op: 'AttributeChange', at: 0, type: 0, count: 1, interval: 0, duration: 0,
          ints: [1], strings: ['chp'],
          inputs: [{ type: 'ActionIn', links: ['P1'] }, { type: 'EntityIn', links: ['E_Target'] }, { type: 'CustomVariable', links: ['V_Dmg'] }],
          outputs: []
        },
        {
          id: 'SEL', op: 'SelectTarget', at: 0, type: 0, count: 1, interval: 0, duration: 0, projectileHitNumber: 1,
          inputs: [{ type: 'ActionIn', links: ['P1'] }],
          outputs: [{ type: 'BranchOutAction', links: ['RED'] }]
        },
        {
          id: 'RED', op: 'RedirectProjectile', at: 0, type: 0, count: 1, interval: 0, duration: 0,
          inputs: [{ type: 'ActionIn', links: ['SEL'] }, { type: 'EntityIn', links: ['E_Sel1'] }],
          outputs: []
        }
      ],
      selections: [{
        node: 'SEL', sceneEnemies: true, candidatePool: 1, maxTargets: 1, unlimitedTargets: false,
        centerReference: 2, excludeCenterTarget: true, centerMaxDistance: 5, executionMode: 1,
        filters: [{ kind: 'TargetAlive' }, { kind: 'TargetUnhit' }],
        priorities: ['TargetNearest'],
        priorityEntries: [{ kind: 'TargetNearest', descending: false, attributeUid: '' }]
      }]
    }],
    statuses: []
  };

  // Case 1A: Within 5m bounces once to Foe2 (4m from Foe1), does NOT bounce to Foe3 (1.4m from Foe2);
  // External provider isolates from closer bystander enemies right in front of caster & hit target!
  const caster = makeUnit('H_Caster', 'friendly', 0, 0, 500, 10);
  const foe1 = makeUnit('H_Foe1', 'hostile', 0, 5, 500, 10);
  const foe2 = makeUnit('H_Foe2', 'hostile', 3.2, 7.4, 500, 10); // 4.0m from foe1
  const foe3 = makeUnit('H_Foe3', 'hostile', 4.2, 8.4, 500, 10); // 1.4m from foe2
  const bystanderFront = makeUnit('H_BystanderFront', 'hostile', 0, 2, 500, 10); // 2m right in front of caster!
  const bystanderNearHit = makeUnit('H_BystanderHit', 'hostile', 1, 5, 500, 10); // 1m from foe1!
  assert.equal(caster.runtimeId, undefined);
  assert.equal(foe1.runtimeId, undefined);

  const extList = [
    { entity: caster, info: { externalIndex: 0, groupOrCampId: 1, slotIndex: 0, tag: 'Hero' } },
    { entity: foe1, info: { externalIndex: 1, groupOrCampId: 2, slotIndex: 0, tag: 'Target1' } },
    { entity: foe2, info: { externalIndex: 2, groupOrCampId: 2, slotIndex: 1, tag: 'Target2' } },
    { entity: foe3, info: { externalIndex: 3, groupOrCampId: 2, slotIndex: 2, tag: 'Target3' } }
  ];
  const provider = {
    get targetCount() { return extList.length; },
    getTarget(i) { return extList[i]?.entity ?? null; },
    tryGetTargetInfo(i) { return extList[i]?.info ?? null; }
  };

  const rtBounce = LocalSkillRuntime.create(bouncePkg, [caster, foe1, foe2, foe3, bystanderFront, bystanderNearHit]);
  const c1 = rtBounce.cast(caster, null, 1, [], 1, null, provider);
  assert.ok(c1, 'external provider cast should succeed');
  assert.ok(caster.runtimeId > 0 && foe1.runtimeId > 0 && foe2.runtimeId > 0, 'H5 runtime must auto-assign runtimeId');
  assert.equal(c1.target, foe1, 'must ignore closer bystanderFront outside external provider');
  assert.equal(c1.targetCount, 1);
  assert.ok(Math.abs(c1.primaryDistance - 5) < 1e-4, 'cast.primaryDistance should be 5m');
  assert.equal(c1.externalTargetCount, 4);
  assert.equal(c1.getExternalTargetInfo(foe1)?.tag, 'Target1');
  rtBounce.advance(2);
  assert.equal(foe1.stats.chp, 450, 'foe1 hit');
  assert.equal(foe2.stats.chp, 450, 'foe2 bounced within 5m');
  assert.equal(foe3.stats.chp, 500, 'foe3 must NOT be hit on 2nd hit');
  assert.equal(bystanderFront.stats.chp, 500, 'bystanderFront must NOT collide');
  assert.equal(bystanderNearHit.stats.chp, 500, 'bystanderNearHit must NOT be bounced to');

  // Case 1B: Beyond 5m (6.5m) must NOT bounce; and null provider falls back to scene (picks bystanderFront at 2m)!
  foe1.stats.chp = 500; foe2.stats.chp = 500; foe2.position = [0, 0, 11.5]; foe3.stats.chp = 0;
  const c2 = rtBounce.cast(caster, null, 1, [], 1, null, provider);
  assert.equal(c2.target, foe1);
  rtBounce.advance(4);
  assert.equal(foe1.stats.chp, 450);
  assert.equal(foe2.stats.chp, 500, 'foe2 at 6.5m (>5m) must NOT bounce');

  const cFallback = rtBounce.cast(caster, null, 1, [], 1, null, null);
  assert.equal(cFallback.target, bystanderFront, 'null provider must fall back to scene and lock 2m bystanderFront');
  assert.equal(cFallback.hasExternalTargets, false);

  // 2) Graded target-centered bidirectional multi-priority (HP desc -> ATK desc) + unlimitedTargets + PassOrderedList N-th + distances + CountTargets.
  const gradedPkg = {
    version: 1, id: 99002, targetLimit: 1, name: 'H5分级多级排序与测距校验', entry: 'main', randomId: '99002',
    graphs: [{
      key: 'main', root: 'N0', output: '',
      nodes: [
        { id: 'N0', op: 'Root', inputs: [{ type: 'RootIn', links: [] }], outputs: [{ type: 'RootOut', links: ['SEL', 'CNT'] }] },
        { id: 'E_Dealer', op: 'Entity', type: 1, inputs: [], outputs: [{ type: 'EntityOut', links: ['REC_SD', 'REC_SND', 'REC_TC', 'REC_TND'] }] },
        { id: 'E_1', op: 'Entity', type: 6, selectedListIndex: 1, rosterShortfall: 0, inputs: [], outputs: [{ type: 'EntityOut', links: ['A1'] }] },
        { id: 'E_2', op: 'Entity', type: 6, selectedListIndex: 2, rosterShortfall: 0, inputs: [], outputs: [{ type: 'EntityOut', links: ['A2'] }] },
        { id: 'E_3', op: 'Entity', type: 6, selectedListIndex: 3, rosterShortfall: 0, inputs: [], outputs: [{ type: 'EntityOut', links: ['A3'] }] },
        { id: 'E_4', op: 'Entity', type: 6, selectedListIndex: 4, rosterShortfall: 0, inputs: [], outputs: [{ type: 'EntityOut', links: ['A4'] }] },
        { id: 'V50', op: 'Variable', type: 0, value: -50, inputs: [], outputs: [{ type: 'Variable', links: ['A1'] }] },
        { id: 'V30', op: 'Variable', type: 0, value: -30, inputs: [], outputs: [{ type: 'Variable', links: ['A2'] }] },
        { id: 'V10', op: 'Variable', type: 0, value: -10, inputs: [], outputs: [{ type: 'Variable', links: ['A3'] }] },
        { id: 'V99', op: 'Variable', type: 0, value: -99, inputs: [], outputs: [{ type: 'Variable', links: ['A4'] }] },
        { id: 'V_SD', op: 'Variable', type: 2, key: 'select.distance', value: -1, inputs: [], outputs: [{ type: 'Variable', links: ['REC_SD'] }] },
        { id: 'V_SND', op: 'Variable', type: 2, key: 'select.nearestDistance', value: -1, inputs: [], outputs: [{ type: 'Variable', links: ['REC_SND'] }] },
        { id: 'V_TC', op: 'Variable', type: 2, key: 'target.count', value: -1, inputs: [], outputs: [{ type: 'Variable', links: ['REC_TC'] }] },
        { id: 'V_TND', op: 'Variable', type: 2, key: 'target.nearestDistance', value: -1, inputs: [], outputs: [{ type: 'Variable', links: ['REC_TND'] }] },
        { id: 'SEL', op: 'SelectTarget', at: 0, type: 0, count: 1, interval: 0, duration: 0, inputs: [{ type: 'ActionIn', links: ['N0'] }], outputs: [{ type: 'BranchOutAction', links: ['A1', 'A2', 'A3', 'A4', 'REC_SD', 'REC_SND'] }] },
        { id: 'CNT', op: 'CountTargets', at: 0, type: 0, count: 1, interval: 0, duration: 0, inputs: [{ type: 'ActionIn', links: ['N0'] }], outputs: [{ type: 'BranchOutAction', links: ['REC_TC', 'REC_TND'] }] },
        { id: 'A1', op: 'AttributeChange', at: 0, type: 0, count: 1, interval: 0, duration: 0, ints: [1], strings: ['chp'], inputs: [{ type: 'ActionIn', links: ['SEL'] }, { type: 'EntityIn', links: ['E_1'] }, { type: 'CustomVariable', links: ['V50'] }], outputs: [] },
        { id: 'A2', op: 'AttributeChange', at: 0, type: 0, count: 1, interval: 0, duration: 0, ints: [1], strings: ['chp'], inputs: [{ type: 'ActionIn', links: ['SEL'] }, { type: 'EntityIn', links: ['E_2'] }, { type: 'CustomVariable', links: ['V30'] }], outputs: [] },
        { id: 'A3', op: 'AttributeChange', at: 0, type: 0, count: 1, interval: 0, duration: 0, ints: [1], strings: ['chp'], inputs: [{ type: 'ActionIn', links: ['SEL'] }, { type: 'EntityIn', links: ['E_3'] }, { type: 'CustomVariable', links: ['V10'] }], outputs: [] },
        { id: 'A4', op: 'AttributeChange', at: 0, type: 0, count: 1, interval: 0, duration: 0, ints: [1], strings: ['chp'], inputs: [{ type: 'ActionIn', links: ['SEL'] }, { type: 'EntityIn', links: ['E_4'] }, { type: 'CustomVariable', links: ['V99'] }], outputs: [] },
        { id: 'REC_SD', op: 'AttributeChange', at: 0, type: 0, count: 1, interval: 0, duration: 0, ints: [0], strings: ['recSelDist'], inputs: [{ type: 'ActionIn', links: ['SEL'] }, { type: 'EntityIn', links: ['E_Dealer'] }, { type: 'CustomVariable', links: ['V_SD'] }], outputs: [] },
        { id: 'REC_SND', op: 'AttributeChange', at: 0, type: 0, count: 1, interval: 0, duration: 0, ints: [0], strings: ['recSelNear'], inputs: [{ type: 'ActionIn', links: ['SEL'] }, { type: 'EntityIn', links: ['E_Dealer'] }, { type: 'CustomVariable', links: ['V_SND'] }], outputs: [] },
        { id: 'REC_TC', op: 'AttributeChange', at: 0, type: 0, count: 1, interval: 0, duration: 0, ints: [0], strings: ['recCnt'], inputs: [{ type: 'ActionIn', links: ['CNT'] }, { type: 'EntityIn', links: ['E_Dealer'] }, { type: 'CustomVariable', links: ['V_TC'] }], outputs: [] },
        { id: 'REC_TND', op: 'AttributeChange', at: 0, type: 0, count: 1, interval: 0, duration: 0, ints: [0], strings: ['recCntNear'], inputs: [{ type: 'ActionIn', links: ['CNT'] }, { type: 'EntityIn', links: ['E_Dealer'] }, { type: 'CustomVariable', links: ['V_TND'] }], outputs: [] }
      ],
      selections: [
        {
          node: 'SEL', sceneEnemies: true, candidatePool: 1, maxTargets: 1, unlimitedTargets: true,
          centerReference: 2, excludeCenterTarget: true, centerMaxDistance: 5, executionMode: 1,
          filters: [{ kind: 'TargetAlive' }],
          priorities: ['TargetLeastHealth', 'TargetAttributePriority'],
          priorityEntries: [
            { kind: 'TargetLeastHealth', descending: true, attributeUid: '' },
            { kind: 'TargetAttributePriority', descending: true, attributeUid: 'atk' }
          ]
        },
        {
          node: 'CNT', sceneEnemies: true, candidatePool: 1, maxTargets: 1, unlimitedTargets: true,
          centerReference: 2, excludeCenterTarget: true, centerMaxDistance: 5, executionMode: 0,
          filters: [{ kind: 'TargetAlive' }],
          priorities: ['TargetNearest'],
          priorityEntries: [{ kind: 'TargetNearest', descending: false, attributeUid: '' }]
        }
      ]
    }],
    statuses: []
  };

  const gHero = makeUnit('GH', 'friendly', 0, 0, 500, 10);
  gHero.stats.recSelDist = 0; gHero.stats.recSelNear = 0; gHero.stats.recCnt = 0; gHero.stats.recCntNear = 0;
  const gCenter = makeUnit('GC', 'hostile', 0, 4, 300, 10);
  const gNearA = makeUnit('GA', 'hostile', 3, 4, 120, 30);    // 3.0m, HP 120, ATK 30 -> #3
  const gNearB = makeUnit('GB', 'hostile', 0, 8, 120, 90);    // 4.0m, HP 120, ATK 90 -> #2
  const gNearC = makeUnit('GC2', 'hostile', -4.5, 4, 260, 50);// 4.5m, HP 260, ATK 50 -> #1
  const gOutD = makeUnit('GD', 'hostile', 0, 10.5, 400, 999); // 6.5m (>5m excluded)
  const rtGraded = LocalSkillRuntime.create(gradedPkg, [gHero, gCenter, gNearA, gNearB, gNearC, gOutD]);
  assert.ok(rtGraded.cast(gHero, gCenter));
  rtGraded.advance(0.1);
  assert.equal(gNearC.stats.chp, 210, '#1 highest HP loses 50');
  assert.equal(gNearB.stats.chp, 90, '#2 tie-broken by ATK desc loses 30');
  assert.equal(gNearA.stats.chp, 110, '#3 loses 10');
  assert.equal(gCenter.stats.chp, 300, 'center target excluded');
  assert.equal(gOutD.stats.chp, 400, '>5m excluded');
  assert.ok(Math.abs(gHero.stats.recSelDist - 4.5) < 1e-4, 'select.distance = #1 distance 4.5m');
  assert.ok(Math.abs(gHero.stats.recSelNear - 3.0) < 1e-4, 'select.nearestDistance = 3.0m');
  assert.equal(gHero.stats.recCnt, 3, 'unlimited CountTargets = 3');
  assert.ok(Math.abs(gHero.stats.recCntNear - 3.0) < 1e-4, 'target.nearestDistance = 3.0m');
}

// H5 parity: OverTimeEffect buffAddLayers, buffAddLayersVar, buffOverrides <- level.*, IndependentInstances,
// SharedCounter, Dispell/Remove by tag + status.removedLayers, VariableType.Random, and multi-level exported packages.
{
  const makeUnit = (id, camp, x, z, hp, atk, crit = 20) => ({
    id, stats: { hp: 5000, chp: hp, atk, def: 0, crit, agi: 10, speed: 100 }, maxHp: 5000,
    tags: [camp], layer: 0, position: [x, 0, z], forward: [0, 0, z < 0 ? 1 : -1],
    hurtCenter: [0, 1, 0], hurtSize: [1.15, 1.4, 1.25]
  });

  // 1) Synthetic IndependentInstances + buffAddLayers=2 + level.* overrides + tag Dispell/Remove + VariableType.Random
  const otePkg = {
    version: 1, id: 99002, targetLimit: 1, name: 'H5动态层数与等级表覆写校验', entry: 'main', randomId: '99002',
    levels: [
      { level: 1, fields: [{ key: 'foyanDuration', value: 2 }, { key: 'foyanRatio', value: 1.2 }, { key: 'foyanCritDown', value: -5 }, { key: 'swordStacks', value: 2 }] },
      { level: 25, fields: [{ key: 'foyanDuration', value: 3 }, { key: 'foyanRatio', value: 1.3 }, { key: 'foyanCritDown', value: -7.5 }, { key: 'swordStacks', value: 2 }] },
      { level: 41, fields: [{ key: 'foyanDuration', value: 3 }, { key: 'foyanRatio', value: 1.5 }, { key: 'foyanCritDown', value: -7.5 }, { key: 'swordStacks', value: 3 }] }
    ],
    graphs: [
      {
        key: 'main', root: 'N0', output: '',
        nodes: [
          { id: 'N0', op: 'Root', inputs: [{ type: 'RootIn', links: [] }], outputs: [{ type: 'RootOut', links: ['ADD_FOYAN', 'ADD_SWORD', 'RAND_REC', 'DISPEL_ONE'] }] },
          { id: 'E_Caster', op: 'Entity', type: 1, inputs: [], outputs: [{ type: 'EntityOut', links: ['ADD_SWORD', 'RAND_REC', 'REC_REMOVED'] }] },
          { id: 'E_Target', op: 'Entity', type: 2, inputs: [], outputs: [{ type: 'EntityOut', links: ['ADD_FOYAN', 'DISPEL_ONE'] }] },
          { id: 'V_FoyanId', op: 'Variable', type: 0, value: 17, inputs: [], outputs: [{ type: 'Variable', links: ['ADD_FOYAN'] }] },
          { id: 'V_SwordId', op: 'Variable', type: 0, value: 21, inputs: [], outputs: [{ type: 'Variable', links: ['ADD_SWORD'] }] },
          { id: 'V_Rand', op: 'Variable', type: 3, value: 0.25, duration: 0.75, inputs: [], outputs: [{ type: 'Variable', links: ['RAND_REC'] }] },
          { id: 'V_RemLayers', op: 'Variable', type: 2, key: 'status.removedLayers', value: -1, inputs: [], outputs: [{ type: 'Variable', links: ['REC_REMOVED'] }] },
          {
            id: 'ADD_FOYAN', op: 'OverTimeEffect', at: 0, type: 0, count: 1, interval: 0, duration: 0, ints: [0],
            buffAddLayers: 2, buffAddLayersVar: '',
            buffOverrides: [
              { uid: 'duration', value: 2, source: 'level.foyanDuration' },
              { uid: 'burnRatio', value: 1.2, source: 'level.foyanRatio' },
              { uid: 'critDelta', value: -5, source: 'level.foyanCritDown' }
            ],
            inputs: [{ type: 'ActionIn', links: ['N0'] }, { type: 'EntityIn', links: ['E_Target'] }, { type: 'CustomVariable', links: ['V_FoyanId'] }, { type: 'ConditionIn', links: [] }],
            outputs: []
          },
          {
            id: 'ADD_SWORD', op: 'OverTimeEffect', at: 0, type: 0, count: 1, interval: 0, duration: 0, ints: [0],
            buffAddLayers: 2, buffAddLayersVar: 'level.swordStacks',
            buffOverrides: [{ uid: 'duration', value: 8, source: '' }],
            inputs: [{ type: 'ActionIn', links: ['N0'] }, { type: 'EntityIn', links: ['E_Caster'] }, { type: 'CustomVariable', links: ['V_SwordId'] }, { type: 'ConditionIn', links: [] }],
            outputs: []
          },
          {
            id: 'RAND_REC', op: 'AttributeChange', at: 0, type: 0, count: 1, interval: 0, duration: 0, ints: [0], strings: ['randSample'],
            inputs: [{ type: 'ActionIn', links: ['N0'] }, { type: 'EntityIn', links: ['E_Caster'] }, { type: 'CustomVariable', links: ['V_Rand'] }],
            outputs: []
          },
          {
            id: 'DISPEL_ONE', op: 'OverTimeEffect', at: 1.5, type: 0, count: 1, interval: 0, duration: 0, ints: [1],
            buffByTag: true, buffTag: 'Burn',
            inputs: [{ type: 'ActionIn', links: ['N0'] }, { type: 'EntityIn', links: ['E_Target'] }, { type: 'CustomVariable', links: [] }, { type: 'ConditionIn', links: [] }],
            outputs: [{ type: 'BranchOutAction', links: ['REC_REMOVED'] }]
          },
          {
            id: 'REC_REMOVED', op: 'AttributeChange', at: 0, type: 0, count: 1, interval: 0, duration: 0, ints: [0], strings: ['removedLayers'],
            inputs: [{ type: 'ActionIn', links: ['DISPEL_ONE'] }, { type: 'EntityIn', links: ['E_Caster'] }, { type: 'CustomVariable', links: ['V_RemLayers'] }],
            outputs: []
          }
        ],
        selections: []
      },
      {
        key: 'foyanTick', root: 'R0', output: '',
        nodes: [
          { id: 'R0', op: 'Root', inputs: [{ type: 'RootIn', links: [] }], outputs: [{ type: 'RootOut', links: ['DOT'] }] },
          { id: 'ET', op: 'Entity', type: 2, inputs: [], outputs: [{ type: 'EntityOut', links: ['DOT'] }] },
          { id: 'EC', op: 'Entity', type: 1, inputs: [], outputs: [{ type: 'EntityOut', links: ['VATK'] }] },
          { id: 'VATK', op: 'Variable', type: 1, key: 'atk', inputs: [{ type: 'EntityIn', links: ['EC'] }], outputs: [{ type: 'Variable', links: ['MUL'] }] },
          { id: 'VRATIO', op: 'Variable', type: 2, key: 'burnRatio', value: 1.2, inputs: [], outputs: [{ type: 'Variable', links: ['MUL'] }] },
          { id: 'VNEG', op: 'Variable', type: 0, value: -1, inputs: [], outputs: [{ type: 'Variable', links: ['NEG'] }] },
          { id: 'MUL', op: 'Math', key: 'Multiply', inputs: [{ type: 'MathIn', links: ['VATK'] }, { type: 'MathIn', links: ['VRATIO'] }], outputs: [{ type: 'Variable', links: ['NEG'] }] },
          { id: 'NEG', op: 'Math', key: 'Multiply', inputs: [{ type: 'MathIn', links: ['MUL'] }, { type: 'MathIn', links: ['VNEG'] }], outputs: [{ type: 'Variable', links: ['DOT'] }] },
          { id: 'DOT', op: 'AttributeChange', at: 0, type: 0, count: 1, interval: 0, duration: 0, ints: [1], strings: ['chp'],
            inputs: [{ type: 'ActionIn', links: ['R0'] }, { type: 'EntityIn', links: ['ET'] }, { type: 'CustomVariable', links: ['NEG'] }], outputs: [] }
        ],
        selections: []
      }
    ],
    statuses: [
      {
        id: 17, key: 'zszs.foyan', graph: 'foyanTick', duration: 2, durationVar: 'duration', interval: 1,
        layered: true, stackingMode: 1, maxLayer: 99, dispellable: true, tags: ['Debuff', 'Burn', 'DoT'],
        variables: [{ uid: 'duration', value: 2 }, { uid: 'burnRatio', value: 1.2 }, { uid: 'critDelta', value: -5 }],
        declaredVars: [{ uid: 'duration', type: 0, defaultValue: 2 }, { uid: 'burnRatio', type: 0, defaultValue: 1.2 }, { uid: 'critDelta', type: 0, defaultValue: -5 }],
        modifiers: [{ attribute: 'crit', op: 0, value: -5, readVariable: true, variableUid: 'critDelta' }]
      },
      {
        id: 21, key: 'zszs.xianjian', graph: '', duration: 8, durationVar: 'duration', interval: 1,
        layered: true, stackingMode: 0, maxLayer: 5, dispellable: true, tags: ['Buff'],
        variables: [{ uid: 'duration', value: 8 }],
        declaredVars: [{ uid: 'duration', type: 0, defaultValue: 8 }],
        modifiers: [{ attribute: 'crit', op: 0, value: 10, readVariable: false, variableUid: '' }]
      }
    ]
  };

  const probeRt = actors => LocalSkillRuntime.create(localBattlePackages[21020], actors);
  // Lv 1: 2 layers of foyan (-5*2 = -10 crit, 2*120 = 240 DoT at t=1), 2 stacks of sword (+10*2 = +20 crit)
  {
    const c1 = makeUnit('C1', 'friendly', 0, -4, 1000, 100, 20), t1 = makeUnit('T1', 'hostile', 0, 4, 1000, 50, 20);
    const sinkEnemy = makeUnit('SE1', 'hostile', 0, 4, 99999, 1, 0), sinkAlly = makeUnit('SA1', 'friendly', 0, -4, 99999, 1, 0);
    const rt = LocalSkillRuntime.create(otePkg, [c1, t1]);
    const snapCrit = (actor, t) => { const pr = probeRt([actor, actor === c1 ? sinkEnemy : sinkAlly]); pr.advance(t); return pr.cast(actor, actor === c1 ? sinkEnemy : sinkAlly).snap.crit; };
    assert.ok(rt.cast(c1, t1, 1));
    assert.ok(c1.stats.randSample >= 0.25 && c1.stats.randSample <= 0.75, 'Random variable in [0.25, 0.75]');
    assert.equal(snapCrit(t1, 0), 10, 'Lv1 2x foyan => 20 - 10 = 10 crit');
    assert.equal(snapCrit(c1, 0), 40, 'Lv1 2x sword => 20 + 20 = 40 crit');
    rt.advance(1.1);
    assert.equal(t1.stats.chp, 760, 'Lv1 t=1s 2 independent layers * 120 = 240 loss');
    rt.advance(1.6); // DISPEL_ONE at t=1.5 removes 1 independent layer!
    assert.equal(c1.stats.removedLayers, 1, 'Tag dispel removed 1 layer');
    assert.equal(snapCrit(t1, 1.6), 15, '1 layer remaining => 20 - 5 = 15 crit');
    rt.advance(2.1);
    assert.equal(t1.stats.chp, 640, 't=2s only 1 remaining layer ticks for 120');
    assert.equal(snapCrit(t1, 2.1), 20, 't>2s foyan expired');
  }
  // Lv 41: 2 layers of foyan (-7.5*2 = -15 crit, duration=3s, burnRatio=1.5 => 2*150=300/tick), 3 stacks of sword (+30 crit)
  {
    const c41 = makeUnit('C41', 'friendly', 0, -4, 2000, 100, 20), t41 = makeUnit('T41', 'hostile', 0, 4, 2000, 50, 20);
    const sinkEnemy = makeUnit('SE41', 'hostile', 0, 4, 99999, 1, 0), sinkAlly = makeUnit('SA41', 'friendly', 0, -4, 99999, 1, 0);
    const rt = LocalSkillRuntime.create(otePkg, [c41, t41]);
    const snapCrit = (actor, t) => { const pr = probeRt([actor, actor === c41 ? sinkEnemy : sinkAlly]); pr.advance(t); return pr.cast(actor, actor === c41 ? sinkEnemy : sinkAlly).snap.crit; };
    assert.ok(rt.cast(c41, t41, 41));
    assert.equal(snapCrit(t41, 0), 5, 'Lv41 2x foyan => 20 - 15 = 5 crit');
    assert.equal(snapCrit(c41, 0), 50, 'Lv41 3x sword => 20 + 30 = 50 crit');
    rt.advance(1.1);
    assert.equal(t41.stats.chp, 1700, 'Lv41 t=1s 2 * 150 = 300');
    rt.advance(3.1); // 1 layer dispelled at 1.5s, 1 layer ticks at t=2s and t=3s (duration=3s!) -> 1700 - 150 - 150 = 1400
    assert.equal(t41.stats.chp, 1400, 'Lv41 duration=3s ticks at t=2s and t=3s');
    assert.equal(snapCrit(t41, 3.1), 20, 'Lv41 t>3s foyan expired');
  }

  // 2) Verify exported 24110 (沧浪剑法) and 26040 (千手如来掌) level-driven Buff overrides when re-exported
  if (localBattlePackages[24110]?.levels?.length) {
    for (const [lv, expectedSpeed, checkTimeActive, checkTimeExpired] of [[1, 85, 5.1, 5.7], [10, 80, 5.1, 5.7], [16, 75, 6.1, 6.7]]) {
      const p = hero(), e = eagle();
      e.stats.hp = 100000; e.stats.chp = 100000; e.stats.agi = -9999;
      const rt = LocalSkillRuntime.create(localBattlePackages[24110], [p, e]);
      rt.cast(p, e, lv);
      rt.advance(1.2);
      assert.ok(Math.abs(LocalSkillRuntime.speed(e) - expectedSpeed) < 0.05, `24110 Lv${lv} speed=${LocalSkillRuntime.speed(e)} expected ${expectedSpeed}`);
      rt.advance(checkTimeActive);
      assert.ok(Math.abs(LocalSkillRuntime.speed(e) - expectedSpeed) < 0.05, `24110 Lv${lv} still slowed at t=${checkTimeActive}`);
      rt.advance(checkTimeExpired);
      assert.equal(LocalSkillRuntime.speed(e), 100, `24110 Lv${lv} slow expired at t=${checkTimeExpired}`);
    }
  }
  if (localBattlePackages[26040]?.levels?.length) {
    for (const [lv, expectedCritDelta, activeAt, expiredAt] of [[1, 20, 3.8, 4.5], [10, 25, 3.8, 4.5], [41, 30, 4.8, 5.5]]) {
      const p = hero(), e = eagle(), sink = eagle();
      const baseCrit = p.stats.crit;
      const rt = LocalSkillRuntime.create(localBattlePackages[26040], [p, e]);
      const snapCrit = t => { const pr = probeRt([p, sink]); pr.advance(t); return pr.cast(p, sink).snap.crit; };
      rt.cast(p, e, lv);
      rt.advance(0.5);
      assert.equal(snapCrit(0.5), baseCrit + expectedCritDelta, `26040 Lv${lv} crit bonus`);
      rt.advance(activeAt);
      assert.equal(snapCrit(activeAt), baseCrit + expectedCritDelta, `26040 Lv${lv} active at ${activeAt}`);
      rt.advance(expiredAt);
      assert.equal(snapCrit(expiredAt), baseCrit, `26040 Lv${lv} expired at ${expiredAt}`);
    }
  }
}

// H5 parity: VariableRange (区间判断) 4 open/closed modes x Inside/Outside, dynamic bounds, degenerate & inverted intervals, NaN.
{
  const evalRangeInRuntime = (xVal, aVal, bVal, boundaryMode, rangeScope, useDynamic = false) => {
    const pkg = {
      version: 1, id: 99003, targetLimit: 1, name: 'H5区间判断校验', entry: 'main', randomId: '99003',
      castWithoutTarget: true,
      levels: [{ level: 1, fields: [{ key: 'lo', value: aVal }, { key: 'hi', value: bVal }] }],
      graphs: [{
        key: 'main', root: 'N0', output: '',
        nodes: [
          { id: 'N0', op: 'Root', inputs: [{ type: 'RootIn', links: [] }], outputs: [{ type: 'RootOut', links: ['ACT', 'BR'] }] },
          { id: 'EC', op: 'Entity', type: 1, inputs: [], outputs: [{ type: 'EntityOut', links: ['ACT', 'BT', 'BF'] }] },
          { id: 'VX', op: 'Variable', type: 0, value: xVal, inputs: [], outputs: [{ type: 'Variable', links: ['VR'] }] },
          useDynamic
            ? { id: 'VA', op: 'Variable', type: 2, key: 'level.lo', value: 0, inputs: [], outputs: [{ type: 'Variable', links: ['VR'] }] }
            : { id: 'VA', op: 'Variable', type: 0, value: aVal, inputs: [], outputs: [{ type: 'Variable', links: ['VR'] }] },
          useDynamic
            ? { id: 'VB', op: 'Variable', type: 2, key: 'level.hi', value: 0, inputs: [], outputs: [{ type: 'Variable', links: ['VR'] }] }
            : { id: 'VB', op: 'Variable', type: 0, value: bVal, inputs: [], outputs: [{ type: 'Variable', links: ['VR'] }] },
          { id: 'V1', op: 'Variable', type: 0, value: 1, inputs: [], outputs: [{ type: 'Variable', links: ['ACT', 'BT'] }] },
          { id: 'V2', op: 'Variable', type: 0, value: 2, inputs: [], outputs: [{ type: 'Variable', links: ['BF'] }] },
          {
            id: 'VR', op: 'VariableRange', ints: [boundaryMode, rangeScope],
            inputs: [{ type: 'CustomVariable', links: ['VX'] }, { type: 'CustomVariable', links: ['VA'] }, { type: 'CustomVariable', links: ['VB'] }],
            outputs: [{ type: 'ConditionOut', links: ['ACT', 'BR'] }]
          },
          {
            id: 'ACT', op: 'AttributeChange', at: 0, type: 0, count: 1, interval: 0, duration: 0, ints: [0], strings: ['preHit'],
            inputs: [{ type: 'ActionIn', links: ['N0'] }, { type: 'EntityIn', links: ['EC'] }, { type: 'CustomVariable', links: ['V1'] }, { type: 'ConditionIn', links: ['VR'] }],
            outputs: []
          },
          {
            id: 'BR', op: 'Branch', key: 'Action',
            inputs: [{ type: 'BranchIn', links: ['VR'] }, { type: 'BranchInAction', links: ['N0'] }],
            outputs: [{ type: 'BranchOutAction', links: ['BT'] }, { type: 'BranchOutAction', links: ['BF'] }]
          },
          {
            id: 'BT', op: 'AttributeChange', at: 0, type: 0, count: 1, interval: 0, duration: 0, ints: [0], strings: ['branchRes'],
            inputs: [{ type: 'ActionIn', links: ['BR'] }, { type: 'EntityIn', links: ['EC'] }, { type: 'CustomVariable', links: ['V1'] }],
            outputs: []
          },
          {
            id: 'BF', op: 'AttributeChange', at: 0, type: 0, count: 1, interval: 0, duration: 0, ints: [0], strings: ['branchRes'],
            inputs: [{ type: 'ActionIn', links: ['BR'] }, { type: 'EntityIn', links: ['EC'] }, { type: 'CustomVariable', links: ['V2'] }],
            outputs: []
          }
        ],
        selections: []
      }],
      statuses: []
    };
    const u = {
      id: 'U', stats: { hp: 100, chp: 100, atk: 10, preHit: 0, branchRes: 0 }, maxHp: 100,
      tags: ['friendly'], layer: 0, position: [0, 0, 0], forward: [0, 0, 1], hurtCenter: [0, 1, 0], hurtSize: [1, 1, 1]
    };
    const rt = LocalSkillRuntime.create(pkg, [u]);
    assert.ok(rt.cast(u, null, 1));
    rt.advance(0.05);
    const passed = u.stats.preHit === 1;
    assert.equal(u.stats.branchRes, passed ? 1 : 2, 'Action precondition and Branch must agree');
    return passed;
  };

  // 40-case truth table on [2, 5]: points 1, 2, 3.5, 5, 6
  const points = [1, 2, 3.5, 5, 6];
  const expectedInside = [
    [false, true, true, true, false],   // 0: Closed [2, 5]
    [false, false, true, false, false], // 1: Open (2, 5)
    [false, true, true, false, false],  // 2: LeftClosedRightOpen [2, 5)
    [false, false, true, true, false]   // 3: LeftOpenRightClosed (2, 5]
  ];
  for (let mode = 0; mode < 4; mode++) {
    for (let pi = 0; pi < points.length; pi++) {
      const exp = expectedInside[mode][pi];
      assert.equal(evalRangeInRuntime(points[pi], 2, 5, mode, 0, pi % 2 === 1), exp, `mode=${mode} Inside x=${points[pi]}`);
      assert.equal(evalRangeInRuntime(points[pi], 2, 5, mode, 1, pi % 2 === 0), !exp, `mode=${mode} Outside x=${points[pi]}`);
    }
  }
  // Degenerate point interval A == B == 4
  assert.equal(evalRangeInRuntime(4, 4, 4, 0, 0), true, '[4, 4] Inside at 4');
  assert.equal(evalRangeInRuntime(4, 4, 4, 0, 1), false, '[4, 4] Outside at 4');
  for (const mode of [1, 2, 3]) {
    assert.equal(evalRangeInRuntime(4, 4, 4, mode, 0), false, `open/half-open (4,4) mode=${mode} Inside`);
    assert.equal(evalRangeInRuntime(4, 4, 4, mode, 1), true, `open/half-open (4,4) mode=${mode} Outside`);
  }
  // Inverted bounds A > B ([8, 3]) => empty interval
  for (let mode = 0; mode < 4; mode++) {
    assert.equal(evalRangeInRuntime(5, 8, 3, mode, 0), false, `inverted [8,3] mode=${mode} Inside`);
    assert.equal(evalRangeInRuntime(5, 8, 3, mode, 1), true, `inverted [8,3] mode=${mode} Outside`);
    assert.equal(evalRangeInRuntime(NaN, 2, 5, mode, 0), false, `NaN Inside mode=${mode}`);
    assert.equal(evalRangeInRuntime(NaN, 2, 5, mode, 1), false, `NaN Outside mode=${mode}`);
  }
}

// Piecewise SkillFormula parity (Branch(Variable) as g.output + VariableRange + VariableCompare + ConditionGroup And/Or/Nor/Xor)
{
  // Mirrors Unity SkillFormulaBranchRegression piecewise formula:
  // ratio = Target.chp / Target.hp
  // Segment 1: ratio in [0, 0.3) AND level.tier >= 2 => atk * 3.0
  // Segment 2: ratio in [0.3, 0.7]                   => atk * 2.0
  // Segment 3: ratio > 0.7                           => atk * 1.0
  // Fallback:                                        => atk * 1.25
  const makePiecewisePkg = (skillLevel) => ({
    version: 1, id: 999904, name: 'PiecewiseFormulaParity', entry: 'main', targetLimit: 1, castWithoutTarget: false,
    levels: [
      { level: 1, fields: [{ key: 'tier', value: 1 }] },
      { level: 2, fields: [{ key: 'tier', value: 2 }] }
    ],
    graphs: [
      {
        key: 'main', root: 'R0', output: '',
        nodes: [
          { id: 'R0', op: 'Root', inputs: [], outputs: [{ type: 'RootOut', links: ['FI'] }] },
          { id: 'ED', op: 'Entity', type: 1, inputs: [], outputs: [{ type: 'EntityOut', links: ['FI'] }] },
          { id: 'ET', op: 'Entity', type: 2, inputs: [], outputs: [{ type: 'EntityOut', links: ['FI'] }] },
          { id: 'VL', op: 'Variable', type: 0, value: skillLevel, inputs: [], outputs: [{ type: 'Variable', links: ['FI'] }] },
          {
            id: 'FI', op: 'FormulaImpact', at: 0, type: 0, count: 1, interval: 0, duration: 0, segment: 1, share: 100,
            levels: [
              { level: 1, fields: [{ key: 'tier', value: 1 }] },
              { level: 2, fields: [{ key: 'tier', value: 2 }] }
            ],
            stages: [
              { id: 'damage', kind: 'BaseDamage', formula: 'piecewise_dmg', conditionChance: '' },
              { id: 'health', kind: 'ApplyHealth', formula: '', conditionChance: '' }
            ],
            inputs: [
              { type: 'ActionIn', links: ['R0'] },
              { type: 'EntityIn', links: ['ED'] },
              { type: 'EntityIn', links: ['ET'] },
              { type: 'CustomVariable', links: ['VL'] }
            ],
            outputs: []
          }
        ],
        selections: []
      },
      {
        key: 'piecewise_dmg', root: 'FR0', output: 'BR_TOP',
        nodes: [
          { id: 'FR0', op: 'Root', inputs: [], outputs: [] },
          { id: 'FD', op: 'Entity', type: 1, inputs: [], outputs: [] },
          { id: 'FT', op: 'Entity', type: 2, inputs: [], outputs: [] },
          { id: 'VATK', op: 'Variable', type: 1, key: 'atk', inputs: [{ type: 'EntityIn', links: ['FD'] }], outputs: [] },
          { id: 'VCHP', op: 'Variable', type: 1, key: 'chp', inputs: [{ type: 'EntityIn', links: ['FT'] }], outputs: [] },
          { id: 'VHP', op: 'Variable', type: 1, key: 'hp', inputs: [{ type: 'EntityIn', links: ['FT'] }], outputs: [] },
          { id: 'MRATIO', op: 'Math', key: 'Divide', inputs: [{ type: 'MathIn', links: ['VCHP'] }, { type: 'MathIn', links: ['VHP'] }], outputs: [] },
          { id: 'VTIER', op: 'Variable', type: 2, key: 'level.tier', value: 1, inputs: [], outputs: [] },
          { id: 'C0', op: 'Variable', type: 0, value: 0, inputs: [], outputs: [] },
          { id: 'C03', op: 'Variable', type: 0, value: 0.3, inputs: [], outputs: [] },
          { id: 'C07', op: 'Variable', type: 0, value: 0.7, inputs: [], outputs: [] },
          { id: 'C1', op: 'Variable', type: 0, value: 1, inputs: [], outputs: [] },
          { id: 'C125', op: 'Variable', type: 0, value: 1.25, inputs: [], outputs: [] },
          { id: 'C2', op: 'Variable', type: 0, value: 2, inputs: [], outputs: [] },
          { id: 'C3', op: 'Variable', type: 0, value: 3, inputs: [], outputs: [] },
          { id: 'RNG_LOW', op: 'VariableRange', ints: [2, 0], inputs: [{ type: 'CustomVariable', links: ['MRATIO'] }, { type: 'CustomVariable', links: ['C0'] }, { type: 'CustomVariable', links: ['C03'] }], outputs: [] },
          { id: 'CMP_TIER', op: 'VariableCompare', ints: [1], inputs: [{ type: 'CustomVariable', links: ['VTIER'] }, { type: 'CustomVariable', links: ['C2'] }], outputs: [] },
          { id: 'CG_SEG1', op: 'ConditionGroup', key: 'And', inputs: [{ type: 'ConditionIn', links: ['RNG_LOW', 'CMP_TIER'] }], outputs: [] },
          { id: 'RNG_MID', op: 'VariableRange', ints: [0, 0], inputs: [{ type: 'CustomVariable', links: ['MRATIO'] }, { type: 'CustomVariable', links: ['C03'] }, { type: 'CustomVariable', links: ['C07'] }], outputs: [] },
          { id: 'CMP_HI', op: 'VariableCompare', ints: [0], inputs: [{ type: 'CustomVariable', links: ['MRATIO'] }, { type: 'CustomVariable', links: ['C07'] }], outputs: [] },
          { id: 'MD3', op: 'Math', key: 'Multiply', inputs: [{ type: 'MathIn', links: ['VATK'] }, { type: 'MathIn', links: ['C3'] }], outputs: [] },
          { id: 'MD2', op: 'Math', key: 'Multiply', inputs: [{ type: 'MathIn', links: ['VATK'] }, { type: 'MathIn', links: ['C2'] }], outputs: [] },
          { id: 'MD1', op: 'Math', key: 'Multiply', inputs: [{ type: 'MathIn', links: ['VATK'] }, { type: 'MathIn', links: ['C1'] }], outputs: [] },
          { id: 'MD125', op: 'Math', key: 'Multiply', inputs: [{ type: 'MathIn', links: ['VATK'] }, { type: 'MathIn', links: ['C125'] }], outputs: [] },
          { id: 'BR_HI', op: 'Branch', key: 'Variable', inputs: [{ type: 'BranchIn', links: ['CMP_HI'] }, { type: 'BranchInValue', links: ['MD1'] }, { type: 'BranchInValue', links: ['MD125'] }], outputs: [] },
          { id: 'BR_MID', op: 'Branch', key: 'Variable', inputs: [{ type: 'BranchIn', links: ['RNG_MID'] }, { type: 'BranchInValue', links: ['MD2'] }, { type: 'BranchInValue', links: ['BR_HI'] }], outputs: [] },
          { id: 'BR_TOP', op: 'Branch', key: 'Variable', inputs: [{ type: 'BranchIn', links: ['CG_SEG1'] }, { type: 'BranchInValue', links: ['MD3'] }, { type: 'BranchInValue', links: ['BR_MID'] }], outputs: [] }
        ],
        selections: []
      }
    ],
    statuses: []
  });

  for (const [lvl, initChp, expLoss] of [
    [2, 200, 150],
    [1, 200, 62.5],
    [2, 300, 100],
    [1, 700, 100],
    [2, 800, 50]
  ]) {
    const hero = {
      id: 'H', stats: { hp: 1000, chp: 1000, atk: 50 }, maxHp: 1000,
      tags: ['friendly'], layer: 0, position: [0, 0, 0], forward: [0, 0, 1], hurtCenter: [0, 1, 0], hurtSize: [1, 1, 1]
    };
    const foe = {
      id: 'F', stats: { hp: 1000, chp: initChp, atk: 10 }, maxHp: 1000,
      tags: ['hostile'], layer: 0, position: [0, 0, 3], forward: [0, 0, -1], hurtCenter: [0, 1, 0], hurtSize: [1, 1, 1]
    };
    const rt = LocalSkillRuntime.create(makePiecewisePkg(lvl), [hero, foe]);
    assert.ok(rt.cast(hero, foe, lvl));
    rt.advance(0.05);
    assert.ok(Math.abs(foe.stats.chp - (initChp - expLoss)) < 1e-4,
      `H5 piecewise SkillFormula L${lvl} chp=${initChp} expected=${initChp - expLoss} got=${foe.stats.chp}`);
  }
}
console.log(localBattleSkillIds.length + ' skill packages and icons passed, including five Unity damage baselines, graded target selection, external provider, conditional branches, and level-table OverTimeEffect parity.');

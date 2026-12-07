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
console.log(localBattleSkillIds.length + ' skill packages and icons passed, including five Unity damage baselines, graded target selection, external provider, and conditional branches.');

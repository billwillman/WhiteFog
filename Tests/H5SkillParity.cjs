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
  runtime.advance(3.4);
  assert.ok(events.some(e => e.kind === 'animation' && e.motion), pkg.name);
  assert.ok(events.some(e => e.kind === 'hit' || e.kind === 'evade'), pkg.name);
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
console.log(localBattleSkillIds.length + ' skill packages and icons passed, including five Unity damage baselines and conditional branches.');

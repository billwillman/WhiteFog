// Run with node Tests/H5AreaPointSamplingParity.cjs
const assert = require('node:assert/strict');
const fs = require('node:fs');
const path = require('node:path');
const vm = require('node:vm');

const demo = path.join(__dirname, '../QingyunSect/LoginDemo');
global.window = global;
function load(file) {
  vm.runInThisContext(fs.readFileSync(path.join(demo, file), 'utf8'), { filename: file });
}
load('battle-art/skills/index.js');
load('local-skill-runtime.js');

function makeActor(id, sideTag, x, z) {
  return {
    id,
    stats: { chp: 100, hp: 100, atk: 20, def: 0, speed: 100, agi: 0, crit: 0 },
    maxHp: 100,
    tags: [sideTag],
    layer: 0,
    position: [x, 0, z],
    forward: [0, 0, z < 0 ? 1 : -1],
    hurtCenter: [0, 1, 0],
    hurtSize: [1.2, 1.6, 1.2]
  };
}

function basePkg(nodes, selections = []) {
  return {
    version: 1,
    id: 999001,
    name: 'AreaPointSamplingParity',
    entry: 'main',
    targetLimit: 1,
    castWithoutTarget: true,
    statuses: [],
    graphs: [{
      key: 'main',
      root: 'root',
      selections,
      nodes: [
        { id: 'root', op: 'Root', inputs: [], outputs: [{ type: 'ActionOut', links: ['sample'] }] },
        { id: 'eCaster', op: 'Entity', type: 1, inputs: [], outputs: [] },
        { id: 'eTarget', op: 'Entity', type: 2, inputs: [], outputs: [] },
        { id: 'vCount', op: 'Variable', type: 0, value: 4, inputs: [], outputs: [] },
        ...nodes
      ]
    }]
  };
}

// 1. Circle annulus + minPointSpacing + pointInterval + deterministic seed + filter modes + AreaWarning & Effect
{
  const pkg = basePkg([
    {
      id: 'sample', op: 'SampleAreaPoints', type: 0, at: 0, count: 1, interval: 0,
      inputs: [
        { type: 'ActionIn', links: [] },
        { type: 'EntityIn', links: ['eTarget'] },
        { type: 'EntityIn', links: [] },
        { type: 'VariableIn', links: ['vCount'] }
      ],
      outputs: [{ type: 'BranchOutAction', links: ['warnAll', 'fxIdx', 'fxLast'] }],
      areaSample: {
        centerMode: 0, facingMode: 0, shape: 0, distribution: 0,
        outerRadius: 4, innerRadius: 1.5, minPointSpacing: 1.0,
        pointInterval: 0.25, cancelRemainingOnInterrupt: true
      }
    },
    {
      id: 'warnAll', op: 'AreaWarning', type: 0, at: 0, count: 1, interval: 0,
      sampledPointUsage: 1, samplePointFilterMode: 0,
      ints: [1, 1], floats: [0, 0, 0.3, 0, 2, 120, 2, 1, 1.0], flags: [true], duration: 1.0, fx: 'gold_ring',
      inputs: [{ type: 'ActionIn', links: [] }, { type: 'EntityIn', links: ['eCaster'] }],
      outputs: []
    },
    {
      id: 'fxIdx', op: 'Effect', type: 0, at: 0, count: 1, interval: 0,
      sampledPointUsage: 1, samplePointFilterMode: 1, samplePointIndicesSpec: '1, 3-4',
      fx: 'spark', value: 0.5, offset: { x: 0, y: 0, z: 0 }, visualRotation: { x: 0, y: 0, z: 0 }, effectScale: 1,
      inputs: [{ type: 'ActionIn', links: [] }, { type: 'EntityIn', links: ['eCaster'] }, { type: 'EntityIn', links: ['eTarget'] }],
      outputs: []
    },
    {
      id: 'fxLast', op: 'Effect', type: 0, at: 0, count: 1, interval: 0,
      sampledPointUsage: 1, samplePointFilterMode: 2,
      fx: 'finale', value: 0.5, offset: { x: 0, y: 0, z: 0 }, visualRotation: { x: 0, y: 0, z: 0 }, effectScale: 1,
      inputs: [{ type: 'ActionIn', links: [] }, { type: 'EntityIn', links: ['eCaster'] }, { type: 'EntityIn', links: ['eTarget'] }],
      outputs: []
    }
  ]);

  const run = seed => {
    const caster = makeActor('caster', 'friendly', 0, -4);
    const target = makeActor('target', 'hostile', 0, 4);
    const events = [];
    const rt = LocalSkillRuntime.create(pkg, [caster, target], e => events.push(e), seed);
    rt.cast(caster, target);
    rt.advance(2.0);
    return events;
  };
  const evA = run(12345), evB = run(12345);
  const ptsA = evA.filter(e => e.kind === 'sampleAreaPoint');
  const ptsB = evB.filter(e => e.kind === 'sampleAreaPoint');
  assert.equal(ptsA.length, 4, 'Must emit 4 sampled points');
  assert.deepEqual(ptsA.map(p => p.point), ptsB.map(p => p.point), 'Same seed must produce identical sampled points');
  // Check staggered times: 0, 0.25, 0.50, 0.75
  for (let i = 0; i < 4; i++) {
    assert.ok(Math.abs(ptsA[i].time - i * 0.25) < 1e-6, 'Point interval time mismatch at ' + i);
    const r = Math.hypot(ptsA[i].point[0] - 0, ptsA[i].point[2] - 4);
    assert.ok(r >= 1.5 - 1e-4 && r <= 4.0 + 1e-4, 'Point must lie inside annulus [1.5, 4.0], got ' + r);
  }
  const warns = evA.filter(e => e.kind === 'areaWarning');
  assert.equal(warns.length, 4, 'EveryPoint AreaWarning should fire 4 times');
  assert.equal(warns[0].actor, null, 'AtSampledPoint AreaWarning has null actor');
  const fxIdx = evA.filter(e => e.kind === 'effect' && e.effect === 'spark');
  assert.equal(fxIdx.length, 3, 'SpecificIndices "1, 3-4" should fire 3 times');
  const fxLast = evA.filter(e => e.kind === 'effect' && e.effect === 'finale');
  assert.equal(fxLast.length, 1, 'LastPoint should fire exactly once');
  assert.ok(Math.abs(fxLast[0].time - 0.75) < 1e-6, 'LastPoint should fire on the 4th point');
}

// 2. Stratified shapes (Ellipse, Sector, Rectangle) + SelectTarget CenterReference.SampledPoint (4)
for (const [label, areaSample, check] of [
  ['Ellipse', { shape: 1, distribution: 1, ellipseRadiusX: 3, ellipseRadiusZ: 5, innerRatio: 0.2, jitterRatio: 0.3 },
    pt => { const v = (pt[0] / 3) ** 2 + ((pt[2] - 4) / 5) ** 2; assert.ok(v >= 0.04 - 1e-3 && v <= 1.0 + 1e-3); }],
  ['Sector', { shape: 2, distribution: 1, outerRadius: 5, innerRadius: 1, sectorAngle: 90, jitterRatio: 0.25 },
    pt => { const r = Math.hypot(pt[0], pt[2] - 4); assert.ok(r >= 1 - 1e-3 && r <= 5 + 1e-3); assert.ok(pt[2] >= 4 - 1e-3); }],
  ['Rectangle', { shape: 3, distribution: 1, rectWidth: 6, rectLength: 4, jitterRatio: 0.35 },
    pt => { assert.ok(Math.abs(pt[0]) <= 3 + 1e-3 && Math.abs(pt[2] - 4) <= 2 + 1e-3); }]
]) {
  const pkg = basePkg([
    {
      id: 'sample', op: 'SampleAreaPoints', type: 0, at: 0, count: 1, interval: 0,
      inputs: [{ type: 'ActionIn', links: [] }, { type: 'EntityIn', links: ['eTarget'] }, { type: 'EntityIn', links: [] }, { type: 'VariableIn', links: ['vCount'] }],
      outputs: [{ type: 'BranchOutAction', links: ['sel'] }],
      areaSample: { centerMode: 0, facingMode: 0, ...areaSample }
    },
    {
      id: 'sel', op: 'SelectTarget', type: 0, at: 0, count: 1, interval: 0,
      inputs: [{ type: 'ActionIn', links: [] }],
      outputs: [{ type: 'BranchOutAction', links: ['sig'] }]
    },
    {
      id: 'sig', op: 'Event', type: 0, at: 0, count: 1, interval: 0,
      strings: ['picked'], flags: [true, false, false, false],
      inputs: [{ type: 'ActionIn', links: [] }, { type: 'EntityIn', links: ['eSel'] }, { type: 'VariableIn', links: ['vIdx'] }],
      outputs: []
    },
    { id: 'eSel', op: 'Entity', type: 6, inputs: [], outputs: [] },
    { id: 'vIdx', op: 'Variable', type: 2, key: 'sample.index', value: 0, inputs: [], outputs: [] }
  ], [{
    node: 'sel', maxTargets: 1, candidatePool: 1, centerReference: 4, centerMaxDistance: 12,
    filters: [{ kind: 'TargetAlive' }], priorities: ['TargetNearest']
  }]);
  const caster = makeActor('caster', 'friendly', 0, -4);
  const target = makeActor('target', 'hostile', 0, 4);
  const events = [];
  const rt = LocalSkillRuntime.create(pkg, [caster, target], e => events.push(e), 42);
  rt.cast(caster, target);
  rt.advance(1.0);
  const pts = events.filter(e => e.kind === 'sampleAreaPoint');
  assert.equal(pts.length, 4, label + ' must emit 4 points');
  for (const p of pts) check(p.point);
  const sigs = events.filter(e => e.kind === 'signal' && e.name === 'picked');
  assert.deepEqual(sigs.map(s => s.value), [1, 2, 3, 4], label + ' sample.index must propagate to downstream');
}

// 3. Projectile DropFromAboveSampledPoint (3) + triggerOnPointArrival
{
  const pkg = basePkg([
    {
      id: 'sample', op: 'SampleAreaPoints', type: 0, at: 0, count: 1, interval: 0,
      inputs: [{ type: 'ActionIn', links: [] }, { type: 'EntityIn', links: ['eCaster'] }, { type: 'EntityIn', links: [] }, { type: 'VariableIn', links: ['vOne'] }],
      outputs: [{ type: 'BranchOutAction', links: ['dropShot'] }],
      areaSample: { centerMode: 0, facingMode: 3, localOffset: { x: 4, y: 0, z: 4 }, shape: 0, distribution: 0, outerRadius: 0.01, innerRadius: 0 }
    },
    { id: 'vOne', op: 'Variable', type: 0, value: 1, inputs: [], outputs: [] },
    {
      id: 'dropShot', op: 'Projectile', type: 0, at: 0, count: 1, interval: 0,
      sampledPointUsage: 3, sampledPointSpawnOffset: { x: 0, y: 10, z: 0 }, triggerOnPointArrival: true,
      speed: 20, acceleration: 0, progressMode: 0, trajectory: 0,
      from: { x: 0, y: 0, z: 0 }, to: { x: 0, y: 0, z: 0 },
      size: { x: 0.5, y: 0.5, z: 0.5 }, offset: { x: 0, y: 0, z: 0 }, open: 0, window: 0,
      mask: 1, recipients: 0, hitTagMode: 0, hitRelation: 0, tags: [],
      inputs: [{ type: 'ActionIn', links: [] }, { type: 'EntityIn', links: ['eCaster'] }, { type: 'EntityIn', links: [] }],
      outputs: [{ type: 'BranchOutAction', links: ['impactFx'] }]
    },
    {
      id: 'impactFx', op: 'Effect', type: 0, at: 0, count: 1, interval: 0,
      sampledPointUsage: 1, fx: 'meteor_boom', value: 0.8,
      offset: { x: 0, y: 0, z: 0 }, visualRotation: { x: 0, y: 0, z: 0 }, effectScale: 1,
      inputs: [{ type: 'ActionIn', links: [] }, { type: 'EntityIn', links: ['eCaster'] }, { type: 'EntityIn', links: ['eTarget'] }],
      outputs: []
    }
  ]);
  const caster = makeActor('caster', 'friendly', 0, -4);
  const farEnemy = makeActor('target', 'hostile', 12, 12); // far away so drop hits ground without colliding
  const events = [];
  const rt = LocalSkillRuntime.create(pkg, [caster, farEnemy], e => events.push(e), 7);
  rt.cast(caster, farEnemy);
  rt.advance(2.0);
  const launch = events.find(e => e.kind === 'launch');
  assert.ok(launch, 'DropFromAboveSampledPoint must launch');
  assert.ok(Math.abs(launch.shot.start[1] - 10) < 1e-4, 'Drop projectile must start at y=10');
  const arrival = events.find(e => e.kind === 'pointArrival');
  assert.ok(arrival, 'Drop projectile must emit pointArrival upon reaching sampled point');
  assert.ok(Math.abs(arrival.time - 0.5) < 1e-3, '10m drop at 20m/s should arrive at t=0.5s, got ' + arrival.time);
  const boom = events.find(e => e.kind === 'effect' && e.effect === 'meteor_boom');
  assert.ok(boom, 'triggerOnPointArrival must trigger downstream meteor_boom effect');
}

console.log('H5 AreaPointSampling & AreaWarning parity passed: 4 shapes, spacing, filters, vars, SelectTarget, Effect, AreaWarning, and DropFromAbove arrival.');

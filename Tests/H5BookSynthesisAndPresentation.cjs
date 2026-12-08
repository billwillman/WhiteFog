// Run with node Tests/H5BookSynthesisAndPresentation.cjs
// Verifies H5 1-10 skill icons & quality frames, unrestricted Q1->Q10 book synthesis
// (including Q4->Q5->Q6->Q7->Q8->Q9->Q10 and non-H5 skills), UI panels, and protagonist GLB/VFX packages.
'use strict';

const assert = require('node:assert/strict');
const crypto = require('node:crypto');
const fs = require('node:fs');
const path = require('node:path');
const vm = require('node:vm');

const loginDemo = path.join(__dirname, '../QingyunSect/LoginDemo');

class El {
  constructor(tag) {
    this.tagName = tag.toUpperCase();
    this.className = '';
    this.id = '';
    this.textContent = '';
    this.hidden = false;
    this.disabled = false;
    this.open = false;
    this.title = '';
    this.src = '';
    this.alt = '';
    this.type = '';
    this.dataset = {};
    this.attributes = new Map();
    this.children = [];
    this.parentNode = null;
    this.listeners = new Map();
    this.style = {
      props: new Map(),
      setProperty(k, v) { this.props.set(k, v); },
      getPropertyValue(k) { return this.props.get(k) || ''; },
    };
    const self = this;
    this.classList = {
      add(...cs) { const s = new Set(self.className.split(/\s+/).filter(Boolean)); cs.forEach(c => s.add(c)); self.className = [...s].join(' '); },
      remove(...cs) { const s = new Set(self.className.split(/\s+/).filter(Boolean)); cs.forEach(c => s.delete(c)); self.className = [...s].join(' '); },
      toggle(c, force) { const has = self.className.split(/\s+/).includes(c); const on = force === undefined ? !has : !!force; if (on) this.add(c); else this.remove(c); return on; },
      contains(c) { return self.className.split(/\s+/).includes(c); },
    };
  }
  setAttribute(k, v) {
    this.attributes.set(k, String(v));
    if (k.startsWith('data-')) {
      const camel = k.slice(5).replace(/-([a-z])/g, (_, ch) => ch.toUpperCase());
      this.dataset[camel] = String(v);
    }
  }
  getAttribute(k) { return this.attributes.get(k) ?? null; }
  hasAttribute(k) {
    if (this.attributes.has(k)) return true;
    if (k.startsWith('data-')) {
      const camel = k.slice(5).replace(/-([a-z])/g, (_, ch) => ch.toUpperCase());
      return camel in this.dataset;
    }
    return false;
  }
  append(...nodes) {
    for (const n of nodes) {
      const el = typeof n === 'string' ? Object.assign(new El('#text'), { textContent: n }) : n;
      if (el.parentNode) el.remove();
      el.parentNode = this;
      this.children.push(el);
    }
  }
  prepend(...nodes) {
    for (const n of [...nodes].reverse()) {
      const el = typeof n === 'string' ? Object.assign(new El('#text'), { textContent: n }) : n;
      if (el.parentNode) el.remove();
      el.parentNode = this;
      this.children.unshift(el);
    }
  }
  after(node) {
    if (!this.parentNode) return;
    const idx = this.parentNode.children.indexOf(this);
    node.parentNode = this.parentNode;
    this.parentNode.children.splice(idx + 1, 0, node);
  }
  before(node) {
    if (!this.parentNode) return;
    const idx = this.parentNode.children.indexOf(this);
    node.parentNode = this.parentNode;
    this.parentNode.children.splice(idx, 0, node);
  }
  insertBefore(node, ref) {
    const idx = this.children.indexOf(ref);
    node.parentNode = this;
    if (idx < 0) this.children.push(node);
    else this.children.splice(idx, 0, node);
  }
  replaceWith(node) {
    if (!this.parentNode) return;
    const idx = this.parentNode.children.indexOf(this);
    if (idx >= 0) { node.parentNode = this.parentNode; this.parentNode.children[idx] = node; this.parentNode = null; }
  }
  remove() {
    if (!this.parentNode) return;
    const idx = this.parentNode.children.indexOf(this);
    if (idx >= 0) this.parentNode.children.splice(idx, 1);
    this.parentNode = null;
  }
  replaceChildren(...nodes) { this.children.forEach(c => { c.parentNode = null; }); this.children = []; this.append(...nodes); }
  addEventListener(type, fn) { (this.listeners.get(type) ?? this.listeners.set(type, []).get(type)).push(fn); }
  focus() {}
  showModal() { this.open = true; }
  close() { this.open = false; (this.listeners.get('close') || []).forEach(fn => fn()); }
  contains(other) { let cur = other; while (cur) { if (cur === this) return true; cur = cur.parentNode; } return false; }
  matches(sel) {
    sel = sel.trim();
    if (sel.startsWith(':scope > ')) sel = sel.slice(9).trim();
    if (sel.startsWith('.')) return this.classList.contains(sel.slice(1));
    if (sel.startsWith('#')) return this.id === sel.slice(1);
    if (sel.startsWith('[') && sel.endsWith(']')) {
      const inner = sel.slice(1, -1);
      const eq = inner.indexOf('=');
      if (eq < 0) return this.hasAttribute(inner);
      const k = inner.slice(0, eq), v = inner.slice(eq + 1).replace(/^"|"$/g, '');
      const actual = k.startsWith('data-')
        ? (this.dataset[k.slice(5).replace(/-([a-z])/g, (_, ch) => ch.toUpperCase())] ?? this.getAttribute(k))
        : this.getAttribute(k);
      return String(actual) === v;
    }
    return this.tagName === sel.toUpperCase();
  }
  querySelectorAll(sel) {
    const groups = sel.split(',').map(s => s.trim().split(/\s+/));
    const out = [];
    const hasAncestors = (node, chain) => {
      if (!node.matches(chain[chain.length - 1])) return false;
      let cur = node.parentNode;
      for (let i = chain.length - 2; i >= 0; i--) {
        while (cur && !cur.matches(chain[i])) cur = cur.parentNode;
        if (!cur) return false;
        cur = cur.parentNode;
      }
      return true;
    };
    const visit = node => {
      for (const c of node.children) {
        if (groups.some(g => hasAncestors(c, g))) out.push(c);
        visit(c);
      }
    };
    visit(this);
    return out;
  }
  querySelector(sel) { return this.querySelectorAll(sel)[0] || null; }
}

function createFakeIndexedDB() {
  const stores = new Map();
  return {
    open() {
      const req = {};
      setImmediate(() => {
        if (!stores.has('player')) {
          stores.set('player', new Map());
          req.result = { createObjectStore() {} };
          req.onupgradeneeded?.();
        }
        const storeData = stores.get('player');
        req.result = {
          close() {},
          transaction() {
            let pending = 0, aborted = false, done = false;
            const tx = {
              abort() { aborted = true; if (!done) { done = true; setImmediate(() => tx.onabort?.()); } },
              objectStore() {
                return {
                  get(k) {
                    pending++;
                    const r = {};
                    setImmediate(() => {
                      r.result = storeData.has(k) ? structuredClone(storeData.get(k)) : undefined;
                      r.onsuccess?.();
                      if (--pending === 0 && !aborted && !done) { done = true; setImmediate(() => tx.oncomplete?.()); }
                    });
                    return r;
                  },
                  put(v, k) { if (!aborted) storeData.set(k, structuredClone(v)); },
                  delete(k) { storeData.delete(k); },
                };
              },
            };
            setImmediate(() => { if (pending === 0 && !aborted && !done) { done = true; tx.oncomplete?.(); } });
            return tx;
          },
        };
        req.onsuccess?.();
      });
      return req;
    },
    seedBooks(state) {
      if (!stores.has('player')) stores.set('player', new Map());
      stores.get('player').set('books-v1', structuredClone(state));
    },
  };
}

async function main() {
  const html = fs.readFileSync(path.join(loginDemo, 'index.html'), 'utf8');
  const assetsStart = html.indexOf('const assets={');
  assert.ok(assetsStart >= 0, 'Missing packed assets in index.html');
  const assetsJson = html.slice(assetsStart).split(/\r?\n/)[0].slice('const assets='.length).replace(/;$/, '');
  const packedBattleUi = JSON.parse(assetsJson).battle.ui;

  const idb = createFakeIndexedDB();
  const rootDoc = new El('body');
  const panel = new El('dialog'); panel.id = 'loadout-panel';
  const header = new El('header');
  const closeBtn = new El('button'); closeBtn.className = 'journey-close'; header.append(closeBtn);
  const nav = new El('nav');
  const tabEquip = new El('button'); tabEquip.setAttribute('data-loadout-tab', 'equip');
  const tabCompose = new El('button'); tabCompose.setAttribute('data-loadout-tab', 'compose');
  nav.append(tabEquip, tabCompose);
  const content = new El('div'); content.className = 'journey-content';
  const equipSec = new El('section'); equipSec.className = 'loadout-equip';
  const slots = new El('div'); slots.className = 'loadout-slots';
  const choices = new El('div'); choices.className = 'loadout-choices';
  const details = new El('div'); details.className = 'loadout-details';
  equipSec.append(slots, choices, details);
  const composeSec = new El('section'); composeSec.className = 'loadout-compose';
  content.append(equipSec, composeSec);
  const out = new El('output');
  panel.append(header, nav, content, out);

  const bar = new El('ol'); bar.id = 'battle-bar';
  for (let i = 0; i < 6; i++) bar.append(new El('li'));
  const toggle = new El('button'); toggle.id = 'battle-bag-toggle';
  const shelf = new El('section'); shelf.id = 'battle-books';
  const shelfHeader = new El('header');
  const idleSpan = new El('span'); idleSpan.className = 'martial-idle';
  const shelfClose = new El('button'); shelfClose.className = 'battle-books-close';
  shelfHeader.append(idleSpan, shelfClose);
  const shelfList = new El('div'); shelfList.className = 'martial-books';
  const shelfNotice = new El('output');
  const shelfActions = new El('div'); shelfActions.className = 'martial-actions';
  shelf.append(shelfHeader, shelfList, shelfNotice, shelfActions);
  rootDoc.append(panel, bar, toggle, shelf);

  const byId = { 'loadout-panel': panel, 'battle-bar': bar, 'battle-bag-toggle': toggle, 'battle-books': shelf };
  const ctx = {
    console, setTimeout, clearTimeout, setInterval: () => 1, clearInterval() {},
    Date, Math, Number, String, Boolean, Array, Object, Map, Set, WeakMap, Uint8Array, Uint32Array, Float32Array, BigInt, Error, JSON, Promise, encodeURIComponent, structuredClone,
    Image: class extends El { constructor() { super('img'); } },
    crypto: { getRandomValues: a => crypto.randomFillSync(a), randomUUID: () => crypto.randomUUID() },
    localStorage: { getItem: () => null, setItem() {}, removeItem() {} },
    indexedDB: idb,
    qingyunBattleUi: packedBattleUi,
    sheetMaterial: name => { const i = new El('img'); i.src = 'mat-' + name; return i; },
    spawnUiFloat() {},
    document: {
      hidden: false,
      body: rootDoc,
      getElementById: id => byId[id] || null,
      createElement: tag => new El(tag),
      elementFromPoint: () => null,
    },
  };
  ctx.window = ctx; ctx.globalThis = ctx;
  vm.createContext(ctx);

  for (const rel of [
    'battle-art/skills/index.js', 'battle-art/skill-tables.js', 'battle-art/skill-icons.js', 'skill-rules.js',
    'battle-art/encounters.js', 'battle-parties.js', 'battle-art/book-start.js', 'training.js', 'leisure-rules.js',
    'skill-inventory.js', 'martial-drag.js', 'loadout-panel.js', 'battle-board.js', 'local-skill-runtime.js',
  ]) {
    vm.runInContext(fs.readFileSync(path.join(loginDemo, rel), 'utf8'), ctx, { filename: rel });
  }

  const skillRules = vm.runInContext('skillRules', ctx);
  const skillInventory = vm.runInContext('skillInventory', ctx);
  const makeLoadoutPanel = vm.runInContext('makeLoadoutPanel', ctx);
  const makeBattleBoard = vm.runInContext('makeBattleBoard', ctx);
  const trainingInitial = () => vm.runInContext('trainingRules.initial()', ctx);
  const localIds = new Set(ctx.localBattleSkillIds);

  // 1. All 1-10 quality border frames & all 175 book icons
  const iface = JSON.parse(fs.readFileSync(path.join(loginDemo, 'battle-art/interface-source.json'), 'utf8'));
  for (let q = 1; q <= 10; q++) {
    const key = 'quality_skill_new_' + String(q).padStart(2, '0');
    const png = fs.readFileSync(path.join(loginDemo, 'battle-art', key + '.png'));
    assert.equal(png.readUInt32BE(0), 0x89504e47, key);
    assert.ok(iface.sprites[key], 'interface-source missing ' + key);
    assert.ok(packedBattleUi[key]?.startsWith('data:image/png;base64,'), 'index.html missing ' + key);
  }
  for (const book of skillRules.books.values()) {
    if (book.id === 9999) continue;
    const iconRel = skillRules.bookIcon(book.id);
    assert.ok(iconRel, 'missing bookIcon ' + book.id);
    const png = fs.readFileSync(path.join(loginDemo, iconRel));
    assert.equal(png.readUInt32BE(0), 0x89504e47, book.name);
  }

  // 2. Unrestricted synthesis across ALL qualities 1->2, 2->3, 3->4, 4->5, 5->6, 6->7, 7->8, 8->9, 9->10
  assert.equal(skillInventory.unlockedBooks.length, 131);
  assert.deepEqual(skillInventory.orbQualities, [1, 2, 3, 4, 5, 6, 7, 8, 9, 10]);
  for (let q = 1; q <= 9; q++) {
    const pool = skillInventory.unlockedBooks.filter(id => skillRules.books.get(id).quality === q);
    const nonH5 = pool.filter(id => !localIds.has(skillRules.resolve(id, 1, 0)?.skill));
    const a = nonH5[0] ?? pool[0];
    const b = nonH5[1] ?? pool[1] ?? a;
    idb.seedBooks({ books: { [a]: { count: 2, advance: 1, level: 0 }, [b]: { count: 2, advance: 1, level: 0 } }, slots: [0, 0, 0, 0, 0, 0], orbs: { [q]: 2 } });
    const res = await skillInventory.craft([a, b]);
    if (res.book) {
      assert.equal(skillRules.books.get(res.book).quality, q + 1, `Q${q}->Q${q + 1} book quality mismatch`);
    } else {
      assert.equal(res.quality, q, `Q${q} fail orb quality mismatch`);
    }
    await skillInventory.mergeOrbs(q);
  }

  // Also verify 500-series alias books in Q5/Q6/Q7 can be used as synthesis materials without restriction
  idb.seedBooks({ books: { 25510: { count: 2, advance: 1, level: 0 } }, slots: [0, 0, 0, 0, 0, 0], orbs: {} });
  const aliasCheck = skillInventory.check(await skillInventory.read(), [25510, 25510]);
  assert.equal(aliasCheck.quality, 5);
  assert.ok(aliasCheck.next.length > 0);

  // 3. UI synthesis panel (合书台) and battle board (藏书匣) after Quality 4 (Q4->Q5, Q7->Q8, Q8->Q9)
  idb.seedBooks({
    books: {
      21020: { count: 1, advance: 1, level: 0 },
      24030: { count: 2, advance: 1, level: 0 }, // non-H5 Q4 裂地神拳
      24050: { count: 1, advance: 1, level: 0 }, // new H5 Q4 天罡北斗阵
      26080: { count: 1, advance: 1, level: 0 }, // new H5 Q6 降龙神掌
      27090: { count: 1, advance: 1, level: 0 }, // new H5 Q7 万剑归宗
      29010: { count: 3, advance: 1, level: 0 }, // non-H5 Q8 火凰葬仙决
      31010: { count: 1, advance: 1, level: 0 }, // non-H5 Q10 炽焱·金乌焚魔
    },
    slots: [21020, 0, 0, 0, 0, 0],
    orbs: { 4: 2, 8: 2 },
  });
  await skillInventory.feed(29010, 8);
  await skillInventory.arrange(27090, 1, []);
  await skillInventory.arrange(26080, 2, []);
  await skillInventory.arrange(29010, 3, []);
  await assert.rejects(() => skillInventory.arrange(25010, 4, []), /尚未获得这门功法/);

  const loadout = makeLoadoutPanel(async () => trainingInitial(), () => {});
  await loadout.open('compose');
  // Synthesize Q4 [24030, 24030] -> Q5 on 合书台
  let composeTiles = composeSec.querySelectorAll('.backpack-grid .skill-tile');
  const q4Left = composeTiles.find(c => Number(c.dataset.loadoutBook) === 24030);
  assert.ok(q4Left && !q4Left.disabled, 'Q4 book 24030 must be enabled on 合书台');
  q4Left.onclick();
  composeTiles = composeSec.querySelectorAll('.backpack-grid .skill-tile');
  composeTiles.find(c => Number(c.dataset.loadoutBook) === 24030).onclick();
  await composeSec.querySelector('.compose-seal').onclick();
  await new Promise(r => setTimeout(r, 20));
  assert.ok(out.textContent.includes('获得【') || out.textContent.includes('四品经验珠'), out.textContent);

  const board = makeBattleBoard(bar, () => {});
  board.open(await skillInventory.read(), [], true);
  assert.ok(toggle.classList.contains('has-upgrade'), '藏书匣 should detect Q8 spare synthesis readiness');
  board.close();

  // 4. Verify localSwordsman.glb clips and VFX sheets for all protagonist skill packages
  const glbBuf = fs.readFileSync(path.join(loginDemo, 'battle-art/actors/localSwordsman.glb'));
  assert.equal(glbBuf.readUInt32LE(0), 0x46546c67);
  const jsonLen = glbBuf.readUInt32LE(12);
  const glbJson = JSON.parse(glbBuf.subarray(20, 20 + jsonLen).toString('utf8'));
  const glbClips = new Set();
  for (const anim of glbJson.animations || []) {
    glbClips.add(anim.name);
    if (anim.extras?.assetId) glbClips.add(anim.extras.assetId);
  }
  for (const id of ctx.localBattleSkillIds) {
    vm.runInContext(fs.readFileSync(path.join(loginDemo, `battle-art/skills/${id}.js`), 'utf8'), ctx);
    const pkg = ctx.localBattlePackages[id];
    for (const g of pkg.graphs) {
      for (const n of g.nodes) {
        if (!pkg.opponent && n.op === 'Animation') {
          assert.ok(glbClips.has(n.motionAsset || n.motion), `${id} missing GLB clip ${n.motion}`);
        }
        if (n.op === 'Projectile') {
          for (const [fx, rev] of [[n.fx, pkg.opponent], [n.trail, pkg.opponent], [n.impact, false]]) {
            if (fx) assert.ok(fs.existsSync(path.join(loginDemo, `battle-art/effects/${fx}${rev ? '-back' : '-front'}.js`)), `${id} missing FX ${fx}`);
          }
        } else if (n.op === 'Effect' && n.fx) {
          const rev = pkg.opponent !== n.onTarget;
          assert.ok(fs.existsSync(path.join(loginDemo, `battle-art/effects/${n.fx}${rev ? '-back' : '-front'}.js`)), `${id} missing FX ${n.fx}`);
        }
      }
    }
  }

  console.log(`H5 synthesis (Q1->Q10 unrestricted, non-H5 skills=${131 - [...localIds].filter(id => id < 100000).length}), 1-10 quality frames, 175 book icons, and ${glbJson.animations.length} GLB animations passed.`);
}

main().catch(err => {
  console.error(err);
  process.exit(1);
});

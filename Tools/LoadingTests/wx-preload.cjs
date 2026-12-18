// node Tools/LoadingTests/wx-preload.cjs [path/to/WxWebAudioBridge.jslib]
const assert = require('node:assert/strict');
const vm = require('node:vm');
const fs = require('node:fs');
const file = process.argv[2] || 'Assets/Plugins/WebGL/WxWebAudioBridge.jslib';
const library = {};
const md5 = 'd'.repeat(32), name = md5 + '.ogg', target = 'wxfile://usr/raw_audio/' + name;
const good = { size: 512, digest: md5 }, files = new Map();
const requests = [];
let hold, pending;
const wx = {
  env: { USER_DATA_PATH: 'wxfile://usr' },
  getFileSystemManager: () => wx,
  getFileInfo(o) {
    if (files.has(o.filePath)) o.success(files.get(o.filePath));
    else o.fail(Error('miss'));
  },
  copyFile(o) {
    const finish = () => {
      files.set(o.destPath, files.get(o.srcPath));
      o.success();
    };
    if (hold) pending = finish;
    else finish();
  },
  mkdirSync() {},
  unlinkSync(p) { files.delete(p); },
  renameSync(from, to) { files.set(to, files.get(from)); files.delete(from); },
  downloadFile(o) {
    const task = {
      aborts: 0, success: o.success, fail: o.fail,
      onProgressUpdate(f) { this.listener = f; },
      offProgressUpdate(f) { assert.equal(f, this.listener); this.listener = null; },
      abort() { this.aborts++; }
    };
    requests.push(task);
    return task;
  }
};
const ctx = { wx, UTF8ToString: p => p, LibraryManager: { library }, mergeInto: Object.assign };
vm.runInNewContext(fs.readFileSync(file, 'utf8'), ctx);
ctx.wxWebAudio = library.$wxWebAudio;
const { WxPreload_Bytes: bytes, WxPreload_Close: close, WxPreload_State: state } = library;
const tick = () => new Promise(resolve => setImmediate(resolve));
const open = (cache = '') => library.WxPreload_Open('https://example.invalid/' + name, name, 512, cache);
const complete = () => requests.at(-1).success({statusCode: 200, tempFilePath: 'temp'});
const clean = () => assert.ok(![...files.keys()].some(x => x.endsWith('.part')));

(async () => {
  files.set('temp', good);
  close(open());
  await tick();
  assert.equal(requests.length, 0);
  let id = open();
  await tick();
  const first = requests[0];
  const progress = first.listener;
  progress({totalBytesWritten: 237});
  assert.equal(bytes(id), 237);
  close(id);
  close(id);
  assert.equal(first.aborts, 1);
  assert.equal(first.listener, null);
  progress({totalBytesWritten: 512});
  complete();
  await tick();
  assert.ok(!files.has(target));
  assert.equal(state(id), -1);

  id = open();
  await tick();
  complete();
  await tick();
  assert.equal(state(id), 1);
  assert.equal(bytes(id), 512);
  close(id);
  assert.equal(requests.at(-1).aborts, 0);
  assert.equal(requests.at(-1).listener, null);
  id = open();
  await tick();
  assert.equal(state(id), 2);
  assert.equal(bytes(id), 0);
  close(id);
  assert.equal(requests.length, 2);
  files.set(target, { size: 512, digest: 'bad' });
  files.set('sdk', good);
  id = open('sdk');
  await tick();
  assert.equal(state(id), 2);
  close(id);
  assert.equal(requests.length, 2);
  assert.equal(files.get(target), good);

  files.delete(target);
  files.set('sdk', { size: 1, digest: md5 });
  hold = true;
  id = open('sdk');
  await tick();
  assert.equal(requests.length, 3);
  complete();
  await tick();
  close(id);
  hold = false;
  const replacement = open();
  await tick();
  complete();
  await tick();
  pending();
  await tick();
  assert.equal(state(replacement), 1);
  close(replacement);
  assert.equal(files.get(target), good);
  clean();

  files.delete(target);
  files.set('temp', { size: 512, digest: 'bad' });
  id = open();
  await tick();
  complete();
  await tick();
  assert.equal(state(id), -1);
  close(id);
  assert.ok(!files.has(target));
  clean();
  for (const [code, result] of [[404, -2], [503, -1], [429, -1]]) {
    id = open();
    await tick();
    requests.at(-1).success({statusCode: code});
    await tick();
    assert.equal(state(id), result);
    close(id);
  }
  for (let i = 0; i < 100; ++i) {
    id = open();
    await tick();
    close(id);
    requests.at(-1).fail(Error('abort'));
  }
  await tick();
  assert.equal(Object.keys(ctx.wxWebAudio.preloads).length, 0);
  const s = ctx.wxWebAudio;
  let interrupted = 0, decoded = 0, finish;
  s.ensureContext = () => true;
  s.stopBgm = () => {};
  s.decode = () => { ++decoded; };
  wx.request = o => {
    finish = o.success;
    return { abort() { ++interrupted; } };
  };
  library.WxWebAudio_LoadBgmFromUrl('song', 0, 'https://example.invalid/song');
  s.unloadBgmInternal('song');
  finish({statusCode: 200, data: new Uint8Array(16)});
  await tick();
  assert.equal(interrupted, 1);
  assert.equal(decoded, 0);
  assert.ok(requests.every(t => !t.listener));
  clean();
  await checkAudioFetch();
  await checkResume();
  console.log('PASS WX raw cache, SDK reuse, corruption, bytes, late success, publish race, HTTP, 100 aborts', file);
})().catch(e => { console.error(e); process.exitCode = 1; });

async function checkAudioFetch() {
  // Weixin export rewrites a bare AbortController construction as UnityWebRequest statements.
  const source = library.$wxWebAudio.readUrl.toString();
  assert.doesNotMatch(source, /\bnew\s+AbortController\b/, 'Weixin export corrupts this constructor');
  const browser = { AbortController, LibraryManager: { library: {} }, mergeInto: Object.assign };
  vm.runInNewContext(fs.readFileSync(file, 'utf8'), browser);
  const bridge = browser.LibraryManager.library.$wxWebAudio;
  const track = {};
  let signal;
  browser.fetch = (url, options) => new Promise((_, reject) => {
    signal = options.signal;
    signal.addEventListener('abort', () => reject(Error('cancelled')));
  });
  const pending = bridge.readUrl('blob:audio', track);
  assert.equal(signal.aborted, false);
  bridge.stopDownload(track, true);
  await assert.rejects(pending, /cancelled/);
  assert.equal(signal.aborted, true);
  assert.equal(track.download, null);
  delete browser.AbortController;
  browser.fetch = async (url, options) => {
    assert.equal(options, undefined);
    return {ok: true, arrayBuffer: () => new ArrayBuffer(16)};
  };
  assert.equal((await bridge.readUrl('blob:audio', track)).byteLength, 16);
  console.log('PASS Weixin export compatibility, browser fetch cancel and fallback');
}

async function checkResume() {
  const crypto = require('node:crypto');
  const hash = data => crypto.createHash('md5').update(data).digest('hex');
  const data = crypto.randomBytes(1337001), key = hash(data), raw = key + '.ogg';
  const root = wx.env.USER_DATA_PATH, temp = root + '/reslib_preload/', dest = root + '/raw_audio/' + raw;
  const partial = temp + raw + '.part', cdn = 'https://cdn.invalid/';
  const disk = new Map(), cache = new Map(), tasks = [], old = Date.now() - 8 * 86400000;
  const expired = 'e'.repeat(32), other = 'a'.repeat(32);
  let outOfSpace = false, refuse = false, saveCount = 0;
  Object.assign(wx, {
    statSync(p) {
      if (!disk.has(p)) throw Error('ENOENT');
      return {size: disk.get(p).length, lastModifiedTime: p === temp + expired + '.part' ? old : Date.now()};
    },
    readdirSync(dir) {
      return [...disk.keys()].filter(p => p.startsWith(dir + '/')).map(p => p.substring(dir.length + 1));
    },
    getFileInfo(o) {
      const b = disk.get(o.filePath);
      if (!b) return o.fail(Error('missing'));
      o.success({size: b.length, digest: hash(b)});
    },
    readFileSync(p) { return disk.get(p); },
    writeFileSync(p, b) { if (outOfSpace) throw Error('ENOSPC'); disk.set(p, b); },
    appendFileSync(p, b) { this.writeFileSync(p, Buffer.concat([disk.get(p), b])); },
    unlinkSync(p) { disk.delete(p); },
    renameSync(a, b) { assert(disk.has(a)); disk.set(b, disk.get(a)); disk.delete(a); },
    downloadFile(o) {
      const t = {
        o, aborts: 0,
        onHeadersReceived(cb) { this.headers = cb; },
        offHeadersReceived(cb) { assert.equal(cb, this.headers); this.headers = null; },
        onProgressUpdate(cb) { this.progress = cb; },
        offProgressUpdate(cb) { assert.equal(cb, this.progress); this.progress = null; },
        abort() { this.aborts++; },
        range: o.header?.Range
      };
      tasks.push(t);
      return t;
    }
  });
  const url = cdn + 'ab/' + key;
  const bundle = root + '/__GAME_FILE_CACHE/ab/' + key;
  ctx.GameGlobal = {
    unityNamespace: {DATA_CDN: cdn, isCacheableFile: u => u.includes('/ab/')},
    manager: {
      fs: {addFileInfo(info) {
        assert.equal(info.size, data.length);
        assert.equal(info.erasable, true);
        assert.equal(info.path, bundle);
        assert.deepEqual(disk.get(bundle), data);
        if (!refuse) cache.set(url, bundle);
        ++saveCount;
      }},
      getCachePath: u => cache.get(u) || ''
    }
  };
  // Run the installed package's URL resolver and filesystem initialization unchanged.
  ctx.unityNamespace = ctx.GameGlobal.unityNamespace;
  ctx.unityNamespace.WXAssetBundles = new Map();
  ctx.unityNamespace.PathInFileOS = p => p;
  ctx.FS = { MAX_OPEN_FDS: 100 };
  ctx.autoAddDeps = () => {};
  const sdk = 'Packages/com.qq.weixin.minigame/Runtime/Plugins/WXAssetBundle.jslib';
  vm.runInNewContext(fs.readFileSync(sdk, 'utf8'), ctx);
  ctx.WXFS = library.$WXFS;
  library.WXFSInit(60, 3);
  assert.equal(ctx.WXFS.url2path(url), bundle);
  const fresh = async (ab = false) => {
    const h = library.WxPreload_Open(ab ? url : url + '.ogg', ab ? key : raw, data.length, '', +ab);
    await tick();
    return h;
  };
  const last = () => tasks.at(-1);
  const respond = async (mode = 'ok', task = last()) => {
    const {o, range} = task;
    const [, a, b] = range ? range.match(/bytes=(\d+)-(\d+)/).map(Number) : [0, 0, data.length - 1];
    const code = typeof mode === 'number' ? mode : range && mode !== 'ignore' ? 206 : 200;
    if (mode === 'offline') { o.fail(Error('offline')); return tick(); }
    if (code < 300) {
      const payload = code === 200 ? data : data.subarray(a, b + 1);
      disk.set(o.filePath, mode === 'short' ? payload.subarray(1) : payload);
      if (mode !== 'missing') task.headers?.({header: {'cOnTent-RangE':
        'bytes ' + (a + (mode === 'wrong' ? 1 : 0)) + '-' + b + '/' + data.length}});
      task.progress?.({totalBytesWritten: payload.length, totalBytesExpectedToWrite: payload.length});
    }
    o.success({statusCode: code, filePath: o.filePath});
    await tick();
  };
  const finish = async h => {
    for (let i = 0; i < 8 && !state(h); i++) await respond();
    assert.equal(state(h), 1);
    assert.equal(bytes(h), data.length);
    close(h);
  };
  const assertNoSlices = () => assert.ok(![...disk.keys()].some(k => k.endsWith('.slice')));
  for (const ab of [false, true]) {
    const prefixPath = ab ? temp + key + '.part' : partial;
    let h = await fresh(ab);
    assert.equal(last().range, 'bytes=0-65535');
    await respond();
    assert.equal(bytes(h), 65536);
    const prior = last(), late = prior.progress;
    prior.progress({totalBytesWritten: 1024});
    assert.equal(bytes(h), 66560);
    close(h); close(h);
    assert.equal(prior.aborts, 1);
    assert.equal(prior.headers, null);
    assert.equal(prior.progress, null);
    assert.deepEqual(disk.get(prefixPath), data.subarray(0, 65536));
    h = await fresh(ab);
    assert.equal(last().range, 'bytes=65536-589823');
    const before = tasks.length;
    late({totalBytesWritten: 400000});
    await respond('ok', prior);
    assert.equal(tasks.length, before);
    assert.equal(bytes(h), 65536);
    assertNoSlices();
    await respond();
    assert.equal(bytes(h), 589824);
    await respond('offline');
    assert.equal(state(h), -1);
    close(h);
    h = await fresh(ab);
    assert.equal(last().range, 'bytes=589824-1114111');
    await finish(h);
    assert.deepEqual(disk.get(ab ? bundle : dest), data);
    assert(!disk.has(prefixPath));
    assertNoSlices();
  }
  assert.equal(cache.get(url), bundle);
  assert.equal(saveCount, 1);
  const before = tasks.length;
  let h = await fresh();
  assert.equal(state(h), 2);
  assert.equal(tasks.length, before);
  close(h);
  disk.delete(dest);
  for (const mode of ['ignore', 416, 'wrong', 'missing', 'short']) {
    disk.set(partial, data.subarray(0, 777));
    h = await fresh();
    assert.equal(bytes(h), 777);
    const n = tasks.length;
    await respond(mode);
    if (mode !== 'ignore') {
      assert.equal(last().range, undefined);
      await respond();
    }
    assert.equal(tasks.length - n, mode === 'ignore' ? 0 : 1);
    assert.equal(state(h), 1);
    assert.deepEqual(disk.get(dest), data);
    close(h);
    disk.delete(dest);
    assertNoSlices();
  }
  disk.set(partial, Buffer.alloc(data.length - 10));
  h = await fresh();
  await respond();
  assert.equal(last().range, undefined);
  await finish(h);
  assert.deepEqual(disk.get(dest), data);
  disk.delete(dest);
  disk.set(partial, data);
  const count = tasks.length;
  h = await fresh();
  assert.equal(state(h), 2);
  assert.equal(tasks.length, count);
  close(h);
  disk.delete(dest);
  disk.set(partial, Buffer.alloc(data.length + 1));
  h = await fresh();
  assert.equal(last().range, 'bytes=0-65535');
  await respond();
  outOfSpace = true;
  await respond();
  assert.equal(state(h), -3);
  assert.equal(disk.get(partial).length, 65536);
  close(h);
  outOfSpace = false;
  h = await fresh();
  assert.equal(bytes(h), 65536);
  await respond(404);
  assert.equal(state(h), -2);
  close(h);
  for (const name of [expired + '.part', other + '.part', key + '.17.slice', 'unrelated.txt'])
    disk.set(temp + name, data);
  library.WxPreload_Prune(raw + '\n' + expired);
  assert(disk.has(partial));
  assert(disk.has(temp + 'unrelated.txt'));
  assert(!disk.has(temp + expired + '.part') && !disk.has(temp + other + '.part'));
  assertNoSlices();
  library.WxPreload_Prune(other);
  assert(!disk.has(partial));
  assert(disk.has(bundle));
  cache.clear(); disk.delete(bundle);
  refuse = true;
  h = await fresh(true);
  await respond('ignore');
  assert.equal(state(h), -4);
  assert(!disk.has(bundle));
  close(h);
  delete ctx.WXFS;
  const oldCount = tasks.length;
  h = await fresh(true);
  assert.equal(state(h), -4);
  assert.equal(oldCount, tasks.length);
  close(h);
  assert.equal(Object.keys(ctx.wxWebAudio.preloads).length, 0);
  assert(tasks.every(t => !t.progress && !t.headers));
  assertNoSlices();
  console.log('PASS WX OGG + AB resume, interrupt, late writes, 200/206/416, corruption, quota, expiry, SDK handoff/fallback');
}

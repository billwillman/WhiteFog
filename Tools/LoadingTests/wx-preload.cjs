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
  console.log('PASS WX raw cache, SDK reuse, corruption, bytes, late success, publish race, HTTP, 100 aborts', file);
})().catch(e => { console.error(e); process.exitCode = 1; });

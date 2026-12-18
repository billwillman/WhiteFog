mergeInto(LibraryManager.library, {
  $wxWebAudio: {
    ctx: null,
    master: null,
    bgmMasterGain: null,
    fade: null,
    gesturesBound: false,
    bgm: { songId: null, tracks: [], loadGen: 0, playGen: 0, duration: 0,
      loadState: 0, playState: 0, pausedOffset: 0, startCtxTime: 0, speed: 1 },
    seMap: null,
    voices: [],
    directVoices: null,
    nextDirectVoice: 0,

    hostApi: function () {
      return (typeof wx !== 'undefined' && wx) ||
        (typeof tt !== 'undefined' && tt) ||
        (typeof ks !== 'undefined' && ks) ||
        (typeof qg !== 'undefined' && qg) ||
        (typeof swan !== 'undefined' && swan) ||
        (typeof my !== 'undefined' && my) || null;
    },
    readStr: function (ptr) {
      if (!ptr) return '';
      if (typeof UTF8ToString === 'function') return UTF8ToString(ptr);
      return typeof Pointer_stringify === 'function' ? Pointer_stringify(ptr) : '';
    },
    moduleHeap: function (name) {
      return (typeof Module !== 'undefined' && Module[name]) ||
        (typeof GameGlobal !== 'undefined' && ((GameGlobal.Module && GameGlobal.Module[name]) ||
          (GameGlobal.unityNamespace && GameGlobal.unityNamespace.Module && GameGlobal.unityNamespace.Module[name])));
    },
    getHeapF32: function () {
      return typeof HEAPF32 !== 'undefined' ? HEAPF32 : this.moduleHeap('HEAPF32');
    },
    getHeapU8: function () {
      return typeof HEAPU8 !== 'undefined' ? HEAPU8 : this.moduleHeap('HEAPU8');
    },
    clamp: function (v, lo, hi) { return Math.max(lo, Math.min(v, hi)); },
    setParam: function (param, value, now) {
      if (!param) return;
      if (typeof param.minValue === 'number') value = Math.max(param.minValue, value);
      if (typeof param.maxValue === 'number') value = Math.min(param.maxValue, value);
      try { param.setValueAtTime(value, now); }
      catch (e) { param.value = value; }
    },
    disconnect: function (node) {
      if (node) { try { node.disconnect(); } catch (e) {} }
    },
    bindGestures: function () {
      if (this.gesturesBound) return;
      var unlock = function () { wxWebAudio.resume(); };
      var host = this.hostApi();
      if (host && typeof host.onTouchStart === 'function') host.onTouchStart(unlock);
      if (host && typeof host.onTouchEnd === 'function') host.onTouchEnd(unlock);
      if (typeof window !== 'undefined' && window.addEventListener) {
        ['touchstart', 'pointerdown', 'mousedown', 'keydown'].forEach(function (type) {
          window.addEventListener(type, unlock, true);
        });
      }
      this.gesturesBound = true;
    },
    resume: function () {
      var ctx = this.ctx;
      if (!ctx) return 0;
      if (ctx.state !== 'running') {
        if (!ctx.resume) return 0;
        try {
          var pending = ctx.resume();
          if (pending && pending.catch) pending.catch(function () {});
        } catch (e) { return 0; }
      }
      return 1;
    },
    ensureContext: function () {
      if (this.master) return this.ctx;
      var ctx = this.ctx;
      try {
        var host = this.hostApi();
        if (!ctx && host && typeof host.createWebAudioContext === 'function') {
          try { ctx = host.createWebAudioContext(); } catch (e) {}
        }
        if (!ctx && host && typeof host.getAudioContext === 'function') {
          try { ctx = host.getAudioContext(); } catch (e) {}
        }
        if (!ctx) {
          var roots = [typeof window !== 'undefined' && window, typeof globalThis !== 'undefined' && globalThis,
            typeof self !== 'undefined' && self];
          for (var i = 0; !ctx && i < roots.length; i++) {
            var ctor = roots[i] && (roots[i].AudioContext || roots[i].webkitAudioContext);
            if (ctor) ctx = new ctor();
          }
        }
        if (!ctx) return null;
        this.ctx = ctx;
        var master = ctx.createDynamicsCompressor ? ctx.createDynamicsCompressor() : ctx.createGain();
        var now = ctx.currentTime;
        this.setParam(master.threshold, -2, now);
        this.setParam(master.knee, 6, now);
        this.setParam(master.ratio, 16, now);
        this.setParam(master.attack, 0.002, now);
        this.setParam(master.release, 0.080, now);
        master.connect(ctx.destination);
        var gain = ctx.createGain();
        this.setParam(gain.gain, 1, now);
        gain.connect(master);
        this.master = master;
        this.bgmMasterGain = gain;
        this.seMap = Object.create(null);
        this.bindGestures();
        return ctx;
      } catch (e) {
        this.disconnect(gain);
        this.disconnect(master);
        this.master = this.bgmMasterGain = null;
        return null;
      }
    },
    pcm: function (ptr, frames, channels, rate) {
      var heap = this.getHeapF32();
      var first = ptr >>> 2;
      if (!ptr || !heap || frames <= 0 || channels <= 0 || rate <= 0 ||
          first + frames * channels > heap.length) throw new Error('Invalid PCM');
      var buffer = this.ctx.createBuffer(channels, frames, rate);
      for (var ch = 0; ch < channels; ch++) {
        var dst = buffer.getChannelData(ch);
        if (channels === 1) dst.set(heap.subarray(first, first + frames));
        else for (var f = 0, j = first + ch; f < frames; f++, j += channels) dst[f] = heap[j];
      }
      return buffer;
    },
    readUrl: function (url, track, current) {
      var host = this.hostApi();
      return new Promise(function (resolve, reject) {
        function fetchUrl(error) {
          if (current && !current()) { reject(Error('Song changed')); return; }
          if (typeof fetch !== 'function') {
            reject(error || new Error('Audio URL reader unavailable'));
            return;
          }
          // Weixin's exporter rewrites bare AbortController construction for UnityWebRequest.
          var scope = typeof globalThis !== 'undefined' ? globalThis : (typeof self !== 'undefined' ? self : null);
          var controller = track && scope && typeof scope.AbortController === 'function' ? new scope.AbortController() : null;
          if (controller) track.download = controller;
          fetch(url, controller ? { signal: controller.signal } : undefined).then(function (res) {
            if (!res.ok) throw new Error('HTTP ' + res.status);
            return res.arrayBuffer();
          }).then(resolve, reject);
        }
        if (/^https?:\/\//i.test(url) && host && typeof host.request === 'function') {
          var task = host.request({ url: url, responseType: 'arraybuffer', success: function (res) {
            if (res.statusCode >= 400) reject(new Error('HTTP ' + res.statusCode));
            else resolve(res.data);
          }, fail: reject });
          if (track) track.download = task;
        } else if (!/^(https?:|blob:|data:)/i.test(url) && host && typeof host.getFileSystemManager === 'function') {
          try {
            var fs = host.getFileSystemManager();
            fs.readFile({ filePath: url, success: function (res) { resolve(res.data); }, fail: fetchUrl });
          } catch (e) { fetchUrl(e); }
        } else fetchUrl();
      });
    },
    decode: function (bytes) {
      var ctx = this.ctx;
      return new Promise(function (resolve, reject) {
        var pending = ctx.decodeAudioData(bytes, resolve, reject);
        if (pending && pending.then) pending.then(resolve, reject);
      });
    },
    track: function (index) {
      var tracks = this.bgm.tracks;
      return tracks[index] || (tracks[index] = {
        buffer: null, sourceNode: null, gainNode: null, volume: 1, request: 0, status: 0
      });
    },
    selectSong: function (id) {
      if (this.bgm.songId && this.bgm.songId !== id) this.unloadBgmInternal(this.bgm.songId);
      this.bgm.songId = id;
    },
    updateLoad: function () {
      var b = this.bgm;
      var status = 2;
      for (var i = 0; i < b.tracks.length; i++) {
        var t = b.tracks[i];
        if (!t) continue;
        if (t.status === -1) { status = -1; break; }
        if (t.status === 1) status = 1;
      }
      b.loadState = status;
      b.duration = b.tracks[0] && b.tracks[0].buffer ? b.tracks[0].buffer.duration : 0;
      if (b.playState < 3) b.playState = status < 0 ? 0 : status;
    },
    loadTrack: function (id, index, getBytes) {
      if (!id || index < 0 || !this.ensureContext()) return 0;
      this.selectSong(id);
      var state = this, b = this.bgm, gen = b.loadGen, t = this.track(index), request = ++t.request;
      function current() { return b.loadGen === gen && t.request === request; }
      t.status = 1;
      this.updateLoad();
      try {
        // getBytes copies WASM bytes before the caller can unpin/free them.
        state.stopDownload(t, true);
        Promise.resolve(getBytes(t, current)).then(function (bytes) {
          if (!current()) return null;
          state.stopDownload(t, false);
          return state.decode(bytes);
        }).then(function (buffer) {
          if (!current()) return;
          t.buffer = buffer;
          t.status = 2;
          state.updateLoad();
        }, function () {
          if (current()) { state.stopDownload(t, false); t.status = -1; state.updateLoad(); }
        });
        return 1;
      } catch (e) { t.status = -1; this.updateLoad(); return 0; }
    },
    preloads: {},
    preloadId: 0,
    stopDownload: function (track, abort) {
      var task = track.download;
      track.download = null;
      if (!task) return;
      if (track.progress && task.offProgressUpdate) {
        try { task.offProgressUpdate(track.progress); } catch (e) {}
      }
      track.progress = null;
      if (track.headers && task.offHeadersReceived) {
        try { task.offHeadersReceived(track.headers); } catch (e) {}
      }
      track.headers = null;
      if (abort && task.abort) { try { task.abort(); } catch (e) {} }
    },
    // Only complete ranges are checkpoints. Never expose a partial file under an SDK URL.
    partialRoot: function (host) { return host.env.USER_DATA_PATH + '/reslib_preload'; },
    discardPartial: function (fs, path) {
      if (path) { try { fs.unlinkSync(path); } catch (e) { /* already absent */ } }
    },
    prunePartials: function (keys) {
      var host = this.hostApi();
      if (!host || !host.env || !host.getFileSystemManager || !keys) return;
      var fs = host.getFileSystemManager(), root = this.partialRoot(host), state = this;
      var valid = new Set(keys.toLowerCase().split('\n')), active = new Set();
      Object.keys(this.preloads).forEach(function (id) {
        var t = state.preloads[id];
        active.add(t.partial);
        active.add(t.slice);
      });
      function sweep(dir, raw) {
        var files;
        try { files = fs.readdirSync(dir); } catch (e) { return; }
        files.forEach(function (name) {
          var file = dir + '/' + name;
          if (active.has(file)) return;
          if (raw) {
            if (/^[a-f0-9]{32}\.[a-z0-9]+\.\d+\.part$/i.test(name)) state.discardPartial(fs, file);
            return;
          }
          var m = /^([a-f0-9]{32}(?:\.[a-z0-9]+)?)\.part$/i.exec(name);
          if (!m) {
            if (/^[a-f0-9]{32}(?:\.[a-z0-9]+)?\.\d+\.slice$/i.test(name)) state.discardPartial(fs, file);
            return;
          }
          var remove = !valid.has(m[1].toLowerCase());
          try {
            var stat = fs.statSync(file), time = Number(stat.lastModifiedTime);
            if (time > 0 && time < 1e11) time *= 1000;
            if (stat.size === 0 || (time > 0 && Date.now() - time > 604800000)) remove = true;
          } catch (e) { /* already absent */ }
          if (remove) state.discardPartial(fs, file);
        });
      }
      sweep(root, false);
      sweep(host.env.USER_DATA_PATH + '/raw_audio', true);
    },
    // Use the bundled WXAssetBundle resolver. Unknown SDK layouts stay on WXAssetBundle.GetAssetBundle.
    bundleTarget: function (url, key) {
      if (typeof GameGlobal === 'undefined' || !GameGlobal.manager || !GameGlobal.unityNamespace ||
          typeof WXFS === 'undefined' || !WXFS.url2path || !/^[a-f0-9]{32}$/i.test(key)) return null;
      var manager = GameGlobal.manager, ns = GameGlobal.unityNamespace, host = this.hostApi();
      if (!host || !host.env || !manager.fs || !manager.fs.addFileInfo || !manager.getCachePath ||
          !ns.DATA_CDN || url.indexOf(ns.DATA_CDN) !== 0 ||
          !ns.isCacheableFile || !ns.isCacheableFile(url)) return null;
      var path = WXFS.url2path(url);
      var root = host.env.USER_DATA_PATH + '/__GAME_FILE_CACHE/';
      if (path.indexOf(root) !== 0 || path.indexOf('..') >= 0 ||
          path.slice(-key.length - 1) !== '/' + key) return null;
      return path;
    },
    resumeFile: function (track, url, key, size, dest, current, bundle) {
      var host = this.hostApi(), fs = host.getFileSystemManager(), s = this;
      var root = this.partialRoot(host), part = root + '/' + key + '.part';
      track.partial = part;
      function check() { if (!current()) throw Error('Preload cancelled'); }
      function remove(file) { s.discardPartial(fs, file); }
      function length(file) {
        try { return fs.statSync(file).size; } catch (e) { return 0; }
      }
      function mkdir(dir) {
        try { fs.mkdirSync(dir, true); } catch (e) {
          if (/space|quota|exceed|ENOSPC/i.test(String(e.errMsg || e))) throw e;
        }
      }
      function digest(file) {
        return new Promise(function (resolve, reject) {
          check();
          var api = host.getFileInfo ? host : fs;
          api.getFileInfo({ filePath: file, digestAlgorithm: 'md5', fail: reject, success: function (info) {
            resolve(info.size === size && (info.digest || '').toLowerCase() === key.slice(0, 32).toLowerCase());
          } });
        });
      }
      function publish(fromDisk) {
        check();
        track.phase = 'verify';
        return digest(part).then(function (valid) {
          check();
          if (!valid) {
            remove(part);
            if (fromDisk || resumed) return restart();
            throw Error('Preload file verification failed');
          }
          mkdir(dest.slice(0, dest.lastIndexOf('/')));
          if (bundle) {
            var manager = GameGlobal.manager;
            if (manager.getCachePath(url)) {
              remove(part);
              track.cached = true;
              return dest;
            }
            // Never overwrite an untracked SDK file or a bundle held by another consumer.
            if (length(dest)) { track.useSdk = true; throw Error('SDK already owns bundle'); }
            try {
              fs.renameSync(part, dest);
              manager.fs.addFileInfo({ path: dest, size: size, erasable: true });
              if (!manager.getCachePath(url)) throw Error('SDK declined bundle');
            } catch (e) {
              track.useSdk = true;
              if (!manager.getCachePath(url) && !length(part)) remove(dest);
              throw e;
            }
          } else {
            remove(dest);
            fs.renameSync(part, dest);
          }
          track.cached = fromDisk;
          return dest;
        });
      }
      function restart() {
        check();
        if (full) throw Error('Invalid full response');
        remove(track.slice);
        track.slice = null;
        full = true;
        resumed = false;
        track.bytes = offset = 0;
        remove(part);
        return next();
      }
      function next() {
        check();
        if (offset === size) return publish(false);
        var end = Math.min(size, offset + (offset ? 524288 : 65536)) - 1;
        var slice = root + '/' + key + '.' + (++s.songCopyId) + '.slice';
        track.slice = slice;
        track.phase = 'download';
        var responseHeaders;
        return new Promise(function (resolve, reject) {
          var options = { url: url, filePath: slice, success: resolve, fail: reject };
          if (!full) options.header = { Range: 'bytes=' + offset + '-' + end };
          var task = track.download = host.downloadFile(options);
          if (task && task.onHeadersReceived) {
            track.headers = function (e) {
              if (current() && track.download === task) responseHeaders = e.header;
            };
            task.onHeadersReceived(track.headers);
          }
          if (task && task.onProgressUpdate) {
            track.progress = function (e) {
              if (current() && track.download === task)
                track.bytes = Math.min(size, (e.totalBytesExpectedToWrite === size ? 0 : offset) + (e.totalBytesWritten || 0));
            };
            task.onProgressUpdate(track.progress);
          }
        }).then(function (res) {
          s.stopDownload(track, false);
          check();
          var code = res.statusCode, file = res.filePath || res.tempFilePath || slice;
          if (code === 200) {
            if (length(file) !== size) throw Error('Truncated full response');
            // Range ignored. Reuse this complete body without a second download.
            remove(part);
            if (file === slice) fs.renameSync(file, part);
            else fs.copyFileSync(file, part);
            track.bytes = size;
            resumed = false;
            return publish(false);
          }
          if (code === 206 && !full) {
            var headers = responseHeaders || res.header || {};
            var field = Object.keys(headers).find(function (k) { return k.toLowerCase() === 'content-range'; });
            var expected = 'bytes ' + offset + '-' + end + '/' + size;
            if (String(headers[field]).trim().toLowerCase() !== expected ||
                length(file) !== end - offset + 1 || length(part) !== offset) return restart();
            var data = fs.readFileSync(file);
            if (!data || data.byteLength !== end - offset + 1) return restart();
            if (!offset) fs.writeFileSync(part, data);
            else fs.appendFileSync(part, data);
            if (length(part) !== end + 1) throw Error('Incomplete range write');
            track.bytes = offset = end + 1;
            return true;
          }
          if (!full && (code === 416 || code === 400 || code === 405 || code === 501)) return restart();
          track.permanent = code >= 400 && code < 500 && code !== 408 && code !== 429;
          throw Error('Download HTTP ' + code);
        }, function (error) {
          s.stopDownload(track, false);
          throw error;
        }).then(function (result) {
          remove(slice);
          if (track.slice === slice) track.slice = null;
          return result === true ? next() : result;
        }, function (error) {
          remove(slice);
          if (track.slice === slice) track.slice = null;
          throw error;
        });
      }
      check();
      mkdir(root);
      var offset = length(part), resumed = offset > 0, full = false;
      if (offset > size) { remove(part); offset = 0; resumed = false; }
      track.bytes = offset;
      return offset === size ? publish(true) : next();
    },
    songCopyId: 0,
    // Only a verified local file is handed to InnerAudio. Never pull PCM into WASM.
    localSongFile: function (track, url, name, size, current) {
      var host = this.hostApi();
      if (!host || !host.env || !host.env.USER_DATA_PATH || !host.getFileSystemManager ||
          !/^[a-f0-9]{32}\.[a-z0-9]+$/i.test(name) || !(size > 0)) throw Error('Invalid song file');
      var fs = host.getFileSystemManager(), dir = host.env.USER_DATA_PATH + '/raw_audio';
      var path = dir + '/' + name, md5 = name.slice(0, 32).toLowerCase();
      function check() { if (!current()) throw Error('Song changed'); }
      function call(api, op, options) {
        return new Promise(function (resolve, reject) {
          check();
          options.success = resolve;
          options.fail = reject;
          var task = api[op](options);
          if (op === 'downloadFile') {
            track.download = task;
            if (task && task.onProgressUpdate) {
              track.progress = function (event) {
                if (current() && track.download === task) track.bytes = event.totalBytesWritten || 0;
              };
              task.onProgressUpdate(track.progress);
            }
          }
        });
      }
      // The Weixin exporter treats a return expression starting with "ver" as a WebGL context check.
      function matchesSongDigest(file) {
        return call(host.getFileInfo ? host : fs, 'getFileInfo', {
          filePath: file, digestAlgorithm: 'md5'
        }).then(function (info) {
          return info.size === size && (info.digest || '').toLowerCase() === md5;
        });
      }
      var state = this;
      function publish(temp) {
        // Downloaded temp files are read-only on Weixin. Only rename our own verified copy.
        track.phase = 'save';
        try { fs.mkdirSync(dir, true); } catch (e) { /* copyFile reports inaccessible directories */ }
        var staged = path + '.' + (++state.songCopyId) + '.part';
        return call(fs, 'copyFile', { srcPath: temp, destPath: staged }).then(function () {
          check();
          track.phase = 'verify';
          return matchesSongDigest(staged);
        }).then(function (ok) {
          check();
          if (!ok) throw Error('BGM file verification failed');
          track.phase = 'publish';
          try { fs.unlinkSync(path); } catch (e) { /* cache miss */ }
          fs.renameSync(staged, path);
          return path;
        }).catch(function (error) {
          try { fs.unlinkSync(staged); } catch (e) { /* no partial copy */ }
          throw error;
        });
      }
      track.phase = 'cache';
      return matchesSongDigest(path).catch(function () { return false; }).then(function (valid) {
        check();
        if (valid) { track.cached = true; return path; }
        function download() {
          check();
          track.phase = 'download';
          if (track.resumable) return state.resumeFile(track, url, name, size, path, current, false);
          return call(host, 'downloadFile', { url: url }).then(function (res) {
            state.stopDownload(track, false);
            check();
            if (res.statusCode !== 200 || !res.tempFilePath) {
              var http = res.statusCode;
              track.permanent = http >= 400 && http < 500 && http !== 408 && http !== 429;
              throw Error('BGM download failed, HTTP ' + http);
            }
            return publish(res.tempFilePath);
          }, function (error) { state.stopDownload(track, false); throw error; });
        }
        if (!/^https?:\/\//i.test(url)) {
          return matchesSongDigest(url).then(function (ok) {
            if (!ok) throw Error('Missing packaged song');
            return url;
          });
        }
        if (!track.sdkPath || track.sdkPath === path) return download();
        return matchesSongDigest(track.sdkPath).catch(function () { return false; }).then(function (ok) {
          check();
          if (!ok) return download();
          track.cached = true;
          return publish(track.sdkPath);
        });
      });
    },
    loadLocalTrack: function (id, index, url, name, size) {
      if (!id || index < 0 || !this.ensureContext()) return 0;
      this.selectSong(id);
      var s = this, b = this.bgm, gen = b.loadGen, t = this.track(index);
      var request = ++t.request;
      function current() { return b.loadGen === gen && t.request === request; }
      function fail(error) {
        if (!current()) return;
        t.status = -1;
        s.updateLoad();
        if (typeof console !== 'undefined') console.warn('[BGM] InnerAudio', id, index, t.phase,
          error && error.errCode, error && (error.errMsg || error.message || String(error)));
      }
      t.phase = 'resolve';
      if (!b.local) b.localGain = 1;
      b.local = true;
      t.status = 1;
      this.updateLoad();
      try {
        this.localSongFile(t, url, name, size, current).then(function (file) {
          if (!current()) return;
          t.phase = 'player';
          var player = t.player = s.hostApi().createInnerAudioContext({useWebAudioImplement:false});
          player.autoplay = false;
          player.loop = false;
          player.onError(fail);
          player.onCanplay(function () {
            if (!current() || t.status !== 1) return;
            t.phase = 'playback';
            t.status = 2;
            s.updateLoad();
          });
          player.src = file;
        }).catch(fail);
        return 1;
      } catch (e) { fail(e); return 0; }
    },
    localVolume: function () {
      var b = this.bgm, f = this.fade, gain = b.localGain;
      if (f) {
        var x = this.clamp((this.ctx.currentTime - f.start) / f.duration, 0, 1);
        gain = f.from + x * (f.to - f.from);
        if (x >= 1) this.fade = null;
      }
      for (var i = 0; i < b.tracks.length; i++) {
        var t = b.tracks[i];
        if (t && t.player) t.player.volume = t.volume * gain;
      }
    },
    // Latch the natural end until the session consumes it. Explicit stop, pause
    // and seek invalidate the previous play generation, even on the same song.
    finishBgm: function (gen) {
      var b = this.bgm;
      if (b.playGen === gen && b.playState === 3) b.playState = 5;
    },
    localPlay: function (offset, speed) {
      var b = this.bgm;
      if (b.loadState !== 2) return 0;
      var s = this, gen = ++b.playGen;
      b.speed = speed;
      b.pausedOffset = b.position = Math.max(0, offset);
      b.playState = 3;
      this.localVolume();
      b.tracks.forEach(function (t, index) {
        var p = t.player;
        if (t.endHandler && p.offEnded) p.offEnded(t.endHandler);
        t.endHandler = null;
        if (t.seekHandler && p.offSeeked) p.offSeeked(t.seekHandler);
        t.seekHandler = null;
        t.seeking = false;
        try {
          if (speed !== 1 || (typeof p.playbackRate === 'number' && p.playbackRate !== 1)) p.playbackRate = speed;
        } catch (e) { /* Some hosts only support normal speed for long audio. */ }
        try {
          var start = function () {
            if (index === 0) {
              t.endHandler = function () {
                if (t.player === p && t.status === 2 && !t.seeking) s.finishBgm(gen);
              };
              p.onEnded(t.endHandler);
            }
            p.play();
          };
          if (Math.abs((p.currentTime || 0) - b.position) < 0.003) { start(); return; }
          p.pause();
          t.seeking = true;
          var ready = t.seekHandler = function () {
            if (b.playGen !== gen || t.seekHandler !== ready) return;
            if (p.offSeeked) p.offSeeked(ready);
            t.seekHandler = null;
            t.seeking = false;
            start();
          };
          p.onSeeked(ready);
          p.seek(b.position);
        } catch (e) { t.status = -1; }
      });
      return 1;
    },
    localPause: function (stop) {
      var b = this.bgm;
      b.playGen++;
      b.tracks.forEach(function (t) {
        if (!t || !t.player) return;
        var p = t.player;
        try {
          if (t.endHandler && p.offEnded) p.offEnded(t.endHandler);
          t.endHandler = null;
          if (t.seekHandler && p.offSeeked) p.offSeeked(t.seekHandler);
          t.seekHandler = null;
          t.seeking = false;
          if (stop) p.stop(); else p.pause();
        } catch (e) {}
      });
    },
    rawTime: function () {
      var b = this.bgm;
      if (b.playState === 4) return b.pausedOffset;
      if (b.local && b.playState === 3) {
        var t = b.tracks[0];
        if (!t || !t.player || t.seeking || t.status !== 2) return b.position;
        var value = t.player.currentTime;
        if (isFinite(value) && value > b.position) b.position = value;
        return b.position;
      }
      return b.playState === 3 ? b.pausedOffset + Math.max(0, this.ctx.currentTime - b.startCtxTime) * b.speed : 0;
    },
    stopSources: function () {
      this.bgm.playGen++;
      var tracks = this.bgm.tracks;
      for (var i = 0; i < tracks.length; i++) {
        var t = tracks[i];
        if (!t) continue;
        var src = t.sourceNode;
        if (src) {
          src.onended = null;
          try { src.stop(); } catch (e) {}
          this.disconnect(src);
          try { src.buffer = null; } catch (e) {}
        }
        this.disconnect(t.gainNode);
        t.sourceNode = t.gainNode = null;
      }
    },
    setFade: function (target, seconds) {
      if (!this.bgmMasterGain) return;
      var now = this.ctx.currentTime, param = this.bgmMasterGain.gain;
      var old = this.fade, value = param.value;
      if (old) value = old.from + (old.to - old.from) * this.clamp((now - old.start) / old.duration, 0, 1);
      target = this.clamp(target, 0, 1);
      if (this.bgm.local) {
        if (this.bgm.localGain != null && !old) value = this.bgm.localGain;
        this.bgm.localGain = target;
        this.fade = seconds > 0.0005 ? {from:value, to:target, start:now, duration:seconds} : null;
        this.localVolume();
        return;
      }
      if (param.cancelScheduledValues) param.cancelScheduledValues(now);
      if (seconds > 0.0005 && param.linearRampToValueAtTime) {
        this.setParam(param, value, now);
        param.linearRampToValueAtTime(target, now + seconds);
        this.fade = { from: value, to: target, start: now, duration: seconds };
      } else {
        this.setParam(param, target, now);
        this.fade = null;
      }
    },
    stopBgm: function () {
      if (this.bgm.local) {
        if (this.bgm.playState >= 3) this.localPause(true);
        this.bgm.position = 0;
      } else this.stopSources();
      this.bgm.pausedOffset = 0;
      this.bgm.playState = 0;
      this.setFade(1, 0);
    },
    unloadBgmInternal: function (id) {
      var b = this.bgm;
      if (id && b.songId !== id) return;
      b.loadGen++;
      this.stopBgm();
      for (var i = 0; i < b.tracks.length; i++) {
        var t = b.tracks[i];
        if (!t) continue;
        t.buffer = null;
        if (t.status === 1 && t.phase && typeof console !== 'undefined')
          console.warn('[BGM] InnerAudio cancelled before ready', b.songId, i, t.phase);
        this.stopDownload(t, true);
        if (t.player) { try { t.player.destroy(); } catch (e) {} }
        t.player = t.download = null;
      }
      b.local = false;
      b.localGain = 1;
      b.tracks.length = 0;
      b.songId = null;
      b.loadState = b.duration = 0;
    },
    play: function (id, offset, speed) {
      var state = this, b = this.bgm, ctx = this.ctx;
      if (b.songId !== id || !b.tracks[0]) return 0;
      if (b.local) return this.localPlay(offset, speed);
      if (!b.tracks[0].buffer) return 0;
      this.stopSources();
      this.resume();
      var gen = b.playGen, now = ctx.currentTime;
      b.speed = this.clamp(speed, 0.25, 2);
      b.pausedOffset = offset;
      b.startCtxTime = now;
      b.playState = 3;
      var when = now + Math.max(0, -offset) / b.speed;
      try {
        for (var i = 0; i < b.tracks.length; i++) {
          var t = b.tracks[i];
          if (!t || !t.buffer) continue;
          var src = t.sourceNode = ctx.createBufferSource();
          var gain = t.gainNode = ctx.createGain();
          src.buffer = t.buffer;
          this.setParam(src.playbackRate, b.speed, now);
          this.setParam(gain.gain, t.volume, now);
          src.connect(gain);
          gain.connect(this.bgmMasterGain);
          if (i === 0) src.onended = function () {
            state.finishBgm(gen);
          };
          src.start(when, this.clamp(offset, 0, t.buffer.duration));
        }
        return 1;
      } catch (e) { this.stopBgm(); return 0; }
    },
    loadSe: function (id, bank, getBytes) {
      if (!id || !this.ensureContext()) return 0;
      var s = this, entry = s.seMap[id] = { buffer: null, bankId: bank, status: 1 };
      function current() { return s.seMap && s.seMap[id] === entry; }
      function failed() {
        if (current()) { entry.buffer = null; entry.status = -1; }
      }
      try {
        entry.ready = Promise.resolve(getBytes()).then(function (bytes) {
          return current() ? s.decode(bytes) : null;
        }).then(function (buffer) {
          if (!current()) return;
          entry.buffer = buffer;
          entry.status = buffer ? 2 : -1;
        }, failed);
        return 1;
      } catch (e) { failed(); return 0; }
    },
    // ResLib stops by token. A pending decode can be shared, but a stopped
    // request must not start when that decode completes.
    prepareDirect: function (id, path, content, loop) {
      var s = this;
      if (!id || !path || !s.ensureContext()) return 0;
      var entry = s.seMap[id];
      if (entry && (entry.content !== content || entry.status < 0)) {
        s.unloadBank(id);
        entry = null;
      }
      if (!entry) {
        if (!s.loadSe(id, id, function () { return s.readUrl(path); })) return 0;
        entry = s.seMap[id];
        entry.content = content;
      }
      var voices = s.directVoices || (s.directVoices = Object.create(null));
      var token;
      do {
        token = s.nextDirectVoice = s.nextDirectVoice >= 2147483647 ? 1 : s.nextDirectVoice + 1;
      } while (voices[token]);
      voices[token] = { id: id, token: token, loop: loop, source: null, entry: entry };
      return token;
    },
    directDuration: function (token) {
      var voice = this.directVoices && this.directVoices[token];
      if (!voice || voice.entry.status < 0) return -1;
      return voice.entry.buffer ? voice.entry.buffer.duration : 0;
    },
    startDirect: function (token, volume, pitch, offset) {
      var voice = this.directVoices && this.directVoices[token];
      if (!voice || voice.source) return 0;
      if (this.seMap && this.seMap[voice.id] === voice.entry && voice.entry.status === 2 &&
          this.playSe(voice.id, volume, pitch, 0, 0, 0, 0, 0, 0, offset, voice)) return token;
      delete this.directVoices[token];
      return 0;
    },
    playDirect: function (id, path, content, volume, pitch, loop) {
      var s = this, token = s.prepareDirect(id, path, content, loop);
      if (!token) return 0;
      var voice = s.directVoices[token];
      if (voice.entry.status === 2) return s.startDirect(token, volume, pitch, 0);
      voice.entry.ready.then(function () {
        if (s.directVoices[token] === voice) s.startDirect(token, volume, pitch, 0);
      });
      return token;
    },
    stopDirect: function (token) {
      var voice = this.directVoices && this.directVoices[token];
      if (!voice) return;
      delete this.directVoices[token];
      var src = voice.source;
      if (!src) return;
      try { src.stop(); } catch (e) {}
      if (src.onended) src.onended();
    },
    unloadBank: function (bank) {
      var s = this;
      if (s.directVoices) Object.keys(s.directVoices).forEach(function (token) {
        if (!bank || s.directVoices[token].id === bank) s.stopDirect(token);
      });
      var map = this.seMap;
      if (!map) return;
      Object.keys(map).forEach(function (id) {
        if (!bank || map[id].bankId === bank) {
          map[id].buffer = null;
          delete map[id];
        }
      });
    },
    playSe: function (id, volume, pitch, fadeIn, fadeOut, pan, type, hz, q, offset, voice) {
      var state = this, entry = this.seMap && this.seMap[id];
      if (!entry || !entry.buffer || offset >= entry.buffer.duration) return 0;
      var ctx = this.ctx, now = ctx.currentTime, src, gain, filter, panner;
      if (ctx.state !== 'running') this.resume();
      var rate = this.clamp(Math.abs(pitch) < 0.001 ? 1 : Math.abs(pitch), 0.05, 4);
      offset = this.clamp(offset, 0, Math.max(0, entry.buffer.duration - 0.002));
      var duration = (entry.buffer.duration - offset) / rate;
      function cleanup() {
        if (voice) {
          voice.source = null;
          if (state.directVoices[voice.token] === voice) delete state.directVoices[voice.token];
        }
        state.disconnect(src);
        state.disconnect(filter);
        state.disconnect(gain);
        state.disconnect(panner);
        if (src) {
          src.onended = null;
          try { src.buffer = null; } catch (e) {}
          var index = state.voices.indexOf(src);
          if (index >= 0) state.voices.splice(index, 1);
        }
      }
      try {
        src = ctx.createBufferSource();
        src.buffer = entry.buffer;
        if (voice) { voice.source = src; src.loop = voice.loop; }
        this.setParam(src.playbackRate, rate, now);
        var tail = src;
        if (type >= 1 && type <= 3 && ctx.createBiquadFilter) {
          filter = ctx.createBiquadFilter();
          filter.type = ['', 'lowpass', 'highpass', 'bandpass'][type];
          this.setParam(filter.frequency, this.clamp(hz, 10, ctx.sampleRate * 0.499), now);
          this.setParam(filter.Q, this.clamp(q, 0.0001, 30), now);
          tail.connect(filter);
          tail = filter;
        }
        gain = ctx.createGain();
        tail.connect(gain);
        tail = gain;
        volume = this.clamp(volume, 0, 2);
        var canRamp = typeof gain.gain.linearRampToValueAtTime === 'function';
        fadeIn = canRamp ? this.clamp(fadeIn, 0, duration) : 0;
        fadeOut = canRamp ? this.clamp(fadeOut, 0, duration) : 0;
        this.setParam(gain.gain, fadeIn > 0 ? 0 : volume, now);
        if (fadeIn + fadeOut > duration) {
          // Intersection of the rising and falling envelopes for short samples.
          var fraction = duration / (fadeIn + fadeOut);
          gain.gain.linearRampToValueAtTime(volume * fraction, now + fadeIn * fraction);
        } else {
          if (fadeIn > 0) gain.gain.linearRampToValueAtTime(volume, now + fadeIn);
          if (fadeOut > 0) this.setParam(gain.gain, volume, now + duration - fadeOut);
        }
        if (fadeOut > 0) gain.gain.linearRampToValueAtTime(0, now + duration);
        if (ctx.createStereoPanner) {
          panner = ctx.createStereoPanner();
          this.setParam(panner.pan, this.clamp(pan, -1, 1), now);
          tail.connect(panner);
          tail = panner;
        }
        tail.connect(this.master);
        src.onended = cleanup;
        this.voices.push(src);
        src.start(now, offset);
        return 1;
      } catch (e) { cleanup(); return 0; }
    }
  },
  WxWebAudio_Init__deps: ['$wxWebAudio'],
  WxWebAudio_Init: function () {
    return wxWebAudio.ensureContext() ? 1 : 0;
  },

  WxWebAudio_TryResumeContext__deps: ['$wxWebAudio'],
  WxWebAudio_TryResumeContext: function () {
    return wxWebAudio.resume();
  },

  WxWebAudio_TryHealBgm__deps: ['$wxWebAudio'],
  WxWebAudio_TryHealBgm: function () {
    var s = wxWebAudio, b = s.bgm;
    if (!b.local) return s.resume();
    if (b.playState !== 3 || b.loadState !== 2) return 0;
    try {
      for (var i = 0; i < b.tracks.length; ++i) {
        var t = b.tracks[i];
        if (t.player && !t.seeking) t.player.play();
      }
      return 1;
    } catch (e) { return 0; }
  },

  WxWebAudio_GetOutputLatencySec__deps: ['$wxWebAudio'],
  WxWebAudio_GetOutputLatencySec: function () {
    var ctx = wxWebAudio.ctx;
    var latency = ctx && ((ctx.baseLatency || 0) + (ctx.outputLatency || 0));
    return latency > 0 ? latency : 0.025;
  },

  WxWebAudio_RegisterBgmPcm__deps: ['$wxWebAudio'],
  WxWebAudio_RegisterBgmPcm: function (song, index, ptr, frames, channels, rate) {
    var s = wxWebAudio, id = s.readStr(song);
    if (!id || index < 0 || !s.ensureContext()) return 0;
    s.selectSong(id);
    var t = s.track(index);
    t.request++;
    try { t.buffer = s.pcm(ptr, frames, channels, rate); t.status = 2; }
    catch (e) { t.status = -1; }
    s.updateLoad();
    return t.status === 2 ? 1 : 0;
  },

  WxWebAudio_DecodeBgmBytes__deps: ['$wxWebAudio'],
  WxWebAudio_DecodeBgmBytes: function (song, index, ptr, length) {
    var s = wxWebAudio;
    return s.loadTrack(s.readStr(song), index, function () {
      var heap = s.getHeapU8(), start = ptr >>> 0;
      if (!start || !heap || length <= 0 || start + length > heap.length) throw new Error('Invalid audio bytes');
      return heap.slice(start, start + length).buffer;
    });
  },

  WxPreload_Prune__deps: ['$wxWebAudio'],
  WxPreload_Prune: function (keys) {
    wxWebAudio.prunePartials(wxWebAudio.readStr(keys));
  },
  WxPreload_Open__deps: ['$wxWebAudio'],
  WxPreload_Open: function (url, name, size, cache, bundle) {
    var s = wxWebAudio, id = ++s.preloadId, host = s.hostApi();
    var t = s.preloads[id] = { bytes: 0, status: 0, sdkPath: s.readStr(cache) };
    function current() { return s.preloads[id] === t; }
    function fail(error) {
      if (!current()) return;
      var message = String(error && (error.errMsg || error.message) || error);
      t.status = /space|quota|exceed.*(limit|size)|(limit|size).*exceed|ENOSPC|storage.*full/i.test(message) ? -3 :
        t.useSdk ? -4 : t.permanent ? -2 : -1;
    }
    try {
      var key = s.readStr(name), src = s.readStr(url), fs = host && host.getFileSystemManager && host.getFileSystemManager();
      t.resumable = fs && fs.statSync && fs.readFileSync && fs.writeFileSync &&
        fs.appendFileSync && fs.renameSync && host.downloadFile && size > 0 && /^https?:\/\//i.test(src);
      var work;
      if (bundle) {
        t.useSdk = true;
        var dest = t.resumable && s.bundleTarget(src, key);
        if (!dest) { t.status = -4; return id; }
        t.useSdk = false;
        work = s.resumeFile(t, src, key, size, dest, current, true);
      } else work = s.localSongFile(t, src, key, size, current);
      work.then(function () {
        if (!current()) return;
        t.bytes = t.cached ? 0 : size;
        t.status = t.cached ? 2 : 1;
      }, fail);
    } catch (error) { t.permanent = true; fail(error); }
    return id;
  },
  WxPreload_State__deps: ['$wxWebAudio'],
  WxPreload_State: function (id) {
    var t = wxWebAudio.preloads[id];
    return t ? t.status : -1;
  },
  WxPreload_Bytes__deps: ['$wxWebAudio'],
  WxPreload_Bytes: function (id) {
    var t = wxWebAudio.preloads[id];
    return t ? t.bytes : 0;
  },
  WxPreload_Close__deps: ['$wxWebAudio'],
  WxPreload_Close: function (id) {
    var s = wxWebAudio, t = s.preloads[id];
    if (!t) return;
    delete s.preloads[id];
    s.stopDownload(t, true);
    if (t.slice) s.discardPartial(s.hostApi().getFileSystemManager(), t.slice);
  },

  WxWebAudio_LoadLocalBgm__deps: ['$wxWebAudio'],
  WxWebAudio_LoadLocalBgm: function (song, index, url, file, size) {
    var s = wxWebAudio;
    return s.loadLocalTrack(s.readStr(song), index, s.readStr(url), s.readStr(file), size);
  },

  WxWebAudio_LoadBgmFromUrl__deps: ['$wxWebAudio'],
  WxWebAudio_LoadBgmFromUrl: function (song, index, url) {
    var s = wxWebAudio, path = s.readStr(url);
    return s.loadTrack(s.readStr(song), index, function (track, current) {
      return s.readUrl(path, track, current);
    });
  },

  WxWebAudio_GetBgmLoadState__deps: ['$wxWebAudio'],
  WxWebAudio_GetBgmLoadState: function (song) {
    var b = wxWebAudio.bgm;
    return b.songId === wxWebAudio.readStr(song) ? b.loadState : 0;
  },

  WxWebAudio_PlayBgm__deps: ['$wxWebAudio'],
  WxWebAudio_PlayBgm: function (song, offset, speed) {
    return wxWebAudio.play(wxWebAudio.readStr(song), offset, speed);
  },

  WxWebAudio_PauseBgm__deps: ['$wxWebAudio'],
  WxWebAudio_PauseBgm: function () {
    var s = wxWebAudio, b = s.bgm;
    if (b.playState !== 3) return;
    b.pausedOffset = s.rawTime();
    if (b.local) s.localPause(false);
    else s.stopSources();
    b.playState = 4;
  },

  WxWebAudio_ResumeBgm__deps: ['$wxWebAudio'],
  WxWebAudio_ResumeBgm: function () {
    var b = wxWebAudio.bgm;
    if (b.playState === 4) wxWebAudio.play(b.songId, b.pausedOffset, b.speed);
  },

  WxWebAudio_SeekBgm__deps: ['$wxWebAudio'],
  WxWebAudio_SeekBgm: function (time) {
    var s = wxWebAudio, b = s.bgm;
    time = Math.max(0, time);
    if (b.playState === 3) s.play(b.songId, time, b.speed);
    else {
      b.playGen++;
      if (b.playState === 2 || b.playState === 4) b.pausedOffset = time;
    }
  },

  WxWebAudio_StopBgm__deps: ['$wxWebAudio'],
  WxWebAudio_StopBgm: function () {
    wxWebAudio.stopBgm();
  },

  WxWebAudio_SetBgmSpeed__deps: ['$wxWebAudio'],
  WxWebAudio_SetBgmSpeed: function (speed) {
    var s = wxWebAudio, b = s.bgm;
    speed = s.clamp(speed, 0.25, 2);
    if (b.local) {
      b.speed = speed;
      b.tracks.forEach(function (t) {
        if (t && t.player) { try { t.player.playbackRate = speed; } catch (e) {} }
      });
      return;
    }
    if (b.playState === 3 && speed !== b.speed) {
      var time = s.rawTime();
      // A scheduled start cannot be moved by changing playbackRate alone.
      if (time < 0) { s.play(b.songId, time, speed); return; }
      b.pausedOffset = time;
      b.startCtxTime = s.ctx.currentTime;
      b.tracks.forEach(function (t) {
        if (t.sourceNode) s.setParam(t.sourceNode.playbackRate, speed, b.startCtxTime);
      });
    }
    b.speed = speed;
  },

  WxWebAudio_SetBgmTrackVolume__deps: ['$wxWebAudio'],
  WxWebAudio_SetBgmTrackVolume: function (index, volume) {
    if (index < 0) return;
    var s = wxWebAudio, t = s.track(index);
    t.volume = s.clamp(volume, 0, 1);
    if (s.bgm.local) s.localVolume();
    else if (t.gainNode) s.setParam(t.gainNode.gain, t.volume, s.ctx.currentTime);
  },

  WxWebAudio_SetBgmMasterFade__deps: ['$wxWebAudio'],
  WxWebAudio_SetBgmMasterFade: function (target, seconds) {
    wxWebAudio.setFade(target, seconds);
  },

  WxWebAudio_GetBgmState__deps: ['$wxWebAudio'],
  WxWebAudio_GetBgmState: function () {
    var s = wxWebAudio, b = s.bgm;
    if (b.local) {
      if (s.fade) s.localVolume();
    } else if (b.playState === 3 && s.rawTime() >= b.duration) s.finishBgm(b.playGen);
    return b.playState;
  },

  WxWebAudio_GetRawBgmTime__deps: ['$wxWebAudio'],
  WxWebAudio_GetRawBgmTime: function () {
    return wxWebAudio.rawTime();
  },

  WxWebAudio_UnloadBgm__deps: ['$wxWebAudio'],
  WxWebAudio_UnloadBgm: function (song) {
    wxWebAudio.unloadBgmInternal(wxWebAudio.readStr(song));
  },

  WxWebAudio_RegisterSePcm__deps: ['$wxWebAudio'],
  WxWebAudio_RegisterSePcm: function (se, bank, ptr, frames, channels, rate) {
    var s = wxWebAudio, id = s.readStr(se);
    if (!id || !s.ensureContext()) return 0;
    try {
      s.seMap[id] = { buffer: s.pcm(ptr, frames, channels, rate), bankId: s.readStr(bank), status: 2 };
      return 1;
    } catch (e) { return 0; }
  },

  WxWebAudio_LoadSeFromUrl__deps: ['$wxWebAudio'],
  WxWebAudio_LoadSeFromUrl: function (se, bank, url) {
    var s = wxWebAudio, path = s.readStr(url);
    return s.loadSe(s.readStr(se), s.readStr(bank), function () { return s.readUrl(path); });
  },

  WxWebAudio_DecodeSeBytes__deps: ['$wxWebAudio'],
  WxWebAudio_DecodeSeBytes: function (se, bank, ptr, length) {
    var s = wxWebAudio;
    return s.loadSe(s.readStr(se), s.readStr(bank), function () {
      var heap = s.getHeapU8(), start = ptr >>> 0;
      if (!start || !heap || length <= 0 || start + length > heap.length) throw new Error('Invalid audio bytes');
      return heap.slice(start, start + length).buffer;
    });
  },

  WxWebAudio_GetSeLoadState__deps: ['$wxWebAudio'],
  WxWebAudio_GetSeLoadState: function (se) {
    var s = wxWebAudio, entry = s.seMap && s.seMap[s.readStr(se)];
    return entry ? entry.status : 0;
  },

  WxWebAudio_GetSeBankLoadState__deps: ['$wxWebAudio'],
  WxWebAudio_GetSeBankLoadState: function (bank) {
    var s = wxWebAudio, name = s.readStr(bank), state = 2;
    for (var id in s.seMap) {
      var entry = s.seMap[id];
      if (entry.bankId !== name) continue;
      if (entry.status === 1) return 1;
      if (entry.status === -1) state = -1;
    }
    return state;
  },

  WxWebAudio_GetSeBankFailedCount__deps: ['$wxWebAudio'],
  WxWebAudio_GetSeBankFailedCount: function (bank) {
    var s = wxWebAudio, name = s.readStr(bank), failed = 0;
    for (var id in s.seMap) {
      var entry = s.seMap[id];
      if (entry.bankId === name && entry.status === -1) ++failed;
    }
    return failed;
  },

  WxWebAudio_HasSe__deps: ['$wxWebAudio'],
  WxWebAudio_HasSe: function (se) {
    var entry = wxWebAudio.seMap && wxWebAudio.seMap[wxWebAudio.readStr(se)];
    return entry && entry.buffer ? 1 : 0;
  },

  WxWebAudio_PrepareDirect__deps: ['$wxWebAudio'],
  WxWebAudio_PrepareDirect: function (key, url, content) {
    var s = wxWebAudio;
    return s.prepareDirect(s.readStr(key), s.readStr(url), s.readStr(content), false);
  },
  WxWebAudio_DirectDuration__deps: ['$wxWebAudio'],
  WxWebAudio_DirectDuration: function (token) {
    return wxWebAudio.directDuration(token);
  },
  WxWebAudio_StartDirect__deps: ['$wxWebAudio'],
  WxWebAudio_StartDirect: function (token, volume, pitch, offset) {
    return wxWebAudio.startDirect(token, volume, pitch, offset);
  },

  WxWebAudio_PlayDirect__deps: ['$wxWebAudio'],
  WxWebAudio_PlayDirect: function (key, url, content, volume, pitch, loop) {
    var s = wxWebAudio;
    return s.playDirect(s.readStr(key), s.readStr(url), s.readStr(content), volume, pitch, !!loop);
  },

  WxWebAudio_StopDirect__deps: ['$wxWebAudio'],
  WxWebAudio_StopDirect: function (token) {
    wxWebAudio.stopDirect(token);
  },

  WxWebAudio_UnloadSeBank__deps: ['$wxWebAudio'],
  WxWebAudio_UnloadSeBank: function (bank) {
    wxWebAudio.unloadBank(wxWebAudio.readStr(bank));
  },

  WxWebAudio_PlaySeWithEffects__deps: ['$wxWebAudio'],
  WxWebAudio_PlaySeWithEffects: function (se, volume, pitch, fadeIn, fadeOut, pan, type, hz, q, offset) {
    return wxWebAudio.playSe(wxWebAudio.readStr(se), volume, pitch, fadeIn, fadeOut, pan, type, hz, q, offset);
  },

  WxWebAudio_Dispose__deps: ['$wxWebAudio'],
  WxWebAudio_Dispose: function () {
    var s = wxWebAudio;
    s.unloadBgmInternal('');
    s.unloadBank('');
    while (s.voices.length) {
      var src = s.voices[s.voices.length - 1];
      try { src.stop(); } catch (e) {}
      if (src.onended) src.onended();
    }
    s.disconnect(s.bgmMasterGain);
    s.disconnect(s.master);
    s.master = s.bgmMasterGain = s.fade = s.seMap = null;
    // Older MiniGame runtimes lack close(). Reuse that context on the next Init.
    if (s.ctx && s.ctx.close) {
      try {
        var pending = s.ctx.close();
        if (pending && pending.catch) pending.catch(function () {});
        s.ctx = null;
      } catch (e) {}
    }
  }
});

mergeInto(LibraryManager.library, {
  AB_GetWxAndroidTargetFps: function () {
    // The deployment wizard only supplies this on Android. SDK-only exports keep engine defaults.
    if (typeof GameGlobal === 'undefined' || !GameGlobal) return 0;
    var fps = GameGlobal.__abWxAndroidTargetFps;
    return fps === 60 || fps === 30 ? fps : 0;
  }
});

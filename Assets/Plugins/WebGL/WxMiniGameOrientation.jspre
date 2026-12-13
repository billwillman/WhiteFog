// Respect the exported direction. WhiteFog uses portrait when the host hides game.json.
(function () {
    if (typeof wx === 'undefined' || typeof wx.setDeviceOrientation !== 'function') return;
    var direction = 'portrait';
    try {
        var config = JSON.parse(wx.getFileSystemManager().readFileSync('game.json', 'utf8'));
        if (config.deviceOrientation) direction = config.deviceOrientation;
    } catch (e) {
        // Not every host exposes its package manifest to scripts.
    }
    if (!/^(portrait|landscape|landscapeLeft|landscapeRight)$/.test(direction)) return;
    try {
        var info = wx.getWindowInfo ? wx.getWindowInfo() : wx.getSystemInfoSync();
        if (!info || !(info.windowWidth > 0 && info.windowHeight > 0)) return;
        if (info.windowWidth === info.windowHeight) return;
        if ((info.windowWidth < info.windowHeight) === (direction === 'portrait')) return;
        wx.setDeviceOrientation({
            value: direction,
            fail: function (error) { console.warn('[Orientation]', error && error.errMsg); }
        });
    } catch (error) {
        console.warn('[Orientation]', error.message);
    }
})();

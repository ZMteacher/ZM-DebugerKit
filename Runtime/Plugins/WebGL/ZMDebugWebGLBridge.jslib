mergeInto(LibraryManager.library, {
    ZMDebugKit_WebGLIsWeChatMiniGame: function () {
        try {
            if (typeof wx !== 'undefined' && wx !== null
                && (typeof wx.getAppBaseInfo === 'function'
                    || typeof wx.getSystemInfoSync === 'function'
                    || typeof wx.getAccountInfoSync === 'function')) {
                return 1;
            }
        } catch (e) {
            // ignore
        }
        return 0;
    },

    ZMDebugKit_WebGLCopyToClipboard__deps: ['$UTF8ToString'],
    ZMDebugKit_WebGLCopyToClipboard: function (textPtr) {
        try {
            var str = UTF8ToString(textPtr) || '';

            // 1. WeChat Mini Game native clipboard API
            if (typeof wx !== 'undefined' && wx !== null && typeof wx.setClipboardData === 'function') {
                wx.setClipboardData({ data: str });
                return 1;
            }

            // Helper: synchronous DOM textarea copy with readonly + iOS Safari setSelectionRange + focus restore
            var tryExecCopySync = function (text) {
                if (typeof document === 'undefined' || !document.body) {
                    return false;
                }
                var prevFocus = document.activeElement;
                var ta = document.createElement('textarea');
                try {
                    ta.value = text;
                    ta.setAttribute('readonly', '');
                    ta.style.position = 'fixed';
                    ta.style.top = '0';
                    ta.style.left = '-9999px';
                    ta.style.opacity = '0';
                    ta.style.pointerEvents = 'none';
                    document.body.appendChild(ta);
                    ta.focus();
                    ta.select();
                    try { ta.setSelectionRange(0, text.length); } catch (eSel) { }
                    return !!document.execCommand('copy');
                } catch (eCopy) {
                    return false;
                } finally {
                    if (ta.parentNode) {
                        ta.parentNode.removeChild(ta);
                    }
                    if (prevFocus && typeof prevFocus.focus === 'function') {
                        try { prevFocus.focus(); } catch (eFocus) { }
                    }
                }
            };

            // 2. Try synchronous copy first (works inside requestAnimationFrame / HTTP LAN / iOS Safari without losing gesture)
            if (tryExecCopySync(str)) {
                return 1;
            }

            // 3. Modern Browser Clipboard API fallback (HTTPS / localhost)
            if (typeof navigator !== 'undefined' && navigator.clipboard && typeof navigator.clipboard.writeText === 'function'
                && (typeof window === 'undefined' || window.isSecureContext !== false)) {
                navigator.clipboard.writeText(str).catch(function () {
                    tryExecCopySync(str);
                });
                return 1;
            }
        } catch (e) {
            // ignore
        }
        return 0;
    },

    ZMDebugKit_WebGLDownloadTextFile__deps: ['$UTF8ToString'],
    ZMDebugKit_WebGLDownloadTextFile: function (fileNamePtr, textPtr, mimeTypePtr) {
        var a = null;
        var url = null;
        var started = false;
        try {
            // WeChat Mini Game has no DOM <a> download; return 0 so C# falls back cleanly to clipboard/shareHandler
            if (typeof wx !== 'undefined' && wx !== null
                && (typeof wx.getAppBaseInfo === 'function'
                    || typeof wx.getSystemInfoSync === 'function'
                    || typeof wx.getAccountInfoSync === 'function')) {
                return 0;
            }
            if (typeof document === 'undefined' || !document.body || typeof Blob === 'undefined'
                || typeof URL === 'undefined' || typeof URL.createObjectURL !== 'function') {
                return 0;
            }

            var fileName = UTF8ToString(fileNamePtr) || 'ZMDebugKit_export.log';
            var content = UTF8ToString(textPtr) || '';
            var mime = UTF8ToString(mimeTypePtr) || 'text/plain;charset=utf-8';

            var blob = new Blob([content], { type: mime });
            url = URL.createObjectURL(blob);
            a = document.createElement('a');
            a.href = url;
            a.download = fileName;
            a.style.display = 'none';
            document.body.appendChild(a);
            a.click();
            started = true;
            setTimeout(function () {
                try { URL.revokeObjectURL(url); } catch (e2) { }
            }, 2000);
            return 1;
        } catch (e) {
            return 0;
        } finally {
            if (a && a.parentNode) {
                try { a.parentNode.removeChild(a); } catch (eRm) { }
            }
            if (url && !started) {
                try { URL.revokeObjectURL(url); } catch (eRev) { }
            }
        }
    }
});

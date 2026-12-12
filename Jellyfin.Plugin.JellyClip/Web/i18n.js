/* JellyClip - translations. The language follows Jellyfin's display language; English is the fallback. */
(function () {
    'use strict';
    if (window.JellyClipI18n) return;

    // Filled in by the server with every file in Web/lang (one per language).
    var DICTS = /*__JC_LANGS__*/{};
    var override = null;

    /** Best available language for a tag such as "pt-BR" or "es_419", or null. */
    function match(tag) {
        if (!tag) return null;
        var wanted = String(tag).toLowerCase().replace(/_/g, '-');
        var keys = Object.keys(DICTS);
        for (var i = 0; i < keys.length; i++) if (keys[i].toLowerCase() === wanted) return keys[i];
        var base = wanted.split('-')[0];
        for (var j = 0; j < keys.length; j++) if (keys[j].toLowerCase().split('-')[0] === base) return keys[j];
        return null;
    }

    /** Jellyfin's web client writes the active display language in <html lang>; before that, use the browser's. */
    function language() {
        var tag = override || document.documentElement.getAttribute('lang') || navigator.language || 'en';
        return match(tag) || 'en';
    }

    /** Language saved by the web client for a user ("<userId>-language"), if one was chosen. */
    function storedLanguage(userId) {
        try { return (userId && localStorage.getItem(userId + '-language')) || null; } catch (e) { return null; }
    }

    function t(key) {
        var args = Array.prototype.slice.call(arguments, 1);
        var dict = DICTS[language()] || {};
        var s = dict[key] || (DICTS.en || {})[key] || key;
        return s.replace(/\{(\d)\}/g, function (m, i) { return i in args ? args[i] : m; });
    }

    function has(key) { return !!(DICTS.en && DICTS.en[key]); }

    /** Message for a server error object { Error, ErrorCode, ErrorArgs }, or null. */
    function error(data) {
        if (!data || typeof data !== 'object') return null;
        if (data.ErrorCode && has(data.ErrorCode)) return t.apply(null, [data.ErrorCode].concat(data.ErrorArgs || []));
        return data.Error || null;
    }

    /** Error to throw for a failed request; keeps the code so callers can tell errors apart. */
    function toError(data, status) {
        var e = new Error(error(data) || (typeof data === 'string' && data) || ('HTTP ' + status));
        e.code = (data && data.ErrorCode) || null;
        return e;
    }

    function num(value, decimals) {
        try { return Number(value).toLocaleString(language(), { minimumFractionDigits: decimals, maximumFractionDigits: decimals }); }
        catch (e) { return Number(value).toFixed(decimals); }
    }

    /** Text direction of the plugin's own windows (a language file can set "_dir": "rtl"). */
    function dir() { return (DICTS[language()] || {})._dir || 'ltr'; }

    /** Translates every element with data-jc-i18n inside root. */
    function apply(root) {
        root.querySelectorAll('[data-jc-i18n]').forEach(function (el) { el.textContent = t(el.getAttribute('data-jc-i18n')); });
    }

    window.JellyClipI18n = {
        t: t, language: language, storedLanguage: storedLanguage, error: error, toError: toError, num: num, dir: dir, apply: apply, match: match,
        setLanguage: function (tag) { override = tag || null; }
    };
})();

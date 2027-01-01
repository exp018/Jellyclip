/* JellyClip - codice comune a player e telecomando: ritocco prima della codifica, condivisione, miniature, preferenze. */
(function () {
    'use strict';
    if (window.JellyClipCommon) return;

    var I18N = window.JellyClipI18n;
    var tr = I18N.t;

    var PREFS_KEY = 'jellyclip_prefs';
    var DEFAULT_PREFS = { format: 'mp4', sizeMb: 8, burnSubs: true, skipEditor: false, lastSeconds: 30 };

    function prefs() {
        var p = {};
        try { p = JSON.parse(localStorage.getItem(PREFS_KEY) || '{}') || {}; } catch (e) { p = {}; }
        var out = {};
        for (var k in DEFAULT_PREFS) out[k] = (k in p) ? p[k] : DEFAULT_PREFS[k];
        return out;
    }

    function savePrefs(changes) {
        var p = prefs();
        for (var k in changes) p[k] = changes[k];
        try { localStorage.setItem(PREFS_KEY, JSON.stringify(p)); } catch (e) { }
        return p;
    }

    function fmt(sec) {
        sec = Math.max(0, Math.floor(sec || 0));
        var h = Math.floor(sec / 3600), m = Math.floor((sec % 3600) / 60), s = sec % 60;
        return (h ? h + ':' + String(m).padStart(2, '0') : m) + ':' + String(s).padStart(2, '0');
    }

    /** Tempo con i decimi, per il ritocco. */
    function fmtPrecise(sec) {
        var tenths = Math.round(Math.max(0, sec || 0) * 10);
        return fmt(Math.floor(tenths / 10)) + '.' + (tenths % 10);
    }

    function esc(s) {
        return String(s == null ? '' : s).replace(/[&<>"']/g, function (c) { return { '&': '&amp;', '<': '&lt;', '>': '&gt;', '"': '&quot;', "'": '&#39;' }[c]; });
    }

    function injectCss() {
        if (document.getElementById('jellyclip-common-style')) return;
        var css = '' +
            '.jcx-overlay{position:fixed;inset:0;z-index:100010;background:rgba(0,0,0,.7);display:flex;align-items:center;justify-content:center;padding:12px;font-family:inherit}' +
            '.jcx-dialog{background:#202020;color:#eee;border-radius:12px;width:min(640px,100%);max-height:calc(100vh - 24px);overflow:auto;padding:16px;box-shadow:0 10px 40px rgba(0,0,0,.6);font-size:14px;line-height:1.4}' +
            '.jcx-dialog h3{margin:0 0 2px;font-size:1.15em}.jcx-sub{opacity:.7;font-size:.88em;margin-bottom:12px}' +
            '.jcx-ends{display:flex;gap:12px;flex-wrap:wrap}.jcx-end{flex:1 1 240px;background:#2a2a2a;border-radius:10px;padding:10px}' +
            '.jcx-end .lbl{font-size:.8em;opacity:.7;text-transform:uppercase;letter-spacing:.4px}' +
            '.jcx-end .tm{font-size:1.3em;font-weight:700;font-variant-numeric:tabular-nums;margin:2px 0 6px}' +
            '.jcx-frame{width:100%;aspect-ratio:16/9;background:#111;border-radius:6px;object-fit:contain;display:block;transition:opacity .2s}' +
            '.jcx-frame.loading{opacity:.35}' +
            '.jcx-steps{display:flex;gap:6px;margin-top:8px}.jcx-steps button{flex:1;padding:8px 0}' +
            '.jcx-dur{margin:12px 0 4px;font-weight:600}.jcx-warn{color:#ffb74d;font-size:.88em;margin:4px 0}' +
            '.jcx-field{margin:10px 0}.jcx-field label{display:block;font-size:.85em;opacity:.75;margin-bottom:4px}' +
            '.jcx-field select{width:100%;padding:9px;border-radius:8px;background:#2c2c2c;color:#fff;border:1px solid #444;font:inherit}' +
            '.jcx-check{display:flex;gap:8px;align-items:center;margin:10px 0;font-size:.92em;cursor:pointer}' +
            '.jcx-note{font-size:.85em;opacity:.75;margin:6px 0}' +
            '.jcx-actions{display:flex;gap:8px;justify-content:flex-end;margin-top:14px}' +
            '.jcx-btn{background:#444;color:#fff;border:0;border-radius:8px;padding:9px 16px;cursor:pointer;font:inherit}' +
            '.jcx-btn:hover{background:#555}.jcx-btn.primary{background:#00a4dc}.jcx-btn.primary:hover{background:#0cb4ef}' +
            '.jcx-btn[disabled]{opacity:.55;cursor:default}' +
            '.jcx-chips{display:flex;gap:4px;flex-wrap:wrap;margin:2px 0 6px}.jcx-chip{font-size:.72em;background:#3a3a3a;border-radius:10px;padding:1px 8px;opacity:.9}' +
            '.jcx-thumb{width:96px;aspect-ratio:16/9;object-fit:cover;border-radius:6px;background:#111;flex:none}' +
            '.jcx-row{display:flex;gap:10px;align-items:flex-start}.jcx-grow{flex:1;min-width:0}' +
            '.jcx-play{position:relative;flex:none;padding:0;border:0;background:none;cursor:pointer;line-height:0;border-radius:6px;min-width:44px;min-height:44px}' +
            '.jcx-play::after{content:"";position:absolute;left:50%;top:50%;width:34px;height:34px;transform:translate(-50%,-50%);border-radius:50%;background:rgba(0,0,0,.6) url("data:image/svg+xml,%3Csvg xmlns=\'http://www.w3.org/2000/svg\' viewBox=\'0 0 24 24\' fill=\'white\'%3E%3Cpath d=\'M8 5v14l11-7z\'/%3E%3C/svg%3E") center/24px no-repeat}' +
            '.jcx-play:hover::after,.jcx-play:focus-visible::after{background-color:#00a4dc}' +
            '.jcx-prog{height:6px;background:#444;border-radius:3px;overflow:hidden;margin:2px 0 10px}.jcx-prog>div{height:100%;width:0;background:#00a4dc;transition:width 1s linear}' +
            '.jcx-prog.wait>div{width:30%;animation:jcxWait 1.4s ease-in-out infinite alternate}@keyframes jcxWait{to{margin-left:70%}}' +
            '.jcx-video{display:block;width:100%;max-height:60vh;background:#000;border-radius:8px;object-fit:contain}' +
            '.jcx-pv{margin-top:12px}.jcx-pv .jcx-btn{width:100%}.jcx-pv .jcx-video{max-height:34vh}' +
            '.jcx-dialog.jcx-player{width:min(960px,100%)}' +
            '.jcx-prefs{display:flex;gap:10px;flex-wrap:wrap;align-items:center;font-size:.85em;margin:4px 0 10px;opacity:.9}' +
            '.jcx-prefs select{background:#2c2c2c;color:#fff;border:1px solid #444;border-radius:6px;padding:3px 6px;font:inherit}' +
            '.jcx-prefs label{display:flex;gap:6px;align-items:center;cursor:pointer}';
        var st = document.createElement('style');
        st.id = 'jellyclip-common-style';
        st.textContent = css;
        document.head.appendChild(st);
    }

    /* ---------- riproduzione dentro le finestre del plugin ---------- */

    /** Il player (o la pagina) non deve ricevere tasti o clic fatti nella finestra. */
    function isolate(ov, onEscape) {
        ['click', 'mousedown', 'mouseup', 'pointerdown', 'pointerup', 'touchstart', 'touchend', 'keydown', 'keyup', 'keypress', 'dblclick', 'wheel'].forEach(function (ev) {
            ov.addEventListener(ev, function (e) {
                e.stopPropagation();
                if (ev === 'keydown' && e.key === 'Escape') onEscape();
            });
        });
        ov.addEventListener('click', function (e) { if (e.target === ov) onEscape(); });
    }

    /** Mette in pausa il film mentre si guarda una clip. Restituisce la funzione che lo fa ripartire. */
    function pauseOthers() {
        var paused = Array.prototype.filter.call(document.querySelectorAll('video:not(.jcx-video)'), function (v) { return !v.paused && !v.ended; });
        paused.forEach(function (v) { v.pause(); });
        return function () {
            paused.forEach(function (v) { if (v.isConnected && v.paused) { var p = v.play(); if (p && p.catch) p.catch(function () { }); } });
            paused = [];
        };
    }

    function newVideo() {
        var v = document.createElement('video');
        v.className = 'jcx-video';
        v.controls = true;
        v.playsInline = true;
        v.setAttribute('playsinline', '');
        return v;
    }

    /** Libera subito file e connessione di un video che non serve piu'. */
    function dropVideo(v) {
        if (!v) return;
        v.pause();
        v.removeAttribute('src');
        v.load();
        v.remove();
    }

    function tryPlay(v) { var p = v.play(); if (p && p.catch) p.catch(function () { }); } // se il browser lo impedisce restano i controlli

    /** Guarda una clip pronta senza scaricarla. */
    function playClip(client, clip) {
        injectCss();
        if (document.querySelector('.jcx-overlay')) return;
        var opener = document.activeElement;
        var ov = document.createElement('div');
        ov.className = 'jcx-overlay';
        ov.dir = I18N.dir();
        ov.innerHTML = '<div class="jcx-dialog jcx-player" role="dialog" aria-modal="true"><h3>' + esc(clip.ItemName) + '</h3>' +
            '<div class="jcx-sub">' + fmt(clip.StartSeconds) + ' → ' + fmt(clip.StartSeconds + clip.DurationSeconds) + '</div>' +
            '<div class="jcx-media"><div class="jcx-note">' + tr('ui.loading') + '</div></div>' +
            '<div class="jcx-warn" hidden></div><div class="jcx-actions"><button class="jcx-btn jcx-close">' + tr('ui.close') + '</button></div></div>';
        var resume = pauseOthers();
        var video = null;
        function close() {
            if (!ov.isConnected) return;
            dropVideo(video);
            ov.remove();
            resume();
            if (opener && opener.isConnected) opener.focus();
        }
        function fail(msg) {
            if (!ov.isConnected) return;
            var w = ov.querySelector('.jcx-warn');
            w.hidden = false;
            w.textContent = msg;
        }
        isolate(ov, close);
        ov.querySelector('.jcx-close').addEventListener('click', close);
        document.body.appendChild(ov);
        ov.querySelector('.jcx-close').focus();
        client.json('POST', 'JellyClip/Clips/' + clip.Id + '/DownloadTicket').then(function (res) {
            if (!ov.isConnected) return;
            var box = ov.querySelector('.jcx-media');
            box.innerHTML = '';
            var media;
            if (clip.Extension === 'gif') {
                media = document.createElement('img');
                media.className = 'jcx-video';
                media.alt = '';
            } else {
                media = video = newVideo();
            }
            media.addEventListener('error', function () { fail(tr('play.failed')); });
            media.src = client.url(res.Url);
            box.appendChild(media);
            if (video) tryPlay(video);
        }).catch(function (e) {
            if (!ov.isConnected) return;
            ov.querySelector('.jcx-media').innerHTML = '';
            fail(e.message);
        });
    }

    /* ---------- avanzamento ---------- */

    function progressHtml(c) { return '<div class="jcx-prog wait" data-prog="' + esc(c.Id) + '"><div></div></div>'; }

    /** Aggiorna barra e testo delle clip in preparazione senza ricostruire l'elenco. */
    function updateProgress(root, clips) {
        clips.forEach(function (c) {
            var bar = c.Status === 'Processing' && root.querySelector('[data-prog="' + c.Id + '"]');
            if (!bar) return;
            var known = typeof c.Progress === 'number';
            bar.classList.toggle('wait', !known);
            bar.firstChild.style.width = known ? c.Progress + '%' : '';
            var txt = root.querySelector('[data-prog-text="' + c.Id + '"]');
            if (txt) txt.textContent = known ? tr('clip.progress', c.Progress) : tr('clip.processing');
        });
    }

    /** Firma dell'elenco: cambia solo quando va ridisegnato (l'avanzamento da solo no). */
    function listSignature(clips) { return JSON.stringify(clips, function (k, v) { return k === 'Progress' ? undefined : v; }); }

    /* ---------- formati ---------- */

    function formatOptions(settings) {
        var gifMax = (settings && settings.GifMaxSeconds) || 20;
        return [
            { v: 'mp4', label: tr('fmt.mp4') },
            { v: 'small:8', label: tr('fmt.small', 8) + ' (Discord)' },
            { v: 'small:16', label: tr('fmt.small', 16) + ' (WhatsApp)' },
            { v: 'small:25', label: tr('fmt.small', 25) },
            { v: 'gif', label: tr('fmt.gif', gifMax) }
        ];
    }

    function formatKey(p) { return p.format === 'small' ? 'small:' + (p.sizeMb || 8) : p.format; }

    function parseFormatKey(key) {
        if (key.indexOf('small:') === 0) return { format: 'small', sizeMb: parseInt(key.slice(6), 10) || 8 };
        return { format: key === 'gif' ? 'gif' : 'mp4' };
    }

    /** Etichette brevi che descrivono una clip (formato, sottotitoli, HDR, codificatore). */
    function chips(c) {
        var out = [];
        if (c.Format === 'gif') out.push('GIF');
        else if (c.Format === 'small') out.push('≤ ' + c.TargetSizeMb + ' MB');
        if (c.SubtitlesBurned) out.push(tr('clip.subtitles') + (c.SubtitleLabel ? ': ' + c.SubtitleLabel : ''));
        if (c.Tonemapped) out.push('HDR → SDR');
        if (c.Encoder && c.Format !== 'gif') out.push(c.Encoder.replace('fallback', tr('enc.fallback')).replace(/^copy$/, tr('enc.copy')));
        return out.length ? '<div class="jcx-chips">' + out.map(function (t) { return '<span class="jcx-chip">' + esc(t) + '</span>'; }).join('') + '</div>' : '';
    }

    /* ---------- creazione dalla bozza ---------- */

    function buildRequest(draft, opts) {
        return {
            ItemId: draft.ItemId,
            MediaSourceId: draft.MediaSourceId || null,
            AudioStreamIndex: (typeof draft.AudioStreamIndex === 'number') ? draft.AudioStreamIndex : null,
            StartSeconds: opts.start,
            EndSeconds: opts.end,
            Format: opts.format,
            TargetSizeMb: opts.format === 'small' ? opts.sizeMb : null,
            SubtitleStreamIndex: (typeof opts.subtitle === 'number' && opts.subtitle >= 0) ? opts.subtitle : null
        };
    }

    /** Crea subito la clip con le preferenze salvate (senza ritocco). */
    function createDirect(client, draft, settings) {
        var p = prefs();
        var start = draft.StartSeconds, end = draft.EndSeconds;
        var format = p.format;
        if (format === 'gif') {
            var gifMax = (settings && settings.GifMaxSeconds) || 20;
            if (end - start > gifMax) start = end - gifMax; // tiene la parte finale, la piu' recente
        }
        var sub = (p.burnSubs && settings && settings.AllowSubtitleBurnIn !== false) ? draft.SubtitleStreamIndex : null;
        return client.json('POST', 'JellyClip/Clips', buildRequest(draft, { start: start, end: end, format: format, sizeMb: p.sizeMb, subtitle: sub }))
            .catch(function (err) {
                // Sottotitoli non utilizzabili: riprova senza, invece di perdere la clip.
                if (sub != null && /^err\.subtitles/.test(err.code || '')) {
                    return client.json('POST', 'JellyClip/Clips', buildRequest(draft, { start: start, end: end, format: format, sizeMb: p.sizeMb, subtitle: null }));
                }
                throw err;
            });
    }

    /** Dopo STOP o "ultimi N secondi": apre il ritocco oppure crea subito, secondo le preferenze. Restituisce la clip o null se annullata. */
    function finishDraft(client, draft, settings) {
        if (prefs().skipEditor) return createDirect(client, draft, settings);
        return openEditor(client, draft, settings);
    }

    /* ---------- editor di ritocco ---------- */

    function openEditor(client, draft, settings) {
        injectCss();
        return new Promise(function (resolve, reject) {
            var p = prefs();
            var maxSec = (settings && settings.MaxClipSeconds) || 300;
            var gifMax = (settings && settings.GifMaxSeconds) || 20;
            var runtime = draft.RuntimeSeconds || 0;
            var st = { start: draft.StartSeconds, end: draft.EndSeconds, key: formatKey(p), subtitle: null, info: null };

            var ov = document.createElement('div');
            ov.className = 'jcx-overlay';
            ov.dir = I18N.dir();
            ov.innerHTML =
                '<div class="jcx-dialog" role="dialog" aria-modal="true">' +
                '<h3>' + tr('trim.title') + '</h3><div class="jcx-sub">' + esc(draft.ItemName || '') + '</div>' +
                '<div class="jcx-ends">' +
                endHtml('start', tr('trim.start')) + endHtml('end', tr('trim.end')) +
                '</div>' +
                '<div class="jcx-pv"><button class="jcx-btn jcx-pv-btn"></button><div class="jcx-pv-box" hidden></div><div class="jcx-note jcx-pv-note" hidden></div></div>' +
                '<div class="jcx-dur"></div><div class="jcx-warn" hidden></div>' +
                '<div class="jcx-field"><label>' + tr('trim.format') + '</label><select class="jcx-format">' +
                formatOptions(settings).map(function (o) { return '<option value="' + o.v + '">' + esc(o.label) + '</option>'; }).join('') +
                '</select></div>' +
                '<div class="jcx-field jcx-subs" hidden><label>' + tr('trim.subs') + '</label><select class="jcx-sub-sel"></select></div>' +
                '<div class="jcx-note jcx-hdr" hidden>' + tr('trim.hdr') + '</div>' +
                '<label class="jcx-check"><input type="checkbox" class="jcx-skip"> ' + tr('trim.skip') + '</label>' +
                '<div class="jcx-actions"><button class="jcx-btn jcx-cancel">' + tr('ui.cancel') + '</button><button class="jcx-btn primary jcx-ok">' + tr('trim.create') + '</button></div>' +
                '</div>';

            function endHtml(which, label) {
                return '<div class="jcx-end" data-end="' + which + '"><div class="lbl">' + label + '</div><div class="tm"></div>' +
                    '<img class="jcx-frame loading" alt="">' +
                    '<div class="jcx-steps"><button class="jcx-btn" data-d="-5">−5</button><button class="jcx-btn" data-d="-1">−1</button>' +
                    '<button class="jcx-btn" data-d="1">+1</button><button class="jcx-btn" data-d="5">+5</button></div></div>';
            }

            isolate(ov, function () { close(null); });

            /* Anteprima del tratto scelto: piccola e senza sottotitoli, preparata dal server su richiesta. */
            var PREVIEW_MAX = 60;
            var pv = { video: null, url: null, abort: null, resume: null };
            function resetPreview() {
                if (pv.abort) pv.abort.abort();
                dropVideo(pv.video);
                if (pv.url) URL.revokeObjectURL(pv.url);
                if (pv.resume) pv.resume();
                pv = { video: null, url: null, abort: null, resume: null };
                ov.querySelector('.jcx-pv-box').hidden = true;
                ov.querySelector('.jcx-pv-note').hidden = true;
                var b = ov.querySelector('.jcx-pv-btn');
                b.hidden = false;
                b.disabled = false;
                b.textContent = '▶ ' + tr('preview.button');
            }
            function pvNote(msg) {
                var n = ov.querySelector('.jcx-pv-note');
                n.hidden = !msg;
                n.textContent = msg || '';
            }
            function loadPreview() {
                resetPreview();
                var btn = ov.querySelector('.jcx-pv-btn');
                btn.disabled = true;
                btn.textContent = tr('preview.loading');
                var mine = pv;
                mine.abort = new AbortController();
                var path = 'JellyClip/Items/' + draft.ItemId + '/Preview?start=' + st.start.toFixed(2) + '&end=' + st.end.toFixed(2) +
                    (draft.MediaSourceId ? '&mediaSourceId=' + encodeURIComponent(draft.MediaSourceId) : '') +
                    (typeof draft.AudioStreamIndex === 'number' ? '&audioStreamIndex=' + draft.AudioStreamIndex : '');
                var long = st.end - st.start > PREVIEW_MAX;
                client.blob(path, mine.abort.signal).then(function (b) {
                    if (pv !== mine || !ov.isConnected) return;
                    mine.url = URL.createObjectURL(b);
                    mine.video = newVideo();
                    mine.video.addEventListener('error', function () { if (pv === mine && mine.video.getAttribute('src')) { resetPreview(); pvNote(tr('preview.failed')); } });
                    mine.resume = pauseOthers();
                    mine.video.src = mine.url;
                    var box = ov.querySelector('.jcx-pv-box');
                    box.appendChild(mine.video);
                    box.hidden = false;
                    btn.hidden = true;
                    pvNote(long ? tr('preview.partial', PREVIEW_MAX) : '');
                    tryPlay(mine.video);
                }).catch(function () {
                    if (pv !== mine || !ov.isConnected) return;
                    resetPreview();
                    pvNote(tr('preview.failed'));
                });
            }
            resetPreview();
            ov.querySelector('.jcx-pv-btn').addEventListener('click', loadPreview);

            var formatSel = ov.querySelector('.jcx-format');
            formatSel.value = st.key;
            if (!formatSel.value) formatSel.value = 'mp4';
            st.key = formatSel.value;
            ov.querySelector('.jcx-skip').checked = false;

            var frameTimers = {}, frameUrls = {};
            function loadFrame(which) {
                clearTimeout(frameTimers[which]);
                var img = ov.querySelector('[data-end="' + which + '"] .jcx-frame');
                img.classList.add('loading');
                frameTimers[which] = setTimeout(function () {
                    var t = st[which];
                    if (which === 'end') t = Math.max(0, t - 0.1); // ultimo fotogramma incluso
                    var path = 'JellyClip/Items/' + draft.ItemId + '/Frame?t=' + t.toFixed(2) + (draft.MediaSourceId ? '&mediaSourceId=' + encodeURIComponent(draft.MediaSourceId) : '');
                    client.blob(path).then(function (b) {
                        if (!ov.isConnected) return;
                        if (frameUrls[which]) URL.revokeObjectURL(frameUrls[which]);
                        frameUrls[which] = URL.createObjectURL(b);
                        img.src = frameUrls[which];
                        img.classList.remove('loading');
                    }).catch(function () { img.classList.remove('loading'); });
                }, 350);
            }

            function limits() {
                var f = parseFormatKey(st.key);
                return f.format === 'gif' ? Math.min(maxSec, gifMax) : maxSec;
            }

            function render() {
                ov.querySelector('[data-end="start"] .tm').textContent = fmtPrecise(st.start);
                ov.querySelector('[data-end="end"] .tm').textContent = fmtPrecise(st.end);
                var dur = st.end - st.start;
                ov.querySelector('.jcx-dur').textContent = tr('trim.duration', fmtPrecise(dur), I18N.num(dur, 1));
                var warn = ov.querySelector('.jcx-warn');
                var ok = ov.querySelector('.jcx-ok');
                var lim = limits();
                var msg = '';
                if (dur < 1) msg = tr('trim.tooShort');
                else if (dur > lim + 0.05) msg = tr('trim.tooLong', lim);
                warn.hidden = !msg;
                warn.textContent = msg;
                ok.disabled = !!msg;
                if (dur < 1) ov.querySelector('.jcx-pv-btn').disabled = true;
            }

            function step(which, d) {
                var v = st[which] + d;
                if (runtime) v = Math.min(v, runtime);
                v = Math.max(0, v);
                st[which] = Math.round(v * 10) / 10;
                resetPreview();
                render();
                loadFrame(which);
            }

            ov.querySelectorAll('.jcx-end').forEach(function (box) {
                var which = box.getAttribute('data-end');
                box.querySelectorAll('[data-d]').forEach(function (b) {
                    b.addEventListener('click', function () { step(which, parseFloat(b.getAttribute('data-d'))); });
                });
            });
            formatSel.addEventListener('change', function () {
                st.key = formatSel.value;
                // Passando a GIF, accorcia tenendo la fine.
                var lim = limits();
                if (st.end - st.start > lim) { st.start = Math.max(0, st.end - lim); resetPreview(); loadFrame('start'); }
                render();
            });

            function close(result) {
                resetPreview();
                Object.keys(frameUrls).forEach(function (k) { URL.revokeObjectURL(frameUrls[k]); });
                ov.remove();
                resolve(result);
            }

            ov.querySelector('.jcx-cancel').addEventListener('click', function () { close(null); });
            ov.querySelector('.jcx-ok').addEventListener('click', function () {
                var okBtn = ov.querySelector('.jcx-ok');
                okBtn.disabled = true; okBtn.textContent = tr('trim.creating');
                var f = parseFormatKey(st.key);
                var subSel = ov.querySelector('.jcx-sub-sel');
                var sub = (!ov.querySelector('.jcx-subs').hidden && subSel.value !== '') ? parseInt(subSel.value, 10) : null;
                var changes = { format: f.format };
                // Ricorda la scelta solo se c'era davvero un sottotitolo attivo da imprimere.
                if (!ov.querySelector('.jcx-subs').hidden && draft.SubtitleStreamIndex != null) changes.burnSubs = sub != null;
                if (f.sizeMb) changes.sizeMb = f.sizeMb;
                if (ov.querySelector('.jcx-skip').checked) changes.skipEditor = true;
                savePrefs(changes);
                client.json('POST', 'JellyClip/Clips', buildRequest(draft, { start: st.start, end: st.end, format: f.format, sizeMb: f.sizeMb, subtitle: sub }))
                    .then(function (clip) { close(clip); })
                    .catch(function (err) {
                        okBtn.disabled = false; okBtn.textContent = tr('trim.create');
                        var warn = ov.querySelector('.jcx-warn');
                        warn.hidden = false; warn.textContent = err.message;
                    });
            });

            document.body.appendChild(ov);
            render();
            loadFrame('start');
            loadFrame('end');
            ov.querySelector('.jcx-ok').focus();

            // Sottotitoli e HDR del contenuto.
            var infoPath = 'JellyClip/Items/' + draft.ItemId + '/Info' + (draft.MediaSourceId ? '?mediaSourceId=' + encodeURIComponent(draft.MediaSourceId) : '');
            client.json('GET', infoPath).then(function (info) {
                if (!ov.isConnected || !info) return;
                st.info = info;
                if (!runtime && info.RuntimeSeconds) runtime = info.RuntimeSeconds;
                ov.querySelector('.jcx-hdr').hidden = !info.Tonemap;
                var subs = (info.Subtitles || []).filter(function (s) { return s.Supported; });
                if (!subs.length) return;
                var sel = ov.querySelector('.jcx-sub-sel');
                sel.innerHTML = '<option value="">' + tr('ui.none') + '</option>' + subs.map(function (s) {
                    return '<option value="' + s.Index + '">' + esc(s.Label || tr('clip.track', s.Index)) + '</option>';
                }).join('');
                var active = draft.SubtitleStreamIndex;
                var hasActive = subs.some(function (s) { return s.Index === active; });
                sel.value = (hasActive && prefs().burnSubs) ? String(active) : '';
                ov.querySelector('.jcx-subs').hidden = false;
            }).catch(function () { });
        });
    }

    /* ---------- condivisione ---------- */

    function canShareFiles() {
        try {
            return !!(navigator.share && navigator.canShare && navigator.canShare({ files: [new File([''], 'clip.mp4', { type: 'video/mp4' })] }));
        } catch (e) { return false; }
    }

    /**
     * Condivide il file della clip (menu di condivisione del telefono). Il file viene prima scaricato in memoria;
     * se il browser non permette piu' di aprire il menu (troppo tempo dal tocco), chiede un secondo tocco.
     */
    function shareClip(client, clip, btn, onError) {
        function doShare(file) {
            return navigator.share({ files: [file], title: clip.ItemName }).then(function () {
                btn.textContent = tr('ui.share');
            }).catch(function (err) {
                if (err && err.name === 'NotAllowedError') { btn.textContent = tr('ui.tapToShare'); return; }
                if (err && err.name === 'AbortError') { btn.textContent = tr('ui.share'); return; }
                throw err;
            });
        }
        if (btn._jcFile) { doShare(btn._jcFile).catch(onError); return; }
        if (btn.disabled) return;
        btn.disabled = true; btn.textContent = tr('ui.preparing');
        client.json('POST', 'JellyClip/Clips/' + clip.Id + '/DownloadTicket').then(function (res) {
            return fetch(client.url(res.Url));
        }).then(function (r) {
            if (!r.ok) throw new Error('HTTP ' + r.status);
            return r.blob();
        }).then(function (blob) {
            var file = new File([blob], clip.FileName || ('clip.' + (clip.Extension || 'mp4')), { type: clip.Extension === 'gif' ? 'image/gif' : 'video/mp4' });
            btn._jcFile = file;
            btn.disabled = false;
            return doShare(file);
        }).catch(function (err) {
            btn.disabled = false; btn.textContent = tr('ui.share');
            if (onError) onError(err);
        });
    }

    /* ---------- miniature ---------- */

    var thumbCache = {};
    function loadThumb(client, clip, img) {
        if (!clip.HasThumbnail) { img.hidden = true; return; }
        if (thumbCache[clip.Id]) { img.src = thumbCache[clip.Id]; return; }
        client.blob('JellyClip/Clips/' + clip.Id + '/Thumbnail').then(function (b) {
            thumbCache[clip.Id] = URL.createObjectURL(b);
            img.src = thumbCache[clip.Id];
        }).catch(function () { img.hidden = true; });
    }

    /* ---------- preferenze rapide ---------- */

    /** Controlli "Ultimi N s" e "ritocca prima di creare" da mettere sopra l'elenco clip. */
    function prefsControls(onChange) {
        injectCss();
        var p = prefs();
        var box = document.createElement('div');
        box.className = 'jcx-prefs';
        box.innerHTML =
            '<label>' + tr('prefs.saveLast') + ' <select class="jcx-last">' + [10, 15, 30, 45, 60, 90, 120].map(function (n) {
                return '<option value="' + n + '"' + (n === p.lastSeconds ? ' selected' : '') + '>' + n + ' s</option>';
            }).join('') + '</select></label>' +
            '<label><input type="checkbox" class="jcx-edit"' + (p.skipEditor ? '' : ' checked') + '> ' + tr('prefs.trimFirst') + '</label>';
        box.querySelector('.jcx-last').addEventListener('change', function (e) { savePrefs({ lastSeconds: parseInt(e.target.value, 10) || 30 }); if (onChange) onChange(); });
        box.querySelector('.jcx-edit').addEventListener('change', function (e) { savePrefs({ skipEditor: !e.target.checked }); if (onChange) onChange(); });
        return box;
    }

    window.JellyClipCommon = {
        version: '__JC_VERSION__',
        prefs: prefs,
        savePrefs: savePrefs,
        fmt: fmt,
        esc: esc,
        injectCss: injectCss,
        chips: chips,
        finishDraft: finishDraft,
        openEditor: openEditor,
        canShareFiles: canShareFiles,
        shareClip: shareClip,
        loadThumb: loadThumb,
        playClip: playClip,
        progressHtml: progressHtml,
        updateProgress: updateProgress,
        listSignature: listSignature,
        prefsControls: prefsControls
    };
})();

/* JellyClip - registra una clip dal player web di Jellyfin (premi per iniziare, ripremi per fermare) */
(function () {
    'use strict';
    if (window.__jellyClipLoaded) return;
    window.__jellyClipLoaded = true;

    var I18N = window.JellyClipI18n; // anteposto a questo script dal server
    var tr = I18N.t;
    var settings = null;
    var rec = null;          // registrazione in corso: { itemId, name, mediaSourceId, audioStreamIndex, start, startVideoTime, startedAt }
    var busy = false;        // richiesta di start/stop in corso
    var recTimer = null;
    var pollTimer = null;
    var downloading = {};

    var ICON_CUT = '<svg viewBox="0 0 24 24" width="1em" height="1em" fill="currentColor" aria-hidden="true"><path d="M9.64 7.64c.23-.5.36-1.05.36-1.64 0-2.21-1.79-4-4-4S2 3.79 2 6s1.79 4 4 4c.59 0 1.14-.13 1.64-.36L10 12l-2.36 2.36C7.14 14.13 6.59 14 6 14c-2.21 0-4 1.79-4 4s1.79 4 4 4 4-1.79 4-4c0-.59-.13-1.14-.36-1.64L12 14l7 7h3v-1L9.64 7.64zM6 8c-1.1 0-2-.89-2-2s.9-2 2-2 2 .89 2 2-.9 2-2 2zm0 12c-1.1 0-2-.89-2-2s.9-2 2-2 2 .89 2 2-.9 2-2 2zm6-7.5c-.28 0-.5-.22-.5-.5s.22-.5.5-.5.5.22.5.5-.22.5-.5.5zM19 3l-6 6 2 2 7-7V3h-3z"/></svg>';
    var ICON_STOP = '<svg viewBox="0 0 24 24" width="1em" height="1em" aria-hidden="true"><circle cx="12" cy="12" r="9" fill="#e53935"/><rect x="8.5" y="8.5" width="7" height="7" rx="1" fill="#fff"/></svg>';
    // Freccia "indietro" con il numero di secondi al centro.
    var ICON_LAST = '<span class="jc-last-ico"><svg viewBox="0 0 24 24" width="1em" height="1em" fill="currentColor" aria-hidden="true"><path d="M12 5V1L7 6l5 5V7c3.31 0 6 2.69 6 6s-2.69 6-6 6-6-2.69-6-6H4c0 4.42 3.58 8 8 8s8-3.58 8-8-3.58-8-8-8z"/></svg><span class="jc-last-n">30</span></span>';
    var ICON_LIST ='<svg viewBox="0 0 24 24" width="1em" height="1em" fill="currentColor" aria-hidden="true"><path d="M5 20h14v-2H5v2zm14-11h-4V3H9v6H5l7 7 7-7z"/></svg>';

    function api() { return window.ApiClient; }

    // Diagnostica: invia al server (log di Jellyfin) se lo script parte e se trova l'intestazione.
    var SCRIPT_BASE = (function () {
        var src = (document.currentScript && document.currentScript.src) || '';
        var i = src.indexOf('/JellyClip/ClientScript');
        return i >= 0 ? src.slice(0, i) : '';
    })();
    var diagSent = {};
    function diag(event, detail) {
        if (diagSent[event]) return;
        diagSent[event] = true;
        try {
            fetch(SCRIPT_BASE + '/JellyClip/ClientLog', {
                method: 'POST',
                keepalive: true, // arriva intero anche se la pagina viene chiusa subito dopo
                headers: { 'Content-Type': 'application/json' },
                body: JSON.stringify({ Event: event, Detail: String(detail || '').slice(0, 300) })
            }).catch(function () { });
        } catch (e) { }
    }
    function headerState() {
        return 'layout=' + document.documentElement.className
            + ' header=' + !!document.querySelector('header, .skinHeader')
            + ' search=' + !!document.querySelector('header a[href="#/search"], .skinHeader a[href="#/search"], .skinHeader .headerSearchButton')
            + ' searchVisible=' + Array.prototype.filter.call(document.querySelectorAll('header a[href="#/search"], .skinHeader a[href="#/search"], .skinHeader .headerSearchButton'), function (el) { return el.getClientRects().length > 0; }).length
            + ' scissors=' + !!document.querySelector('.jcHeaderRemote')
            + ' scissorsVisible=' + (function (el) { return !!el && el.getClientRects().length > 0; })(document.querySelector('.jcHeaderRemote'))
            + ' native=' + !!window.NativeShell
            + ' lang=' + document.documentElement.lang + '>' + I18N.language()
            + ' page=' + location.hash.slice(0, 40);
    }

    function authHeaders(extra) {
        var h = { 'Authorization': 'MediaBrowser Token="' + api().accessToken() + '"' };
        for (var k in extra || {}) h[k] = extra[k];
        return h;
    }

    function request(method, path, body) {
        return fetch(api().getUrl(path), {
            method: method,
            headers: authHeaders(body ? { 'Content-Type': 'application/json' } : {}),
            body: body ? JSON.stringify(body) : undefined
        }).then(function (r) {
            if (r.status === 204) return null;
            return r.text().then(function (t) {
                var data = null;
                try { data = t ? JSON.parse(t) : null; } catch (e) { data = t; }
                if (!r.ok) throw I18N.toError(data, r.status);
                return data;
            });
        });
    }

    /* Codice comune (ritocco, condivisione, miniature): caricato alla prima occorrenza. */
    var commonPromise = null;
    function common() {
        if (window.JellyClipCommon) return Promise.resolve(window.JellyClipCommon);
        if (!commonPromise) {
            commonPromise = new Promise(function (resolve, reject) {
                var s = document.createElement('script');
                s.src = (SCRIPT_BASE || api().getUrl('').replace(/\/$/, '')) + '/JellyClip/CommonScript?v=__JC_VERSION__';
                s.onload = function () { window.JellyClipCommon ? resolve(window.JellyClipCommon) : reject(new Error('invalid common script')); };
                s.onerror = function () { commonPromise = null; reject(new Error('could not load the common script')); };
                document.head.appendChild(s);
            });
        }
        return commonPromise;
    }

    var client = {
        json: function (method, path, body) { return request(method, path, body); },
        blob: function (path, signal) {
            return fetch(api().getUrl(path), { headers: authHeaders(), signal: signal }).then(function (r) {
                if (!r.ok) throw new Error('HTTP ' + r.status);
                return r.blob();
            });
        },
        url: function (path) { return api().getUrl(path); }
    };

    function loadSettings() {
        if (settings) return Promise.resolve(settings);
        var user = currentUser();
        return request('GET', 'JellyClip/Settings').then(function (s) {
            if (user === currentUser()) { settings = s; settingsUser = user; }
            return s;
        });
    }

    /* Permesso di creare clip deciso dall'amministratore: finche' non si conosce, i pulsanti restano. */
    var settingsUser = null;
    var accessRequested = null;
    function currentUser() {
        try { return (api().accessToken() && api().getCurrentUserId()) || null; } catch (e) { return null; }
    }
    function allowed() { return !(settings && settings.Allowed === false); }
    function checkAccess() {
        var user = currentUser();
        if (settings && settingsUser !== user) settings = null; // e' entrato un altro utente
        if (!user) accessRequested = null;
        if (user && !settings && accessRequested !== user) {
            accessRequested = user;
            loadSettings().catch(function () { });
        }
        if (!allowed()) document.querySelectorAll('.btnJellyClip,.btnJellyClipLast,.btnJellyClipList,.jcHeaderRemote').forEach(function (el) { el.remove(); });
    }

    function fmt(sec) {
        sec = Math.max(0, Math.floor(sec));
        var h = Math.floor(sec / 3600), m = Math.floor((sec % 3600) / 60), s = sec % 60;
        return (h ? h + ':' + String(m).padStart(2, '0') : m) + ':' + String(s).padStart(2, '0');
    }

    function escapeHtml(s) {
        return String(s).replace(/[&<>"']/g, function (c) { return { '&': '&amp;', '<': '&lt;', '>': '&gt;', '"': '&quot;', "'": '&#39;' }[c]; });
    }

    function toast(msg, isError) {
        var t = document.createElement('div');
        t.className = 'jc-toast' + (isError ? ' jc-toast-err' : '');
        t.textContent = msg;
        document.body.appendChild(t);
        setTimeout(function () { t.remove(); }, isError ? 6000 : 3500);
    }

    /* ---------- posizione di riproduzione ---------- */

    function getVideo() {
        var vids = document.querySelectorAll('video:not(.jcx-video)');
        for (var i = 0; i < vids.length; i++) {
            if (vids[i].offsetParent !== null || vids[i].readyState > 0) return vids[i];
        }
        return null;
    }

    function isPlayingVideo() {
        return !!document.querySelector('.videoOsdBottom') && !!getVideo();
    }

    /** Legge contenuto e posizione correnti. videoTime = currentTime catturato al momento della pressione del tasto. */
    function getNowPlaying(videoTime) {
        return request('GET', 'Sessions?deviceId=' + encodeURIComponent(api().deviceId())).then(function (sessions) {
            var s = (sessions || []).filter(function (x) { return x.NowPlayingItem; })[0];
            if (!s) throw new Error(tr('err.noPlayback'));
            var ps = s.PlayState || {};
            var serverPos = (ps.PositionTicks || 0) / 1e7;
            if (!ps.IsPaused && s.LastPlaybackCheckIn) {
                var elapsed = (Date.now() - new Date(s.LastPlaybackCheckIn).getTime()) / 1000;
                if (elapsed > 0 && elapsed < 15) serverPos += elapsed;
            }
            // Il tempo del <video> e' preciso, ma con alcuni transcode e' relativo: lo usiamo solo se coerente.
            var pos = (typeof videoTime === 'number' && isFinite(videoTime) && Math.abs(videoTime - serverPos) < 20) ? videoTime : serverPos;
            var it = s.NowPlayingItem;
            return {
                itemId: it.Id,
                name: it.SeriesName ? (it.SeriesName + ' - ' + it.Name) : it.Name,
                runtime: (it.RunTimeTicks || 0) / 1e7,
                mediaSourceId: ps.MediaSourceId || null,
                audioStreamIndex: (typeof ps.AudioStreamIndex === 'number') ? ps.AudioStreamIndex : null,
                subtitleStreamIndex: (typeof ps.SubtitleStreamIndex === 'number' && ps.SubtitleStreamIndex >= 0) ? ps.SubtitleStreamIndex : null,
                position: pos
            };
        });
    }

    function currentVideoTime() {
        var v = getVideo();
        return v ? v.currentTime : null;
    }

    /* ---------- registrazione ---------- */

    function toggleRec() {
        if (busy) return;
        if (rec) stopRec(); else startRec();
    }

    function startRec() {
        busy = true;
        var vt = currentVideoTime();
        Promise.all([loadSettings(), getNowPlaying(vt)]).then(function (res) {
            var np = res[1];
            rec = {
                itemId: np.itemId,
                name: np.name,
                runtime: np.runtime,
                mediaSourceId: np.mediaSourceId,
                audioStreamIndex: np.audioStreamIndex,
                start: np.position,
                startVideoTime: vt,
                startedAt: Date.now(),
                lostSince: null
            };
            busy = false;
            updateRecUi();
            recTimer = setInterval(recTick, 250);
            toast(tr('rec.startedHint', fmt(rec.start)));
        }).catch(function (err) {
            busy = false;
            toast('JellyClip: ' + err.message, true);
        });
    }

    /** Secondi registrati finora (stima lato client, per il contatore). */
    function recElapsed() {
        if (!rec) return 0;
        var vt = currentVideoTime();
        if (typeof vt === 'number' && typeof rec.startVideoTime === 'number') {
            var d = vt - rec.startVideoTime;
            if (d >= 0 && d < 3600) return d;
        }
        return (Date.now() - rec.startedAt) / 1000;
    }

    function recTick() {
        if (!rec) return;
        if (!isPlayingVideo()) {
            rec.lostSince = rec.lostSince || Date.now();
            if (Date.now() - rec.lostSince > 3000) {
                cancelRec();
                toast(tr('rec.cancelledEnded'), true);
                return;
            }
        } else {
            rec.lostSince = null;
        }
        var el = recElapsed();
        if (settings && el >= settings.MaxClipSeconds) {
            toast(tr('rec.maxReached', fmt(settings.MaxClipSeconds)));
            stopRec();
            return;
        }
        var badge = document.querySelector('.jc-rec-badge .jc-rec-time');
        if (badge) badge.textContent = fmt(el) + (settings ? ' / ' + fmt(settings.MaxClipSeconds) : '');
    }

    function cancelRec() {
        clearInterval(recTimer); recTimer = null;
        rec = null;
        updateRecUi();
    }

    function stopRec() {
        if (!rec || busy) return;
        busy = true;
        var r = rec;
        var vt = currentVideoTime();
        clearInterval(recTimer); recTimer = null;
        getNowPlaying(vt).then(function (np) {
            if (np.itemId !== r.itemId) throw new Error(tr('err.contentChanged'));
            var end = np.position;
            // Se e' lo stesso elemento video usiamo la differenza di currentTime: e' la misura piu' precisa.
            if (typeof vt === 'number' && typeof r.startVideoTime === 'number') {
                var d = vt - r.startVideoTime;
                if (d > 0 && Math.abs((r.start + d) - end) < 5) end = r.start + d;
            }
            if (settings) end = Math.min(end, r.start + settings.MaxClipSeconds);
            if (r.runtime) end = Math.min(end, r.runtime);
            // La registrazione e' finita: da qui in poi il pulsante torna a ✂ anche se l'editor e' aperto.
            rec = null;
            updateRecUi();
            return finishDraft({
                ItemId: r.itemId,
                ItemName: r.name,
                MediaSourceId: r.mediaSourceId,
                AudioStreamIndex: r.audioStreamIndex,
                SubtitleStreamIndex: np.subtitleStreamIndex,
                StartSeconds: r.start,
                EndSeconds: end,
                RuntimeSeconds: r.runtime
            });
        }).catch(function (err) {
            toast('JellyClip: ' + err.message, true);
        }).then(function () {
            busy = false;
            rec = null;
            updateRecUi();
        });
    }

    /** Ritocco (se attivo) e creazione; mostra l'esito. */
    function finishDraft(draft) {
        return Promise.all([common(), loadSettings()]).then(function (res) {
            return res[0].finishDraft(client, draft, res[1]);
        }).then(function (clip) {
            if (!clip) { toast(tr('clip.cancelled')); return; }
            toast(tr('clip.creating', fmt(clip.StartSeconds), fmt(clip.StartSeconds + clip.DurationSeconds)));
            openPanel();
        });
    }

    /** Salva gli ultimi N secondi appena visti, senza aver premuto REC. */
    function saveLast() {
        if (busy) return;
        busy = true;
        var vt = currentVideoTime();
        Promise.all([common(), loadSettings(), getNowPlaying(vt)]).then(function (res) {
            var n = res[0].prefs().lastSeconds || 30;
            var np = res[2];
            var end = np.position;
            var start = Math.max(0, end - Math.min(n, res[1].MaxClipSeconds));
            if (end - start < 1) throw new Error(tr('err.nothingToSave'));
            busy = false;
            return finishDraft({
                ItemId: np.itemId,
                ItemName: np.name,
                MediaSourceId: np.mediaSourceId,
                AudioStreamIndex: np.audioStreamIndex,
                SubtitleStreamIndex: np.subtitleStreamIndex,
                StartSeconds: start,
                EndSeconds: end,
                RuntimeSeconds: np.runtime
            });
        }).catch(function (err) {
            toast('JellyClip: ' + err.message, true);
        }).then(function () { busy = false; });
    }

    function updateRecUi() {
        document.querySelectorAll('.btnJellyClip').forEach(function (b) {
            b.innerHTML = rec ? ICON_STOP : ICON_CUT;
            b.title = rec ? tr('btn.stop') : tr('btn.record');
            b.classList.toggle('jc-recording', !!rec);
        });
        var badge = document.querySelector('.jc-rec-badge');
        if (rec && !badge) {
            badge = document.createElement('div');
            badge.className = 'jc-rec-badge';
            badge.title = tr('rec.clickToStop');
            badge.innerHTML = '<span class="jc-dot"></span>REC <span class="jc-rec-time">0:00</span>';
            badge.addEventListener('click', function (e) { e.stopPropagation(); stopRec(); });
            document.body.appendChild(badge);
        } else if (!rec && badge) {
            badge.remove();
        }
    }

    /* ---------- pannello "Le mie clip" ---------- */

    function openPanel() {
        var p = document.querySelector('.jc-panel');
        if (!p) {
            p = document.createElement('div');
            p.className = 'jc-panel';
            p.dir = I18N.dir();
            p.innerHTML = '<div class="jc-panel-head"><span>' + ICON_CUT + ' ' + tr('btn.myClips') + '</span><button class="jc-x" title="' + tr('ui.close') + '">✕</button></div><div class="jc-prefs-slot"></div><div class="jc-items"><div class="jc-sub">' + tr('ui.loading') + '</div></div>';
            p.querySelector('.jc-x').addEventListener('click', closePanel);
            common().then(function (C) {
                var slot = p.querySelector('.jc-prefs-slot');
                if (slot && !slot.firstChild) slot.appendChild(C.prefsControls(updateLastButtons));
            }).catch(function () { });
            ['click', 'mousedown', 'mouseup', 'keydown', 'dblclick'].forEach(function (ev) {
                p.addEventListener(ev, function (e) { e.stopPropagation(); });
            });
            document.body.appendChild(p);
        }
        lastListJson = '';
        refreshList();
        clearInterval(pollTimer);
        // Una volta al secondo mentre una clip e' in preparazione, altrimenti ogni due.
        var tick = 0;
        pollTimer = setInterval(function () {
            if (++tick % 2 === 0 || document.querySelector('.jc-panel [data-prog]')) refreshList();
        }, 1000);
    }

    function closePanel() {
        var p = document.querySelector('.jc-panel');
        if (p) p.remove();
        clearInterval(pollTimer); pollTimer = null;
    }

    function togglePanel() {
        if (document.querySelector('.jc-panel')) closePanel(); else openPanel();
    }

    function downloadClip(c, btn, el) {
        if (downloading[c.Id]) return;
        downloading[c.Id] = true;
        btn.disabled = true; btn.textContent = tr('ui.preparing');
        request('POST', 'JellyClip/Clips/' + c.Id + '/DownloadTicket').then(function (res) {
            var link = api().getUrl(res.Url);
            // Il server risponde con "Content-Disposition: attachment": il browser scarica senza lasciare la pagina.
            var a = document.createElement('a');
            a.href = link;
            a.setAttribute('download', c.FileName || '');
            a.rel = 'noopener';
            document.body.appendChild(a);
            a.click();
            setTimeout(function () { a.remove(); }, 1000);
            btn.textContent = tr('ui.downloadAgain');
            // Ripiego per app/browser che ignorano il download: link da aprire a mano (valido 5 minuti).
            var alt = el.querySelector('.jc-alt');
            if (!alt) {
                alt = document.createElement('div');
                alt.className = 'jc-alt';
                el.appendChild(alt);
            }
            alt.innerHTML = tr('dl.notStarted', '<a target="_blank" rel="noopener" href="' + escapeHtml(link) + '">', '</a>');
        }).catch(function (err) {
            btn.textContent = tr('ui.download');
            toast(tr('dl.failed', err.message), true);
        }).then(function () {
            downloading[c.Id] = false;
            btn.disabled = false;
        });
    }

    function updateCountdowns() {
        document.querySelectorAll('.jc-panel [data-exp]').forEach(function (el) {
            var left = (new Date(el.getAttribute('data-exp')).getTime() - Date.now()) / 1000;
            el.textContent = left > 0 ? tr('clip.available', fmt(left)) : tr('clip.expired');
        });
    }

    var lastListJson = '';
    function refreshList() {
        var box = document.querySelector('.jc-panel .jc-items');
        if (!box) return;
        updateCountdowns();
        Promise.all([request('GET', 'JellyClip/Clips'), common().catch(function () { return null; })]).then(function (res) {
            var clips = res[0], C = res[1];
            var json = C ? C.listSignature(clips) : JSON.stringify(clips);
            if (json === lastListJson) { if (C) C.updateProgress(box, clips); return; }
            lastListJson = json;
            if (!clips || !clips.length) { box.innerHTML = '<div class="jc-sub">' + tr('panel.empty') + '</div>'; return; }
            box.innerHTML = '';
            var share = C && C.canShareFiles();
            clips.forEach(function (c) {
                var el = document.createElement('div');
                el.className = 'jc-clip';
                var meta = fmt(c.StartSeconds) + ' → ' + fmt(c.StartSeconds + c.DurationSeconds) + ' · ' + Math.round(c.DurationSeconds) + ' s';
                var title = '<div class="t">' + escapeHtml(c.ItemName) + '</div>' + (C ? C.chips(c) : '');
                if (c.Status === 'Ready') {
                    el.innerHTML = '<div class="jcx-row"><button class="jcx-play" title="' + tr('ui.play') + '" aria-label="' + tr('ui.play') + '"><img class="jcx-thumb" alt=""></button><div class="jcx-grow">' + title +
                        '<div class="m">' + meta + ' · ' + I18N.num(c.SizeBytes / 1048576, 1) + ' MB · <span data-exp="' + c.ExpiresAt + '"></span></div></div></div>' +
                        '<div class="jc-btns"><button class="jc-btn primary b-dl">' + tr('ui.download') + '</button>' + (share ? '<button class="jc-btn b-share">' + tr('ui.share') + '</button>' : '') + '<button class="jc-btn danger b-del">' + tr('ui.delete') + '</button></div>';
                    if (C) C.loadThumb(client, c, el.querySelector('.jcx-thumb')); else el.querySelector('.jcx-thumb').hidden = true;
                    var pl = el.querySelector('.jcx-play');
                    if (C) pl.addEventListener('click', function () { C.playClip(client, c); }); else pl.hidden = true;
                    var dl = el.querySelector('.b-dl');
                    if (downloading[c.Id]) { dl.disabled = true; dl.textContent = tr('ui.preparing'); }
                    dl.addEventListener('click', function () { downloadClip(c, dl, el); });
                    var sh = el.querySelector('.b-share');
                    if (sh) sh.addEventListener('click', function () { C.shareClip(client, c, sh, function (e) { toast(tr('share.failed', e.message), true); }); });
                } else if (c.Status === 'Processing') {
                    el.innerHTML = title + '<div class="m">' + meta + ' · <b data-prog-text="' + c.Id + '">' + tr('clip.processing') + '</b></div>' + (C ? C.progressHtml(c) : '') +
                        '<div class="jc-btns"><button class="jc-btn danger b-del">' + tr('ui.cancel') + '</button></div>';
                } else {
                    el.innerHTML = title + '<div class="m">' + meta + '</div><div class="jc-err">' + escapeHtml(tr('clip.error', I18N.error(c) || tr('ui.unknown'))) + '</div>' +
                        '<div class="jc-btns"><button class="jc-btn danger b-del">' + tr('ui.remove') + '</button></div>';
                }
                el.querySelector('.b-del').addEventListener('click', function () {
                    request('DELETE', 'JellyClip/Clips/' + c.Id).then(refreshList).catch(function (e) { toast(e.message, true); });
                });
                box.appendChild(el);
            });
            updateCountdowns();
            if (C) C.updateProgress(box, clips);
        }).catch(function (err) {
            box.innerHTML = '<div class="jc-err">' + escapeHtml(err.message) + '</div>';
        });
    }

    /* ---------- stile ---------- */

    function injectStyles() {
        if (document.getElementById('jellyclip-style')) return;
        var css = '' +
            '.btnJellyClip svg,.btnJellyClipList svg{width:1.5em;height:1.5em}' +
            '.jc-last-ico{position:relative;display:inline-flex;width:1.5em;height:1.5em}.jc-last-ico svg{width:1.5em;height:1.5em}' +
            '.jc-last-n{position:absolute;left:0;right:0;top:56%;transform:translateY(-50%);font-size:.42em;font-weight:700;text-align:center;line-height:1}' +
            '.btnJellyClip.jc-recording{animation:jcPulse 1.2s infinite}' +
            '@keyframes jcPulse{50%{opacity:.45}}' +
            '.jc-rec-badge{position:fixed;top:72px;left:50%;transform:translateX(-50%);z-index:100002;background:rgba(0,0,0,.75);color:#fff;border:1px solid #e53935;border-radius:18px;padding:6px 14px;font-size:14px;font-weight:600;letter-spacing:.5px;cursor:pointer;display:flex;align-items:center;gap:8px;font-variant-numeric:tabular-nums}' +
            '.jc-dot{width:10px;height:10px;border-radius:50%;background:#e53935;animation:jcPulse 1s infinite}' +
            '.jc-panel{position:fixed;right:16px;bottom:110px;width:min(380px,92vw);max-height:60vh;overflow:auto;z-index:100001;background:rgba(32,32,32,.97);color:#eee;border-radius:10px;padding:12px 14px;box-shadow:0 8px 30px rgba(0,0,0,.6);font-size:14px}' +
            '.jc-panel-head{display:flex;justify-content:space-between;align-items:center;font-weight:600;margin-bottom:8px}' +
            '.jc-panel-head span{display:flex;align-items:center;gap:6px}' +
            '.jc-x{background:none;border:0;color:#ccc;font-size:16px;cursor:pointer;padding:2px 6px}' +
            '.jc-sub{opacity:.7;font-size:.9em}' +
            '.jc-clip{background:#2a2a2a;border-radius:8px;padding:10px;margin-bottom:8px}' +
            '.jc-clip .t{font-weight:600;font-size:.95em}.jc-clip .m{font-size:.8em;opacity:.75;margin:3px 0 8px}' +
            '.jc-btns{display:flex;gap:8px;flex-wrap:wrap}' +
            '.jc-btn{background:#444;color:#fff;border:0;border-radius:6px;padding:7px 14px;cursor:pointer;font-size:.9em;font-family:inherit}' +
            '.jc-btn:hover{background:#555}.jc-btn.primary{background:#00a4dc}.jc-btn.primary:hover{background:#0cb4ef}' +
            '.jc-btn.danger{background:#7a2b2b}.jc-btn[disabled]{opacity:.6;cursor:default}' +
            '.jc-err{color:#ff8a80;font-size:.85em;margin-bottom:6px}' +
            '.jc-toast{position:fixed;bottom:200px;left:50%;transform:translateX(-50%);background:#00a4dc;color:#fff;padding:10px 18px;border-radius:20px;z-index:100003;font-size:14px;max-width:90vw;text-align:center}' +
            '.jc-toast-err{background:#c62828}' +
            '.jcHeaderRemote{display:inline-flex;align-items:center;justify-content:center;width:40px;height:40px;color:inherit;border-radius:50%}.jcHeaderRemote:hover{background:rgba(255,255,255,.1)}.jcHeaderRemote svg{width:24px;height:24px}' +
            '.jc-alt{font-size:.8em;opacity:.85;margin-top:8px}.jc-alt a{color:#4fc3f7}';
        var st = document.createElement('style');
        st.id = 'jellyclip-style';
        st.textContent = css;
        document.head.appendChild(st);
    }

    /* ---------- pulsanti nel player ---------- */

    function makeButton(cls, html, title, onClick) {
        var b = document.createElement('button');
        b.setAttribute('is', 'paper-icon-button-light');
        b.className = 'autoSize paper-icon-button-light ' + cls;
        b.title = title;
        b.innerHTML = html;
        b.addEventListener('click', function (e) { e.preventDefault(); e.stopPropagation(); onClick(); });
        return b;
    }

    function lastSecondsPref() {
        return (window.JellyClipCommon && window.JellyClipCommon.prefs().lastSeconds) || 30;
    }

    function updateLastButtons() {
        var n = lastSecondsPref();
        document.querySelectorAll('.btnJellyClipLast').forEach(function (b) {
            b.title = tr('btn.last', n);
            var lbl = b.querySelector('.jc-last-n');
            if (lbl) lbl.textContent = n;
        });
    }

    function addButtons() {
        if (!allowed()) return;
        document.querySelectorAll('.videoOsdBottom .buttons').forEach(function (bar) {
            if (bar.querySelector('.btnJellyClip')) return;
            var rb = makeButton('btnJellyClip', ICON_CUT, tr('btn.record'), toggleRec);
            var sb = makeButton('btnJellyClipLast', ICON_LAST, tr('btn.last', lastSecondsPref()), saveLast);
            var lb = makeButton('btnJellyClipList', ICON_LIST, tr('btn.myClips'), togglePanel);
            var anchor = bar.querySelector('.btnVideoOsdSettings, .btnSubtitles, .btnAudio');
            [rb, sb, lb].forEach(function (b) { if (anchor) bar.insertBefore(b, anchor); else bar.appendChild(b); });
        });
        updateRecUi();
        updateLastButtons();
    }

    document.addEventListener('keydown', function (e) {
        if ((e.key === 'c' || e.key === 'C') && !e.ctrlKey && !e.metaKey && !e.altKey) {
            var t = e.target;
            if (t && (t.tagName === 'INPUT' || t.tagName === 'TEXTAREA' || t.tagName === 'SELECT' || t.isContentEditable)) return;
            if (document.querySelector('.jcx-overlay')) return; // editor di ritocco aperto
            if (!isPlayingVideo() || !allowed()) return;
            e.preventDefault();
            e.stopPropagation();
            toggleRec();
        }
    }, true);

    /* Link al telecomando (per registrare cio' che gira su TV o app native) nell'intestazione. */
    var SEARCH_SELECTOR = 'header a[href="#/search"], .skinHeader a[href="#/search"], .skinHeader .headerSearchButton';

    function isVisible(el) {
        return !!el && el.isConnected && el.getClientRects().length > 0;
    }

    // Puo' esistere piu' di un'intestazione (es. app Android: quella classica viene nascosta e sostituita):
    // usa il pulsante di ricerca davvero visibile.
    function visibleSearch() {
        var list = document.querySelectorAll(SEARCH_SELECTOR);
        for (var i = 0; i < list.length; i++) if (isVisible(list[i])) return list[i];
        return null;
    }

    // La lingua viene passata al telecomando, che puo' aprirsi in un altro browser (es. dall'app Android).
    function remoteUrl() {
        return api().getUrl('JellyClip/Remote') + '?lang=' + encodeURIComponent(I18N.language());
    }

    /** Aggiorna i testi gia' presenti quando in Jellyfin cambia la lingua. */
    function onLanguageChange() {
        var a = document.querySelector('.jcHeaderRemote');
        if (a) { a.title = tr('btn.remote'); a.href = remoteUrl(); }
        document.querySelectorAll('.btnJellyClipList').forEach(function (b) { b.title = tr('btn.myClips'); });
        updateRecUi();
        updateLastButtons();
        if (document.querySelector('.jc-panel')) { closePanel(); openPanel(); }
    }

    function addHeaderLink() {
        if (!allowed()) return;
        var search = visibleSearch();
        var existing = document.querySelector('.jcHeaderRemote');
        if (existing && (isVisible(existing) || !search)) return;
        if (!search || !search.parentNode) return;
        if (existing) { search.parentNode.insertBefore(existing, search); return; }
        var a = document.createElement('a');
        a.className = 'jcHeaderRemote';
        a.href = remoteUrl();
        a.target = '_blank';
        a.rel = 'noopener';
        a.title = tr('btn.remote');
        a.innerHTML = ICON_CUT;
        search.parentNode.insertBefore(a, search);
    }

    var startTries = 0;
    function start() {
        if (!window.ApiClient) {
            if (++startTries === 40) diag('ApiClient missing', headerState());
            setTimeout(start, 500);
            return;
        }
        diag('started', headerState());
        setTimeout(function () { diag('state after 4s', headerState()); }, 4000);
        setTimeout(function () { diag('state after 15s', headerState()); }, 15000);
        window.addEventListener('error', function (e) {
            if (e && e.filename && e.filename.indexOf('JellyClip') >= 0) diag('error', e.message + ' @' + e.lineno);
        });
        injectStyles();
        common().then(function (C) { C.injectCss(); updateLastButtons(); }).catch(function (e) { diag('common script error', e.message); });
        new MutationObserver(function () {
            // Jellyfin puo' tenere in memoria piu' barre del player (es. episodio precedente): controlla ognuna.
            var bars = document.querySelectorAll('.videoOsdBottom .buttons');
            for (var i = 0; i < bars.length; i++) {
                if (!bars[i].querySelector('.btnJellyClip')) { addButtons(); break; }
            }
            addHeaderLink();
        }).observe(document.body, { childList: true, subtree: true });
        new MutationObserver(onLanguageChange).observe(document.documentElement, { attributes: true, attributeFilter: ['lang'] });
        // Un'intestazione puo' essere nascosta solo cambiando classe/stile (nessuna modifica al DOM osservata).
        setInterval(function () { checkAccess(); addHeaderLink(); }, 2000);
        checkAccess();
        addButtons();
        addHeaderLink();
    }

    if (document.readyState === 'loading') document.addEventListener('DOMContentLoaded', start); else start();
})();

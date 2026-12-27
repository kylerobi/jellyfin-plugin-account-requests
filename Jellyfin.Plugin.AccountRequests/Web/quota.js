'use strict';

/*
 * Account Requests: shows a signed-in person their own Seerr request limits on their Jellyfin profile page
 * (how many movie and show requests they have left, and when the next one comes back).
 * The server answers only for the person who is signed in. Nothing is written to Jellyfin's own elements;
 * one card with its own class names is added, and removed again when it no longer applies.
 */
(function () {
    var CARD = 'arQuotaCard';
    var lastFetch = 0;
    var data = null;
    var busy = false;

    function client() { return typeof ApiClient !== 'undefined' && ApiClient ? ApiClient : null; }
    function onProfile() { return /^#!?\/?userprofile/i.test(location.hash); }

    function ownProfile() {
        var m = /[?&]userId=([0-9a-f-]+)/i.exec(location.hash);
        if (!m) { return true; }
        try { return client().getCurrentUserId().replace(/-/g, '').toLowerCase() === m[1].replace(/-/g, '').toLowerCase(); } catch (e) { return false; }
    }

    function style() {
        if (document.getElementById('arQuotaStyle')) { return; }
        var s = document.createElement('style');
        s.id = 'arQuotaStyle';
        s.textContent =
            '.' + CARD + '{margin:0 auto 1.4em;max-width:50em;padding:1.2em 1.5em;background:rgba(255,255,255,.05);border-radius:1.2em;box-sizing:border-box}' +
            '.' + CARD + ' .arqTitle{font-size:.8em;text-transform:uppercase;letter-spacing:.08em;opacity:.65;margin:0 0 .6em}' +
            '.' + CARD + ' .arqRow{display:flex;justify-content:space-between;gap:1em;flex-wrap:wrap;padding:.5em 0}' +
            '.' + CARD + ' .arqRow+.arqRow{border-top:1px solid rgba(255,255,255,.1)}' +
            '.' + CARD + ' .arqKind{font-size:1.1em}' +
            '.' + CARD + ' .arqLeft{font-size:1.1em;font-weight:600}' +
            '.' + CARD + ' .arqNote{font-size:.9em;opacity:.7;margin-top:.2em}';
        document.head.appendChild(s);
    }

    function when(iso) {
        var d = new Date(iso);
        if (isNaN(d)) { return ''; }
        try { return d.toLocaleString(undefined, { weekday: 'short', month: 'short', day: 'numeric', hour: 'numeric', minute: '2-digit' }); } catch (e) { return d.toLocaleString(); }
    }

    function row(label, k) {
        var r = document.createElement('div');
        r.className = 'arqRow';
        var left = document.createElement('div');
        var kind = document.createElement('div');
        kind.className = 'arqKind';
        kind.textContent = label;
        var note = document.createElement('div');
        note.className = 'arqNote';
        var right = document.createElement('div');
        right.className = 'arqLeft';
        if (!k) {
            right.textContent = 'No limit';
        } else {
            right.textContent = k.remaining + ' of ' + k.limit + ' left';
            var days = k.days === 1 ? 'day' : k.days + ' days';
            var next = k.used > 0 && k.next ? ' The next one comes back ' + when(k.next) + '.' : '';
            note.textContent = 'Limit is per ' + (k.days === 1 ? 'day' : k.days + ' days') + ', counted from each request, so they come back one at a time.' + next;
            if (k.used === 0) { note.textContent = 'Limit is per ' + days + ', counted from each request.'; }
        }
        left.appendChild(kind);
        if (note.textContent) { left.appendChild(note); }
        r.appendChild(left);
        r.appendChild(right);
        return r;
    }

    function render() {
        var existing = document.querySelector('.' + CARD);
        if (!onProfile() || !ownProfile() || !data || !data.available) {
            if (existing) { existing.remove(); }
            return;
        }
        if (existing) { return; }
        var anchor = document.querySelector('form.updatePasswordForm');
        var parent = anchor ? anchor.parentNode : document.querySelector('#userProfilePage .content-primary, .userProfilePage .content-primary');
        if (!parent) { return; }
        style();
        var card = document.createElement('div');
        card.className = CARD;
        var t = document.createElement('div');
        t.className = 'arqTitle';
        t.textContent = 'Requests left';
        card.appendChild(t);
        card.appendChild(row('Movies', data.movie));
        card.appendChild(row('Shows', data.tv));
        if (anchor) { parent.insertBefore(card, parent.firstChild); } else { parent.insertBefore(card, parent.firstChild); }
    }

    function load() {
        var c = client();
        if (!c || busy || !onProfile() || !ownProfile()) { return; }
        if (data && Date.now() - lastFetch < 30000) { render(); return; }
        busy = true;
        c.getJSON(c.getUrl('AccountRequests/Quota')).then(function (r) {
            data = r; lastFetch = Date.now(); busy = false; render();
        }, function () { data = null; busy = false; });
    }

    new MutationObserver(function () { if (onProfile()) { if (data) { render(); } else { load(); } } }).observe(document.documentElement, { childList: true, subtree: true });
    window.addEventListener('hashchange', function () { data = null; setTimeout(load, 400); });
    setTimeout(load, 1000);
})();

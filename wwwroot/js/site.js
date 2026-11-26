// A brief, non-blocking note in the corner. Used where the answer is "saved, but not live
// yet" and an alert() would stop the page dead.
function kbToast(text) {
    if (!text) return;
    var box = document.getElementById('kbToasts');
    if (!box) {
        box = document.createElement('div');
        box.id = 'kbToasts'; box.className = 'kb-toasts';
        box.setAttribute('role', 'status'); box.setAttribute('aria-live', 'polite');
        document.body.appendChild(box);
    }
    var t = document.createElement('div');
    t.className = 'kb-toast'; t.textContent = text;
    box.appendChild(t);
    setTimeout(function () { t.classList.add('out'); setTimeout(function () { t.remove(); }, 400); }, 5000);
}

// Syntax-highlight any code blocks rendered on the page.
document.addEventListener('DOMContentLoaded', function () {
    if (window.hljs) {
        document.querySelectorAll('pre code').forEach(function (el) {
            // If the tagged language isn't loaded, drop the class so hljs
            // auto-detects instead of failing (which would skip the dark styling).
            var m = (el.className || '').match(/language-([\w-]+)/);
            if (m && !window.hljs.getLanguage(m[1])) {
                el.classList.remove('language-' + m[1]);
            }
            try { window.hljs.highlightElement(el); } catch (e) { el.classList.add('hljs'); }
        });
    }

    // Live search suggestions (typeahead) in the header search box.
    (function () {
        var input = document.getElementById('kbSearchInput');
        var box = document.getElementById('kbSuggest');
        if (!input || !box) return;
        var items = [], active = -1, timer = null, lastQ = '';

        function close() { box.hidden = true; box.innerHTML = ''; items = []; active = -1; input.setAttribute('aria-expanded', 'false'); }
        function go(url) { window.location.href = url; }

        function render(data) {
            items = data;
            if (!data.length) { box.innerHTML = '<div class="kb-suggest-empty">No matches</div>'; box.hidden = false; input.setAttribute('aria-expanded', 'true'); return; }
            box.innerHTML = data.map(function (d, i) {
                var variant = d.type === 'Solution' ? 'solution' : (d.type === 'Script' ? 'script' : '');
                return '<a class="kb-suggest-item" role="option" data-i="' + i + '" href="' + d.url + '">' +
                    '<span class="kb-type-badge ' + variant + '">' + d.type + '</span>' +
                    '<span class="kb-suggest-title"></span></a>';
            }).join('');
            // set titles via textContent to avoid HTML injection
            box.querySelectorAll('.kb-suggest-title').forEach(function (el, i) { el.textContent = data[i].title; });
            box.hidden = false;
            input.setAttribute('aria-expanded', 'true');
            active = -1;
        }

        function fetchSuggest(q) {
            fetch('/api/suggest?q=' + encodeURIComponent(q))
                .then(function (r) { return r.json(); })
                .then(function (data) { if (input.value.trim() === q) render(data); })
                .catch(function () { });
        }

        input.addEventListener('input', function () {
            var q = input.value.trim();
            if (timer) clearTimeout(timer);
            if (q.length < 1) { close(); return; }
            if (q === lastQ) return;
            lastQ = q;
            timer = setTimeout(function () { fetchSuggest(q); }, 150);
        });

        input.addEventListener('keydown', function (e) {
            if (box.hidden || !items.length) return;
            if (e.key === 'ArrowDown') { e.preventDefault(); active = (active + 1) % items.length; }
            else if (e.key === 'ArrowUp') { e.preventDefault(); active = (active - 1 + items.length) % items.length; }
            else if (e.key === 'Enter') { if (active >= 0) { e.preventDefault(); go(items[active].url); return; } }
            else if (e.key === 'Escape') { close(); return; }
            else return;
            box.querySelectorAll('.kb-suggest-item').forEach(function (el, i) { el.classList.toggle('active', i === active); });
        });

        document.addEventListener('click', function (e) {
            if (!box.contains(e.target) && e.target !== input) close();
        });
        input.addEventListener('focus', function () { if (input.value.trim().length >= 1 && items.length) box.hidden = false; });
    })();

    // Grid/list view toggle (remembers choice per page in localStorage).
    document.querySelectorAll('.kb-viewtoggle').forEach(function (tg) {
        var scope = tg.getAttribute('data-scope') || 'default';
        var target = document.getElementById(tg.getAttribute('data-target'));
        if (!target) return;
        var key = 'kb-view-' + scope;
        function apply(view) {
            if (view === 'list') target.classList.add('as-list'); else target.classList.remove('as-list');
            tg.querySelectorAll('button').forEach(function (b) {
                b.classList.toggle('active', b.getAttribute('data-view') === view);
            });
        }
        var saved = 'grid';
        try { saved = localStorage.getItem(key) || 'grid'; } catch (e) { }
        apply(saved);
        tg.querySelectorAll('button').forEach(function (b) {
            b.addEventListener('click', function () {
                var v = b.getAttribute('data-view');
                apply(v);
                try { localStorage.setItem(key, v); } catch (e) { }
            });
        });
    });

    // Dark-mode toggle (persists in localStorage; boot script in <head> applies it early).
    // Until the user picks a mode, the theme follows the OS setting, live.
    (function () {
        if (window.matchMedia) {
            var mq = window.matchMedia('(prefers-color-scheme: dark)');
            var follow = function (e) {
                var saved = null;
                try { saved = localStorage.getItem('kb-theme'); } catch (err) { }
                if (saved === 'dark' || saved === 'light') return;
                document.documentElement.setAttribute('data-theme', e.matches ? 'dark' : 'light');
            };
            if (mq.addEventListener) mq.addEventListener('change', follow);
            else if (mq.addListener) mq.addListener(follow);
        }
        var btn = document.getElementById('kbThemeToggle');
        if (!btn) return;
        btn.addEventListener('click', function () {
            var cur = document.documentElement.getAttribute('data-theme') === 'dark' ? 'dark' : 'light';
            var next = cur === 'dark' ? 'light' : 'dark';
            document.documentElement.setAttribute('data-theme', next);
            try { localStorage.setItem('kb-theme', next); } catch (e) { }
        });
    })();

    // Inline card editing (editors only; the controls are rendered server-side). A change by a
    // non-admin comes back as pending: the card says so instead of pretending it went live.
    function cardBadge(card) {
        if (!card || card.querySelector('.kb-pending-badge')) return;
        var body = card.querySelector('.kb-card-body');
        var title = card.querySelector('.kb-card-title');
        if (!body || !title) return;
        var badge = document.createElement('span');
        badge.className = 'kb-pending-badge';
        badge.title = 'A change to this item is waiting for an admin to approve it';
        badge.textContent = 'Pending approval';
        body.insertBefore(badge, title);
    }

    // Edit a card's photo directly from the grid.
    document.querySelectorAll('.kb-photo-edit').forEach(function (btn) {
        btn.addEventListener('click', function (e) {
            e.preventDefault(); e.stopPropagation();
            var ot = btn.getAttribute('data-owner-type'), oid = btn.getAttribute('data-owner-id');
            var input = document.createElement('input');
            input.type = 'file'; input.accept = 'image/*'; input.click();
            input.onchange = function () {
                var f = input.files && input.files[0];
                if (!f) return;
                var fd = new FormData();
                fd.append('file', f); fd.append('ownerType', ot); fd.append('ownerId', oid);
                var old = btn.textContent; btn.textContent = '…';
                fetch('/api/thumbnail', { method: 'POST', body: fd })
                    .then(function (r) { return r.json().then(function (j) { return { ok: r.ok, j: j }; }); })
                    .then(function (res) {
                        btn.textContent = old;
                        if (!res.ok) { alert('Upload failed: ' + (res.j.error || 'error')); return; }
                        var media = btn.closest('.kb-card-media');
                        var img = media && media.querySelector('img');
                        if (img) { img.src = res.j.url + '?t=' + Date.now(); }
                        else if (media) {
                            var ph = media.querySelector('.kb-initial'); if (ph) ph.remove();
                            var ni = document.createElement('img'); ni.src = res.j.url; ni.alt = 'thumbnail';
                            media.insertBefore(ni, btn);
                        }
                        if (res.j.pending) { cardBadge(btn.closest('.kb-card')); kbToast(res.j.message); }
                    })
                    .catch(function (err) { btn.textContent = old; alert('Upload error: ' + err); });
            };
        });
    });

    // Edit a card's title and description in place.
    document.querySelectorAll('.kb-card-edit').forEach(function (btn) {
        btn.addEventListener('click', function (e) {
            e.preventDefault(); e.stopPropagation();
            var card = btn.closest('.kb-card');
            var titleEl = card && card.querySelector('.kb-card-title');
            var descEl = card && card.querySelector('.kb-card-desc');
            if (!card || !titleEl || card.querySelector('.kb-card-editor')) return;

            var box = document.createElement('div');
            box.className = 'kb-card-editor';
            var title = document.createElement('input');
            title.type = 'text'; title.className = 'form-control form-control-sm';
            title.maxLength = 200; title.value = titleEl.textContent.trim();
            title.setAttribute('aria-label', 'Title');
            var desc = document.createElement('textarea');
            desc.className = 'form-control form-control-sm'; desc.rows = 2; desc.maxLength = 400;
            desc.value = descEl ? descEl.textContent.trim() : '';
            desc.setAttribute('aria-label', 'Description');
            var actions = document.createElement('div');
            actions.className = 'kb-card-editor-actions';
            var save = document.createElement('button');
            save.type = 'button'; save.className = 'btn btn-sm btn-kb'; save.textContent = 'Save';
            var cancel = document.createElement('button');
            cancel.type = 'button'; cancel.className = 'btn btn-sm btn-outline-secondary'; cancel.textContent = 'Cancel';
            actions.appendChild(save); actions.appendChild(cancel);
            box.appendChild(title); box.appendChild(desc); box.appendChild(actions);

            // Keep the card from navigating while someone is typing in it.
            box.addEventListener('click', function (ev) { ev.preventDefault(); ev.stopPropagation(); });

            titleEl.hidden = true; if (descEl) descEl.hidden = true; btn.hidden = true;
            titleEl.parentNode.insertBefore(box, titleEl);
            title.focus();

            function close() {
                box.remove();
                titleEl.hidden = false; if (descEl) descEl.hidden = false; btn.hidden = false;
            }
            cancel.addEventListener('click', function (ev) { ev.preventDefault(); ev.stopPropagation(); close(); });
            box.addEventListener('keydown', function (ev) { if (ev.key === 'Escape') { ev.preventDefault(); close(); } });

            save.addEventListener('click', function (ev) {
                ev.preventDefault(); ev.stopPropagation();
                if (!title.value.trim()) { alert('A title is required.'); title.focus(); return; }
                var fd = new FormData();
                fd.append('ownerType', card.getAttribute('data-card-type'));
                fd.append('ownerId', card.getAttribute('data-card-id'));
                fd.append('title', title.value.trim());
                fd.append('description', desc.value.trim());
                save.disabled = true; save.textContent = '…';
                fetch('/api/card', { method: 'POST', body: fd })
                    .then(function (r) { return r.json().then(function (j) { return { ok: r.ok, j: j }; }); })
                    .then(function (res) {
                        save.disabled = false; save.textContent = 'Save';
                        if (!res.ok) { alert('Save failed: ' + (res.j.error || 'error')); return; }
                        if (res.j.pending) { cardBadge(card); kbToast(res.j.message); }
                        else {
                            titleEl.textContent = res.j.title || '';
                            if (descEl) descEl.textContent = res.j.description || '';
                        }
                        close();
                    })
                    .catch(function (err) { save.disabled = false; save.textContent = 'Save'; alert('Save error: ' + err); });
            });
        });
    });

    // Favorite / pin toggle.
    document.querySelectorAll('.kb-fav').forEach(function (btn) {
        btn.addEventListener('click', function () {
            var fd = new FormData(); fd.append('itemType', btn.dataset.type); fd.append('itemId', btn.dataset.id);
            btn.disabled = true;
            fetch('/api/favorite', { method: 'POST', body: fd })
                .then(function (r) { return r.json(); })
                .then(function (j) {
                    btn.disabled = false;
                    var on = !!j.favorited;
                    btn.classList.toggle('on', on);
                    btn.setAttribute('aria-pressed', on ? 'true' : 'false');
                    var star = btn.querySelector('.kb-fav-star'); if (star) star.textContent = on ? '★' : '☆';
                    var lbl = btn.querySelector('.kb-fav-label'); if (lbl) lbl.textContent = on ? 'Favorited' : 'Favorite';
                    btn.title = on ? 'Remove from favorites' : 'Add to favorites';
                })
                .catch(function () { btn.disabled = false; });
        });
    });

    // Account & settings: ticking Admin grants every capability, so show the other boxes
    // as ticked and locked. Disabled boxes post nothing, and the server grants them anyway.
    (function () {
        var admins = document.querySelectorAll('.kb-cap-admin');
        if (!admins.length) return;
        admins.forEach(function (adminBox) {
            var scope = adminBox.closest('tr') || adminBox.closest('.row');
            if (!scope) return;
            var caps = scope.querySelectorAll('.kb-cap');
            function sync() {
                caps.forEach(function (c) {
                    if (adminBox.checked) { c.dataset.was = c.checked ? '1' : '0'; c.checked = true; }
                    else if (c.dataset.was !== undefined) { c.checked = c.dataset.was === '1'; }
                    c.disabled = adminBox.checked;
                });
            }
            adminBox.addEventListener('change', sync);
            sync();
        });
    })();

    // Copy-to-clipboard buttons for script code blocks.
    document.querySelectorAll('.kb-copy-btn').forEach(function (btn) {
        btn.addEventListener('click', function () {
            var sel = btn.getAttribute('data-target');
            var codeEl = sel ? document.querySelector(sel) : btn.parentElement.querySelector('code, pre');
            if (!codeEl) return;
            var text = codeEl.innerText;
            navigator.clipboard.writeText(text).then(function () {
                var original = btn.textContent;
                btn.textContent = 'Copied!';
                btn.classList.add('copied');
                setTimeout(function () { btn.textContent = original; btn.classList.remove('copied'); }, 1500);
            });
        });
    });
});

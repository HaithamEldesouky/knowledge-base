// kbProgress: one window that follows a long job step by step (Update, Roll back, Restore).
// Each step is waiting, running, done or failed; the header keeps an elapsed clock, so a quiet
// minute still reads as "working". It cannot be closed while a step runs, only when it ends.
//
//   kbProgress.open('Update to 2.9.2', [{ key: 'download', label: 'Download' }, ...]);
//   kbProgress.step('download', 'run', '151 MB');   // 'wait' | 'run' | 'done' | 'fail'
//   kbProgress.bar(42);                              // a percentage under the running step, or null
//   kbProgress.ask('Install it?', 'Install now').then(function (yes) { ... });
//   kbProgress.finish(true, 'Updated.', [{ label: 'Reload', primary: true, onClick: fn }]);
window.kbProgress = (function () {
    var el, modal, timer, started, active = null;
    var $ = function (sel) { return el.querySelector(sel); };
    var ICON = { wait: '', run: '<span class="spinner-border spinner-border-sm" aria-hidden="true"></span>', done: '✓', fail: '✕' };

    function build() {
        el = document.createElement('div');
        el.className = 'modal fade kb-progress';
        el.tabIndex = -1;
        el.setAttribute('data-bs-backdrop', 'static');
        el.setAttribute('data-bs-keyboard', 'false');
        el.setAttribute('aria-labelledby', 'kbProgressTitle');
        el.innerHTML =
            '<div class="modal-dialog modal-dialog-centered"><div class="modal-content">' +
            '<div class="modal-header"><h2 class="modal-title h5" id="kbProgressTitle"></h2>' +
            '<span class="kb-progress-clock ms-auto" aria-label="Elapsed time"></span></div>' +
            '<div class="modal-body"><ol class="kb-steps" aria-live="polite"></ol>' +
            '<div class="kb-progress-msg d-none" role="status"></div></div>' +
            '<div class="modal-footer"></div></div></div>';
        document.body.appendChild(el);
        modal = new bootstrap.Modal(el);
    }

    function tick() {
        var s = Math.floor((Date.now() - started) / 1000);
        $('.kb-progress-clock').textContent = Math.floor(s / 60) + ':' + String(s % 60).padStart(2, '0');
    }
    function li(key) { return el.querySelector('.kb-steps li[data-key="' + key + '"]'); }

    function buttons(list) {
        var foot = $('.modal-footer');
        foot.innerHTML = '';
        (list || []).forEach(function (b) {
            var x = document.createElement(b.href ? 'a' : 'button');
            if (b.href) { x.href = b.href; x.target = '_blank'; } else x.type = 'button';
            x.className = 'btn ' + (b.primary ? 'btn-kb' : 'btn-outline-secondary');
            x.textContent = b.label;
            if (b.onClick) x.addEventListener('click', b.onClick);
            foot.appendChild(x);
        });
        foot.classList.toggle('d-none', !foot.children.length);
    }

    function message(html, kind) {
        var m = $('.kb-progress-msg');
        m.className = 'kb-progress-msg' + (html ? ' kb-progress-' + (kind || 'info') : ' d-none');
        m.innerHTML = html || '';
    }

    return {
        open: function (title, steps) {
            if (!el) build();
            $('#kbProgressTitle').textContent = title;
            $('.kb-steps').innerHTML = steps.map(function (s) {
                return '<li data-key="' + s.key + '" data-state="wait"><span class="kb-step-icon"></span>' +
                    '<div><div class="kb-step-label"></div><div class="kb-step-detail"></div>' +
                    '<div class="progress kb-step-bar d-none" role="progressbar"><div class="progress-bar"></div></div></div></li>';
            }).join('');
            steps.forEach(function (s) { li(s.key).querySelector('.kb-step-label').textContent = s.label; });
            message(null); buttons([]); active = null;
            started = Date.now(); clearInterval(timer); tick(); timer = setInterval(tick, 1000);
            modal.show();
        },
        step: function (key, state, detail) {
            var row = li(key); if (!row) return;
            // Starting a step closes the one before it, so callers only name what begins.
            if (state === 'run' && active && active !== key && li(active).dataset.state === 'run') this.step(active, 'done');
            row.dataset.state = state;
            row.querySelector('.kb-step-icon').innerHTML = ICON[state] || '';
            // A finished step keeps only what it was given ("Version 2.7"), not its "…ing" line.
            if (detail !== undefined || state === 'done') row.querySelector('.kb-step-detail').textContent = detail || '';
            if (state !== 'run') row.querySelector('.kb-step-bar').classList.add('d-none');
            if (state === 'run') active = key;
        },
        // Mark every step before `key` done: used when the page reopens mid-job.
        doneBefore: function (key) {
            var rows = el.querySelectorAll('.kb-steps li');
            for (var i = 0; i < rows.length && rows[i].dataset.key !== key; i++) this.step(rows[i].dataset.key, 'done');
        },
        title: function (text) { $('#kbProgressTitle').textContent = text; },
        label: function (key, text) { var row = li(key); if (row) row.querySelector('.kb-step-label').textContent = text; },
        detail: function (text) { if (active) li(active).querySelector('.kb-step-detail').textContent = text || ''; },
        bar: function (pct) {
            if (!active) return;
            var b = li(active).querySelector('.kb-step-bar');
            b.classList.toggle('d-none', pct == null);
            if (pct != null) { b.firstChild.style.width = pct + '%'; b.setAttribute('aria-valuenow', pct); }
        },
        buttons: buttons,
        ask: function (html, okLabel, cancelLabel) {
            message(html, 'ask');
            return new Promise(function (resolve) {
                buttons([
                    { label: cancelLabel || 'Cancel', onClick: function () { message(null); buttons([]); resolve(false); } },
                    { label: okLabel, primary: true, onClick: function () { message(null); buttons([]); resolve(true); } }
                ]);
            });
        },
        // End the job: a failed one marks the running step failed. `extra` buttons sit before Close.
        finish: function (ok, html, extra) {
            clearInterval(timer);
            if (!ok && active && li(active).dataset.state === 'run') this.step(active, 'fail');
            if (ok && active && li(active).dataset.state === 'run') this.step(active, 'done');
            message(html, ok ? 'ok' : 'error');
            var self = this;
            buttons((extra || []).concat([{ label: 'Close', primary: !(extra && extra.some(function (b) { return b.primary; })), onClick: function () { self.close(); } }]));
        },
        close: function () { clearInterval(timer); if (modal) modal.hide(); }
    };
})();

// A readable reason for a request that did not answer with our JSON: the expired sign-in that
// lands on the login page, or the status and page title of an IIS/proxy error page.
window.kbProgress.describeFailure = function (status, text, url) {
    if (url && /\/Account\/Login/i.test(url)) return 'Your sign-in has expired. Sign in again and retry.';
    if (status === 0) return 'The connection to the server was lost.';
    var title = (/<title>([^<]*)<\/title>/i.exec(text || '') || [])[1];
    return 'The server answered ' + status + (title ? ' (' + title.trim() + ')' : '') + '.';
};

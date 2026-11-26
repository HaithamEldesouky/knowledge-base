// The Update card on Account & settings (Pages/Account/_SettingsUpdate.cshtml). Stages a package
// (upload or GitHub), asks once, starts the update, then follows it through the restart until
// the helper on the server reports how it ended. The GitHub token lives only in the input box.
// Every job runs in the kbProgress window (js/progress-dialog.js): one step list from download
// to "the site answers again", so the person always sees what is happening and for how long.
(function () {
    var card = document.getElementById('updCard');
    if (!card) return;
    var P = window.kbProgress;
    var $ = function (id) { return document.getElementById(id); };
    var installed = $('updInstalled').textContent.trim();
    var watching = null;      // the request id being followed
    var restarted = false;    // the site has gone away at least once during this job
    var timer = null;

    function show(el, on) { el.classList.toggle('d-none', !on); }
    function fmt(iso) { return iso ? new Date(iso).toLocaleString([], { day: 'numeric', month: 'short', hour: '2-digit', minute: '2-digit' }) : ''; }
    function esc(s) { var d = document.createElement('div'); d.textContent = s == null ? '' : s; return d.innerHTML; }
    function mb(bytes) { return Math.round(bytes / 1048576) + ' MB'; }
    function bare(v) { return String(v || '').replace(/^v/i, ''); }

    function api(method, url, body) {
        var opts = { method: method, headers: {} };
        if (body !== undefined) { opts.headers['Content-Type'] = 'application/json'; opts.body = JSON.stringify(body); }
        return fetch(url, opts).then(function (r) {
            return r.text().then(function (text) {
                var j = null; try { j = JSON.parse(text); } catch (e) { }
                if (!r.ok || j === null) throw new Error((j && j.error) || P.describeFailure(r.status, text, r.url));
                return j;
            });
        });
    }

    // The steps of one job. `source` adds the first step: 'github' or 'upload'.
    function steps(action, version, source) {
        var list = [];
        if (source === 'github') list.push({ key: 'fetch', label: 'Download ' + version + ' from GitHub' });
        if (source === 'upload') list.push({ key: 'fetch', label: 'Upload and check the package' });
        list.push({ key: 'confirm', label: 'Confirm' });
        list.push({ key: 'backup', label: action === 'rollback' ? 'Back up today\'s data' : 'Back up the data' });
        list.push({ key: 'install', label: (action === 'rollback' ? 'Put back version ' : 'Install version ') + version });
        list.push({ key: 'restart', label: 'Restart the site and check it answers' });
        return list;
    }

    // ---- the card ------------------------------------------------------------------------
    function render(s) {
        installed = s.installedVersion;
        $('updInstalled').textContent = installed;
        show($('updHelper'), !s.helperReady);
        $('updBtn').disabled = !s.helperReady;

        var last = s.last, line = $('updLast');
        if (last && last.state !== 'running') {
            var when = fmt(last.finishedAt), by = esc(last.requestedBy), html;
            if (last.state === 'succeeded')
                html = '<span class="text-success">✓</span> Updated ' + esc(last.fromVersion) + ' → ' + esc(last.toVersion) + ' · ' + when + ' · by ' + by;
            else if (last.action === 'rollback' && last.state === 'rolled-back')
                html = '<span class="text-success">✓</span> Rolled back to ' + esc(last.toVersion) + ' · ' + when + ' · by ' + by;
            else
                html = '<span class="text-danger">⚠</span> ' + failureText(last)
                    + ' · ' + when + (last.message ? '<br><span class="text-muted">' + esc(last.message) + '</span>' : '')
                    + ' · <a href="/api/update/log" target="_blank">View log</a>';
            line.innerHTML = html; show(line, true);
        } else show(line, false);

        var prev = last && last.previous;
        $('updRollback').textContent = prev ? '↩ Roll back to ' + prev.version : '';
        show($('updRollback'), !!prev && s.helperReady);

        var staged = $('updStaged');
        if (s.staged && !s.pending) {
            staged.innerHTML = 'Package <strong>' + esc(s.staged.version) + '</strong> is uploaded and waiting. '
                + '<button type="button" class="btn btn-sm btn-kb ms-1" id="updInstallStaged">Install</button> '
                + '<button type="button" class="btn btn-sm btn-outline-secondary" id="updDiscard">Discard</button>';
            show(staged, true);
            $('updInstallStaged').onclick = function () {
                P.open('Update to ' + s.staged.version, steps('update', s.staged.version));
                confirmStart(s.staged.version, s.stagedKind);
            };
            $('updDiscard').onclick = function () { api('POST', '/api/update/cancel').then(load); };
        } else show(staged, false);

        // Opened (or reloaded) while a job runs: reopen the window where it stands.
        if (!watching && (s.pending || (last && last.state === 'running'))) {
            var job = s.pending || last, rollback = job.action === 'rollback';
            P.open((rollback ? 'Roll back to ' : 'Update to ') + job.toVersion, steps(job.action, job.toVersion));
            P.doneBefore('install');
            follow(job.id);
        }
    }
    function failureText(last) {
        return last.state === 'rolled-back'
            ? 'The update to ' + esc(last.toVersion) + ' failed, so ' + esc(last.fromVersion) + ' was put back'
            : (last.action === 'rollback' ? 'Rolling back to ' : 'Updating to ') + esc(last.toVersion) + ' failed; nothing was changed';
    }
    function load() { return api('GET', '/api/update/status').then(render).catch(function () { }); }

    // ---- following a job through the restart ----------------------------------------------
    function follow(id) {
        watching = id; restarted = false;
        P.step('install', 'run', 'Waiting for the server\'s update helper to pick it up (it checks every minute)…');
        P.buttons([{ label: 'Cancel', onClick: cancel }]);
        clearTimeout(timer); poll();
    }
    function cancel() {
        api('POST', '/api/update/cancel').then(function (j) {
            if (!j.cancelled) return;     // the helper already started: too late to stop it
            watching = null; clearTimeout(timer);
            P.step('install', 'wait', 'Cancelled');
            P.finish(true, 'Cancelled. Nothing was changed.');
            load();
        }).catch(function () { });
    }
    function poll() {
        fetch('/api/update/status', { cache: 'no-store' })
            .then(function (r) { if (!r.ok) throw 0; return r.json(); })
            .then(function (s) {
                var last = s.last;
                if (last && last.id === watching && last.state !== 'running') return finished(last, s);
                if (last && last.id === watching) {
                    P.buttons([]);
                    if (restarted) P.step('restart', 'run', 'The site is back; checking it answers properly…');
                    else P.step('install', 'run', (last.action === 'rollback' ? 'Putting back ' : 'Installing ') + last.toVersion + ' on the server…');
                } else if (s.pending && s.pending.id === watching) {
                    var waited = (Date.now() - new Date(s.pending.requestedAt)) / 1000;
                    if (waited > 180) P.detail('The server hasn\'t picked this up after 3 minutes. Is the update helper running? (Task Scheduler → ITKnowledgeBase Update Helper)');
                }
                timer = setTimeout(poll, 3000);
            })
            // The site is offline or restarting (the Updating page answers 503): keep waiting.
            .catch(function () {
                restarted = true; P.buttons([]);
                P.step('restart', 'run', 'The site is restarting. Everyone sees an "Updating" page until it is back.');
                timer = setTimeout(poll, 3000);
            });
    }
    function finished(last, s) {
        watching = null;
        if (last.state === 'succeeded' || (last.action === 'rollback' && last.state === 'rolled-back')) {
            P.step('install', 'done'); P.step('restart', 'done', '');
            P.finish(true, (last.action === 'rollback' ? 'Rolled back to ' : 'Updated to ') + '<strong>' + esc(last.toVersion) + '</strong>. The page reloads in a few seconds.',
                [{ label: 'Reload now', primary: true, onClick: function () { location.reload(); } }]);
            setTimeout(function () { location.reload(); }, 4000);
            return;
        }
        P.finish(false, failureText(last) + '.' + (last.message ? '<br><span class="text-muted">' + esc(last.message) + '</span>' : ''),
            [{ label: 'View log', href: '/api/update/log' }]);
        render(s);
    }

    // ---- starting ------------------------------------------------------------------------
    // The window is already open with its steps; this asks, then takes the backup and starts.
    function confirmStart(version, kind) {
        var msg = kind === 'reinstall'
            ? 'Version <strong>' + esc(version) + '</strong> is already installed. Reinstall it?'
            : kind === 'downgrade'
                ? 'Version <strong>' + esc(version) + '</strong> is <strong>older</strong> than the installed ' + esc(installed) + '. Install it anyway?'
                : 'Update from <strong>' + esc(installed) + '</strong> to <strong>' + esc(version) + '</strong>?';
        msg += '<br><span class="text-muted">A backup is taken first. The site is offline for about a minute; everyone sees an "Updating" page.</span>';
        P.title((kind === 'reinstall' ? 'Reinstall ' : kind === 'downgrade' ? 'Downgrade to ' : 'Update to ') + version);
        P.label('install', 'Install version ' + version);
        P.step('confirm', 'run');
        P.ask(msg, kind === 'reinstall' ? 'Reinstall' : 'Install now').then(function (yes) {
            if (!yes) { api('POST', '/api/update/cancel').then(load, load); P.close(); return; }
            P.step('backup', 'run', 'Copying the database and uploaded files…');
            api('POST', '/api/update/start')
                .then(function (req) { $('updToken').value = ''; show($('updGitHub'), false); show($('updStaged'), false); follow(req.id); })
                .catch(function (e) { P.finish(false, esc(e.message)); load(); });
        });
    }

    // Upload: XHR rather than fetch, for upload progress on a ~150 MB package.
    $('updUpload').addEventListener('click', function () { $('updFile').click(); });
    $('updFile').addEventListener('change', function () {
        var f = this.files && this.files[0]; this.value = '';
        if (!f) return;
        P.open('Update from ' + f.name, steps('update', 'the new version', 'upload'));
        P.step('fetch', 'run', 'Uploading ' + mb(f.size) + '…');
        var fd = new FormData(); fd.append('file', f);
        var xhr = new XMLHttpRequest();
        xhr.open('POST', '/api/update/upload');
        xhr.upload.onprogress = function (e) {
            if (!e.lengthComputable) return;
            var pct = Math.round(e.loaded * 100 / e.total);
            P.bar(pct); P.detail('Uploading · ' + pct + '% of ' + mb(e.total));
        };
        xhr.upload.onload = function () { P.bar(null); P.detail('Checking the package…'); };
        xhr.onload = function () {
            var j = null; try { j = JSON.parse(xhr.responseText); } catch (e) { }
            if (xhr.status !== 200 || !j) {
                P.finish(false, esc((j && j.error) || (xhr.status === 413 ? 'The file is too large.' : P.describeFailure(xhr.status, xhr.responseText, xhr.responseURL))));
                return;
            }
            P.title('Update to ' + j.version);
            P.step('fetch', 'done', 'Version ' + j.version);
            confirmStart(j.version, j.kind);
        };
        xhr.onerror = function () { P.finish(false, 'Upload failed: the connection was lost.'); };
        xhr.send(fd);
    });

    // GitHub: list the releases with the pasted token, then download the chosen one.
    $('updFromGitHub').addEventListener('click', function () { show($('updGitHub'), true); $('updToken').focus(); });
    $('updToken').addEventListener('keydown', function (e) { if (e.key === 'Enter') { e.preventDefault(); $('updReleases').click(); } });
    $('updReleases').addEventListener('click', function () {
        var list = $('updReleaseList'), token = $('updToken').value.trim();
        if (!token) { $('updToken').focus(); return; }
        list.innerHTML = '<div class="list-group-item text-muted">Asking GitHub…</div>';
        api('POST', '/api/update/github/releases', { token: token }).then(function (rels) {
            if (!rels.length) { list.innerHTML = '<div class="list-group-item text-muted">No releases with a server package.</div>'; return; }
            list.innerHTML = '';
            rels.forEach(function (r) {
                var label = r.kind === 'reinstall' ? 'Reinstall' : r.kind === 'downgrade' ? 'Downgrade' : 'Install';
                var row = document.createElement('div');
                row.className = 'list-group-item d-flex align-items-center gap-2';
                row.innerHTML = '<div class="flex-grow-1"><strong>' + esc(r.tag) + '</strong>'
                    + (r.kind === 'reinstall' ? ' <span class="badge text-bg-secondary">installed</span>' : '')
                    + '<div class="text-muted" style="font-size:.8rem;">' + fmt(r.publishedAt) + ' · ' + mb(r.size) + '</div></div>';
                var b = document.createElement('button');
                b.type = 'button'; b.className = 'btn btn-sm ' + (r.kind === 'update' ? 'btn-kb' : 'btn-outline-secondary'); b.textContent = label;
                b.onclick = function () {
                    var v = bare(r.tag);
                    P.open((r.kind === 'reinstall' ? 'Reinstall ' : r.kind === 'downgrade' ? 'Downgrade to ' : 'Update to ') + v, steps('update', v, 'github'));
                    P.step('fetch', 'run', 'The server is downloading ' + mb(r.size) + ' from GitHub. This can take a minute or two.');
                    api('POST', '/api/update/github/download', { token: $('updToken').value.trim(), assetId: r.assetId })
                        .then(function (j) { P.step('fetch', 'done', mb(r.size) + ', checked against GitHub\'s checksum'); confirmStart(j.version, j.kind); })
                        .catch(function (e) { P.finish(false, esc(e.message)); });
                };
                row.appendChild(b); list.appendChild(row);
            });
        }).catch(function (e) { list.innerHTML = '<div class="list-group-item text-danger">' + esc(e.message) + '</div>'; });
    });

    // Roll back to the version the last update replaced.
    $('updRollback').addEventListener('click', function () {
        api('GET', '/api/update/status').then(function (s) {
            var p = s.last && s.last.previous; if (!p) return load();
            P.open('Roll back to ' + p.version, steps('rollback', p.version));
            P.step('confirm', 'run');
            P.ask('Roll back to version <strong>' + esc(p.version) + '</strong>?<br>This puts back ' + esc(p.version) + ' and the data as it was just before the update ('
                + esc(fmt(p.at)) + '). <strong>Anything added or changed since then is lost.</strong> A backup of today\'s data is taken first, just in case.', 'Roll back')
                .then(function (yes) {
                    if (!yes) { P.close(); return; }
                    P.step('backup', 'run', 'Copying today\'s database and uploaded files…');
                    api('POST', '/api/update/rollback').then(function (req) { follow(req.id); })
                        .catch(function (e) { P.finish(false, esc(e.message)); });
                });
        });
    });

    load();
})();

// Restore from a backup (Pages/Account/_SettingsBackup.cshtml), in the kbProgress window: confirm,
// upload with a percentage, the server's restore, then back to the dashboard. A failure names its
// cause, including when the answer is not ours (an expired sign-in, an IIS or proxy error page).
(function () {
    var btn = document.getElementById('restoreBtn'), input = document.getElementById('restoreFile');
    if (!btn || !input) return;
    var P = window.kbProgress;
    function esc(s) { var d = document.createElement('div'); d.textContent = s == null ? '' : s; return d.innerHTML; }
    function mb(bytes) { return Math.round(bytes / 1048576) + ' MB'; }

    btn.addEventListener('click', function () { input.click(); });
    input.addEventListener('change', function () {
        var f = input.files && input.files[0]; input.value = '';
        if (!f) return;
        P.open('Restore from a backup', [
            { key: 'confirm', label: 'Confirm' },
            { key: 'upload', label: 'Upload ' + f.name },
            { key: 'restore', label: 'Replace the database and uploaded files' },
            { key: 'reload', label: 'Open the restored knowledge base' }
        ]);
        P.step('confirm', 'run');
        P.ask('Restore from <strong>' + esc(f.name) + '</strong> (' + mb(f.size) + ')?<br>This <strong>overwrites</strong> the current database and every uploaded file, '
            + 'and cannot be undone. Download a backup first if you may need what is on the site now.', 'Restore').then(function (yes) {
            if (!yes) { P.close(); return; }
            P.step('upload', 'run', 'Uploading ' + mb(f.size) + '…');
            var fd = new FormData(); fd.append('file', f);
            var xhr = new XMLHttpRequest();
            xhr.open('POST', '/api/restore');
            xhr.upload.onprogress = function (e) {
                if (!e.lengthComputable) return;
                var pct = Math.round(e.loaded * 100 / e.total);
                P.bar(pct); P.detail('Uploading · ' + pct + '% of ' + mb(e.total));
            };
            xhr.upload.onload = function () { P.step('restore', 'run', 'The server is unpacking the backup. Keep this page open.'); };
            xhr.onload = function () {
                var j = null; try { j = JSON.parse(xhr.responseText); } catch (e) { }
                if (xhr.status === 200 && j && j.ok) {
                    P.step('reload', 'run', '');
                    P.finish(true, 'Restored. Opening the dashboard…');
                    setTimeout(function () { window.location.href = '/'; }, 2000);
                    return;
                }
                P.finish(false, 'Restore failed. ' + esc((j && j.error) || P.describeFailure(xhr.status, xhr.responseText, xhr.responseURL)));
            };
            xhr.onerror = function () { P.finish(false, 'Restore failed: the connection to the server was lost.'); };
            xhr.send(fd);
        });
    });
})();

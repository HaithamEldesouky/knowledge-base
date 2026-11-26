// Featured-video picker (Pages/Shared/_FeaturedVideoEditor.cshtml) on the Project form and the
// Newcomer step form. Uploads go through /api/upload; the returned /media URL lands in the hidden
// VideoUrl / VideoCaptionsUrl fields, and VideoDurationSeconds is read from the video's metadata.
// The server derives the transcript from the captions when the form is saved.
(function () {
    'use strict';

    document.querySelectorAll('[data-kb-video]').forEach(function (box) {
        function q(sel) { return box.querySelector(sel); }
        var url = q('[data-kb-video-url]'), caps = q('[data-kb-video-captions]'), dur = q('[data-kb-video-duration]');
        var preview = q('[data-kb-video-preview]'), status = q('[data-kb-video-status]'), link = q('[data-kb-video-link]');

        function isUpload(u) { return u.indexOf('/media/') === 0; }
        function say(text) { status.textContent = text || ''; }

        function render() {
            var u = url.value.trim();
            preview.innerHTML = '';
            box.querySelectorAll('[data-kb-video-needs]').forEach(function (el) { el.hidden = !u; });
            q('[data-kb-video-remove-captions]').hidden = !caps.value;
            if (!u) return;

            if (isUpload(u)) {
                var v = document.createElement('video');
                v.controls = true; v.preload = 'metadata'; v.src = u;
                v.addEventListener('loadedmetadata', function () {
                    // Ignore a preview that loads after the video was swapped or removed.
                    if (url.value.trim() === u && isFinite(v.duration) && v.duration > 0) dur.value = Math.round(v.duration);
                });
                if (caps.value) {
                    var t = document.createElement('track');
                    t.kind = 'captions'; t.srclang = 'en'; t.label = 'English'; t.src = caps.value; t.default = true;
                    v.appendChild(t);
                }
                preview.appendChild(v);
            } else {
                // Only a web link becomes clickable; anything else is refused by the server on save.
                var a = document.createElement(/^https?:\/\//i.test(u) ? 'a' : 'span');
                if (a.tagName === 'A') { a.href = u; a.target = '_blank'; a.rel = 'noopener noreferrer'; }
                a.textContent = '▶ ' + u;
                preview.appendChild(a);
            }
            var note = document.createElement('div');
            note.className = 'form-text';
            note.textContent = caps.value ? 'Captions attached — the transcript is saved with the page.' : 'No captions yet.';
            preview.appendChild(note);
        }

        // XHR rather than fetch, for an upload progress readout on 10–30 MB videos.
        function upload(file, done) {
            var fd = new FormData();
            fd.append('file', file, file.name);
            var xhr = new XMLHttpRequest();
            xhr.open('POST', '/api/upload');
            xhr.upload.onprogress = function (e) {
                if (e.lengthComputable) say('Uploading ' + file.name + '… ' + Math.round(e.loaded * 100 / e.total) + '%');
            };
            xhr.onload = function () {
                var res = {};
                try { res = JSON.parse(xhr.responseText); } catch (e) { /* not JSON */ }
                if (xhr.status >= 200 && xhr.status < 300 && res.url) { say('Uploaded — save the page to keep it.'); done(res.url); }
                else say('Upload failed: ' + (res.error || xhr.status));
            };
            xhr.onerror = function () { say('Upload failed: network error.'); };
            xhr.send(fd);
        }

        function picked(input, done) {
            input.addEventListener('change', function () {
                var file = input.files && input.files[0];
                input.value = '';
                if (file) upload(file, done);
            });
        }

        picked(q('[data-kb-video-file]'), function (u) { url.value = u; dur.value = ''; render(); });
        picked(q('[data-kb-video-captions-file]'), function (u) { caps.value = u; render(); });

        function useLink() {
            var u = link.value.trim();
            if (!/^https?:\/\//i.test(u)) { say('Paste a link starting with https://'); return; }
            url.value = u; dur.value = ''; link.value = ''; say('Link set — save the page to keep it.'); render();
        }
        q('[data-kb-video-use-link]').addEventListener('click', useLink);
        link.addEventListener('keydown', function (e) { if (e.key === 'Enter') { e.preventDefault(); useLink(); } });

        q('[data-kb-video-remove]').addEventListener('click', function () {
            url.value = ''; caps.value = ''; dur.value = ''; say('Video removed — save the page to apply.'); render();
        });
        q('[data-kb-video-remove-captions]').addEventListener('click', function () {
            caps.value = ''; say('Captions removed — save the page to apply.'); render();
        });

        render();
    });
})();

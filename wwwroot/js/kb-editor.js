// Rich text editor (Quill 2) with image + uploaded-video support, paste-to-upload
// images, and a "callout" block format. Every element with class .kb-editor
// becomes an editor; on submit its HTML is copied into the matching hidden
// <textarea id="{editorId}_input">.
(function () {
    if (!window.Quill) { console.error('Quill not loaded'); return; }

    // Embed uploaded video files as <video> elements.
    var BlockEmbed = Quill.import('blots/block/embed');
    var VideoBlot = class extends BlockEmbed {
        static create(url) {
            var node = super.create();
            node.setAttribute('src', url);
            node.setAttribute('controls', 'controls');
            node.setAttribute('preload', 'metadata');
            node.setAttribute('style', 'max-width:100%;border-radius:10px;');
            return node;
        }
        static value(node) { return node.getAttribute('src'); }
    };
    VideoBlot.blotName = 'kbvideo';
    VideoBlot.tagName = 'video';
    Quill.register(VideoBlot);

    // Callout block: <div class="kb-callout">…</div>
    var Block = Quill.import('blots/block');
    var CalloutBlot = class extends Block { };
    CalloutBlot.blotName = 'kbcallout';
    CalloutBlot.tagName = 'div';
    CalloutBlot.className = 'kb-callout';
    Quill.register(CalloutBlot, true);

    // Table support (quill-table-better), if the module is loaded.
    var hasTables = !!window.QuillTableBetter;
    if (hasTables) {
        Quill.register({ 'modules/table-better': window.QuillTableBetter }, true);
    }

    function uploadFile(file, onUrl) {
        var fd = new FormData();
        fd.append('file', file, file.name || 'upload');
        fetch('/api/upload', { method: 'POST', body: fd })
            .then(function (r) { return r.json().then(function (j) { return { ok: r.ok, j: j }; }); })
            .then(function (res) {
                if (!res.ok) { alert('Upload failed: ' + (res.j.error || 'error')); return; }
                onUrl(res.j.url);
            })
            .catch(function (e) { alert('Upload error: ' + e); });
    }

    function pickAndInsert(quill, accept, embed) {
        var input = document.createElement('input');
        input.type = 'file'; input.accept = accept; input.click();
        input.onchange = function () {
            var file = input.files && input.files[0];
            if (!file) return;
            var range = quill.getSelection(true);
            uploadFile(file, function (url) {
                quill.insertEmbed(range ? range.index : quill.getLength(), embed, url, 'user');
                quill.setSelection((range ? range.index : quill.getLength()) + 1);
            });
        };
    }

    var toolbar = [
        [{ header: [1, 2, 3, false] }],
        ['bold', 'italic', 'underline', 'strike'],
        [{ color: [] }, { background: [] }],
        [{ list: 'ordered' }, { list: 'bullet' }],
        ['blockquote', 'code-block', 'kbcallout'],
        ['link', 'image', 'video'].concat(hasTables ? ['table-better'] : []),
        ['clean']
    ];

    var editors = [];
    document.querySelectorAll('.kb-editor').forEach(function (el) {
        var modules = { toolbar: { container: toolbar } };
        if (hasTables) {
            modules.table = false;
            modules['table-better'] = {
                language: 'en_US',
                menus: ['column', 'row', 'merge', 'table', 'cell', 'wrap', 'copy', 'delete'],
                toolbarTable: true
            };
            modules.keyboard = { bindings: window.QuillTableBetter.keyboardBindings };
        }

        // Quill loads a container's markup with setContents, which drops
        // quill-table-better cells: a saved table reopened empty. Take the saved
        // HTML out first and load it with updateContents, which builds tables.
        var savedHtml = el.innerHTML.trim();
        el.innerHTML = '';
        var quill = new Quill(el, {
            theme: 'snow',
            placeholder: 'Write documentation here… use the toolbar to add images, videos, tables and callouts. You can also paste images directly.',
            modules: modules
        });
        if (savedHtml) {
            var loaded = quill.clipboard.convert({ html: savedHtml, text: '\n' });
            quill.updateContents(loaded, 'silent');
            // The editor starts with one empty line and the content is inserted before it. When the content
            // itself ends a block (a list, a heading), that line stays behind as a blank paragraph under the
            // article — plain to see after an import. Drop it; a body ending in plain text needs it as its
            // own line terminator, and Quill's converter has already trimmed that case.
            // Only a block the converter closed itself counts: its last op carries that block's format
            // (list, header, code-block) on the newline. A blank paragraph the writer deliberately left at
            // the end arrives as a plain newline with no format — that one is content, so it stays.
            var last = loaded.ops.length ? loaded.ops[loaded.ops.length - 1] : null;
            var tail = last ? last.insert : '';
            if (last && last.attributes && typeof tail === 'string' && tail.charAt(tail.length - 1) === '\n'
                && quill.getLength() === loaded.length() + 1)
                quill.deleteText(loaded.length(), 1, 'silent');
            quill.history.clear();
        }

        // Tab / Shift+Tab in a table cell moves to the next / previous cell.
        // Quill's own Tab binding runs first and inserts a tab character, so
        // ours is moved to the front of the list.
        if (hasTables) {
            quill.keyboard.addBinding({ key: 'Tab', shiftKey: null }, function (range, ctx) {
                var line = quill.getLine(range.index)[0];
                var cell = line && line.domNode.closest ? line.domNode.closest('td,th') : null;
                if (!cell || !quill.root.contains(cell)) return true;
                var cells = Array.prototype.slice.call(cell.closest('table').querySelectorAll('td,th'));
                var target = cells[cells.indexOf(cell) + (ctx.event && ctx.event.shiftKey ? -1 : 1)];
                if (target) {
                    var blot = Quill.find(target);
                    if (blot) quill.setSelection(quill.getIndex(blot), 0, 'user');
                }
                return false;
            });
            var tabBindings = quill.keyboard.bindings.Tab;
            tabBindings.unshift(tabBindings.pop());
        }

        var tb = quill.getModule('toolbar');
        tb.addHandler('image', function () { pickAndInsert(quill, 'image/*', 'image'); });
        tb.addHandler('video', function () { pickAndInsert(quill, 'video/*', 'kbvideo'); });
        tb.addHandler('kbcallout', function () {
            var fmt = quill.getFormat();
            quill.format('kbcallout', !fmt.kbcallout, 'user');
        });

        // Paste an image from the clipboard -> upload -> insert.
        quill.root.addEventListener('paste', function (e) {
            var items = (e.clipboardData || {}).items || [];
            for (var i = 0; i < items.length; i++) {
                if (items[i].type && items[i].type.indexOf('image') === 0) {
                    var file = items[i].getAsFile();
                    if (!file) continue;
                    // Capture phase + stopImmediatePropagation: Quill's own paste
                    // handler is on the same element and would also insert a base64 copy.
                    e.preventDefault();
                    e.stopImmediatePropagation();
                    var range = quill.getSelection(true);
                    uploadFile(file, function (url) {
                        quill.insertEmbed(range ? range.index : quill.getLength(), 'image', url, 'user');
                    });
                    break;
                }
            }
        }, true);

        editors.push({ quill: quill, hidden: document.getElementById(el.id + '_input') });
    });

    document.querySelectorAll('form').forEach(function (form) {
        form.addEventListener('submit', function () {
            editors.forEach(function (e) {
                if (e.hidden) e.hidden.value = e.quill.root.innerHTML;
            });
        });
    });
})();

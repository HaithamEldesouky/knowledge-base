# 6. Articles move as a Word file plus a media zip, and import only pre-fills

Date: 2026-10-19

## Status

Accepted

## Decision drivers

People write and review documentation in Word, and want to start a Knowledge Base article from a document they already have, or hand one to someone who doesn't use the site. The KB's own content is rich HTML plus uploaded files (a thumbnail, a featured video and its captions, attachments), so a Word file alone cannot carry an article.

## Context

Options for the file format:

- **JSON (or Markdown) per article.** Round-trips perfectly, but nobody opens it, and the request was for a normal document.
- **A Word file only.** Readable, but videos and attachments have nowhere to go, and the fields (category, owner, tags) would be free text with no structure to read back.
- **A zip holding a Word file and a `media/` folder.** The Word file is the readable article; the folder carries what Word cannot.

Options for import:

- **Create the article straight away.** Fast, but it skips validation, the mandatory-field rule, sanitising and approval, and a bad file leaves a half-made article behind.
- **Pre-fill the Create form.** The person reviews it and presses Create, so every rule that applies to a typed article applies to an imported one.

## Decision

- **Export** (`/export/{type}/{id}`, Project, Solution, Script and Task report) writes a zip: `article.docx` and `media/` (`thumbnail.*`, `featured-video.*`, `captions.vtt`, `attachments/`, `inline/`). The Word file opens with a two-column table of the fields (a `Type` row first, an owner written as "Name (login)", related items by title), then each body section under a Heading 1. Inline pictures are embedded; an uploaded video in the body becomes a "[Video: …]" note and its file goes in the zip.
- **Import** accepts that zip or any `.docx` and **only fills in the Create form** (each Create page has an Import handler; `ArticleTransferService.ImportIntoAsync`). Saving, validation, sanitising and approval are the ordinary Create path. A `.doc` is refused with how to save it as `.docx`.
- A **plain Word file** works too: its first heading becomes the title and the rest the main body (a script's code).
- **Media an import stores** (pictures, thumbnail, featured video, captions) goes through `FileStorageService` under the normal type and size rules. Attachments are listed but not imported, since an attachment needs the article to exist first.
- Libraries: HtmlToOpenXml writes the Word body from the article's HTML and Mammoth reads it back; both are MIT/BSD and work offline.
- `ArticleTransferService` keeps the fields of each type in one spec (`Specs`) that export and import both read, so the file one writes is the file the other reads.

## Consequences

- An import that is abandoned leaves the media it stored behind as unreferenced uploads. There is no sweep; that is a separate decision (an earlier orphan finder was removed in #42).
- Round-tripping is faithful for headings, lists, bold/italic, links, tables, code and pictures. Callout boxes and other editor-only formatting arrive as plain paragraphs, and inline videos are not restored.
- Inline `<code>` is written as a run in a "Code" character style (Consolas) that the export adds to the Word file, and import maps that style — and Word's own "HTML Code" — back to `<code>`. HtmlToOpenXml writes a bare `<code>` as plain text and drops line breaks inside anything nested in a `<pre>`, so the export does both itself: inline code becomes a styled span, and a `<code>` inside a `<pre>` is unwrapped so the block keeps its lines. A code block still comes back as lines of a paragraph, not as a `<pre>`.
- A cover that is one of the site's built-in pictures (`/img/seed/…`, as the seeded articles use) travels as a "Cover image" row in the field table rather than as a file; an uploaded cover still travels in `media/` and leaves the row blank. Import accepts the row only when it is a single file name under `/img/seed/`, and `ContentService.CreateAsync` keeps a carried thumbnail only when it is one of our `/media/` uploads or such a picture (`FileStorageService.IsOwnThumbnail`).
- The format is ours: someone editing the table's labels in Word can break the match. Unknown or missing values are noted on the form rather than failing the import.

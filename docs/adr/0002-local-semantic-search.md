# 2. Local semantic search via in-process embeddings

Date: 2026-09-22

## Status

Proposed (in development on `feat/ai-semantic-search`)

## Context

Search today is keyword-only: `LIKE`/`Contains` over title, body, tags and extracted
attachment text, with multi-term AND matching and title-first ranking. It cannot match
on *meaning* — a query like "my vpn keeps dropping" won't find a Solution titled
"Reconnect the corporate VPN" unless the words overlap. We want semantic ("search by
meaning") results, and eventually an "Ask the KB" assistant, without weakening the
exact-match behaviour people rely on.

Hard constraints from the project:

- **On-prem, no cloud.** IT/knowledge data must never leave the network, so no hosted
  embedding or LLM API. Everything runs locally. See `constraint-data-stays-internal`.
- **Runs on the existing modest IIS box** — CPU only, no GPU.
- **Self-contained deploy.** The app ships as one `win-x64` package installed via `deploy/`;
  adding a separate service to install and babysit on the server is undesirable.
- Corpus is small — dozens of content items plus their attachment text, i.e. hundreds to
  low-thousands of text chunks.

Options considered:

- **A local model *service* (e.g. Ollama) for embeddings.** Simple HTTP API, but an extra
  process to install, run, and keep alive on the server — against the self-contained goal.
- **A dedicated vector database** (Qdrant, etc.). Overkill for this corpus and another
  server component to operate.
- **`sqlite-vec` extension** for on-disk ANN. Elegant and co-located in `kb.db`, but it is
  a *native* extension that must be loaded at runtime — extra moving part in the
  self-contained IIS deploy for a corpus small enough not to need ANN.
- **In-process embeddings + brute-force cosine.** Embed text with a small ONNX model loaded
  inside the app on CPU; store vectors as BLOBs in SQLite; rank by cosine similarity in C#.

## Decision

Add semantic search as an **in-process** capability, behind a feature flag, layered on top
of the existing keyword search rather than replacing it.

- **Embeddings in-process (ONNX, CPU).** A small sentence-embedding model (~384-dim, e.g.
  BGE-small class) loaded once at startup via ONNX Runtime and run on CPU. The model file
  ships inside the deployment package (~100–130 MB); no external service, no GPU.
- **Vectors in SQLite as BLOBs.** Each content item (and each attachment-text chunk) stores
  its embedding in a column/table in `kb.db`. No native extension.
- **Brute-force cosine in C#.** At query time, embed the query and rank candidates by cosine
  similarity in memory. Adequate for this corpus; if the corpus ever grows large enough to
  need it, `sqlite-vec` can replace the brute-force step without changing the feature.
- **Hybrid ranking.** Combine the semantic score with the current keyword score so exact
  matches still win and semantic matches are additive — never a regression versus today.
- **Permissions by construction.** The semantic step yields candidate ids; the items are then
  loaded **through EF**, so the existing draft query filters and project ACL apply
  automatically. Drafts and gated projects can never leak into results.
- **Indexing reuses existing patterns.** Embeddings are (re)computed on save, and a
  "Rebuild search index" admin action backfills existing content — mirroring the current
  "Re-index attachments" flow.
- **Feature-flagged with graceful fallback.** Off by default; when the model isn't loaded or
  the flag is off, search silently falls back to today's keyword behaviour.

## Consequences

- Search gains meaning-based recall with no loss of exact-match behaviour, and no new server
  component — the model is part of the app.
- The deployment package grows by the size of the model (~100–130 MB). Acceptable for a
  self-contained app; noted so the size isn't a surprise.
- A one-time reindex embeds the whole corpus on CPU (seconds-to-minutes at this size);
  on-save embedding keeps it current incrementally.
- Startup loads the model into memory once (a few hundred MB resident). Fine for the box;
  the flag lets it be turned off entirely if needed.
- This builds the retrieval foundation for a future **"Ask the KB" RAG assistant** (Phase 2),
  which additionally needs a local LLM runtime and more hardware (a GPU or dedicated AI box)
  to answer at acceptable speed — out of scope here.
- Brute-force cosine is O(n) per query; the deliberate bet is that n stays small. Revisit
  (`sqlite-vec` or an ANN index) only if the corpus grows by orders of magnitude.

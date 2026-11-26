# docs

| Folder | What it holds | Who it is for |
| --- | --- | --- |
| [`user-manual/`](user-manual/) | **IT-Knowledge-Base-User-Manual.docx** — how to use the KB, front to back: signing in, finding things, writing content, the newcomer roadmap, admin tasks. | Everyone on the team. |
| [`documentation/`](documentation/) | **IT-Knowledge-Base-Documentation.docx** — the illustrated feature and administration reference: what every part does, with screenshots, plus configuration, security and running the app. | Anyone who needs the whole picture, and whoever takes the app over. |
| [`presentation/`](presentation/) | **IT-Knowledge-Base-Overview.pptx** — the demo deck: why the KB exists, what it does, in fifteen slides. | Showing the KB to the team or to management. |
| [`screenshots/`](screenshots/) | The PNGs the two Word documents embed. | Regenerate these before re-exporting either document. |
| [`adr/`](adr/) | Architecture decision records — why the code is shaped the way it is. | Anyone changing the code. |
| [`agents/`](agents/) | Working notes for coding agents (issue tracker, domain docs). | Agents, and whoever sets them up. |
| `CODING_STANDARDS.md` | How code in this repo is written. | Anyone changing the code. |

## Keeping the screenshots current

They are captured from a local run with login switched off, so no account or password is involved:

```bash
dotnet run --urls http://localhost:5099 -- --Auth:Mode=Open --Auth:DevUser="IT Admin"
```

Then capture each page with headless Edge, for example:

```bash
"/c/Program Files (x86)/Microsoft/Edge/Application/msedge.exe" --headless=new --disable-gpu --hide-scrollbars --window-size=1440,1100 --screenshot="docs/screenshots/02-projects.png" "http://localhost:5099/Projects"
```

Each run needs its own process — launching several at once against the same browser profile silently writes nothing. The file names are numbered in the order the documents use them. `scripts/build-docs.py` is the authoritative list: every figure it places must exist here, and a PNG it never places is dead weight.

## Versions

The three documents carry the app version on their title page. Bump them together with `AppInfo:Version` in `appsettings.json` when a release changes what they describe.

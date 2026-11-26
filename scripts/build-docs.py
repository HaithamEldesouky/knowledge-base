"""Rebuild the two Word documents under docs/ from the outlines below.

    python scripts/build-docs.py          # writes both documents
    python scripts/build-docs.py manual   # or just one: manual | documentation

Needs `pip install python-docx`. Figures come from docs/screenshots/ — capture them first
(docs/README.md says how) or the build stops and names the missing file.

The outlines in CONTENT are the source of truth: edit them, re-run, commit the .docx.
"""

from __future__ import annotations

import sys
from pathlib import Path

from docx import Document
from docx.enum.table import WD_TABLE_ALIGNMENT
from docx.enum.text import WD_ALIGN_PARAGRAPH
from docx.oxml import OxmlElement
from docx.oxml.ns import qn
from docx.shared import Inches, Pt, RGBColor

REPO = Path(__file__).resolve().parent.parent
SHOTS = REPO / "docs" / "screenshots"

VERSION = "2.9.6"
BRAND = RGBColor(0x1F, 0x5F, 0xBF)
BRAND_DARK = RGBColor(0x17, 0x48, 0x8F)
MUTED = RGBColor(0x64, 0x74, 0x8B)


# --------------------------------------------------------------------------- building blocks

def _title_page(doc: Document, title: str, subtitle: str, tagline: str) -> None:
    for text, size, bold, color in (
        (title, 36, True, BRAND),
        (subtitle, 22, False, BRAND_DARK),
        (tagline, 12, False, MUTED),
        (f"Version {VERSION}", 13, True, None),
        (f"IT Knowledge Base v{VERSION} · Portfolio demo with sample data", 11, False, MUTED),
    ):
        p = doc.add_paragraph()
        p.alignment = WD_ALIGN_PARAGRAPH.CENTER
        run = p.add_run(text)
        run.bold = bold
        run.font.size = Pt(size)
        if color is not None:
            run.font.color.rgb = color


def _contents(doc: Document) -> None:
    doc.add_heading("Contents", level=1)
    p = doc.add_paragraph()
    fld = OxmlElement("w:fldSimple")
    fld.set(qn("w:instr"), r'TOC \h \o "1-2"')
    inner = OxmlElement("w:r")
    text = OxmlElement("w:t")
    text.text = "Right-click and choose Update Field to build the contents."
    inner.append(text)
    fld.append(inner)
    p._p.append(fld)


def _tip(doc: Document, text: str) -> None:
    p = doc.add_paragraph()
    label = p.add_run("Tip  ")
    label.bold = True
    label.font.color.rgb = BRAND
    p.add_run(text)


def _table(doc: Document, header: list[str], rows: list[list[str]]) -> None:
    table = doc.add_table(rows=1, cols=len(header))
    table.style = "Light Grid Accent 1"
    table.alignment = WD_TABLE_ALIGNMENT.LEFT
    for cell, text in zip(table.rows[0].cells, header):
        cell.text = ""
        run = cell.paragraphs[0].add_run(text)
        run.bold = True
    for row in rows:
        cells = table.add_row().cells
        for cell, text in zip(cells, row):
            cell.text = text
    doc.add_paragraph()


_FIGURE_NO = [0]


def _figure(doc: Document, name: str, caption: str, width: float = 6.3) -> None:
    """Captions are numbered here rather than written into the outline: a figure added in
    the middle used to mean renumbering every caption after it, by hand, in both documents."""
    path = SHOTS / name
    if not path.exists():
        raise SystemExit(f"missing screenshot: {path}\nSee docs/README.md for how to capture it.")
    doc.add_picture(str(path), width=Inches(width))
    doc.paragraphs[-1].alignment = WD_ALIGN_PARAGRAPH.CENTER
    _FIGURE_NO[0] += 1
    p = doc.add_paragraph()
    p.alignment = WD_ALIGN_PARAGRAPH.CENTER
    run = p.add_run(f"Figure {_FIGURE_NO[0]} — {caption}")
    run.italic = True
    run.font.size = Pt(9)
    run.font.color.rgb = MUTED


def _render(doc: Document, blocks: list) -> None:
    """One (kind, payload) tuple per block — the outlines below are lists of these."""
    for kind, *payload in blocks:
        if kind == "h1":
            doc.add_heading(payload[0], level=1)
        elif kind == "h2":
            doc.add_heading(payload[0], level=2)
        elif kind == "p":
            doc.add_paragraph(payload[0])
        elif kind == "b":
            for item in payload[0]:
                doc.add_paragraph(item, style="List Bullet")
        elif kind == "n":
            for item in payload[0]:
                doc.add_paragraph(item, style="List Number")
        elif kind == "tip":
            _tip(doc, payload[0])
        elif kind == "table":
            _table(doc, payload[0], payload[1])
        elif kind == "fig":
            _figure(doc, payload[0], payload[1])
        elif kind == "pagebreak":
            doc.add_page_break()
        else:
            raise ValueError(f"unknown block: {kind}")


def build(path: Path, title: str, subtitle: str, tagline: str, blocks: list) -> None:
    _FIGURE_NO[0] = 0
    doc = Document()
    for style, size, color in (("Heading 1", 18, BRAND_DARK), ("Heading 2", 14, BRAND)):
        s = doc.styles[style]
        s.font.size = Pt(size)
        s.font.bold = True
        s.font.color.rgb = color
    _title_page(doc, title, subtitle, tagline)
    doc.add_page_break()
    _contents(doc)
    _render(doc, blocks)
    footer = doc.add_paragraph()
    footer.alignment = WD_ALIGN_PARAGRAPH.CENTER
    run = footer.add_run(f"IT Knowledge Base v{VERSION} · Portfolio demo with sample data")
    run.font.size = Pt(10)
    run.font.color.rgb = MUTED
    path.parent.mkdir(parents=True, exist_ok=True)
    doc.save(str(path))
    print(f"wrote {path.relative_to(REPO)}")


# --------------------------------------------------------------------------- shared content

CAPABILITIES = (
    ["What an admin grants", "What it lets the person do"],
    [
        ["Read", "See content, search, favourite items, build personal lists, add notes and @mention people."],
        ["Write", "Create and edit content. Changes go to the approval queue unless the person is an admin or the "
                  "approver for that section."],
        ["Delete", "Remove content. Granted separately from Write — someone can edit without being able to delete."],
        ["Mentor", "Newcomer duties only: write the roadmap, tailor a newcomer’s copy, follow their progress, "
                   "confirm the handover. It grants nothing on the knowledge base itself."],
        ["Admin", "Everything above, plus users, capabilities, who approves each section, email and API keys. "
                  "An admin’s own changes go live without review."],
    ],
)


# --------------------------------------------------------------------------- the user manual

MANUAL = [
    ("h1", "1. Introduction"),
    ("p", "The IT Knowledge Base (KB) is an internal website where the IT team keeps everything it needs in one "
          "searchable place: the platforms we run, fixes for recurring issues, ready-to-run scripts, recurring "
          "tasks and reports, a directory of who owns what, and the roadmap new team members follow as they join."),
    ("p", "It runs entirely on our own network — no cloud, no external services. Everyone can read; people with "
          "the Write capability add and change content in the browser, and the section’s approver reviews it "
          "before it goes live."),
    ("h2", "Who this manual is for"),
    ("b", ["Everyone — sections 1 to 8 cover finding, reading and discussing information.",
           "Editors — sections 9 and 10 cover creating content, required fields and owners, importing a Word file, "
           "keeping content current, and the approval queue.",
           "Newcomers and mentors — section 11 covers the roadmap.",
           "Admins — sections 13 and 14 cover users, approvers, email, the API and backups."]),

    ("h1", "2. Signing in"),
    ("n", ["Open the KB in your browser at https://kb.example.com (or the address your IT team gave you). Your browser may warn that the site is “not secure” because it uses an "
           "internal certificate; this is expected and safe to proceed.",
           "Enter your username (usually firstname.lastname) and password, then choose Sign in.",
           "The first time, you’ll be asked to change the temporary password to one only you know."]),
    ("fig", "16-signin.png", "The sign-in page, with “Keep me logged in”."),
    ("tip", "For your security you’re signed out after 1 hour of inactivity. Tick Keep me logged in — only "
            "on a machine that’s just yours — to stay signed in for 14 days instead. While you’re signed in, opening the sign-in page takes you straight to your home page."),
    ("h2", "What you are allowed to do"),
    ("p", "Rights are granted per person, one by one, rather than as a single fixed role."),
    ("table", *CAPABILITIES),
    ("tip", "When an admin changes your capabilities you are signed out at once, and the change applies when you "
            "sign back in."),
    ("p", "Without Read you see only what you can open. A newcomer who has only their checklist lands on it after "
          "signing in, and a mentor on My newcomers."),

    ("h1", "3. Finding your way around"),
    ("p", "Every page shares the same header:"),
    ("b", ["Search box — searches the whole KB (see section 4).",
           "Menu — one dropdown holding every section, in the same order as the dashboard cards: Solutions, "
           "Projects, Tasks and Reports, Newcomer, Queue, Scripts and Systems Owners. It lists only the sections "
           "you can open. Mentors also find My newcomers here.",
           "\U0001f514 Bell — your notifications; a red number means unread items (see section 8).",
           "\U0001f319 / ☀ Theme — switch between light and dark mode. Until you pick one, the site follows your computer's light/dark setting; your choice is remembered on your device.",
           "Your name — My lists, Account & settings, Approvals (if you approve a section), Audit (if you can "
           "write), Activity log (admins) and Sign out."]),
    ("h2", "The dashboard (home)"),
    ("p", "The home page shows a card for each section — always in the same order, for everyone — a Browse by "
          "topic row, your favourites, and Recently updated and Most viewed lists. If you can write, an Audit button "
          "beside the title counts the items due a review (section 9)."),
    ("fig", "01-dashboard.png", "The home dashboard."),

    ("h1", "4. Searching & browsing"),
    ("h2", "Global search"),
    ("p", "Type in the header search box. Live suggestions appear as you type; press Enter for the full results page. "
          "Search is case-insensitive and covers every section at once."),
    ("fig", "09-search.png", "Search results, grouped by section."),
    ("h2", "Searching inside files"),
    ("p", "Search also looks inside attachments — the text of PDFs, Word, Excel, PowerPoint and text or script "
          "files is read when the file is uploaded, so a search can match something buried in a document."),
    ("h2", "Results found by meaning"),
    ("p", "Some results carry a ✨ badge. Those were found by meaning rather than by matching words — asking "
          "“my vpn keeps dropping” can surface a solution titled “reconnect the VPN client” even "
          "though they share no words. This runs on our own server; nothing is sent anywhere."),
    ("h2", "Browse by topic"),
    ("p", "On the dashboard, the Browse by topic chips group everything by category (Network, Accounts, Backup…). "
          "Pick a topic to see every item in it."),

    ("h1", "5. The sections"),
    ("p", "The sections appear in the same order on the dashboard and in the Menu."),
    ("h2", "Solutions"),
    ("p", "Documented fixes for recurring issues and quick how-to answers, grouped by category. Open one for the "
          "step-by-step, and use Copy steps to paste the whole thing into a ticket or chat."),
    ("p", "The list opens with the most common issues first: each solution can record how many Service Desk "
          "tickets it resolved (Tickets resolved), and the Most common sort orders by it. Pick Recently updated "
          "from the sort list to see the latest changes first."),
    ("fig", "04-solutions.png", "The Solutions grid, filterable by category and tag."),
    ("tip", "Solutions is also where the old FAQ answers live — a “how do I…” question is just a "
            "Solution in a How-to category."),
    ("h2", "Projects"),
    ("p", "Major platforms and tools we run (e.g. SCVMM, MDT). Each project has a How to use tab and a Build & setup "
          "docs tab, an owner (a person, or N/A when nobody owns it), tags and attachments. A project can also "
          "name the people allowed to edit it. The list can be filtered by owner, so you can see the projects "
          "that are yours."),
    ("fig", "02-projects.png", "The Projects grid, with search, owner filter, sort and a grid/list toggle."),
    ("p", "A project can carry a walkthrough video at the top of its page, with captions and a transcript "
          "underneath. The transcript is searchable, so searching for something said in a video finds the "
          "project it belongs to."),
    ("fig", "03-project-details.png", "A project page: owner, versions, tabs and attachments."),
    ("h2", "Tasks and Reports"),
    ("p", "Recurring tasks, reports and records (Azure Consumption, Weekly Backup, Hardware Inventory…). Each has an "
          "owner — the person responsible, or N/A — and the list can be filtered by owner, so you can see "
          "everything that is yours. The latest export is usually attached."),
    ("fig", "07-reports.png", "Tasks and Reports."),
    ("h2", "Queue"),
    ("p", "How each kind of ticket is handled. One entry per kind of request — a hundred Microsoft 365 "
          "tickets, one queue entry — saying who approves it and in what order, or which team it is "
          "transferred to. The approval chain is on the card, so you can see who to send a request to without "
          "opening anything."),
    ("fig", "17-queue.png", "The Queue: each card carries its approval chain or routing."),
    ("p", "Open an entry for the rest, written in its body: the ServiceDesk Plus template it is raised under where "
          "one is prescribed, the approval chain or the team it goes to, the steps, what to check, and what to do "
          "if it is rejected."),
    ("fig", "18-queue-details.png", "A queue entry, with its approval chain in order."),
    ("tip", "“Ticket” means a specific request in ServiceDesk Plus. A queue entry is the *kind* of "
            "request and how to handle it — that is why this section never calls them tickets."),
    ("h2", "Scripts"),
    ("p", "Ready-to-run scripts with syntax highlighting and a one-click Copy button. The list opens with the "
          "most common first: each script takes the Tickets resolved count of the solution it is linked to."),
    ("b", ["Run (PowerShell/cmd scripts) downloads a small .bat launcher — double-click it to run the script. "
           "Browsers can’t start PowerShell directly, which is why it arrives as a file.",
           "Needs administrator — a script whose editor ticked Runs as administrator shows this on its page, and "
           "its launcher asks Windows to elevate, so you get the usual “Do you want to allow…” prompt when "
           "you double-click it. Say yes, or the script runs without the rights it needs.",
           "Download (other languages) saves the code as a file."]),
    ("fig", "06-scripts.png", "The Scripts grid."),
    ("h2", "Systems Owners"),
    ("p", "The ownership directory: which system or service is owned by whom. A searchable table — look a service "
          "up here before chasing someone in chat."),
    ("fig", "08-systems-owners.png", "Systems Owners."),

    ("h1", "6. Reading an item"),
    ("p", "Open any item to see its full details. Common elements:"),
    ("b", ["Tags — click a tag to see related items.",
           "★ Favourite — pin the item so it appears in My favourites on your dashboard.",
           "✚ Save to list — add the item to one of your personal lists (section 12).",
           "Versions — the buttons above the body; see section 7.",
           "Attachments — download related files (runbooks, configs, exports…).",
           "Related items — other items linked to this one (a Solution and its Script, for example).",
           "Export — downloads the item as a Word file, with its pictures, video and attachments, in one zip — for "
           "someone who doesn’t use the KB, or to start a copy elsewhere (section 9).",
           "Notes & comments — discuss the item and @mention teammates (section 8).",
           "History — the full version list, and for editors the button to restore one."]),

    ("h1", "7. Versions — who wrote what"),
    ("p", "Every save keeps the previous state, so an item is a short stack of versions. The buttons above the body "
          "switch between them: v1 is the oldest recorded state and the highest number, marked current, is what "
          "everyone sees."),
    ("b", ["The line under the buttons reads “v1 made by” and a name for the first version, and "
           "“Last edited by” and a name for every version after it, followed by the fields that changed.",
           "Opening an older version shows it read-only — the Edit button is hidden while you are looking at it.",
           "Back to current returns you to the live version; Restore this version brings an old one back (an edit "
           "like any other, so it goes to the approval queue unless you are an admin).",
           "The History button opens the same list as a page, with the full trail."]),
    ("fig", "12-history.png", "The History page for one item."),
    ("tip", "Names on versions are a record of what happened, so they stay put. If someone leaves and their account "
            "is deleted, the versions they wrote still say they wrote them."),

    ("h1", "8. Notes, @mentions & notifications"),
    ("p", "Every item has a Notes & comments area at the bottom. Add a note to record context, a caveat, or a question."),
    ("h2", "Mentioning a teammate"),
    ("n", ["In the note box, type @ followed by a name — a list of people appears.",
           "Pick the person. Their @username is inserted.",
           "Add your note and choose Add note. The person you mentioned gets a notification."]),
    ("h2", "Your notifications"),
    ("p", "The \U0001f514 bell in the header shows how many unread notifications you have. Open it for recent items, "
          "or the Notifications page for all of them. Mentors are also told here as their newcomers tick steps off."),

    ("h1", "9. For editors — adding & changing content"),
    ("h2", "Create or edit"),
    ("n", ["Open the section and choose + New …, or open an existing item and choose Edit.",
           "Fill in the fields. Those marked with a red * are required — the title, the category where there is "
           "one, the short summary and the main body — and the form names any that are missing, flagging a blank one "
           "under the field as soon as you try to save, without reloading the page. The rich editor "
           "supports headings, lists, code, links, inline images and videos, tables and callouts. You can paste "
           "images straight in.",
           "Choose Save / Create."]),
    ("tip", "An older item that is missing a required field opens as it is; you are asked to complete it the next "
            "time you save it."),
    ("h2", "Owners"),
    ("p", "Projects and Tasks and Reports have an owner: pick a person from the list, or N/A when nobody owns it. "
          "A task report starts with you as its owner and any editor can change it. A project’s owner and its "
          "editors can be changed only by the owner or an admin; a project owned by N/A can be edited by any "
          "editor."),
    ("h2", "Starting from a Word file"),
    ("n", ["Open the section and choose + New ….",
           "Under Import from a file, choose a Word file (.docx) or the zip an Export made, and choose Import.",
           "The form fills in: the title and fields, and the body with its formatting and pictures. Check it, "
           "complete anything marked, and choose Create. Nothing is saved until you do."]),
    ("fig", "20-import.png", "Import from a file, at the top of every New … page."),
    ("tip", "An old .doc file is refused — open it in Word and save it as .docx. Attachments in an export zip "
            "are not imported; add them once the item exists. A plain Word document works too: its first heading "
            "becomes the title. Bulleted, numbered and checklist items, code blocks and callouts survive the round "
            "trip in both directions."),
    ("h2", "Drafts — publish when ready"),
    ("p", "Every content form has a Published checkbox. Uncheck it to save as a draft. A draft is visible only to the "
          "person who saved it (and to admins) — hidden from everyone else everywhere at once: lists, search, "
          "the dashboard and links."),
    ("h2", "Linking related items"),
    ("p", "On any item’s Related items panel, type in the search box to find another item and click it to link "
          "them. The link shows on both items and is never required."),
    ("h2", "Attachments & photos"),
    ("b", ["Attachments — add files up to 200 MB each. Pick as many as you like in one go, or drag them "
           "straight onto the panel. Their text is indexed for search (PDF, Word, Excel, PowerPoint, text and "
           "script files). A file the KB will not take is named with the reason, and the rest still attach. A file "
           "over the limit is refused before it uploads, so you don’t wait for it.",
           "Card photo — change any card’s image inline with ✎ Photo, or on the edit form."]),
    ("tip", "Deleting is permanent and is confirmed first. It also removes the item’s attachments, notes and links, "
            "takes it off everyone’s favourites and lists, and closes any change still waiting on it. Prefer editing, "
            "or un-publishing back to a draft, over deleting when you can."),
    ("h2", "Keeping content current — Audit"),
    ("p", "Anything nobody has edited or marked as reviewed for three months (an admin sets the period) is listed "
          "on Audit, under your name, and counted on the dashboard’s Audit button. Open each item and read it: "
          "edit it if something has changed, or choose Mark as reviewed if it is still right. Filter by section or "
          "owner to find your own."),
    ("fig", "19-audit.png", "Audit: items due a review, oldest first."),
    ("tip", "Mark as reviewed only records the date — it isn’t an edit, so it makes no new version and needs no "
            "approval."),

    ("h1", "10. Changes that need approval"),
    ("p", "Anything you change is reviewed before it goes live, unless you are an admin or the approver for that "
          "section. That covers creating, editing and deleting an item, adding an attachment, a note or a link, and "
          "changing a card’s photo, title or description."),
    ("p", "Each section (Projects, Solutions, Scripts, Tasks and Reports, Queue) has one approver: any admin, or a "
          "person an admin has named for it. An attachment, note or link goes to the approver of the item it "
          "belongs to; a link between two sections needs both approvers."),
    ("n", ["You make the change as usual and save. A message tells you it has been sent for approval.",
           "The item shows a Pending approval badge. What everyone else sees is unchanged in the meantime.",
           "The approver opens Approvals and compares your version with the live one field by field, under the "
           "same names the form uses and with rich text shown formatted. They approve "
           "it, correct it first with Edit then approve, or reject it.",
           "Approved, your change goes live credited to you, with its own version entry — and if the approver "
           "corrected it, the notification says so. Rejected, you get the reason by bell and email."]),
    ("fig", "14-approvals.png", "The approval queue: each field as it is now and as proposed."),
    ("tip", "Only one change can be waiting per item. If you save again before it is reviewed, your newer version "
            "replaces the older one in the queue, and your bell tells you the older one was replaced. If the item is "
            "deleted meanwhile, your change is closed and you are told."),

    ("h1", "11. The Newcomer roadmap"),
    ("p", "The roadmap is the checklist a new team member works through — grouped into stages, with a page per "
          "step holding instructions, pictures and any files they need. Open it from ☰ Menu → Newcomer."),
    ("h2", "If you are the newcomer"),
    ("p", "You see your own checklist and a progress bar. Open a step for the full page, and tick it when you are "
          "done; your mentor is told as you go."),
    ("fig", "10-newcomer.png", "A newcomer’s roadmap, seen by their mentor, with a due date on every step."),
    ("h2", "Deadlines"),
    ("p", "Every step has a deadline, counted in days from the day the newcomer was paired with a mentor. The "
          "checklist shows Due and the date on each step, Overdue by … in red once one is late, and Done (due …) "
          "after it is ticked; the progress bar counts what is overdue, and My newcomers has an Overdue column. "
          "A newcomer who hasn’t been paired yet sees how many days each step allows, but no dates."),
    ("h2", "If you are a mentor or an admin"),
    ("b", ["The people you follow appear as buttons at the top of the page — one click switches between them.",
           "You can tick a step on their behalf (useful when you walked them through it together).",
           "My newcomers shows everyone assigned to you with their progress, and the Confirm handover button once "
           "they reach 100%."]),
    ("h2", "One template, tailored per person"),
    ("p", "Manage steps (without a newcomer picked) edits the shared template — the checklist everyone starts "
          "from. Picking a newcomer first edits their copy instead, and nobody else is affected:"),
    ("b", ["Customise — gives them their own version of a shared step, which you can then rewrite for them.",
           "Skip — takes a step off their checklist. It stays on everyone else’s, and their total drops "
           "to match.",
           "Add a step just for them — a step only they get.",
           "Change a deadline — a customised step can allow them more or fewer days than the template.",
           "Reset to template — drops their copy and puts them back on the shared version."]),
    ("fig", "11-newcomer-tailor.png", "Tailoring one newcomer’s roadmap: shared steps offer Customise and "
                                      "Skip, tailored ones Reset to template, and one step is theirs alone."),
    ("tip", "Tailoring never costs anyone progress — a step they had already ticked stays ticked when you "
            "customise it, and again when you reset it."),

    ("h1", "12. Personalising the KB"),
    ("h2", "My Lists"),
    ("p", "Beyond favourites, you can create your own named lists — private collections of items, like "
          "“New-hire setup” or “Things to document”."),
    ("n", ["On any item, choose ✚ Save to list.",
           "Tick an existing list, or type a name and choose Create & add.",
           "Manage everything under your name → My lists — open items, remove them, or delete a whole list."]),
    ("tip", "Lists are private to you. Removing an item from a list never deletes the item itself."),
    ("h2", "Favourites & dark mode"),
    ("b", ["Favourites — the ★ button pins items to My favourites on your dashboard.",
           "Dark mode — the header toggle switches themes; your choice is remembered on that device. Until you choose, the site follows your computer's light/dark setting."]),
    ("fig", "15-dark.png", "The dashboard in dark mode."),

    ("h1", "13. For admins"),
    ("p", "Open your name → Account & settings. It has five tabs; everyone else sees only Account, with just "
          "their password."),
    ("b", ["Account — your password, and Backup & restore: download a single zip of the database and all "
           "uploaded files, or restore from one. Admins only: a backup is a copy of everything and a restore "
           "replaces it. Under it, Update installs a new version: Update → Upload local file (the "
           "ITKnowledgeBase-x.y-win-x64.zip from a release) or From GitHub (paste a GitHub token, used once and not "
           "saved, and pick a release). A progress window lists every step — download, confirm, backup, install, "
           "restart — with a clock, so you can see what it is doing. Confirm once; a backup is taken first, everyone sees an Updating page for "
           "about a minute, and if the site does not come back the previous version is put back by itself. Roll "
           "back to x.y puts the previous version and its data back — anything changed since the update is lost, "
           "so today’s data is backed up first. Admins get an email with the result. If the card says the "
           "server’s update helper isn’t set up, the server administrator registers it once (see deploy/README.md).",
           "Users — add or remove people, tick what each may do (Read / Write / Delete / Mentor / Admin), reset a "
           "password, and pair each newcomer with a mentor (one mentor per newcomer; re-assigning replaces the "
           "pairing). Changing someone’s rights or resetting their password signs them out everywhere at once. "
           "Passwords need at least 8 characters.",
           "Permissions — who approves each section, and how long before content counts as due a review on Audit.",
           "Integrations — email notifications & SMTP (recipients, the internal relay, a test message), and API "
           "access (enable it, named keys, read-only or read & write).",
           "System — Deployment: the folder on the server that the update script looks in for a new package. "
           "Leave it alone unless whoever deploys the app asks you to change it."]),
    ("fig", "13-settings.png", "Account & settings — the Users tab."),
    ("h2", "Choosing who approves a section"),
    ("p", "On the Permissions tab, each section is set to Any admin (the default) or one named person, who needs "
          "the Write capability. A named approver is then the only one who decides that section’s changes — "
          "admins no longer approve there — and their own changes on it go live directly. They see only their "
          "sections in Approvals. Set it back to Any admin at any time; deleting the person, or taking away their "
          "Read or Write, does that automatically."),
    ("fig", "21-permissions.png", "Permissions: an approver per section, and the review period for Audit."),
    ("h2", "Deleting someone who has left"),
    ("p", "Deleting an account removes the person’s sign-in and what is purely theirs — favourites, lists, "
          "notifications, their roadmap progress and any roadmap steps written for them, and their mentor pairing. "
          "It changes nothing they wrote: content, versions, notes and the activity log all keep their name, so the "
          "history still reads the same."),
    ("tip", "Anything they owned — projects and tasks and reports — is set to N/A, and the confirmation lists "
            "it. Open each one and choose a new owner."),
    ("h2", "Backups"),
    ("p", "The whole KB lives in the App_Data folder on the server. A backup zip (or a copy of that folder) is a "
          "complete copy of the knowledge base. Take one before any upgrade."),
    ("p", "Restore from backup takes a zip of any size up to 4 GB and shows its progress: the upload percentage, "
          "then the server replacing the data. A restore replaces everything on the site with what is in the zip. "
          "If the browser cannot reach the server, the server administrator can restore the same zip on the "
          "server with deploy/restore-on-server.ps1 (see deploy/README.md)."),

    ("h1", "14. JSON API"),
    ("p", "Other internal tools can work with the KB over a simple JSON API under /api/v1. It stays on our network "
          "and is off until an admin turns it on."),
    ("h2", "Enabling it"),
    ("n", ["Go to Account & settings → Integrations → API access and choose Create key. Give each key a name; create as many "
           "as you need and revoke any one on its own.",
           "Copy the key and store it securely — treat it like a password. It is shown only once: the KB keeps "
           "just a hash of it.",
           "Callers send it in the X-Api-Key request header."]),
    ("h2", "Read-only or read & write"),
    ("b", ["Read-only (default) — callers can only read (GET).",
           "Read & write — callers can also create, edit and delete content (POST / PUT / DELETE)."]),
    ("p", "Anyone holding a key in read & write mode can change or delete content, so use it only for trusted "
          "internal tools. Every write a key makes is recorded in the Activity log against the key’s name."),
    ("h2", "Endpoints"),
    ("p", "/projects, /solutions, /scripts, /taskreports, /system-owners and /search?q=…, plus /{id} for a single "
          "item. Calls are limited to 120 per minute per key."),
    ("p", "Example: curl -H \"X-Api-Key: YOUR_KEY\" https://kb.example.com/api/v1/solutions"),

    ("h1", "15. Quick reference"),
    ("table",
     ["I want to…", "Where"],
     [["Find anything", "The search box in the header"],
      ["See everything in one topic", "Dashboard → Browse by topic"],
      ["Keep an item handy", "★ Favourite, or ✚ Save to list"],
      ["See who changed an item", "The version buttons on the item, or History"],
      ["Ask a teammate about an item", "Notes & comments — type @ and pick their name"],
      ["Add or change content", "+ New … in a section, or Edit on an item"],
      ["Start an article from a Word file", "+ New … → Import from a file"],
      ["Give an article to someone outside the KB", "Export on the item"],
      ["Find content due a review", "Your name → Audit"],
      ["Check what is waiting for review", "Your name → Approvals (approvers)"],
      ["Follow a newcomer", "☰ Menu → Newcomer, then pick their name"],
      ["Change the roadmap for one person", "Newcomer → pick them → Tailor their steps"],
      ["Add a user or reset a password", "Account & settings → Users"],
      ["Choose who approves a section", "Account & settings → Permissions"],
      ["Take a backup", "Account & settings → Account → Backup & restore"],
      ["Install a new version", "Account & settings → Account → Update"]]),
]


# --------------------------------------------------------------------------- the reference doc

DOCUMENTATION = [
    ("h1", "1. Overview"),
    ("p", "The IT Knowledge Base is an internal, on-premises web application where the IT team keeps everything it "
          "needs in one place: the platforms it runs, fixes for recurring issues, ready-to-run scripts, recurring "
          "tasks and reports, the standing instruction for each kind of ticket, an ownership directory and the onboarding roadmap. All content is created and edited in the "
          "browser — no developer or code change is needed to add or update an entry."),
    ("p", "It runs entirely inside the internal network. There are no cloud services at runtime and all front-end "
          "libraries are bundled with the app, so nothing is fetched from the internet while it is used — "
          "including the model behind search-by-meaning, which runs in the app’s own process."),
    ("h2", "1.1 What it holds"),
    ("table",
     ["Section", "What it holds"],
     [["Solutions", "Documented fixes for recurring issues and how-to answers, grouped by category."],
      ["Projects", "Main platforms/tools (SCVMM, MDT, Asset Manager, TrueNAS). Each has a usage guide, build/setup "
                   "docs, an owner, an edit allow-list and attached files."],
      ["Tasks and Reports", "Recurring tasks, reports and records (Azure Consumption, Weekly Backup, Hardware "
                            "Inventory…), each with an owner."],
      ["Newcomer roadmap", "The onboarding checklist, with a deadline per step: a shared template each "
                           "newcomer’s mentor can tailor."],
      ["Queue", "How each kind of ticket is handled: who approves it and in what order, or where it goes."],
      ["Scripts", "Ready-to-run scripts with syntax highlighting, one-click copy, download and a .bat launcher."],
      ["Systems Owners", "A directory of which system or service is owned by whom."]]),
    ("h2", "1.2 Technology"),
    ("b", ["Platform: ASP.NET Core 10 (Razor Pages).",
           "Database: SQLite, a single file at App_Data/kb.db.",
           "Storage: uploaded images, videos and files live in App_Data/uploads/.",
           "Editor: Quill rich text with tables, images, videos and callouts (bundled locally).",
           "Search: keyword search over content and extracted attachment text, plus an in-process ONNX embedding "
           "model for search by meaning.",
           "Auth: cookie-based local login by default; Windows/AD supported."]),

    ("h1", "2. Getting started"),
    ("h2", "2.1 Signing in"),
    ("b", ["Open the site (https://kb.example.com in production, http://localhost:5099 when run locally).",
           "Enter the username (firstname.lastname) and password.",
           "First-time users sign in with the temporary password and are immediately asked to set a new one "
           "(at least 8 characters).",
           "After sign-in each user lands on their home: the dashboard with Read, My newcomers for a mentor without "
           "Read, their checklist for a paired newcomer without Read, and Access denied when they have none yet. "
           "The header logo and the Access denied page use the same rule, and the Menu lists only what the user "
           "can open.",
           "Keep me logged in extends the session from 1 hour of inactivity to 14 days on that device.",
           "A user who is already signed in skips the sign-in page: it sends them on to the page they were headed "
           "to, or to their home."]),
    ("fig", "16-signin.png", "The sign-in page."),
    ("h2", "2.2 The dashboard"),
    ("p", "The home page carries a card per section with its item count, in one fixed order shared with the header "
          "Menu (Solutions, Projects, Tasks and Reports, Newcomer, Queue, Scripts, Systems Owners), the Browse by "
          "topic chips, the signed-in user’s favourites, and Recently updated and Most viewed. Anyone who can "
          "write also gets an Audit button with the number of items due a review (4.9)."),
    ("fig", "01-dashboard.png", "The home dashboard."),

    ("h1", "3. The content sections"),
    ("h2", "3.1 Solutions"),
    ("p", "Fixes and how-to answers, grouped by category, with a Copy steps button that puts the whole procedure on "
          "the clipboard for a ticket or a chat. The former FAQ content lives here."),
    ("p", "Each solution has an optional Tickets resolved count. The list's default sort, Most common, orders by it "
          "(highest first); solutions without a count follow, newest first. Editing a solution doesn't change its "
          "place. The count is versioned and can be corrected by an approver before approving."),
    ("fig", "04-solutions.png", "The Solutions grid."),
    ("h2", "3.2 Projects"),
    ("p", "A project holds a How to use tab and a Build & setup docs tab, an owner, tags, attachments, cross-links "
          "and its own version history. The owner is mandatory: a user, or the explicit N/A. Projects are the only "
          "access-gated section: the owner (or an admin) names the people allowed to edit, and everyone else "
          "reads; a project owned by N/A is editable by any editor. The list filters by owner, like Tasks and "
          "Reports."),
    ("fig", "02-projects.png", "The Projects grid."),
    ("fig", "03-project-details.png", "A project page, with the version switcher above the body."),
    ("h2", "3.3 Tasks and Reports"),
    ("p", "Recurring tasks and records, grouped by category, usually with the latest export attached. The type is "
          "TaskReport, so the route is /TaskReports (the old /Reports address redirects there). Each one has an "
          "owner — a user or N/A — that defaults to its creator and that any editor can change, and the list "
          "filters by owner."),
    ("fig", "07-reports.png", "Tasks and Reports."),
    ("h2", "3.4 Queue"),
    ("p", "The standing instruction for each kind of ticket the team receives: who approves it and in what order, "
          "or which team it is transferred to. One entry is the kind of request rather than one request — a "
          "hundred Microsoft 365 tickets, one entry. The type is Request, so the route is /Requests while the card "
          "and the menu say Queue."),
    ("b", ["Handling — the at-a-glance line shown on the card and in the list, so the question “who do I "
           "send this to” is answered without opening anything. Deliberately plain text, because handling "
           "varies: an approval chain on one entry, a routing target on the next.",
           "The body — everything else, starting with the ServiceDesk Plus template the ticket is raised under "
           "and the full approval chain. An entry's page shows the body only; the template has no field of its own "
           "any more (2.9.5), and a value stored earlier is kept and still searchable.",
           "Everything a content item has: attachments, related items, notes, version history, drafts and the "
           "approval queue. History matters most here — who changed a chain, and when, is the question asked "
           "after a request reaches the wrong manager."]),
    ("fig", "17-queue.png", "The Queue, with each entry's approval chain on its card."),
    ("fig", "18-queue-details.png", "A queue entry."),
    ("p", "Approvers are plain names, edited on the entry. There is no roles table and no person record behind "
          "them: Systems Owners is free text and the user list is sign-in accounts, so there is nothing to point "
          "an approver at. If someone who approves moves on, the entries naming them are edited."),
    ("h2", "3.5 Scripts"),
    ("p", "Code with syntax highlighting, copy and download. PowerShell and cmd scripts also offer Run, which "
          "downloads a small .bat launcher — a browser cannot start PowerShell directly. A script can be linked "
          "to a Solution and/or a Project."),
    ("p", "A script can be marked Runs as administrator on its form. Its page then says so, and the launcher it "
          "hands out carries a self-elevation prologue, so Windows shows the usual elevation prompt before the "
          "script starts. Nothing else about the script changes."),
    ("p", "The list's default sort, Most common, ranks each script by the Tickets resolved count of its linked "
          "solution (highest first); scripts with no linked solution, or an uncounted one, follow, newest first."),
    ("fig", "06-scripts.png", "The Scripts grid."),
    ("h2", "3.6 Systems Owners"),
    ("p", "A lightweight directory (not app accounts): service name, owners, notes. Added and edited in a popup."),
    ("fig", "08-systems-owners.png", "Systems Owners."),

    ("h1", "4. Features across all sections"),
    ("h2", "4.1 Search"),
    ("p", "One box searches every section, case-insensitively, with live suggestions. Text extracted from uploaded "
          "PDFs, Word, Excel, PowerPoint and script files is searched too. On top of that, results found by meaning "
          "are appended with a ✨ badge: a small embedding model runs in the app’s own process, so a phrase "
          "with no words in common can still find the right article. It is always on when the model is installed, "
          "and the index refreshes itself after every change."),
    ("fig", "09-search.png", "Search results."),
    ("h2", "4.2 Tags, sorting and views"),
    ("p", "Every item takes free-text tags, clickable to filter. Each section sorts by name, recently updated, most "
          "viewed, category or language (Solutions and Scripts also by most common, their default), and switches between grid and list — remembered per browser."),
    ("h2", "4.3 Attachments"),
    ("p", "Files up to 200 MB attach to any item and are served from App_Data/uploads. Their text is extracted on "
          "upload (PdfPig for PDF, OpenXml for Office) and folded into search."),
    ("p", "A whole selection uploads at once — several files from the picker, or dropped onto the panel. Each "
          "is validated on its own, so a file the KB refuses (wrong type, over the limit) is reported by name with "
          "its reason while the rest still attach. The panel is one shared partial, so every content type and every "
          "newcomer step behaves the same way."),
    ("p", "Where the uploader is not an admin, a selection of several files becomes one pending change carrying all "
          "of them. The approval queue keeps one pending change per item, so a change per file would leave only the "
          "last one queued."),
    ("h2", "4.4 Versions and history"),
    ("p", "Every save snapshots the previous state. All four content types show a version switcher above the body: "
          "v1 is the oldest recorded state, the highest number is current, and the line beneath reads “v1 made "
          "by” for the first version and “Last edited by” plus the changed fields for the rest. A past "
          "version opens read-only; restoring one is an ordinary edit (so it is reviewed like any other). Authorship "
          "is stored as a name, so deleting a user never changes what the history says."),
    ("fig", "12-history.png", "The History page."),
    ("h2", "4.5 Cross-links, notes and notifications"),
    ("p", "Any item can be linked to any other; links show on both ends and are never required. Notes carry "
          "@mentions, which raise an in-app notification on the header bell."),
    ("h2", "4.6 Favourites, lists and dark mode"),
    ("p", "★ pins an item to the dashboard; ✚ Save to list adds it to a private named collection. The theme "
          "follows the operating system's light/dark setting until the user picks one with the header toggle; that choice is remembered per browser."),
    ("fig", "15-dark.png", "Dark mode."),
    ("h2", "4.7 Required fields"),
    ("p", "On Projects, Solutions, Scripts and Tasks and Reports the title, the category where the type has one, the "
          "short summary and the main body are required (a script’s description, language and code; a project’s "
          "How to use). The form marks them with a red * and a legend, and refuses an empty rich-text body as well "
          "as blank text. A missing title or owner is flagged in the browser the moment you save, under the "
          "field itself; the rich-text bodies are checked by the server when the page posts. The rule applies on save, so an older item missing a field opens as it is and must be "
          "completed at its next edit. The JSON API applies the same rule and names the missing fields."),
    ("h2", "4.8 Export and import"),
    ("p", "Every item page has an Export button that downloads a zip: article.docx — a table of the fields "
          "(owner as “Name (login)”, related items by title), then the body under headings, pictures "
          "embedded — and a media/ folder with the thumbnail, the featured video and its captions, and the "
          "attachments. Inline code keeps its look as a Code character style, code blocks and callouts get their "
          "own paragraph styles, and a built-in cover picture travels as a row in the table. Lists keep the page’s "
          "look: bullets, numbers that go 1. → a. → i. by level and restart for each list, and checklist items "
          "with their ☐/☑ box, which import back as checklist items."),
    ("p", "Every New … page has an Import from a file box that reads that zip or any .docx and fills in the "
          "form. It saves nothing, so the required fields, sanitising and approval apply exactly as to a typed "
          "article. The pictures and media it carries are stored through the normal upload rules; attachments are "
          "listed but not imported, because an attachment needs the item to exist. A .doc is refused with how to "
          "convert it, and a plain Word file works too — its first heading becomes the title."),
    ("fig", "20-import.png", "The import box on a New … page."),
    ("h2", "4.9 Audit — content due a review"),
    ("p", "An item not edited or marked as reviewed within the review period (three months by default; Account & "
          "settings → Permissions) is stale. Audit, in the user menu of anyone who can write, lists stale items "
          "with their section, last edit, last editor, last review and owner, filterable by section and owner. "
          "Mark as reviewed stamps the date without making a version or going through approval; on a project it "
          "needs the same rights as editing it."),
    ("fig", "19-audit.png", "Audit."),

    ("h1", "5. Access and approval"),
    ("h2", "5.1 Capabilities"),
    ("p", "Rights are granted per person rather than as one fixed role. They are independent — Write does not "
          "imply Delete. Saving a change ends that person’s open sessions, so it applies as soon as they sign in "
          "again; a password reset does the same."),
    ("table", *CAPABILITIES),
    ("h2", "5.2 Project access"),
    ("p", "A project names an owner and an allow-list of editors. The owner and admins may change both; a project "
          "owned by N/A falls back to “any editor”. Solutions, Scripts and Tasks and Reports linked to a "
          "project are not gated by it."),
    ("h2", "5.3 Drafts"),
    ("p", "An unpublished item is visible only to the person who last saved it and to admins — everywhere at "
          "once, including search, lists, the dashboard and cross-links."),
    ("h2", "5.4 The approval queue"),
    ("p", "Every change by someone other than an admin or the section’s approver is recorded instead of applied: "
          "content create/edit/delete, attachments, notes, cross-links and card photo/title/description. The item "
          "shows a Pending approval badge while the live content stays as it was. The approver reviews the "
          "field-by-field difference at /Approvals (fields named as on the form, rich text rendered and sanitised, "
          "a new photo shown as the picture) and approves — which applies the change credited to its "
          "author, with its own version entry — or rejects it with a reason that reaches the author by bell and "
          "email. One change is pending per item; a newer submission replaces the older. API writes and newcomer "
          "steps are exempt."),
    ("p", "Each section has one approver: Any admin (the default) or one named user holding Write, set on Account & "
          "settings → Permissions. A named approver is the only person who decides that section — admins "
          "cannot — sees only its changes, is the one notified of them, and writes on it directly. Attachments, "
          "notes and links belong to their item’s section; a link between two sections needs both approvers. "
          "Nobody approves their own change: one stuck on its submitter as approver is decided by an admin. "
          "Deleting a named approver, or taking away their Read or Write, hands the section back to Any admin "
          "(ADR 0007). Deleting an item — in the browser or through the API — closes every change still waiting "
          "on it, links and notes included, and tells each author once; a superseded change tells its author too."),
    ("p", "Edit then approve opens a pending create or edit in the type’s normal form, filled with what was "
          "submitted. The approver can correct the content fields — not the owner, the editor list, the thumbnail, "
          "the published flag or the video — and saving sanitises, validates and approves it, still credited to "
          "the author. The log names the fields the approver changed, and the author is told it was approved with "
          "edits."),
    ("fig", "14-approvals.png", "The approval queue: every field, as it is now and as proposed."),

    ("h1", "6. The Newcomer roadmap"),
    ("h2", "6.1 The shared template"),
    ("p", "Admins and mentors write the roadmap at Newcomer → Manage steps: ordered steps, optionally grouped "
          "into stages, each with a short summary for the checklist and a full page of its own (rich text, images, "
          "video, attached files). Steps are not knowledge-base content — they are edited directly and never "
          "go through the approval queue."),
    ("h2", "6.2 Tailoring it for one newcomer"),
    ("p", "Picking a newcomer first turns the same page into their copy. A shared step can be customised (they get "
          "their own version to rewrite) or skipped (it leaves their checklist and their total), a step can be added "
          "for them alone, and Reset to template puts them back on the shared version. Everyone else’s roadmap "
          "is untouched, and a step they had already ticked stays ticked through all of it."),
    ("fig", "11-newcomer-tailor.png", "Tailoring one newcomer’s roadmap: customised, skipped and an extra step."),
    ("h2", "6.3 Mentors and handover"),
    ("p", "An admin pairs each newcomer with a mentor on Account & settings — one mentor per newcomer. The "
          "mentor sees the people they follow as buttons at the top of the roadmap page, can open and tick any of "
          "their checklists, and is told by bell (and by email if they have an address) once per step completed and "
          "once when the roadmap reaches 100%. My newcomers lists their progress and carries the Confirm handover "
          "button. A mentor can only reach the newcomers assigned to them; admins can reach everyone."),
    ("fig", "10-newcomer.png", "A newcomer’s roadmap with the picker at the top."),
    ("h2", "6.4 Deadlines"),
    ("p", "Every step carries a due offset — 1 to 365 days, required on the Manage form; a tailored copy starts "
          "from the template’s and may change it. A newcomer’s due date is the day they were first paired "
          "with a mentor plus the offset; handing them to a new mentor keeps the original date. The checklist and "
          "step page read “Due 23 Oct”, “Overdue by 2 days” or “Done (due …)”, the progress "
          "card counts overdue steps, and My newcomers has an Overdue column. A newcomer not yet paired sees the "
          "offsets but no dates and is never overdue."),

    ("h1", "7. Accounts and administration"),
    ("p", "Everything below is on Account & settings, which has five tabs: Account (password, backup and restore), "
          "Users (users and mentors), Permissions (approvers and the review period), Integrations (email and API) "
          "and System (deployment). Non-admins see only Account, and on it only their password."),
    ("h2", "7.1 Users"),
    ("p", "Add and remove people, tick each person’s capabilities, and reset a password to the shared temporary "
          "one (they must change it at next sign-in). The last admin cannot be removed or demoted, and nobody can "
          "delete their own account."),
    ("h2", "7.2 Deleting an account"),
    ("p", "Deleting a user removes the sign-in and what is purely theirs: favourites, lists, notifications, roadmap "
          "progress, any roadmap steps written for them alone, their mentor pairing and their per-project edit "
          "rights. Nothing they authored changes — content, versions, notes, the activity log and any change "
          "still awaiting approval all keep their name. Projects and tasks and reports they owned are set to N/A, "
          "and the confirmation lists them so an admin can set a new owner. A section they were the named "
          "approver of goes back to Any admin."),
    ("h2", "7.3 Mentors"),
    ("p", "Pair a newcomer with a user holding the Mentor capability. Re-assigning replaces the pairing and the "
          "notification bookkeeping starts again for the new mentor."),
    ("h2", "7.4 Email and SMTP"),
    ("p", "Turn notification mail on for new content and/or edits, set the recipients and the internal relay, and "
          "send a test message. The same settings carry approval and mentor notifications."),
    ("h2", "7.5 API keys"),
    ("p", "Enable the JSON API, create named keys and revoke them individually, and choose read-only or read & write. "
          "Only a hash of each key is stored, so a key is shown once, when it is created. Every successful write "
          "through a key is written to the Activity log against that key’s name, naming the item it touched; calls "
          "are limited to 120 per minute per key (unknown keys per address), and a refused call answers 429 with "
          "Retry-After."),
    ("h2", "7.6 Backup, restore and update"),
    ("p", "On the Account tab: download one zip holding a consistent copy of the database and every uploaded file, "
          "or restore from one. Admins only — the card is hidden from everyone else and /api/backup and "
          "/api/restore refuse them. Restoring replaces the current content, so take a backup first. The restore "
          "runs in a progress window that shows the upload percentage, and if it fails it says why — an expired "
          "sign-in, or the status and title of the error page the server answered with. A zip may be up to 4 GB: "
          "web.config raises IIS request filtering for the whole site and the app keeps every other upload to "
          "200 MB. On the server, deploy/restore-on-server.ps1 restores a zip without the browser (it stops the "
          "app pool, keeps a copy of App_Data beside it, and starts the pool again); content restored that way "
          "is added to the search-by-meaning index when the app next starts."),
    ("p", "The Update card under it installs a new version from the browser. Update → Upload local file takes a "
          "release package; From GitHub lists the repository’s releases with a token the admin pastes each time "
          "(used for that request only, never stored; a fine-grained token with read-only Contents access is "
          "enough) and downloads the chosen package on the server, checked against GitHub’s checksum. The app "
          "checks the package is one of ours, says whether it is an update, a reinstall or a downgrade, and asks "
          "once. The whole job is shown in one progress window — download or upload, confirm, backup, install, "
          "restart — with an elapsed clock; it reopens where the job stands if the page is reloaded, and closes "
          "only when the job has ended. It then takes a backup into App_Data/update/backups (the last three are kept) and writes a "
          "request; the app cannot replace its own files, so a scheduled task on the server, update-helper.ps1 "
          "running as SYSTEM every minute, carries it out. The helper keeps a copy of the current files, runs "
          "update.ps1 behind an Updating page, and if the site does not answer afterwards it puts the old files "
          "and the backup back by itself. Roll back to x.y does the same on request, after backing up today’s "
          "data. Every request and its outcome is in the activity log, and admins with an email address get "
          "the result. The card warns when the helper is not running; update.ps1 -Reinstall registers it. If the "
          "warning stays and Task Scheduler has no ITKnowledgeBase Update Helper task, run deploy/register-helper.ps1 "
          "directly as Administrator with -SiteName and -AppPoolName from deploy.config.json (deploy/README.md has "
          "the one-line command); the warning clears within a minute."),
    ("fig", "13-settings.png", "Account & settings — the Users tab."),
    ("h2", "7.7 Deployment"),
    ("p", "The Deployment card holds one value: the folder on the server that deploy/update.ps1 scans for a new "
          "package zip (relative to the site root, or an absolute path; “dist” when left blank). Saving it "
          "writes App_Data/update-path.txt, which the script reads — so the path survives an upgrade and nobody "
          "has to edit a script to change it. A -UpdatePath argument on the command line still wins."),
    ("h2", "7.8 Approvers and the review period"),
    ("p", "The Permissions tab sets each section’s approver (Any admin, or one named user with Write — see 5.4) "
          "and the review period in months that decides when content is listed on Audit (4.9)."),
    ("fig", "21-permissions.png", "The Permissions tab."),

    ("h1", "8. Security"),
    ("b", ["On-premises only. No cloud service is called at runtime, and all front-end libraries are served from the "
           "app itself.",
           "Passwords are stored as PBKDF2-SHA256 hashes with a per-user salt — never in plain text.",
           "All rich text is sanitised on the server before it is saved, which is what stops stored cross-site "
           "scripting.",
           "Sessions expire after 1 hour of inactivity, or 14 days when the user opts in on their own machine.",
           "Changes are reviewed by the section’s approver before they go live (except an admin’s or the "
           "approver’s own), and every change is written to the activity log.",
           "The JSON API is off until enabled, key-protected, rate-limited, read-only unless write is turned on, and "
           "audited."]),

    ("h1", "9. Data, backup and configuration"),
    ("h2", "9.1 Where the data lives"),
    ("b", ["App_Data/kb.db — the whole database, one SQLite file.",
           "App_Data/uploads/ — every uploaded image, video and attachment.",
           "A backup zip of those two is a complete copy of the knowledge base."]),
    ("h2", "9.2 Key settings"),
    ("p", "Site-specific settings belong in appsettings.Production.json or environment variables — never in "
          "appsettings.json, which each update overwrites."),
    ("table",
     ["Setting", "What it does"],
     [["AppInfo:Version", "The version shown in the footer, and on the cover of these documents."],
      ["Auth:Mode", "Local (username/password), Windows (AD) or Open (no login — local development only)."],
      ["Auth:SeedPassword", "The temporary password given to seeded, added and reset accounts."],
      ["Email / SMTP", "Held in the database and edited on Account & settings → Integrations, not in config."],
      ["Approvers, review period", "Held in the database and edited on Account & settings → Permissions."],
      ["Update path", "Where update.ps1 looks for a new package. Held in the database, edited on Account & "
                      "settings, and mirrored to App_Data/update-path.txt for the script to read."]]),
    ("h2", "9.3 Upgrades"),
    ("p", "Database changes are additive and applied automatically when the app starts, so an update is: take a "
          "backup, stop the site, replace the files (keeping App_Data), start it again. The Update card (7.6) "
          "does all of that from the browser, with an automatic rollback; update.ps1 on the server still works."),

    ("h1", "10. Running and deploying"),
    ("p", "The app is published as a self-contained win-x64 build and runs on IIS at https://kb.example.com, so the "
          "server needs no .NET install. The deploy/ folder holds the scripts: build-package.ps1 makes the zip, "
          "install.ps1 sets up the app pool, site, bindings and certificate, update.ps1 redeploys while "
          "preserving App_Data, and register-helper.ps1 schedules update-helper.ps1, which carries out updates "
          "requested from the Update card. A release is cut by pushing a vX.Y tag, which builds the package and attaches it to "
          "the GitHub release."),
    ("p", "To run it locally: dotnet run --urls http://localhost:5099"),

    ("h1", "11. What changed since 2.1"),
    ("h2", "2.4 – 2.9.4"),
    ("b", ["2.4: required fields are flagged in the browser before saving; a project's edit list also covers its "
           "attachments and links.",
           "2.5 – 2.6: Solutions and Scripts open with the most common issues first (Tickets resolved).",
           "2.7: the Projects list filters by owner. 2.8: a signed-in visitor skips the sign-in page.",
           "2.9: Update installs a new version from Account & settings, with an automatic rollback; Queue entries "
           "can be pinned, and a long entry shows its Heading 2 sections as tabs.",
           "2.9.1: the theme follows the computer's light/dark setting until the user picks one.",
           "2.9.2: Update, Roll back and Restore run in one progress window that lists every step.",
           "2.9.3: the update helper checks the site through its real IIS bindings.",
           "2.9.4: Restore from the browser works on IIS again (2.9 – 2.9.3 answered 404), and content restored "
           "straight on the server is indexed for search by meaning at the next start.",
           "2.9.5: Approvals shows each field by its form name with rich text formatted, not raw HTML; a Queue "
           "entry's page shows only its body, which carries the template and the approval chain.",
           "2.9.6: an item saved without a picture gets its category banner straight away (no restart), and "
           "each Queue team — Service Desk, Infra, Internal Applications, Allocation — has its own banner."]),
    ("h2", "2.2 – 2.3"),
    ("p", "Versions 2.2 and 2.3 are fixes found by two full scenario test runs; nothing was removed."),
    ("b", ["Access: the Menu lists only what you can open, and each user lands on their own home after sign-in "
           "— a newcomer or mentor without Read goes straight to the Newcomer pages instead of Access denied.",
           "Accounts: changing someone’s rights or resetting their password signs them out at once; passwords need "
           "8 characters; a deleted user’s session stops working.",
           "Approvals: deleting an item closes its waiting changes and tells the authors; bells name the kind of "
           "change (a note, a link, a file); a superseded change is reported; an approver who loses Read or Write "
           "hands their sections back to Any admin.",
           "Lists: bullets, numbers and checklists look the same on the page, in the editor and in Word, and each "
           "numbered list starts again at 1.",
           "Import: Create saves straight after an import; Word code blocks and callouts come back as such.",
           "Attachments: an over-limit file is refused before it uploads; Backup & restore is admins only.",
           "API: keys are stored hashed; deletes take links, files and notes with them; PUT leaves out-of-body "
           "fields alone; bad input answers 400 rather than 500; rate-limited calls say when to retry.",
           "Dark mode: readable editor, toolbar, tables, links and form help."]),
]


# --------------------------------------------------------------------------- entry point

TARGETS = {
    "manual": (
        REPO / "docs" / "user-manual" / "IT-Knowledge-Base-User-Manual.docx",
        "IT Knowledge Base", "User Manual",
        "The team's single place for platforms, fixes, scripts, tasks and reports, ownership and onboarding.",
        MANUAL,
    ),
    "documentation": (
        REPO / "docs" / "documentation" / "IT-Knowledge-Base-Documentation.docx",
        "IT Knowledge Base", "Features & Administration",
        "Internal IT team — on-premises knowledge base.",
        DOCUMENTATION,
    ),
}

if __name__ == "__main__":
    wanted = sys.argv[1:] or list(TARGETS)
    for name in wanted:
        if name not in TARGETS:
            raise SystemExit(f"unknown target {name!r}; choose from {', '.join(TARGETS)}")
        build(*TARGETS[name])

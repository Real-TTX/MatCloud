# Office in MatCloud, and files from the Drive opened in their app

Status: **agreed by the owner 13.12.2026 (D1–D7 as proposed).** Phase 1 (MatCloud.Modules 1.3.0) and phase 2 (view from the Drive) are live since 13.12.2026; phase 3 (edit, save, new files, shared drives) is live since 13.12.2026; phase 4 (Access databases) is live since 24.12.2026 (MatCloud 0.1.230, section 5).

The owner (13.12.2026): the office apps go into MatCloud; a file opened in the Drive opens in its cloud app (pptx, xlsx, sqlite …);
later a local Drive installation connects a NAS and shares that connection with MatCloud, so the NAS at home is reachable through MatCloud.

Rules this concept keeps: MatDesign `docs/PRODUCT-MODULES.md` (the core product delivers its module, section 1a's six rules),
[MODULES.md](MODULES.md), Matthix.Apps `docs/NAMING.md` and `docs/CONNECTIONS.md` (Verbindungen, Server, MatCloud, NAS, Trennen),
Models + business layer + frontend (no SQL in a page).

---

## 1. What exists today

| Piece | Where | What it gives us | What it lacks |
| --- | --- | --- | --- |
| **MatOffice** (web-first office) | `Real-TTX/MatOffice` dev | Browser editors Docs/Sheets/Slides/Base (plain JS modules, one frame `wwwroot/js/editor/frame.js`), autosave, conflict choice on 409, offline queue, versions. Provides **`office.edit`**: a host posts `{fileId, fileName, contentUrl, accessToken, canWrite, user, returnUrl}` to `/api/provides/office.edit/sessions`, the editor opens at `/h/{token}`, reads the file from `contentUrl`, writes it back with `If-Match` (412 = changed at the host). | Stores its own documents as JSON in Postgres. Formats: docx, xlsx (ClosedXML, charts not written), csv/tsv, pptx (own reader/writer). **No ODF, no accdb/mdb/sqlite.** No real-time co-editing, no locks. Not a MatCloud module. |
| **ThixOffice engines** | `Real-TTX/ThixOffice` dev, `src/*.Core`, `ThixData.Access` | UI-free `net10.0`: ThixWrite.Core docx/odt, ThixCalc.Core xlsx/ods/csv with formula engine, ThixShow.Core pptx/odp, ThixData.Core (SQLite working copy; accdb/mdb through the pure-C# ThixData.Access; sqlite; Access SQL translated). Runs in a Linux container (Skia only for PDF export in `ThixOffice.Text.Skia`). | No web editors. Not published as packages. |
| **ThixContacts module** (the model) | ThixOffice `src/ThixContacts.Web` + `src/ThixContacts.CloudModule`, `ThixContactsModuleVersion` 1.0.4 | The pattern: product RCL with its own seam `IContactsHost`, thin adapter on `MatCloud.Modules`, own CI that packs on a version bump. | – |
| **ThixPdf** | `Real-TTX/ThixPdf` | Desktop app, engine `ThixPdf.Pdf` (PDFium, PDFsharp 6.2.4, Skia), Drive guest `pdf`. | No web side, no MatPdf. |
| **MatShape** | `Real-TTX/MatShape` | 3D CAD in the browser (STEP/STL/3MF …). | No Drive link. Not part of this concept; it can register handlers later the same way (section 3). |
| **`MatCloud.Modules` 1.2.0** | `src/MatCloud.Modules` | `ICloudModule`, `Actor` (`GuestOf`, `MayRead`), `IModuleFiles`, `IModuleShell`, `GuestApps`/`ReadingGuestApps`. | **No file-type handlers, no way for one module to hand a file to another.** |
| **Drive** (MatDrive.Web + MatDrive.CloudModule, PR #8) | MatDrive `feature/cloud-module` | `FileTypes.PreviewOf` (image/video/audio/pdf/text in the browser), text editor `/drive/edit/{id}`, `/api/v1/drive` with ETag = version id and `If-Match`, a version per save (same person within 10 min = one version). "Open in MatOffice" through the seam `IOfficeBindings` (standalone: MatPlatform binding `office.edit`, formats fetched from the editor). | In MatCloud the adapter registers no `IOfficeBindings`: **office is off**. No locks in the API (WebDAV locks only). Storage locations (SMB/SFTP/FTP/WebDAV) exist but are off in MatCloud. MatCloud's old `DriveOpeners` stub was deliberately not ported. |
| **Desktop guests** | ThixOffice Write/Calc/Show, ThixPdf, ThixSync | Open/save Drive files by id with `If-Match`, working copy + `drive.json` sidecar. | – |
| **Matgate agent** | `Real-TTX/MatGate` | Outbound `wss` attach, `AgentWire` request/response frames, `TunnelPlugin` (`tcp.open` to an allow-list), pairing by permit. | – |

**The finding that shapes the concept:** the browser editors exist once, in MatOffice, and MatOffice already speaks exactly the
"open a host's file, save it back with If-Match" flow that the Drive needs. The good format code exists once too, in ThixOffice's engines.
Nothing should be written a third time.

---

## 2. Who delivers which module

| MatCloud module | App id | Core product (delivers it) | Packages | Opens |
| --- | --- | --- | --- | --- |
| **Office** (menu: Texte, Tabellen, Präsentationen, Datenbanken – names see D2) | `office` | **MatOffice** (web-first, NAMING.md) | `MatOffice.Web` + `MatOffice.CloudModule`, `MatOfficeModuleVersion` | docx, doc*, odt, rtf*, md, html · xlsx, xls*, ods, csv, tsv · pptx, odp · accdb, mdb, sqlite/db (phase 4) |
| **Drive** | `drive` | MatDrive (PR #8) | as today | its own previews (image, video, audio, pdf, text) and the text editor |
| **Pdf** (later, D4) | `pdf` stays the desktop id; module id open | ThixPdf (no web-first product exists) | `ThixPdf.Web` + `ThixPdf.CloudModule` after ThixContacts' pattern | pdf: annotate, fill in, sign |

\* read only (import), saved as the modern format on "Als … speichern".

- **One module, not four.** MatOffice is one product with one frame for its four editors; four modules would copy the frame, the session
  handling and the settings four times. The menu shows the four editors as entries of one module.
- **The module id is `office`, not `write`/`calc`/`show`.** Those ids are the desktop apps' device ids (Drive guests); a device token is one
  app (CONTRACT.md), so a module may not take them over.
- **Inside MatCloud the Drive is the library.** The Office module has no document list, no shares, no trash of its own in MatCloud: the adapter
  switches those pages off (as the Drive adapter switches its storage locations off). It keeps only what an open file needs: sessions, the
  draft of an unsaved change, settings, in its own schema `office`. Standalone MatOffice keeps its library unchanged (rule 6).
- **One format code: MatOffice takes ThixOffice's engines.** ThixOffice publishes `ThixOffice.Formats` (ThixWrite.Core, ThixCalc.Core,
  ThixShow.Core, ThixOffice.Text, ThixOffice.Charts; later ThixData.Core + ThixData.Access) as packages, like the domain packages. MatOffice's
  `IKindHandler` import/export calls them instead of ClosedXML and its own PptxReader. That brings ODF and Access and keeps charts in xlsx.
  This is a step of its own (phase 2b); phase 2 starts on MatOffice's converters and guards fidelity (section 4.3).

---

## 3. The contract: file handlers and file access (`MatCloud.Modules` 1.3, additive only)

Rule 4 forbids anything Drive- or Office-specific in the contract, and rule 3 forbids one module referencing another. So the contract gets two
**general** ideas: a module may *offer* files (a file source) and a module may *open* files (a file handler). The host joins them.
Everything is new members with defaults; no existing signature changes (binary compatibility, package validation against 1.2.0).

**Built in 1.3.0** (13.12.2026, `src/MatCloud.Modules/Files.cs`, host `src/MatCloud.Core/Modules/CloudFiles.cs`, tests `CloudFilesTests`):

```csharp
public sealed record CloudFileRef(string Source, string Id);        // Source = app id of the offering module ("drive"); Id is the source's own
public sealed record CloudFileInfo(CloudFileRef Ref, string Name, long Size, string ETag, bool CanWrite, string? Place = null, string? PlaceUrl = null);
[Flags] public enum FileAction { View = 1, Edit = 2, Create = 4 }
public sealed record FileHandler(string Id /* "office.text" */, string Label, IReadOnlyList<string> Extensions /* "docx" */, FileAction Actions,
    string OpenPath /* "/Office/Open" */, string? Icon = null, int Rank = 0, string? NewLabel = null, string? NewExtension = null);

public interface ICloudModule                                         // new defaults only
{
    IReadOnlyList<FileHandler> FileHandlers => [];
    ICloudFileSource? FileSource(IServiceProvider services) => null;  // a module that offers files (the Drive)
}

public interface ICloudFileSource                                     // the offering module; only the host calls it
{
    Task<CloudFileInfo?> InfoAsync(Actor actor, string id, CancellationToken ct);
    Task<Stream?> OpenReadAsync(Actor actor, string id, CancellationToken ct);
    Task<CloudFileSave> SaveAsync(Actor actor, string id, Stream content, string ifMatch, string app, CancellationToken ct);
    Task<CloudFileSave> CreateAsync(Actor actor, string placeId, string name, Stream content, string app, CancellationToken ct);  // into a folder / next to a file
}

public sealed record CloudFileSave(CloudFileInfo? Saved, CloudFileInfo? Current = null, string? Error = null, bool NotFound = false);
//  Success(saved) · Changed(current) = conflict · Fail(message) · Missing()

public interface ICloudFiles                                          // host service (scoped), browser only
{
    Task<IReadOnlyList<FileHandler>> HandlersForAsync(string fileName, FileAction action = FileAction.View, CancellationToken ct = default);
    Task<IReadOnlyList<FileHandler>> CreatorsAsync(CancellationToken ct = default);
    Task<string?> OpenUrlAsync(Actor actor, CloudFileRef file, string fileName, string? handlerId = null, CancellationToken ct = default);
    CloudFileRef? Resolve(string? token, Actor actor, string app);
    Task<CloudFileInfo?> InfoAsync(Actor actor, CloudFileRef file, CancellationToken ct = default);
    Task<Stream?> OpenReadAsync(Actor actor, CloudFileRef file, CancellationToken ct = default);
    Task<CloudFileSave> SaveAsync(Actor actor, CloudFileRef file, Stream content, string ifMatch, string app, CancellationToken ct = default);
    Task<CloudFileSave> CreateAsync(Actor actor, CloudFileRef nextTo, string name, Stream content, string app, CancellationToken ct = default);
}
```

- The start refuses a handler that is not well-formed: id `<app>.<name>`, a label, extensions lower case without the dot, `View` at least,
  `OpenPath` under the module's `Home` without a query, `Create` only with `NewLabel` and a `NewExtension` among the extensions; no id twice.
- Later NAS files (section 6) come through the Drive as their source: `CloudFileRef("drive", "<the Drive's id of a shared NAS file>")`.

- The **host** checks every call: the actor must be the person in the browser, the source module checks its own rights again (the Drive's
  `DriveAccess`). The token in `?file=` is DataProtection-signed, bound to the person and the file, 12 h, never a bare id in a URL.
- `SaveAsync` returns the Drive's existing outcomes: success with the new ETag, **conflict** (the ETag moved; carries the current info), quota,
  missing, not allowed. The saving app is recorded in the Drive version as `office` (like `write` from the desktop).
- **The Drive** implements `ICloudFileSource` in `MatDrive.CloudModule` over its business layer, and asks `ICloudFiles.HandlersForAsync(name)` to
  build its click and its "Öffnen in" menu. Standalone MatDrive keeps `IOfficeBindings` (`office.edit`): the product sees one seam
  `IFileOpeners` with two implementations (MatPlatform binding standalone, `ICloudFiles` in the adapter).
- **MatOffice** gets one seam `IOfficeFiles` in `MatOffice.Web` (read, save with If-Match, save as new, info). Standalone it is today's
  `office.edit` host client (`contentUrl` + token); in MatCloud the adapter implements it on `ICloudFiles`. The editor JS does not change:
  it already saves "to a host".
- A precedence rule decides the click when two modules open the same extension: highest `Rank`; ties → the Drive's preview. The owner can
  later get a per-person "Standard-App" setting; not in the first step.
- MatShape, ThixPdf, MatPhoto … can register handlers later without any change to the Drive or to MatCloud.

---

## 4. Opening, editing, saving

### 4.1 Flow

1. Drive list: a click on `Bericht.docx` → the Drive asks `ICloudFiles.HandlersForAsync("Bericht.docx")` → default handler `office.text` →
   `ICloudFiles.OpenUrlAsync(drive:<id>)` → `/Office/Open?file=<token>`. The context menu shows **Öffnen in › Texte / Herunterladen / Vorschau**.
2. `/Office/Open` resolves the token, reads `InfoAsync` + `OpenReadAsync`, converts (engine), opens the editor in the **MatCloud shell**
   (`IModuleShell.Layout`, crumbs: Drive › folder › file), read-only if `CanWrite` is false or the format is import-only.
3. Editing: autosave as today (about 1.2 s after a change) into the module's **draft** (schema `office`), not into the Drive.
4. **Saving to the Drive**: on "Speichern", on leaving the page, and at most every 60 s while changed: convert → `SaveAsync(file, etag)`.
   The Drive merges saves of the same person within 10 minutes into one version, so autosave does not flood the version list.
5. Closing: the draft is deleted once its last state is in the Drive. A draft that never reached the Drive (tab closed offline) is offered
   on the next open: "Ungespeicherte Änderungen von 14:02 übernehmen?"

### 4.2 Conflicts, locks, versions, editing together

- **Conflicts:** If-Match with the Drive's ETag, as the desktop guests do today. A conflict shows MatOffice's existing choice, worded for a
  file: **"Neu laden"** (drop mine), **"Als Kopie speichern"** (`CreateAsync` next to the file, "Bericht (Konflikt 14.02).docx" next to it),
  **"Überschreiben"** (only with a second question). Never a silent overwrite.
- **Locks: none in the first steps.** The Drive API has none and the desktop apps take none. Instead a **soft notice**: the module tells
  the Drive through `ICloudFileSource` nothing new; it keeps its own list of open sessions per file and shows "Auch geöffnet von Anna (Browser)"
  when a second person opens it. A real lock across desktop and web would need a lock in the Drive contract (`/api/v1/drive/items/{id}/lock`)
  and in every desktop guest – only if the owner wants it (D5).
- **Versions:** the Drive's (`/api/v1/drive/items/{id}/versions`); the editor's "Versionen" opens the Drive's version page, it does not keep a
  second history. Restoring is the Drive's.
- **Editing together:** MatOffice has none (polling every 20 s only for its own documents). Not part of this concept; a second person gets
  the notice above and the conflict choice.

### 4.3 Fidelity: never destroy a file

A converter that cannot write a file back losslessly must not save over it. Every handler reports per opened file:
`full` (edit and save in place), `lossy` (edit, but saving in place asks "Einige Inhalte (Diagramme, Makros) gehen verloren – als Kopie
speichern?"), `view` (read only, "Als Kopie bearbeiten"). Before ThixOffice's engines are in (phase 2b) xlsx with charts, docx with tracked
changes, pptx with media are `lossy`. Tests: a round trip of a corpus (ThixOffice's test files) must give the same bytes or the same model.

### 4.4 New files

`FileAction.Create`: the Drive's "Neu" menu lists "Neues Dokument / Neue Tabelle / Neue Präsentation" from the handlers' `NewLabel`;
`ICloudFiles` creates an empty file in the current folder through the source and opens it.

---

## 5. Order: first view, then edit

| Phase | What | Repos | Done when |
| --- | --- | --- | --- |
| **1 Contract** | `MatCloud.Modules` 1.3: `FileHandler`, `ICloudFileSource`, `ICloudFiles`, host implementation, package validation against 1.2.0, tests (routing, signed tokens, rights, rank) | MatCloud | ✅ 1.3 published, **live 13.12.2026** (0.1.151) |
| **2 View** | MatOffice.Web split (RCL + `IOfficeFiles` + `IOfficeHost`, after ThixContacts), `MatOffice.CloudModule` with handlers `View` only; Drive implements `ICloudFileSource` and builds click + "Öffnen in" from `HandlersFor` | MatOffice, MatDrive | ✅ built 13.12.2026 (see "Phase 2 as built" below), on the branch `feature/office-in-drive` with PR #8 |
| **2b Engines** | `ThixOffice.Formats` packages; MatOffice's `IKindHandler`s on them; round-trip corpus | ThixOffice, MatOffice | ODF in, xlsx charts survive |
| **3 Edit** Texte, Tabellen, Präsentationen | `Edit` + `Create`, drafts, save with If-Match, conflict choice, fidelity guard, open-sessions notice | MatOffice, MatDrive | ✅ built 13.12.2026 (see "Phase 3 as built"; no server drafts, no open-sessions notice yet) |
| **4 Datenbanken** | ThixData.Core in MatOffice Base: accdb/mdb/sqlite open in a SQLite working copy per session, saved back whole with If-Match; big files (> 200 MB) view only | ThixOffice, MatOffice | accdb from the Drive: view, edit a row, save, Jackcess check as in ThixData – ✅ built 24.12.2026 without a working copy per session and without sqlite (see "Phase 4 as built") |
| **5 Pdf** (D4) | Drive's pdf preview stays; annotate/fill/sign as `ThixPdf.Web` module | ThixPdf | – |
| **6 Later** | lock in the Drive contract (D5), "Standard-App" per person, NAS (section 6) | – | – |

### Phase 2 as built (13.12.2026)

- **MatCloud.Modules 1.4.0**: `ICloudModule.EditorPages` – only those pages answer with the editor policy (inline styles, fonts as `data:`, never an inline script).
  Contract 1.31.0: the app id `office`. MatCloud runs with ICU (`InvariantGlobalization` false): the modules set the UI culture "de", which invariant
  globalization refused (every page of the Drive module answered 500 – that was already the case on PR #8's branch).
- **MatOffice** (dev): MatUi from the package (0.18.1 instead of the copy of 0.13.1); `MatOffice.Web` = formats, texts, editors, `_LayoutEditor` behind
  `IOfficeShell`, a host's file to read behind `IOfficeFiles` (`/Office/Open?file=`, `/live/office/files/{token}`); `MatOffice.CloudModule` 1.0.1 with the
  handlers Texte (docx), Tabellen (xlsx, csv, tsv), Präsentationen (pptx). The pages are in `Pages/OfficeHost`: page paths are one namespace in a host and
  MatDrive.Web has `Pages/Office`.
- **MatDrive** (dev, MatDrive.Module 1.2.0): `DriveModule.FileSource` over `AppItems` (the person's own drive), the seam `IFileOpeners` – the list, the preview
  and the menu offer "In Texte öffnen", a click on a Word, Excel or PowerPoint file opens it there (`/drive/open/{id}` → MatCloud's signed address).
- Shared drives came with phase 3 (below).

| The Drive | Texte | Tabellen | Präsentationen (dark) |
| --- | --- | --- | --- |
| ![](images/office-drive-list.png) | ![](images/office-texte.png) | ![](images/office-tabellen.png) | ![](images/office-praesentationen-dark.png) |

### Phase 3 as built (13.12.2026)

- **Save** (MatOffice.Module 1.1.0): the editor saves about 1.2 s after a change, as for MatOffice's own documents, straight into the Drive
  (`PUT /live/office/files/{token}` → `IOfficeFiles.SaveAsync` → `ICloudFiles.SaveAsync` with the ETag the editor started from). The Drive keeps the saves
  of one person from the module within 10 minutes as one version (source "MatOffice" in the list of versions), so autosave does not flood the history.
- **Conflict**: a file saved elsewhere meanwhile (a desktop app, another person, another tab) answers 412; the editor asks: **Neuen Stand öffnen**,
  **Als Kopie speichern** ("Bericht (Kopie).docx" next to it, the editor goes on there) or **Überschreiben** (a second question; the other state stays in the
  versions). Never a silent overwrite.
- **Fidelity guard** (`OfficeFidelity`): a docx/xlsx/pptx with charts, SmartArt, embedded objects, video or audio, macros, pivot tables, links to other
  workbooks or tracked changes opens **read-only** with a notice and **Als Kopie bearbeiten** (an editable copy of what the editor shows). Pictures, comments,
  footnotes, headers and footers are read and written by MatOffice's formats and need no guard.
- **New files**: the Drive's "Neu" lists **Neues Dokument / Neue Tabelle / Neue Präsentation** (the handlers' `NewLabel`); the Drive makes an empty file with a
  free name and opens it; the editor writes a blank file of the type at once.
- **Shared drives** (MatDrive.Module 1.3.0): the source runs on MatDrive's own rights (`DriveAccess`): My Drive, the shared drives the person is a member of
  and what was shared with them; a viewer reads, an editor saves. The ETag is the checksum of the current version.
- **Not built (deviations from 4.1/4.2)**: no draft on the server – the working copy is the editor's and, while the network is gone, the browser's
  (`localStorage`, sent when it is back); a tab closed offline keeps its changes on that device only. No "Auch geöffnet von …" notice yet. Both can come
  with a table of the module if they are missed.

| Konflikt | Mit Diagramm (dunkel) | Neu | Handy |
| --- | --- | --- | --- |
| ![](images/office-p3-conflict.png) | ![](images/office-p3-readonly-dark.png) | ![](images/office-p3-new.png) | ![](images/office-p3-phone.png) |

### Phase 4 as built (live since 24.12.2026)

- **Access files** (accdb, mdb) open in MatOffice's Base from the Drive and are saved into the same file: MatOffice.Module 1.3.2 with ThixData.Engine 1.1.0
  (`DataSession.ApplyRows`), handler `office.database` ("Datenbanken", "Neue Datenbank"), the filter "Datenbanken" and "Leere Datenbank" on `/Office`.
- **No working copy per session** (the plan above): the content carries which table, field, query and row of the file it is (`source`). A save reads the file again, compares,
  writes only the differences with If-Match and reads the result back; nothing is kept on the server between two saves (MatOffice docs/EDITORS.md, "Access files").
- **Kept, not shown:** forms, reports, macros, modules, hidden tables. **Shown, not changeable:** rich text, GUIDs, OLE objects, attachments, numbers beyond 2^53.
- **Conflict:** the new state or a copy; an Access file is never overwritten with another version. A copy is made from the file itself; only when its rows changed meanwhile is
  it a new file, and then it says what it lacks.
- **Limits:** 60 MB per file, 200,000 records, Access 97 read only, no password-protected files. **Not built:** SQLite files (triggers, SQLite's own SQL).
- **ThixData** (desktop) signs in as the app `data` (contract 1.43.0, on `main` 1.44.0), a guest of the Drive (MatDrive.Module 1.10.3): opens and saves databases in the Drive like ThixWrite.
  Release it only after a MatCloud with 1.43.0 is live: an older one does not know the app.

### The start page /Office (15.12.2026)

- **MatCloud.Modules 1.6.0**: `ICloudFiles.FilesAsync(actor, CloudFileQuery(extensions, search, limit))` – the person's files of some extensions from every
  source whose app is on, opened or changed last first (`CloudFileEntry.LastUsed`), at most 100 – and `HomeAsync(actor)` – `CloudFilePlace`, where a new file
  goes (the top of My Drive). Both default members of `ICloudFileSource` too (empty / null), so older modules keep working.
- **MatDrive.Module 1.6.0** answers them over MatDrive's rights (`NodeService.Visible`: My Drive, shared drives, shared with the person; not the trash), with
  where each file is; the place id `my` is the top of My Drive, and a new file there makes the person and their drive when they never came to the Drive.
- **MatOffice.Module 1.2.0**: `/Office` is a start page – **Neu beginnen** (a blank document, table and presentation and one template of each, written as a
  real docx/xlsx/pptx into My Drive and opened in its editor), **Zuletzt verwendet** (the Word, Excel, CSV and PowerPoint files used last, each opening in
  `/Office/Open`), a search and a filter per app (also in the menu). Its look comes with the module (`ICloudModule.Stylesheets`).

| Hell | Dunkel | Handy | Handy dunkel |
| --- | --- | --- | --- |
| ![](images/office-home-light.png) | ![](images/office-home-dark.png) | ![](images/office-home-phone-light.png) | ![](images/office-home-phone-dark.png) |

Each phase on `dev` with tests and screenshots; MatCloud takes a module only by version; main and live only with the owner's yes, backup of
server1 before every rollout. Matthix.Apps catalogue: `office` as a new MatCloud app id and the new connection Drive → Office after phase 2.

---

## 6. Later: the local NAS through MatCloud

*Concept only, nothing is built.*

**Goal:** at home a **local MatDrive** (Docker on a home server or the NAS itself) already reaches the NAS: storage locations with SMB/SFTP/WebDAV
exist (`StorageLocation`, `SmbProvider`, admin-managed). The owner shares one such **Verbindung** with MatCloud and sees it in MatCloud's Drive as
"NAS (Zuhause)", opens files there in Office like Drive files.

### 6.1 Shape: a relay at file level, not a network tunnel

- The local MatDrive connects **outbound** to MatCloud over `wss` (no open port at home, no VPN, no port forwarding), like Matgate's agent
  (`AgentWire`: header + payload frames, request/response by id). MatCloud gets a small **relay** in the Drive module, not a general tunnel.
- The relay speaks **file operations** only: `list`, `info`, `read` (ranges, chunks), `write` (If-Match on an ETag = size + mtime + hash where
  known), `create`, `rename`, `move`, `trash`. The local MatDrive executes them on its `ILocationProvider`, inside the shared path.
- **Not** Matgate's `TunnelPlugin` (`tcp.open` to the NAS's SMB port): MatCloud would hold the NAS password and speak SMB to the home
  network; a fault in MatCloud would reach every share. At file level the NAS password never leaves home and MatCloud can only do what the
  local side allows.
- In MatCloud it is just another file source: `CloudFileRef("drive", <the Drive's id of the shared NAS file>)`. Office opens NAS files through the same
  `ICloudFiles` as Drive files (section 3) – the Drive stays the one source; the relay is its business.

### 6.2 Sharing per connection

- In the local MatDrive, at the storage location: **"Für MatCloud freigeben"** → "Anmelden im Browser" with a code (LOGIN.md; the same device
  pairing as the desktop apps) → MatCloud issues a token for app `drive-relay` (new id) bound to this one connection.
- Per share: **path** (whole share or one folder), **read only / read and write**, **who** in MatCloud may see it: by default only the account
  that paired; more accounts only by name, chosen in MatCloud by that account.
- **Trennen** on either side revokes the token; the data on the NAS stays. MatCloud lists the share under **Verbindungen** with its state
  (verbunden / nicht erreichbar seit …).

### 6.3 Rights and security

- Two checks: MatCloud checks the person and the share; the local MatDrive checks the share's path and mode again for every operation (never
  trusts MatCloud for `..`, symlinks or a path outside the share).
- Transport TLS to MatCloud. MatCloud sees file contents in transit (it is the owner's cloud); end-to-end encryption is out of scope.
- Limits: size per operation, rate per connection, a time-out per request, a kill switch per share on the local side; an audit log on both
  sides (who, which file, when).
- No caching in MatCloud in the first step: a NAS that is offline shows "nicht erreichbar", files are not copied into the cloud.
- Updates of the local MatDrive come as today; the relay protocol carries a version, MatCloud refuses an older major.

### 6.4 Open for this chapter

- Is the relay side the local **MatDrive** (server, Docker) only, or also a desktop app (ThixSync has SMB/NAS providers and mounts)? The
  concept starts with MatDrive because it already has admin-managed locations and runs all day.
- Thumbnails and search over the relay: later, only on request.

---

## 7. Decisions for the owner

| # | Question | Proposal |
| --- | --- | --- |
| D1 | Core product of the Office module | **MatOffice** (web-first, editors and `office.edit` exist); ThixOffice supplies the format engines as packages |
| D2 | Names in MatCloud's menu | MatOffice's sub-apps are Docs/Sheets/Slides/Base, ThixOffice's are Write/Calc/Show/Data. Proposal: one menu "Office" with **Texte, Tabellen, Präsentationen, Datenbanken** in German; or align MatOffice's names with Write/Calc/Show/Data |
| D3 | Module id | `office` (the desktop ids `write`/`calc`/`show` stay device ids) |
| D4 | Pdf beyond the Drive's preview | later, as `ThixPdf.Web` module |
| D5 | Locks | none; notice "auch geöffnet von …" + If-Match conflicts; a real lock only on request |
| D6 | MatOffice's own library in MatCloud | off; the Drive is the library |
| D7 | NAS relay | file-level relay in the local MatDrive, not an SMB tunnel; built after phases 1–4 |

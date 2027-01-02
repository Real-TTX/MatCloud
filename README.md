<div align="center">

<img src="branding/png/matcloud-256.png" width="96" alt="MatCloud" />

# MatCloud

**The cloud of the Thix apps – your clipboard, notes, calendars, files and settings the same on every PC and Mac.**

Self-hosted, one container plus PostgreSQL. Every Thix app signs its devices in here; apps with a module get their own pages in the browser
(ThixClip: the clipboard history, ThixNote: the notes, ThixCalendar: the calendars, MatDrive: the files – where ThixWrite, ThixCalc and ThixShow open
and save their documents –, MatDo: the tasks, MatOffice, TapSale, MatFamily, MatStudy, MatHealth), every other app keeps its data in the general sync. An app of the Mat family: sign-in through MatIdentity,
installed and connected by Mattiverse – or on its own with `docker compose up`.

</div>

![The overview: a greeting, a large tile per app in its colour, the bar of what is kept, the computers](docs/images/overview.png)

---

## What it does

| Area | What you get |
|---|---|
| **Devices per app** | Every Thix app on every computer is a device of your account; it reads and writes only its own data. Remove one and it stops at once. |
| **Sign-in in the browser** | The app shows a code and opens MatCloud; you confirm the code – also with an account of MatIdentity. Or sign in with user name and password. |
| **ThixClip** (module) | The clipboard history of all your computers: texts, links and pictures with their recognised text, searchable, live, favourites and pinned entries, "Verlauf löschen" like a browser, retention per account. |
| **MatNote** (module) | The notes of all your computers in the browser, as cards: folders, search, Markdown drawn as a page, write, rename, move, delete – every device of ThixNote sees it at once. A real Markdown editor: toolbar and keys (Strg+B, Strg+K …), lists that continue themselves, a preview beside the text, Strg+S, a warning before unsaved text is left. Protected notes are opened and saved only in your browser with their password; the server never sees their text. |
| **ThixCalendar** (module) | The calendars of all your computers in the browser: week and month, the events as a list, new events and changes (they reach ThixCalendar at once). Accounts of Microsoft 365 / Outlook.com, Google and ICS addresses can run **over MatCloud**: MatCloud keeps the sign-in (protected) and syncs on the server, also while no computer runs – the computers then need no sign-in of their own. Per account and as a default for new ones; connect Microsoft in the browser with a code, Google with the web client the administrator enters, or hand the sign-in over from ThixCalendar. |
| **MatDrive** (module) | Your files in the cloud: folders, upload (also by drag and drop, large files in pieces with progress), download, rename, move, copy, stars, recent, a trash for 30 days, every saved state as a version (restore or download one), a quota per account. **ThixWrite, ThixCalc, ThixShow and ThixPdf** open and save their documents (.docx, .xlsx, .pptx, .odt, .pdf …) here directly: a save on a state somebody else changed meanwhile is refused, the app offers "Überschreiben" or "Als Kopie speichern". The same content is stored once. |
| **ThixContacts** (module) | Your contacts in the browser, the same as in ThixContacts on every computer: a list with search, favourites, groups and categories, sorted by first name, last name or company, letters to jump; a contact with several e-mail addresses, numbers, addresses and web addresses, birthday, notes and a picture (tabs Allgemein, Details, Notizen); contact groups; duplicates found and merged field by field; import of vCard (2.1, 3.0, 4.0 – Outlook, Apple, Google) and CSV (columns matched to fields), export as vCard or CSV. **ThixMail** reads and writes the contacts and the calendar of its account, **ThixCalendar** reads the contacts – nothing else gets at them. |
| **MatDo** (module) | Your tasks in the browser, the same list as MatDo on your PC, Mac and iPhone (the cloud list of the app `do`): **Eingang**, **Heute** (with the overdue ones, all onto today with one button), **Demnächst** (the next 14 days, a quick add for each day), projects with sections and sub-tasks, labels, a search and **Erledigt** (every check-off, the newest one taken back). A project shows itself as a **list**, a **board** (a column per section, cards moved by drag and drop or the keyboard, a new column is a new section) or a **calendar** (a month or a week by the due dates, the later dates of a repeating task dimmed, a task dragged onto another day, the tasks without a date in a strip) – the view is the project's, so MatDo shows it the same on every device. The **quick add** reads one line with MatDo's own parser while you type – `Angebot schreiben morgen 9 Uhr #Arbeit /Büro @kunde p1 {freitag}` – and shows what it understood. A task page for title, description, project and section, date, time, repetition, deadline, priority, labels, sub-tasks and comments; projects (colour, favourite, archive, view) and labels with their own forms. A change made while a device changed the same task is **merged field by field**; a repeating task checked off moves to its next date. Shown only while the app is switched on. |
| **MatOffice** (module) | Documents, spreadsheets, presentations and databases in the browser: Word, Excel, PowerPoint and Access files of MatDrive are read, edited and saved back; the start page makes new ones and shows those used last. |
| **TapSale** (module) | The till for clubs and events: products as tiles or a list, the change, deposit, receipts and reports. Sale lists are shared between accounts of this cloud; the till also starts without a network. |
| **MatFamily** (module) | The family organizer: calendar, shopping and task lists, recipes and a meal plan, a board with photos. A circle is shared by invitation between accounts of this cloud; a calendar address for other calendars, notifications in the browser. |
| **MatStudy** (module) | The planner for school and studies: timetable with alternating weeks, homework with photos, exams, grades and flashcards. What you enter is yours; groups are joined by invitation and see only what is shared with them. A calendar address for other calendars, notifications in the browser. |
| **MatHealth** (module) | The health diary for people and pets: complaints, food and what is not tolerated, cycle, medication, readings, appointments, vaccinations, an emergency pass and sheets to print for the doctor or the vet. What you enter about yourself is yours; the profile of a child or a pet is shared by invitation. |
| **Every app looks like itself** | `/Clip` is ThixClip, `/Note` is MatNote: their logo and name at the top of the menu, their colour, their favicon – and each can be installed as an app of its own. |
| **General sync** | MatTalk Desktop (optional encrypted voice profiles), ThixNote (notes), ThixCalendar, ThixTunnel, MatLauncher, ThixFred (the launcher: settings, themes, web searches, scripts, store plugins), ThixSpace (disk usage: sources and analyses), ThixSync (file sync and backup: jobs and connections; MatDrive as a source or target), MatGate (remote manager: folders, connections and credentials; passwords never leave the device), ThixPdf (signatures and stamps; its PDFs in MatDrive), ThixScribe (writing: projects, manuscripts, characters and places, timeline, think board, writing days), ThixDock (containers: connections to engines, registry accounts without their passwords, templates and stacks), KommasKorrektus (the desktop app of the editing studio: projects, documents with their versions and original files, remarks, style sheets), MatPhoto (photos: its libraries without their passwords, develop and export presets), ThixFlash (USB sticks and SD cards: its profiles with options and own files, without passwords), ThixCleaner (cleaning and maintenance: its cleaning profiles, exclusions, the cookies to keep and the summaries of the runs of every device, never a path), ThixSense (hardware monitor: its alerts, its logs with their samples when they are small, the status of every computer of the account and the sensor preferences of each computer, never a path), ThixBar (widgets for the task bar and the menu bar: its widgets with sources, look, actions and scripts, and its data sources for Home Assistant, UniFi and web services – never a token, password or API key), ThixGlide (one mouse and keyboard for several computers: its computers with the fingerprints of their keys, their arrangement and the pairings – never a private key), MatPaper (documents: its libraries in a folder, on a NAS or in MatPaper, without passwords and API keys), MatBill (invoices, quotes and expenses: its libraries without passwords or API keys, and the files of its cloud libraries – documents, PDFs, receipts – as human readable files on every device), MatDesk (remote maintenance like TeamViewer: its server accounts without their tokens, its saved connections – "My computers" with note, own name, default mode and group – and the groups of them), MatDo (tasks, the desktop sister of MatDo: its projects and lists, labels, tasks and settings, and its libraries without passwords or tokens), ThixGit (the Git client, an alternative to GitKraken: its repositories with name, remote, group and the folder on each computer, its profiles – the Git identities – and its hosting accounts, never a token), MatBiz (the business software, the desktop sister of MatBiz: its connections to MatBiz servers, never a key or a password), MatPixel (the image editor with layers: the settings of its editor and its connections; its pictures in MatDrive), MatMail (the mail client: its accounts without passwords, its signatures, templates and saved searches; mail stays on the device): their data the same everywhere – last change wins, deletions travel, nothing is missed (revisions + long poll). The cloud never reads it: protected notes stay encrypted. |
| **Mail for every app** | Every Thix app can send mail through the cloud – an invoice of MatBill with its PDF – without SMTP settings of its own: from the sender address of this cloud with the name of the company, answers to the company's address, at most 50 recipients and 20 MB, limits per account (24 hours, 30 days, its own or stopped under Benutzer), for the whole cloud and the recipients per mail. Through MatSMTP when Mattiverse connects it, else the server of Administration › Mail. Every account sees what it sent under Konto › Gesendete Mails (never the text). |
| **Apps** | Only your own apps stand in the menu and on the overview: an app is yours as soon as it keeps something of yours. Hide one you do not want to see (its data stays), or add another on **Alle Apps**, the store of this cloud. |
| **Speicher** | What each app keeps for you, its devices, and "Daten in der Cloud löschen". |
| **Administration** | Accounts, which apps this cloud serves (switch one off: its devices stop, the data stays), the public address, the Connections of the platform. Administrators never see the data of others. |
| **Mat platform** | `/api` describes MatCloud to Mattiverse (tiles, settings, actions, the launcher with quick actions, two widgets), `/api/health` for Docker and the broker. |
| **PWA** | Installable, works at 390 px, light and dark, the last pages offline. |

| | |
|---|---|
| ![Alle Apps: the store of this cloud, add what you want to use](docs/images/apps.png) | ![The overview, dark](docs/images/overview-dark.png) |
| ![The overview on a tablet](docs/images/overview-tablet.png) | ![The overview on a phone, dark](docs/images/overview-phone-dark.png) |
| ![The clipboard history of ThixClip](docs/images/clipboard.png) | ![Connecting a device: compare the code, confirm](docs/images/connect.png) |
| ![The notes of ThixNote as cards](docs/images/notes-list.png) | ![The Markdown editor: toolbar, the text and its preview side by side](docs/images/note-editor.png) |
| ![A note of ThixNote, its Markdown drawn as a page](docs/images/notes.png) | ![Administration: the apps](docs/images/admin-apps.png) |
| ![On a phone, dark](docs/images/phone-dark.png) | ![MatDrive on a phone, dark](docs/images/drive-phone-dark.png) |
| ![MatDrive: the files with the toolbar above and the actions below](docs/images/drive.png) | ![MatDrive: the versions of a document, saved by ThixWrite](docs/images/drive-versions.png) |
| ![ThixContacts: the contacts with search, filter and sort, the actions below](docs/images/contacts.png) | ![ThixContacts: a contact in its tabs Allgemein, Details, Notizen](docs/images/contacts-edit.png) |
| ![ThixContacts: the columns of a CSV file matched to fields](docs/images/contacts-import-mapping.png) | ![ThixContacts on a phone, dark](docs/images/contacts-phone-dark.png) |
| ![MatDo: Heute with the overdue tasks and the tasks of today](docs/images/do-today.png) | ![MatDo: the quick add marks what it understood and shows it as chips](docs/images/do-quickadd.png) |
| ![MatDo: a project with its sections and sub-tasks, dark](docs/images/do-project-dark.png) | ![MatDo on a phone, dark](docs/images/do-phone-dark.png) |
| ![MatDo: a project as a board, a column per section](docs/images/do-board.png) | ![MatDo: a project as a calendar, the later dates of a repeating task dimmed](docs/images/do-calendar.png) |
| ![MatDo: the week of a project's calendar, dark](docs/images/do-week-dark.png) | ![MatDo: the calendar on a phone – the month with dots, the chosen day under it](docs/images/do-calendar-phone.png) |

## Run it

| File | Stack | What | Addresses |
|---|---|---|---|
| `docker-compose.yml` | `matcloud` | Release (branch `main`), image `ghcr.io/real-ttx/matcloud:latest` | app http://localhost:4950 |
| `docker-compose.dev.yml` | `matcloud-dev` | Development (branch `dev`), image `:nightly`, plus pgAdmin | app :4950, pgAdmin :4951 |
| `docker-compose.local.yml` | `matcloud-local` | Built from this folder, plus pgAdmin, Postgres published | app :4950, pgAdmin :4951, Postgres :4952 |

```
docker compose up -d                                   # release
./scripts/redeploy.ps1                                 # local: rebuild the image and restart the local stack (-Clean also drops the volumes)
```

The first visit opens the **setup assistant**, which creates the administrator (with MatIdentity configured, the first person who signs in there is
the administrator). Then, in every Thix app: **Einstellungen › Cloud**, the address of this installation, **Im Browser anmelden**. For use over the
internet put a TLS proxy in front (Matcad, Caddy, nginx, Traefik; `X-Forwarded-*` are honoured).

### Settings (environment, all optional)

| Variable | Meaning |
|---|---|
| `MATCLOUD_DB` | the connection string of PostgreSQL (default: `Host=db;Port=5432;Database=matcloud;Username=matcloud;Password=matcloud`, fits the compose files) |
| `MATCLOUD_ADMIN_PASSWORD`, `MATCLOUD_ADMIN_USER` (default `admin`) | creates the administrator of a fresh installation (Mattiverse generates the password); without it the setup assistant does it |
| `MAT_API_KEY` | the key of `/api` (state, configure, actions, bindings) for a broker such as Mattiverse; without it only a token of MatIdentity is accepted |
| `MAT_PUBLIC_URL` | the public address (for the link of the sign-in in the browser); otherwise the setting in Administration › System, else the address of the request |
| `MATIDENTITY_AUTHORITY`, `MATIDENTITY_CLIENT_ID` (default `matcloud`), `MATIDENTITY_CLIENT_SECRET`, `MATIDENTITY_INTERNAL_URL` | sign-in through MatIdentity (OpenID Connect, back-channel logout); the local sign-in stays at `/Account/Login?local=1` |
| `MAT_FRAME_ANCESTORS` | the origins that may show MatCloud in a frame (Mattiverse) |
| `MATCLOUD_CALENDAR_GOOGLE_SECRET` | the client secret of ThixCalendar's Google desktop client (the image of GitHub has it built in): MatCloud keeps the Google sign-ins ThixCalendar hands over |
| `MATCLOUD_CALENDAR_GOOGLE_WEB_CLIENT_ID`, `MATCLOUD_CALENDAR_GOOGLE_WEB_CLIENT_SECRET` | a Google web client of this MatCloud (redirect `<address>/Calendar/Google`): Google accounts can be connected in the browser; otherwise the administrator enters it under Kalender › Einstellungen |
| `MATCLOUD_CALENDAR_WORKER` | `off` stops the calendar sync on the server (tests) |
| `MATCLOUD_BRIDGE_DOMAIN` | the domain of the bridges (`bridge.example.com`, better a domain of its own than one of MatCloud's): MatDrive and MatFile at home become reachable at `https://<name>.<domain>`; needs a wildcard DNS entry and a wildcard certificate, and a proxy that passes the host and WebSockets. **Needs MatCloud's own address** (`MAT_PUBLIC_URL` or Administration › System): until it is set there are no bridges. Empty: no bridges |
| `MATCLOUD_DRIVE_QUOTA_GB` | the space of an account in MatDrive (default 10; 0 = no limit) |
| `MATCLOUD_DRIVE_MAX_FILE_MB` | the largest file in MatDrive (default 2048) |
| `MATSMTP_HOST`, `_PORT`, `_USERNAME`, `_PASSWORD`, `_FROM`, `_TLS` | the mail of the apps goes through MatSMTP (Mattiverse sets them for `mail.smtp`); otherwise the server of Administration › Mail, else no mail |

Volumes: `web-data` (`/data`: the keys that protect the sessions, the bindings of the platform, the files of MatDrive in `/data/drive`, the pictures of ThixContacts in `/data/contacts` – back it up)
and `db-data` (the database).

## For developers

- [docs/ARCHITECTURE.md](docs/ARCHITECTURE.md) – platform, modules, accounts, data and sync
- [docs/CONTRACT.md](docs/CONTRACT.md) – the protocol for the apps (sign-in, general sync, ThixClip) and how an app copies the contract
- [docs/MODULES.md](docs/MODULES.md) – the module SDK `MatCloud.Modules` and how a product delivers its module
- [CLAUDE.md](CLAUDE.md) – build, test, conventions

```
dotnet build MatCloud.slnx
$env:MATCLOUD_TEST_DB = "Host=localhost;Port=4952;Database=postgres;Username=matcloud;Password=matcloud"   # the Postgres of the local stack
dotnet test tests/MatCloud.Tests
cd tests/e2e; npm install; node run.js http://localhost:4950   # browser checks, screenshots in tests/e2e/shots
```

© Matthias Schmoldt

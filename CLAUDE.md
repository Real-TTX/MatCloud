# CLAUDE.md

Guidance for working in this repository. Keep it in sync with the code: update it whenever architecture, interfaces or conventions change.

## What MatCloud is

**The cloud of the Thix apps** (the desktop apps for Windows and macOS: ThixClip, MatNote Desktop (until 1.1 ThixNote), ThixCalendar, ThixWrite, ThixCalc, ThixShow, ThixTunnel, MatLauncher, ThixFred, ThixSpace, ThixSync, MatGate, ThixPdf, ThixScribe, ThixDock, KommasKorrektus, MatPhoto, ThixFlash, ThixCleaner, ThixSense, ThixBar, ThixGlide, MatPaper, MatBill, MatDesk, MatDo, ThixGit, MatBiz, MatTalk, MatPixel). Every app signs its
devices in here and keeps its data the same on every PC and Mac of an account. Two kinds of apps:

- **Apps with a module** (`src/Apps/*`, an `ICloudModule`): their own tables, their own API for their devices and their own pages in the browser.
  The first is **ThixClip**: the clipboard history, searchable (also the text recognised in pictures), live in the browser – since 12.12.2026 from
  ThixClip's repository like ThixContacts (packages `ThixClip.Web` + `ThixClip.CloudModule`, `ThixClipModuleVersion`; its tables in its own schema
  `clip`; no code of it here: here only `ClipApiTests` – the device API through host and package, the module in MatCloud, an installation of before).
  The second is **MatNote** (app `note`) – since this branch **a module from its product** (packages `MatNote.Web` + `MatNote.CloudModule` from
  `Real-TTX/MatNote`, `MatNoteModuleVersion`; MatNote docs/CLOUD-MODULE.md and docs/APP-API.md): MatNote's own pages under `/Note` (folders, tags, shares,
  history, protected notes opened only in the browser), its API for apps `/api/v1/note` (ThixNote's sync), `/live/note`, its tables in its own schema
  `matnote`. The app keeps no general sync (`SyncCollections` empty: an old ThixNote's push is refused with 403); the notes of the old module move into
  MatNote at an account's first visit and their items are removed 90 days later; the old addresses `/Note/View?key=`, `/Note/Edit?key=` lead to the moved
  notes. Since 1.9.0 a person can have their notes as `.md` files on the Drive of the account, both ways (*Verbindungen* in MatNote's menu; `ICloudDrives`, MatNote docs/DRIVE.md). No code of it here: here only `MatNoteModuleTests`. `MatCloud.Apps.Note` (the old web client of the general sync) is switched off – out of the
  host, `MatCloud.slnx`, the image's restore and the test build (`NoteTests`, `NoteCryptFixtureTests`) – until it is deleted. **Merged only after ThixNote
  speaks MatNote's API (clients first).** The account itself (its pages, a module acting for it, never a device) may read and lock the items of an app whose
  module keeps no general sync (`SyncService.Require`/`RequireRead`): that is how a module moves its app's old items.
- The third is **ThixCalendar** – since 12.12.2026 **a module from its product** (packages `ThixCalendar.Web` + `ThixCalendar.CloudModule` from
  `Real-TTX/ThixCalendar`, version `ThixCalendarModuleVersion` in `Directory.Build.props`; the code, its tests and its stylesheet live there, never here),
  a web client of the general sync that also **syncs on the server**: for the accounts the user lets
  MatCloud keep (sync mode Cloud) it holds the Microsoft / Google sign-in (Data Protection) in the table `calendar."CalendarConnection"` (ThixCalendar's own schema and migrations), a worker (`CalendarWorker`)
  pulls their calendars and events with ThixCalendar's own providers (the package **ThixCalendar.Domain**, brought by the module's package; user agent `ThixCalendar/MatCloud`, set in the adapter `CalendarModule`;
  `MATCLOUD_CALENDAR_GOOGLE_SECRET`, `MATCLOUD_CALENDAR_GOOGLE_WEB_CLIENT_ID/_SECRET`, `MATCLOUD_CALENDAR_WORKER=off` are read by the adapter) and writes them as items only MatCloud writes (`cloud-accounts`, `cloud-calendars`, `cloud-events`); events of such accounts
  are changed at the provider first. Pages `/Calendar` (MatUI's schedule: day, week, month, agenda; the events as JSON from `?handler=Events`, in the colours of their
  calendars; a click into the grid starts an event there; the calendars are switched beside it), `/Calendar/Events`, `/Calendar/Event`, `/Calendar/Accounts` (sync mode, Microsoft
  with a code, Google through the web client the administrator enters, ICS), `/Calendar/Settings`.
- The fourth is **MatDrive** (app `drive`) – since 12.12.2026 **a module from its core product MatDrive** (packages `MatDrive.Web` + `MatDrive.CloudModule`
  from `Real-TTX/MatDrive`, version `MatDriveModuleVersion`; its data in MatDrive's schema `matdrive`, its bytes in `/data/drive/files`; pages
  `/Drive/drive/…`, the old addresses of `/Drive` redirect there). At its first start it moves the old Drive in (the same ids and ETags, the bytes
  hard-linked, once per account); the API for the apps and the grant below are the same on the wire (`DriveApiTests`, `DriveModuleTests`). The old module
  `MatCloud.Apps.Drive` is **retired** (`CloudModules.Retire`: its tables stay read only for the move, its pages, API and worker are off; deleted later).
  What the old module was: the files of an account (ported from MatDrive, without MatOffice): a personal drive per
  account, folders and files with a materialized path, versions, trash, stars, recent, quota; the bytes once per content in `/data/drive/blobs`; uploads
  in pieces; every new version only with `If-Match`. Its device API `/api/v1/drive` is **granted** to ThixWrite, ThixCalc, ThixShow, ThixSync (a source or target of its sync jobs) and ThixPdf (its PDFs)
  (`ICloudModule.GuestApps` = `DriveContract.GuestApps`): their devices reach the Drive of their account; nothing else is loosened. Pages `/Drive`
  (folder or search, list or tiles), `/Drive/Recent`, `/Drive/Starred`, `/Drive/Trash`, `/Drive/Item` (Allgemein), `/Drive/Item/Versions`.
  **Feature stop since 12.12.2026: fixes of faults and security only – features go into MatDrive, its core product.**
- The fifth is **ThixContacts** (app `contacts`, contract 1.5.0) – the first module that **comes from its product's repository** (MatDesign
  docs/PRODUCT-MODULES.md): ThixOffice `src/ThixContacts.Web` (pages, business layer, picture routes; knows nothing of MatCloud) and
  `src/ThixContacts.CloudModule` (the adapter `ThixContacts.CloudModule.ContactsModule` on MatCloud.Modules), taken as the package
  `ThixContacts.CloudModule` by `ThixContactsModuleVersion` (Directory.Build.props, GitHub Packages). **No code of it here**: a fault or a feature of
  `/Contacts` is fixed in ThixOffice and comes with the next version. A web client of the general sync like ThixNote (collections `contacts` =
  `ContactData`, `contact-groups` = `ContactGroupData`, JSON of the contract), no tables; the pictures once per account and content in
  `/data/contacts/photos/<user>/` (through `IModuleFiles`, routes `/api/v1/contacts/photos`); its stylesheet and script come from the package
  (`_content/ThixContacts.Web/`). Here only: `ContactsTests` (the module in MatCloud: grants, guests, the pages in MatCloud's sign-in and layout, the data
  kept before the move), the brand (`AppBrands`, the accent in app.css) and the contract (`Contacts/ContactsContract.cs`). **Grants:** `mail` reads and
  writes the contacts (`GuestApps`) and the calendar (`CalendarModule.GuestApps`) of its account; `calendar` only reads the contacts
  (`ICloudModule.ReadingGuestApps`, `Actor.MayRead`). A device names another app's general sync with `?app=<id>` (`SyncContract.AppParameter`). The
  grant reaches ONLY the general sync and the contact pictures (`ForApp(…, guests: true)`: GET for `calendar`, GET/POST for `mail`); ThixCalendar's own
  routes (handover, disconnect, sync now, event change) are 403 for `mail` (`Actor.IsOwnApp` in the business layer too). Pages
  `/Contacts` (list: search, filter Favoriten/Gruppe/Kategorie, sort Vorname/Nachname/Firma, letters, selection actions), `/Contacts/Contact` (tabs
  Allgemein | Details | Notizen), `/Contacts/Groups`, `/Contacts/Group`, `/Contacts/Import` (vCard at once, CSV with column mapping), `/Contacts/Duplicates`,
  `/Contacts/Merge`.
- The sixth is **MatDo** (app `do`) – since 12.12.2026 **a module from its product** like ThixCalendar: the packages `MatDo.Web` (MatDo's own pages,
  business layer, app API and tables) + `MatDo.CloudModule` (the adapter `MatDo.CloudModule.DoModule`) from `Real-TTX/MatDo`, version `MatDoModuleVersion`;
  **no code of it here** (a fault or a feature of `/Do` is fixed in MatDo and comes with the next version). Its tables are MatDo's own `MatDoDb` in the
  schema `matdo` (its own migrations, run after MatCloud's); a MatCloud account is a MatDo person (same id), teams of accounts of this cloud (the member is
  found by `ICloudAccounts.FindToShareWithAsync`). Pages under `/Do` (MatDo's: Heute, Eingang, Demnächst, projects with list/board/calendar, labels, teams
  with the Putzplan, Erledigt, MatDo's settings), the app API `/api/v1/do` for the devices of `do` (MatDo docs/APP-API.md, MatCloud's device token), the
  browser API and live updates `/live/do`, the webhook `/api/v1/do/webhook`. The general sync of `do` keeps only `libraries` (`SyncCollections`); the
  old items (`projects`, `labels`, `tasks`, `settings`) move into MatDo at an account's first visit (page or device; old keys in `matdo."LegacyId"`,
  `GET /api/v1/do/legacy-ids`) and stay read only; the old addresses `/Do/Task?id=` … lead to MatDo's pages. Here only `MatDoModuleTests` (the module in
  MatCloud), the brand (`AppBrands`, the accent in app.css). The old re-implementation `MatCloud.Apps.Do` is switched off (not in the build, its
  `DoTests` out of the test build) and goes at step 6 of PRODUCT-MODULES.md with the old items after 90 days.
- **Apps in the general sync** (everything else, ThixNote first): no code here. They keep items of their own choosing (collection + key + data) and
  MatCloud keeps them in step (last writer wins, tombstones, revisions, long poll).

**Every module comes from its product's repository (decided 12.12.2026, MatDesign `docs/PRODUCT-MODULES.md`; docs/MODULES.md).** A product builds
its web side and an adapter against the module SDK **`MatCloud.Modules`** (`src/MatCloud.Modules`, published to GitHub Packages); MatCloud takes them
as packages by version (`<Product>ModuleVersion`) and never writes a second implementation of a product. **New module code is never written into
`src/Apps`**; the six modules there move out one at a time until it is empty. **Feature stop: `MatCloud.Apps.Do`, `MatCloud.Apps.Drive` and
`MatCloud.Apps.Note` get only fixes of faults and security – a feature for `/Do` goes into MatDo, for `/Drive` into MatDrive, for `/Note` into
MatNote** (the owner named MatDrive and MatNote the core products of Drive and Note on 12.12.2026); each will deliver its module itself, as MatDo does.
A fault of a product's module is fixed in the product's repository, never here.

MatCloud is an app of the **Mat family** (MatDesign docs/PLATFORM.md, contract 2, MatPlatform 2.4): `/api` describes it to a broker (Mattiverse), it
consumes `identity.oidc` (sign-in through **MatIdentity**, optional) and `mail.smtp` (the mail of the apps through **MatSMTP**, optional), contributes the launcher MatCloud and two admin widgets, and works without any of
the platform variables. Port **4950** (pgAdmin 4951, local Postgres 4952). UI language German; code, comments and identifiers English.
Accent sky blue `#0369a1` (white text 5.9:1). It replaced ThixClip.Cloud (the server that lived in the ThixClip repository); there was no data migration.

Stack: ASP.NET Core on **.NET 10**, C#, **Razor Pages** + tag helpers, EF Core + **PostgreSQL 17**, **MatUi 0.18.1** (the NuGet package `MatUi`,
`MatUiVersion`: the toolkit's files under `/_content/MatUi/` and its Razor helpers; no copy; `Program` pins its texts to German: `UiTexts.Language = "de"`), **MatPlatform 2.4.0** (copied into `src/MatCloud.Core/MatPlatform`, never edited here),
plain JavaScript, Docker-first.

## Build / run / test

- `dotnet build MatCloud.slnx` – expected: 0 warnings, 0 errors.
- `dotnet test tests/MatCloud.Tests` – unit tests always; the business layer, the API over HTTP (`WebApplicationFactory`) and the platform contract
  run when **`MATCLOUD_TEST_DB`** names a PostgreSQL with the right to create databases (each test makes and drops its own database, migrated like
  the real one). Temporary folders only through `TempFolders.Create("matcloud-…")`: the run deletes them at its end (`CleaningTestFramework`; VSTest ends the
  test host before `ProcessExit`) and the next run those an aborted run left (older than a day). With the local stack: `$env:MATCLOUD_TEST_DB = "Host=localhost;Port=4952;Database=postgres;Username=matcloud;Password=matcloud"`.
- **Run it: always rebuild and redeploy the stack:** `./scripts/redeploy.ps1` (`-Clean` drops the volumes: an empty database, the setup assistant comes
  again). App http://localhost:4950, pgAdmin :4951, Postgres :4952. `dotnet run --project src/MatCloud` (Development) uses the Postgres of the local stack.
- **Browser checks:** `cd tests/e2e && npm install && node run.js http://localhost:4950` (Playwright's own headless shell): setup, a second account,
  ThixClip devices over the API (push, pictures, merge, live list, OCR search, tombstones), ThixNote through the sign-in in the browser and the general
  sync, the overview, the apps, switching an app off (403) and on, removing a device (401), 390 px light and dark, offline, the forced password change.
  Screenshots in `tests/e2e/shots` – LOOK at them.
- **Migrations:** `dotnet ef migrations add <Name> -p src/MatCloud -o Data/Migrations` (local tool in `dotnet-tools.json`, `dotnet tool restore` once).
  One migration history for the platform and MatCloud's own modules: the migrations live in the host (`AppDatabase.MigrationsAssembly`), the design-time factory
  installs the modules first. Applied at start-up; then the own `DbContext` of every module from a product (`ICloudModule.DbContexts`: its own schema,
  its own history, its migrations made in the product's repository; `ModuleHost.MigrateModulesAsync`).
- **Icons:** `node tools/render-icons.js` (after `npm install` in tests/e2e) renders `branding/matcloud.svg` and `branding/matcloud-maskable.svg` into
  `branding/png` and `src/MatCloud/wwwroot/img` (logo, favicon, PWA icons).
- **The contract for the apps** is `src/MatCloud.Contract`; the apps COPY it with `node tools/contract-copy.js <folder of the app's project>`
  (`<folder>/MatCloud/**` + `matcloud.version`, the apps' tests hold the copy to it). See docs/CONTRACT.md.
- **MatPlatform:** copy again from MatDesign with `node ../MatDesign/tools/matplatform-copy.js src/MatCloud.Core`. **MatUi:** raise `MatUiVersion` in
  `Directory.Build.props` (the package MatUi of GitHub Packages; `_Head` links `UiAssets.BootScript` and `UiAssets.Stylesheets`, the layouts `UiAssets.Script`,
  `Assets` reads `UiAssets.Sprite`); `sw.js` and `offline.html` name the same files (`MatUiPackageTests`). Never copy MatUi into `wwwroot`.

### Local test accounts (local stack only)

| Account | User name | Password | Note |
|---|---|---|---|
| Administrator | `admin` | `MatCloud-Admin-2026` | created by the setup assistant (tests/e2e) |
| User | `anna` | `Anna-Test-2026` | created by the administrator; must choose a new password at the first sign-in |
| Self-registered | any e-mail address | your choice | through the welcome page (/Account/Register) while the registration is open |

## Map

```
src/MatCloud.Contract       THE contract with the apps (copied into them, no dependencies): CloudContract (protocol 1, header X-MatCloud-Protocol, routes of
                            the sign-in and the account, JSON options), CloudApps (the known app ids: clip, note, calendar, drive, write, calc, show, tunnel,
                            launcher, fred, contacts, mail, space, sync, gate, pdf, scribe, dock, komma, photo, flash, clean, sense, bar, glide, paper, bill, desk, do, biz, matbill, matpaper, matbiz, matnote, office, git, matgame, tapsale, shred, talk, data, pixel, family, matdrive, matfile, matmail, study, health – contract 1.52.0 (health: MatHealth, the health diary for people and pets, its module comes from its product, 1.52.0; study: MatStudy, the planner for school and studies, its module comes from its product, 1.51.0; matmail: MatMail, the mail client, its accounts without passwords, signatures, templates and saved searches in the general sync, 1.50.0; 1.48.0: main (1.47.0, without the bridge) and dev together; family: MatFamily, the family organizer, its module comes from its product, 1.47.0; matdrive and matfile: MatDrive and MatFile on a server, for the bridge, Bridge/BridgeContract.cs, 1.46.0; pixel: MatPixel, guest of the Drive, its editor settings and connections in the general sync, 1.45.0; 1.44.0: main and dev together, all of the following; data: ThixData, guest of the Drive, 1.43.0; talk: MatTalk Desktop, optional encrypted voice profiles in the general sync, 1.41.0; biz: MatBiz for Windows and macOS, only the list of its connections in the general sync, and matbiz: MatBiz as a web app on a server like matbill, 1.42.0; 1.41.0 is `talk` on `main`; shred: ThixShred, guest of the Drive, 1.40.0; tapsale: TapSale, the till, its module comes from its product, 1.39.0; matnote: a MatNote server, guest of the Drive, 1.38.0; matgame: MatGame signs its players in with the sign-in in the browser and signs the device out at once, AccountInfo.UserId, 1.36.0; git: ThixGit, the Git client, 1.35.0; matbill and matpaper: the web apps on a server, MatPlatform MatCloudConnection, platform `server`, 1.30.0; office: MatOffice's module, no device app, 1.31.0); photo, paper, bill, desk, do and gate are named MatPhoto, MatPaper, MatBill, MatDesk, MatDo and MatGate, launcher is MatLauncher, note is MatNote since 1.37.0), Devices.cs (password sign-in, sign-in in the browser: DeviceLinkRequest/Start/PollResponse, AccountInfo), Sync.cs
                            (the general sync: SyncContract, SyncItemDto, SyncChangeSet, SyncPushRequest/Result), Clip/ (ClipContract, ClipDto ..., ClearRange),
                            Drive/ (DriveContract: routes, limits, GuestApps; DriveItem, DriveListing, DriveConflict ...; 1.33.0: the feed Changes/ChangesWait,
                            DriveChangePage, DriveChange, DriveChangesWait, served by MatDrive.Module 1.4.0; 1.34.0: sharing Shares/Links/People
                            (DriveShares, DriveLink, DriveSharePerson …, MatDrive's own devices only), DriveItem.WebUrl, DriveVersion.ModifiedAt/Origin/CreatedBy/
                            KeepForever, served by MatDrive.Module 1.5.0; MatCloudClient.Drive.cs: the calls
                            of the office apps, DriveConflictException), Store/ (contract 1.16.0: StoreContract – the ticket route, /.well-known/jwks.json,
                            audience "thixapps-store", ES256, 300 s –, StoreTicketRequest, StoreTicket { ticket, expiresAt, issuer }; MatCloudClient.Store.cs),
                            Mail/ (contract 1.23.0: MailContract – GET /api/v1/mail, POST /api/v1/mail/send, the limits –, MailStatus, MailMessage, MailAttachment,
                            MailSent; MatCloudClient.Mail.cs: mail for every app), Backups/ (contract 1.29.0: BackupContract – GET /api/v1/backups, PUT /{name}?keep=&encrypted=,
                            GET/DELETE /{id}, keep 10, 2 GB –, BackupInfo, BackupList; MatCloudClient.Backups.cs: backups for every app),
                            MatCloudClient (partial: HttpClient of all of it, CloudException)
src/MatCloud.Modules        THE module SDK (package MatCloud.Modules, own SemVer, assembly version <major>.0.0.0; .github/workflows/modules.yml publishes a
                            new <Version>, tag MatCloud.Modules/v<x>): ICloudModule (1.2: Stylesheets/Scripts in the head of its pages, _Head), AppUsage, ModuleSdk (Major), Actor (+ GuestOf/ReadingGuestOf), Outcome,
                            NotAllowedException, SyncEntry/SyncWrite, AppPage (ViewData keys), the host services ICloudAccounts, ICloudAppSwitch, IDeviceRoutes,
                            IRevisionSignals, IModuleShell, IModuleDatabase, IModuleFiles (1.1: the folder of an app in /data), IGeneralSync, 1.5: ICloudStorage (the space of the account's plan), 1.4: EditorPages (inline styles only there, SecurityHeaders.EditorPolicy), 1.3: FileHandler/ICloudFileSource/ICloudFiles (files one module offers and another opens, docs/OFFICE-IN-MATCLOUD.md; the host side is Modules/CloudFiles; 1.6: FilesAsync (a handler's recent files and search) and HomeAsync (where a new file goes)), 1.7: ICloudDrives/ICloudDrive (the own drive of an account for the work of another module, also without the person in the browser: MatNote's notes as files; the grant DriveApps; the host side is Modules/CloudDrives). .NET and ASP.NET Core only: no implementation, entity, page or product
src/MatCloud.Core           (Razor class library) what everything stands on:
  Data/                     Entities (User, UserSession, Device (per app), DeviceLink, AppSetting, SystemSetting, SyncItem, SentMail, MailLimit, StoragePlan + User.StoragePlanId, Bridge + User.MayBridge), AppDbContext (audit columns,
                            soft delete, the model of every module), AppDatabase (Npgsql, migrations in the host)
  Modules/                  CloudModules (the installed ones; Install refuses a module of another SDK major or one from outside this repository that
                            references MatCloud.Core/Contract; DeviceActor with the grants; UsesGeneralSync/KeepsInGeneralSync with SyncCollections),
                            IBuiltInCloudModule (ConfigureModel: tables in the one model, MatCloud's own modules only), ModuleHost (AddModuleHost: the host
                            services of the SDK; ServicesFor(db), services.Db(); MigrateModulesAsync + SchemaProblem), SyncEntries (SyncItemDto <-> SyncEntry)
  Bridge/                   the bridge (namespace MatCloud.Core.Bridging; docs/ARCHITECTURE.md "The bridge"): BridgeSettings (MATCLOUD_BRIDGE_DOMAIN, times, limits, the matching
                            of hosts), BridgeEdge (+ BridgeTransformer, BridgeStartupFilter: before everything else), BridgeRegistry/BridgeTunnel/BridgeStream (the
                            tunnels in memory), BridgeVisitors (requests of one address at once), BridgeWatch (+ BridgeSignals: ends a tunnel that lost its right), BridgeHosting (AddBridges before AddMatPlatform, UseBridges
                            directly behind UseForwardedHeaders); Business/BridgeService (names, rights, the table Bridge), Api/BridgeEndpoints; tests BridgeTests (real sockets, BridgeKit)
  Business/                 THE business layer of the platform, static classes taking the AppDbContext and the Actor (person or device of one app):
                            UserService (setup, sign-in, administration), SessionService (+ MatIdentity sid / ID token), ExternalSignInService (MatIdentity),
                            AccountService, DeviceService (devices per app, the token), DeviceLinkService (the sign-in in the browser), AppService (which
                            apps are on, usage, MyDataAsync: only the apps with data of the person's own – an administrator too –, the largest first, delete an app's data), AppChoices (Meine Apps: the apps the switcher and the overview show a person – as soon as an app keeps something of theirs, unless they hid it; one still empty after they added it on Alle Apps (table AppChoice, only what is shown: data, devices, addresses stay). The switcher asks on every page, so whether an app has data is kept for a minute (MemoryCache); an app without data of its own (MatOffice) becomes theirs with the first file opened in it, middleware OpenedApps), SyncService (the general sync; ChangeAsync + ItemsAsync for a module's pages that merge), Revisions (+ RevisionSignals: streams per app and
                            account, advisory locks, long polls), SystemService (public address, numbers, housekeeping), Passwords, Actor/Outcome,
                            StoreTicketService (the ticket of MatLauncher for the store on thixapps.de: a compact JWS, ES256, iss = MAT_PUBLIC_URL else the
                            public address – never the request's –, https only (else 503), sub = <installation>:<user id>, 5 minutes; only a launcher
                            device; the JWKS; for /Admin/Store the keys, the entry for the store {issuer, keys} and the rotation, administrators only),
                            StoreSigningKeys (singleton like CalendarKeys: one SystemSetting per key "Store.SigningKey.<kid>" {state next|active|retired,
                            createdAt, retiredAt?, x, y, privateKey? (PKCS#8 under Data Protection, gone when retired)}, kid = RFC 7638 thumbprint, the
                            installation id "Store.Installation"; an active key made at the first need and every change of the administration under a lock in the process and in the
                            database (pg_advisory_xact_lock, so several instances make one key); one that cannot be read is
                            never retired on its own – 503 for tickets until the Data Protection keys are back or an administrator presses "Neuen
                            Schlüssel erzeugen"; at most 5 keys (StoreJwk.MaxKeys: the store refuses more); the rules of a change are pure functions).
                            See MatLauncher docs/PERSONAL-APPS.md §4 and §8.
                            RegistrationService (the registration with the confirmation of the address, the mail with the link), MailSpooler (the spool of
                            MatCloud's own mails, table SpooledMail: EnqueueAsync writes and wakes, DeliverDueAsync sends what is due through the server in
                            force after claiming the row (several instances never send twice), pauses 1 min … 8 h then Failed, a 5xx refused recipient/sender
                            fails at once, no server = the mails wait without an attempt; the text goes once sent; records 30 days; Administration › Warteschlange
                            › Warteschlange: counts, list, send waiting now, remove failed; the worker MailSpoolWorker every 30 s or when woken,
                            MATCLOUD_MAIL_SPOOL=off switches it off; the mails of the apps stay direct: a device learns at once whether its mail went out),
                            MailService (mail for every app: status, checks, send, the record SentMail without text, the limits (per account 24 h / 30 days, the whole cloud, recipients per mail; MailLimit = an account's own limits or its stop, set on Benutzer), the own settings of
                            Administration › Mail in SystemSetting "Mail.*" with the password under Data Protection, MatSMTP first when MATSMTP_* are set,
                            the test mail, numbers for the administration, 90 days), BackupService + BackupStore (backups for every app: files in <data>/backups/<user>/<app>/<id>.bin + .json, no table;
                            a device only its own app, every device of it; the last keep per app and device; MATCLOUD_BACKUP_QUOTA_GB per account (default 10); removed with the app's data
                            (Apps/Detail) and the account (Admin/Users/Edit)), StorageService (plans, docs/CONTRACT.md "Plans": one space per account for
                            everything – every app of the contract and the backups; Free 1 GB is the default, other plans only by an administrator
                            (Admin/Plans, Admin/Users/Edit); ProblemAsync/UploadProblemAsync → 507 for the backups, a push of the general sync over 256 KB,
                            ForApp's SpaceAsync, the browser's StorageGuard; the host service ICloudStorage of the SDK), MailTransport (IMailTransport, SmtpMailTransport with MailKit,
                            MailServer, MailSetup: the singleton of transport, MatSmtpSettings and protector; the tests replace the transport).
  Api/DeviceEndpoints       /api/v1: sign-in, link, account, the general sync, the store ticket (POST /api/v1/store/ticket, rate limit "store-ticket" 30/min
                            per address) and GET /.well-known/jwks.json (anonymous, no protocol header); ForApp(app, id) = the guarded group for a module's device routes
  Web/                      CurrentUser, CookieSignIn, AppPageModel (MatUi's UiPageModel + Db, Me, Actor), Menu (menus of the platform and the modules),
                            Ui (MatCloud's name, accent, logo), Assets (sprites: MatUi's from the package + app-icons.svg), AppInfo (version), AppBrands (name, word mark, logo, favicon, data-app of every
                            Thix app: the pages of a module wear the brand of their app), AppManifests (/<Home>/manifest.webmanifest per module)
  Pages/Shared/             the layout (menu switcher with one menu per module), _LayoutAuth, _Head (MatUi from the package: UiAssets.BootScript, then
                            UiAssets.Stylesheets – the ten parts in the order of the bundle and matui-razor.css), _Menu{Home,Account,Admin} – used by the
                            host's and the modules' pages
  (package MatUi)           MatUi itself and its Razor helpers (MatDesign docs/RAZOR.md, MatUiVersion in Directory.Build.props): the CSS parts, script and
                            sprite under /_content/MatUi/ (UiAssets); <mat-field>, <mat-buttons>, <mat-table>, <mat-tabs>/<mat-tab>, _MatToolbar, _MatPager,
                            _MatEmpty, _MatFormSummary with ToolbarModel, FilterField, FilterOption, SortOption, ViewOption, PagerModel, EmptyStateModel,
                            Choice, ListQuery; UiHtml (Icon, Initials, Number, Bytes), UiDates, UiPageModel. Never copied here: a change is made in
                            MatDesign and taken by raising MatUiVersion
  MatPlatform/              copy of MatDesign's MatPlatform 2.4.0 (never edit here)
(package) MatOffice.CloudModule + MatOffice.Web  the module office from MatOffice (MatOfficeModuleVersion, nothing of it here): its editors open the Drive's
                            Word, Excel, PowerPoint and Access files through the file handlers (docs/OFFICE-IN-MATCLOUD.md) to read, edit and save back (If-Match, conflict choice, read-only
                            with "Als Kopie bearbeiten" when something would be lost) and makes new ones ("Neu" in the Drive); /Office = its start page (1.2.0: new files from a blank page or a template into My Drive, the office files used last, search, filter per app; over ICloudFiles.FilesAsync/HomeAsync of SDK 1.6), /Office/Open (EditorPages), /live/office/files;
                            no tables, no data of its own; the brand MatOffice (AppBrands, accent #205a8e)
(package) TapSale.CloudModule + TapSale.Web  the module TapSale, the till, from TapSale's repository (TapSaleModuleVersion, nothing of it here): the pages
                            /TapSale, /live/tapsale, the app API /api/v1/tapsale (TapSale docs/APP-API.md), sale lists shared between accounts, its own
                            TapSaleDb in the schema "tapsale", the pictures in <data>/tapsale; its own service worker (/TapSale/sw.js) starts the till
                            without a network – MatCloud's sw.js touches only caches named matcloud-* until the sign-out (TapSaleModuleTests)
(package) MatFamily.CloudModule + MatFamily.Web  the module MatFamily, the family organizer, from MatFamily's repository (MatFamilyModuleVersion, nothing of
                            it here): the pages /Family, /live/family, the app API /api/v1/family (MatFamily docs/APP-API.md), circles shared by invitation between
                            accounts, its own MatFamilyDb in the schema "matfamily" (the photos too: they count for the plan), its own service worker
                            (/Family/sw.js) for its notifications; /Family/Data = the export (FamilyModuleTests)
(package) MatStudy.CloudModule + MatStudy.Web  the module MatStudy, the planner for school and studies, from MatStudy's repository (MatStudyModuleVersion,
                            nothing of it here): the pages /Study, /live/study, the app API /api/v1/study (MatStudy docs/APP-API.md), groups joined by
                            invitation between accounts, its own MatStudyDb in the schema "matstudy" (the photos too: they count for the plan), its own
                            service worker (/Study/sw.js) for its notifications; /Study/Data = the export (StudyModuleTests)
(package) MatHealth.CloudModule + MatHealth.Web  the module MatHealth, the health diary for people and pets, from MatHealth's repository (MatHealthModuleVersion,
                            nothing of it here): the pages /MatHealth (/health is the health check of MatCloud), /live/health, the app API /api/v1/health
                            (MatHealth docs/APP-API.md), what an account enters about itself is its own, a child or a pet is shared by invitation, its own
                            MatHealthDb in the schema "mathealth", its own service worker (/MatHealth/sw.js) for its notifications, which name nothing;
                            /MatHealth/Data = the export (HealthModuleTests)
(package) ThixClip.CloudModule + ThixClip.Web  the module ThixClip, from ThixClip's repository (ThixClipModuleVersion, nothing of it here): the
                            pages /Clip, the device API /api/v1/clip, /live/clip, its own ClipDb in the schema "clip" (migrated after MatCloud's)
src/Apps/MatCloud.Apps.Note (Razor class library) the module ThixNote, no tables: NoteModule (UsesGeneralSync); Business/NoteService (the notes on the
                            items of the general sync in ThixNote's format: collection notes {path, content | bytes, unprotected?}, hash = SHA-256 hex of
                            the text or the bytes, collection folders; stale texts refused by the hash the page opened with, also when a device protected
                            the note meanwhile; ReviewChange = the module's ReviewSyncChange: AcceptsChange (no plain text over a protected note
                            without the marker "unprotected") + CarryUnprotectedMarker (the marker stays on the note while it stays plain: a plain push
                            without it over a plain note with it is stored with it, JsonNode, every other field as pushed)); Api/NoteEndpoints (/live/note);
                            Business/NoteMarkdown (Markdig without HTML, the first heading that repeats the title left out; plain lines for cards);
                            Pages/Note (Index: cards, View: the note as a page, Edit: the editor), Pages/Shared/_NoteMenu (folders); wwwroot/js
                            note-live.js, note-editor.js (toolbar, keys, lists that continue, preview from POST /live/note/preview, Strg+S, a warning
                            before unsaved text is left), note-view.js (E edits), note-crypt-core.js (the format of ThixNote.Domain, no page: "QNSEC1" | iterations | salt | nonce | tag | ciphertext, PBKDF2-SHA256 + AES-256-GCM; NoteCryptFixtureTests runs it in Node against the package's fixtures/encryption.json) + note-crypt.js (the page, checked before it is sent)
(ThixCalendar)              NOT here any more: the packages ThixCalendar.Web + ThixCalendar.CloudModule (Real-TTX/ThixCalendar), ThixCalendarModuleVersion
(package) MatDrive.CloudModule + MatDrive.Web  the module MatDrive from MatDrive (MatDriveModuleVersion): pages /Drive/drive/…, the device API
                            /api/v1/drive, its own MatDriveDb in the schema "matdrive", the move of the old Drive at the first start
src/Apps/MatCloud.Apps.Drive (Razor class library, RETIRED: only its tables for the move and the deletion of data) the old module MatDrive: DriveModule (GuestApps write/calc/show/sync/pdf, DriveStore + DriveWorker as services);
                            Data/DriveModel (DriveSpace, DriveNode, DriveNodeVersion, DriveBlob, DriveStar, DriveVisit, DriveUpload, sequence DriveRevision);
                            Business/ DriveAccess (who reaches the Drive: RequireAsync first in every function; DriveOutcome/DriveFailure), DriveItems (lists,
                            the tree: folder, rename, move, copy, trash, restore, delete, star; everything under Revisions.ChangeAsync), DriveFiles (new
                            file, new version with If-Match, open, versions, uploads in pieces, quota), DriveStore (/data/drive: blobs by SHA-256, temp),
                            DriveNames (the rules of names), DriveTypes (category, icon, MIME; DriveOpeners: the seam for "Öffnen mit" in the browser,
                            nothing registered yet), DriveLimits (MATCLOUD_DRIVE_QUOTA_GB, MATCLOUD_DRIVE_MAX_FILE_MB), DriveHousekeeping (+ DriveWorker:
                            blobs nobody names, temp files); Api/DriveEndpoints (/api/v1/drive, /live/drive: revision, download, uploads); Pages/Drive
                            (Index, Recent, Starred, Trash, Item, Versions; DrivePages.cs: DrivePageModel, DriveListPageModel, DriveUi), Pages/Shared
                            (_DriveMenu, _DriveList, _DriveActions, _DriveTopActions); wwwroot/js/drive.js (selection, uploads, live)
src/Apps/MatCloud.Apps.Do   SWITCHED OFF (not in MatCloud.slnx or the host): the old re-implementation of MatDo, replaced by the packages MatDo.Web +
                            MatDo.CloudModule (MatDoModuleVersion); deleted at step 6 of PRODUCT-MODULES.md
(package) MatDo.CloudModule + MatDo.Web  the module "do", from MatDo's repository (nothing of it here): pages /Do, /api/v1/do, /live/do, its MatDoDb in
                            the schema "matdo" (migrated after MatCloud's)
src/MatCloud                the host: Program (composition: modules, MatPlatform, MatIdentity, cookie, rate limit, body limit), Modules.cs (the list of
                            modules), Infrastructure (health check, migrations, design-time factory, setup redirect and forced password change – both let
                            /.well-known through –, StorageGuard (507 for an upload in the browser that does not fit the plan), security
                            headers, housekeeping every hour, SeedAdminAsync: MATCLOUD_ADMIN_PASSWORD makes the first administrator), Platform/ (MatCloudPlatform: the MatApiDefinition, state, configure, actions, health;
                            MatCloudIdentityUsers), Data/Migrations, Pages (the welcome page – / for a visitor: _Welcome.cshtml + css/welcome.css in _LayoutAuth, the apps that are on, three steps, the ways to register and sign in –, Account/Register – an account of one's own with an e-mail address as the user name, rate limit "signin", a hidden trap field; only while Administration › System keeps it open (SystemSetting "Registration.Open") AND a mail server is set up (RegistrationService.AvailableAsync); the account stays User.EmailUnconfirmed (no sign-in, no device) until the link of its mail is opened –, Account/Confirm – "Prüfe dein Postfach" with a new mail (once a minute), and the link (?token=: Data Protection "MatCloud.Registration.Confirm", 48 h) that confirms and signs in; registering again before the confirmation renews name, password and link; never confirmed: gone after 7 days (housekeeping); with MatIdentity both go on to its sign-in –, Übersicht – a greeting, a large tile per own app with pages in its colour, "App hinzufügen" (how much it keeps, the latest change), Speicher, Geräte (DeviceService.ComputersAsync: the apps of one computer are one device), Gerät verbinden, the apps of the general sync with the person's data –, Apps (/Apps = Meine Apps: open, hide, show again; /Apps/All = Alle Apps, the store: add an app with pages; the apps for the devices come by themselves), Speicher (/Storage: only the apps with the person's own data, the bar of what is kept; HomeUi + Shared/_UsageBar, css/home.css: widths as SVG attributes, colours from data-app, no inline styles; hidden apps too) (+ /Apps/Detail), Gerät verbinden, Account/* (+ Gesendete Mails), Admin/
                            (System, Benutzer (+ Tarif and Speicher of an account), Tarife (the plans: name, space, the default), Apps, Mail – the server of the mail of the apps, fixed while MatSMTP is bound, a test mail, numbers –, Store – issuer, the entry for the store to copy, the signing keys: prepare, activate, remove retired
                            ones 10 min after –, Verbindungen), About, Error), wwwroot (css/app.css, js, sw.js, offline.html, manifest, img; MatUi comes from the package)
tests/MatCloud.Tests        unit tests; business layer, API and platform against PostgreSQL (MATCLOUD_TEST_DB)
tests/e2e                   browser checks (see above)
tools/                      contract-copy.js, render-icons.js
docs/                       ARCHITECTURE.md (platform, modules, sync), CONTRACT.md (the protocol for the apps), MODULES.md (the module SDK, how a product builds its module, the rules)
```

## Conventions

- **The bridge:** a change that can end somebody's right to a bridge (device, account, app) raises `BridgeSignals.Raise()` after it is saved. No middleware goes before
  `UseBridges()` but `UseForwardedHeaders`: a bridged host must never meet MatCloud's pages, cookies or headers. Never log a path, query or header of a visitor.
- **Microsoft C# coding conventions**, file-scoped namespaces, `_camelCase` fields, human-readable names, early returns.
- **Business layer = static classes** (platform and modules alike): they take the `AppDbContext` and the `Actor` and check what the actor may do (an
  administrator has NO access to the data of others; a device only to the data of its app: `Actor.MayUse(app)`). Pages call the business layer only,
  never the database. Errors are `Outcome.Fail(message, field)`; pages show them at the field.
- **Relational rules** (PostgreSQL): tables PascalCase and singular, key `Id` BIGINT, `CreateDate`, `CreateUserId`, `UpdateDate`, `UpdateUserId`
  (filled by AppDbContext), `UpdateState` (0 deleted, 1 created, 2 updated) for soft deletes and tombstones, a `Token` uuid where a key is a secret
  (UserSession, Device, DeviceLink).
- **Sync rules:** one revision sequence per kind of data (`SyncRevision` for the general sync, `ClipRevision` for the clips); every change of a stream
  (an app of an account) runs under its advisory lock (`Revisions.ChangeAsync`), so "everything above N" never misses a change; the long polls are woken
  after the commit (in memory: one server instance). General sync: last writer wins by `UpdatedAt`, a delete too, a later write revives; collections
  `cloud-*` are written by the server only (a device's push into them is not applied); a module that is a web client of it reviews a change of an item
  it has (`ICloudModule.ReviewSyncChange`: null = kept as it is, answered like a lost push; else the item whose data is stored): ThixNote's protected
  note (`bytes`, `.txts`) becomes plain text only with `"unprotected": true` in the note's data (set by ThixNote on the push of a deliberate "Schutz
  aufheben"), never through an old plain copy, and the cloud keeps the marker on the note while it stays plain (a device that was away still sees it
  after later changes; protecting again or deleting ends it) – **deploy
  it only after the ThixNote release with the marker is on the devices** (an older ThixNote cannot unprotect and pushes again every round; docs/CONTRACT.md);
  the pages report a push the cloud did not take as not saved. Clips:
  deleting wins, the same content is merged. Never log clipboard contents, note contents, the texts of mails, passwords or tokens (store tickets and signing keys included).
- **Modules:** a module is an `ICloudModule` of the SDK `MatCloud.Modules`. A module from a product comes as a package (adapter + web library) and
  compiles against the SDK only; MatCloud's own six under `src/Apps` keep everything of their app in their project (tables, business, routes, pages,
  scripts, menu partial) until they move – **no new module code in `src/Apps`; `MatCloud.Apps.Do`, `.Drive` and `.Note` fixes only**. The platform knows no module by name
  (only `Modules.cs` lists them). Device routes go through `ForApp` (`IDeviceRoutes` / `DeviceEndpoints.ForApp`). `ModuleRuleTests` holds the rules
  (PRODUCT-MODULES.md 1a, rules 1–4). A change of `src/MatCloud.Modules` needs a new `<Version>` (a changed member: a new major). See docs/MODULES.md.
  **One device token = one app**: the only way another app reaches a module's data is the module's explicit grant (`GuestApps`: the Drive for
  write/calc/show/sync/pdf, the contacts and the calendar for mail; `ReadingGuestApps`: the contacts for calendar, GET only), checked in the general sync, in
  `ForApp` and in the business layer (`Actor.MayUse`); never loosen the rule globally. A grant reaches a module's own routes only where the group is
  mapped with `ForApp(…, guests: true)` (the Drive's API, the contact pictures) – everything else is 403 for a guest; what only the app itself may do
  checks `Actor.IsOwnApp`.
- **The contract** (`src/MatCloud.Contract`) changes only backwards-compatibly (new optional fields) or raises `CloudContract.ProtocolVersion`; after
  a change the apps copy it again. A new app id goes into `CloudApps` first.
- **UI rules (MatUi):** the controls are MatUi's Razor helpers (package `MatUi`: `<mat-field>`, `<mat-buttons>`, `<mat-table>`, `<mat-tabs>`, `_MatToolbar`,
  `_MatPager`, `_MatEmpty`, `_MatFormSummary`, `UiHtml.Icon`, `UiDates`); toolbar above lists, actions below, left-aligned, positive to negative, delete with a gap; tabs for areas of one item; colours
  only from the tokens (`app.css` sets only the accents: MatCloud `#0369a1`, ThixClip `#c026d3`, MatNote `#c34f00`, MatDrive `#0f766e`, ThixWrite
  `#185abd`, ThixCalc `#107c41`, ThixShow `#c43e1c`, ThixContacts `#8764b8`, ThixMail `#0f6cbd`, MatDo `#d03d33`, MatBiz `#17b0a7` and MatPixel `#ff5470` with dark text on them (they also set `--mat-app-on-accent` and `--mat-app-accent-text`); MatDo's palette of project and label colours is data, one class each: `mc-do-color--*`); icons of the sprite (MatCloud's
  own, for example the marks of the editor, in `wwwroot/img/app-icons.svg`); one `h1`; 390 px without sideways scrolling; texts German. The look is `airy` (`data-look` on `<html>` in every layout, MatDesign rule COLOR-12).
- **Every app looks like itself:** the pages of a module (`/Clip`, `/Note`) wear the brand of their app (`AppBrands`): logo and word mark above the
  menu with "MatCloud" below it, `<html data-app="matnote">` (the accent), the tab title "Seite · MatNote", favicon and manifest. The logos are
  copies from the apps (`wwwroot/img/apps`, from `ThixClip/branding`, `MatNoteDesktop/assets` (MatNote's logo, the files `matnote*` since 16.12.2026), `ThixOffice/branding/thix{write,calc,show}` …); a new app
  gets its entry in `AppBrands` and its logo there. The logo of MatDrive (still the files `thixdrive.svg`, `-small.svg`, the PNGs: the addresses stay) is drawn here.
- Edit text files with the editor tools (Windows PowerShell 5.1 `Get-Content`/`Set-Content` double-encode umlauts).

## Versioning, branches, CI

- `Directory.Build.props` holds major/minor. CI sets `Channel`, `BuildNumber` (GitHub run number), `BuildDate`: release `0.1.42-20261117` (main),
  nightly `nightly-43-20261117` (dev), local `local-20261117` (everything else).
- Branches: `main` = release, `dev` = nightly. **Commits are authored by Matthias Schmoldt only – no co-author trailers, no other names, no
  "generated with" lines.**
- `.github/workflows/modules.yml`: the module SDK `MatCloud.Modules` – the rules of the SDK (`ModuleRuleTests`), pack, publish a new `<Version>` to
  GitHub Packages and tag `MatCloud.Modules/v<version>` (a changed SDK without a new version fails).
- `.github/workflows/cloud.yml`: tests (with a Postgres service) and the multi-arch image `ghcr.io/real-ttx/matcloud` (`:latest`/`:release`/`:<version>`
  from main, `:nightly`/`:<version>` from dev). Compose files: `docker-compose.yml` (release), `docker-compose.dev.yml` (nightly + pgAdmin),
  `docker-compose.local.yml` (build + pgAdmin + Postgres on 4952), no variables, one stack each (services `web`, `db`, volumes `web-data`, `db-data`).
- MatCloud is registered in MatDesign (`AppRegistry.cs`, `matui.apps.css`: id `matcloud`, port 4950, accent `#0369a1`) and has a catalog entry in
  Mattiverse (`src/Mattiverse.Core/Catalog/apps/matcloud.yml`).

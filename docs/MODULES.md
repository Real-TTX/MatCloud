# App modules

An app gets a **module** when MatCloud should do more than keep its data the same on every device: pages in the browser, an API of its own, rules of
its own (ThixClip: a searchable history, pictures with previews, merging the same content, retention). Every other app uses the **general sync** and
needs no code here (docs/CONTRACT.md).

Modules are built in at compile time (not loaded at run time, never a proxy): one image, built and tested together. MatCloud takes every module by
version, as it takes a domain package.

## Every module comes from its product (decided 12.12.2026)

MatDesign `docs/PRODUCT-MODULES.md`: **the core product delivers its MatCloud module.** A product's repository builds its web side (pages, business
layer, data model) and a thin adapter against MatCloud's module SDK **`MatCloud.Modules`**; MatCloud takes both as NuGet packages by version and never
writes a second implementation of a product.

- **No new module code is ever written into `src/Apps`.** A new module, and every feature of a module, lands in its product's repository. The six
  modules under `src/Apps` move out one at a time (Clip, Calendar, Contacts into their Thix products' repositories; Do, Drive and Note come from their
  core products MatDo, MatDrive and MatNote), until `src/Apps` is empty. `ModuleRuleTests` holds the list of those still here; it may only shrink.
- **Feature stop for `MatCloud.Apps.Do`, `MatCloud.Apps.Drive` and `MatCloud.Apps.Note`**: from 12.12.2026 they get only fixes of faults and
  security, no new features. A feature for `/Do` goes into **MatDo** (`Real-TTX/MatDo`), for `/Drive` into **MatDrive**, for `/Note` into **MatNote**:
  the owner named MatDrive and MatNote the core products of the Drive and the Note module (12.12.2026), and each will deliver its module itself after
  MatDo's pattern (PRODUCT-MODULES.md, sections 6 and 7).
- **Contacts has moved** (12.12.2026): ThixOffice `src/ThixContacts.Web` + `src/ThixContacts.CloudModule`, taken by `ThixContactsModuleVersion`; the project
  `src/Apps/MatCloud.Apps.Contacts` is gone. Its data did not move (the general sync of app `contacts`, the pictures in `<data>/contacts/photos`).
- **Calendar has moved** (12.12.2026): ThixCalendar `src/ThixCalendar.Web` + `src/ThixCalendar.CloudModule`, taken by `ThixCalendarModuleVersion`; the
  project `src/Apps/MatCloud.Apps.Calendar` is gone. Its table moved into ThixCalendar's schema `calendar` (MatCloud's migration
  CalendarModuleFromThixCalendar only takes it out of the model; ThixCalendar's TakeOverFromMatCloud moves it with its rows).
- **Clip has moved** (12.12.2026): ThixClip `src/ThixClip.Web` + `src/ThixClip.CloudModule`, taken by `ThixClipModuleVersion`; the project
  `src/Apps/MatCloud.Apps.Clip` is gone. Its tables moved into the schema `clip` (its own `ClipDb`; the first migration of ThixClip.Web takes them over
  from `public`, MatCloud's migration `ClipMovesToThixClip` only lets them leave its model).
- **Drive comes from MatDrive** (12.12.2026): MatDrive `src/MatDrive.Web` + `src/MatDrive.CloudModule`, taken by `MatDriveModuleVersion`; the API for the
  apps (`/api/v1/drive`, `DriveContract`, the grant to write/calc/show/sync/pdf) is the same on the wire (`DriveApiTests`, unchanged). The project
  `src/Apps/MatCloud.Apps.Drive` is **retired**, not yet deleted (`CloudModules.Retire` in `Modules.cs`): its tables stay in the model, read only, so that the
  module moves their rows at its first start (MatDrive docs/CLOUD-MODULE.md section 5: the same ids, so the same ETags; the bytes in `<data>/drive/blobs`
  hard-linked, never copied; once per account) and "delete my data" still clears them; its pages, its API and its worker are gone (Program removes its
  application part). `DriveModuleTests`: an installation of before moves in and the apps see no difference. Deleting the project and its tables is a later
  step.
- **TapSale comes from TapSale** (19.12.2026): `src/TapSale.Web` + `src/TapSale.CloudModule`, taken by `TapSaleModuleVersion`, a module from its first day:
  tables in the schema `tapsale`, the API of its desktop and iOS apps under `/api/v1/tapsale`. **A module may bring a service worker of its own** for its pages
  (scope `/<Home>/`): its caches are named after the module, MatCloud's worker deletes only its own older shell (`matcloud-*`), and the sign-out clears the
  caches of all of them and ends every Web Push subscription of the browser (`pwa.js`).
- **MatFamily comes from MatFamily** (29.12.2026): `src/MatFamily.Web` + `src/MatFamily.CloudModule` (with `MatFamily.Domain`), taken by `MatFamilyModuleVersion`,
  a module from its first day: tables in the schema `matfamily`, the API of its desktop and iOS apps under `/api/v1/family`, the calendar address for other
  calendars under `/api/v1/family/calendar/<key>.ics` (anonymous: the key is the secret). Its own worker (`/Family/sw.js`) shows its notifications (Web Push) and
  keeps no cache. **The pages of a product lie in a folder of its own** (`/Pages/Family/…`, here also the partials): two products with `/Pages/Calendar/Index`
  would hide each other, whatever their addresses are.
- **MatStudy comes from MatStudy** (01.01.2027): `src/MatStudy.Web` + `src/MatStudy.CloudModule` (with `MatStudy.Domain`), taken by `MatStudyModuleVersion`, a module
  from its first day: tables in the schema `matstudy` (the photos too), the API of its iPhone and iPad app under `/api/v1/study`, the calendar address under
  `/api/v1/study/calendar/<key>.ics` (anonymous: the key is the secret), its own worker (`/Study/sw.js`) for its notifications. What an account enters is its own;
  groups are joined by invitation. **Its three packages are private, like its repository**: each names `Real-TTX/MatCloud` under *Package settings › Manage Actions
  access* (role Read). Forks of MatCloud may then read them too, and the published image contains the compiled module.
- **MatHealth comes from MatHealth** (02.01.2027): `src/MatHealth.Web` + `src/MatHealth.CloudModule` (with `MatHealth.Domain`), taken by `MatHealthModuleVersion`, a
  module from its first day: tables in the schema `mathealth`, the API of its apps under `/api/v1/health`, the calendar address under `/api/v1/health/calendar/<key>.ics`
  (anonymous: the key is the secret), its own worker (`/MatHealth/sw.js`). Its pages are under `/MatHealth`, because `/health` is the health check of MatCloud. What an
  account enters about itself nobody else sees; the profile of a child or a pet is shared by invitation. Its three packages are private like those of MatStudy: each
  names `Real-TTX/MatCloud` under *Package settings › Manage Actions access* (role Read).
- A fault of a product's module is fixed in the product's repository and comes with its next version – never a "small fix here": no page, partial,
  script or stylesheet of the host over one of the product's, no subclass (rule 2 below).

## The module SDK: `MatCloud.Modules`

`src/MatCloud.Modules` is the thin, versioned contract between MatCloud (the host) and a module – and the **only** thing of MatCloud a product's
repository compiles against. It holds the interfaces and records below and nothing else: no implementation, no entity, no `DbContext`, no page,
nothing of a product. It knows .NET and ASP.NET Core only. `MatCloud.Core` implements its host services (`Core/Modules/ModuleHost.cs`) and keeps the
registry (`CloudModules`).

- **Version**: its own SemVer in `MatCloud.Modules.csproj` (`<Version>`), not MatCloud's (1.0.0 on 12.12.2026; 1.1.0 adds `IModuleFiles`; 1.2.0 adds `Stylesheets` and `Scripts`; 1.3.0 adds `FileHandlers`, `FileSource` and `ICloudFiles`; 1.4.0 adds `EditorPages`; 1.5.0 adds the host service `ICloudStorage`; 1.6.0 adds `ICloudFiles.FilesAsync`/`HomeAsync` and `ICloudFileSource.FilesAsync`/`HomeAsync`; 1.7.0 adds `DriveApps`, `DriveOf`, `ICloudDrive` and the host service `ICloudDrives`). A new optional member (a default interface member, a new host
  service) is a minor; a changed or removed member is a new **major**. The assembly version is `<major>.0.0.0`.
- **Published** by `.github/workflows/modules.yml` to GitHub Packages (`nuget.pkg.github.com/Real-TTX`, like the domain packages) with the tag
  `MatCloud.Modules/v<version>`; a change of `src/MatCloud.Modules` without a new `<Version>` fails the run (a published version never changes).
- **Checked at start-up**: `CloudModules.Install` refuses a module built against another major of the SDK (read from its reference to
  `MatCloud.Modules`), and a module from outside MatCloud's repository that references `MatCloud.Core`, `MatCloud.Contract` or any other assembly of
  MatCloud. MatCloud does not start with it, so a mismatch fails in CI, never in production.

### `ICloudModule`: what a module implements

| Member | What |
|---|---|
| `AppId` | the app of the contract (`CloudApps.Clip`); the app id must be in `CloudApps` first |
| `Home`, `Icon`, `MenuTitle`, `MenuPartial` | its pages in the browser (`/Clip`), its icon of the sprite, the title of its menu in the switcher, the partial that draws its menu entries (in the module's `Pages/Shared`, model: whether its menu is the open one) |
| `Stylesheets`, `Scripts` | its own static files the host puts in the head of every page under `Home` (`/_content/<assembly>/…` only, the start refuses anything else): stylesheets after MatUi's and the host's, scripts with `defer` in their order, each with `?v=` of its content. A script only one page needs stays in that page's `Scripts` section. Empty by default. Since 1.2 |
| `EditorPages` | the pages of the module that are an editor whose document carries its look as inline styles (MatOffice's `/Office/Open`): paths under `Home` (a page and everything under it). Only there the host answers with `SecurityHeaders.EditorPolicy` (`style-src 'self' 'unsafe-inline'`, fonts as `data:`), never an inline script; the start refuses a page outside the module. Empty by default. Since 1.4 |
| `MaxRequestBodyBytes` | the largest body it takes (pictures), or null (the default). It raises the limit of the whole server, so keep it small; a route that takes more raises its own (the Drive: a piece of 16 MB for the server, 64 MB on the routes that take a whole file) |
| `UsesGeneralSync` | true for a module that is a web client of the general sync (ThixNote: its devices keep `/api/v1/sync`, its pages read and write the same items, no tables); false (the default) for a module with an API of its own (ThixClip). A page that changes items from their current state (a merge) uses `IGeneralSync.ChangeAsync` (`SyncService.ChangeAsync` inside MatCloud): its function runs under the lock of the stream, reads the items as they are and returns those to store, so no device's push slips in between |
| `SyncCollections` | for a module with an API of its own: the collections of the general sync its app still keeps there (a list a device shares with the other devices of the account). Its devices may then read the general sync of the app and push only into these collections; a push into another one is refused with 403 ("… speichert „tasks“ in der MatCloud über eine eigene Schnittstelle. Bitte die App aktualisieren."). Old items stay readable until the module removes them. The module counts and deletes these items itself (`IGeneralSync.UsageAsync`, `DeleteAsync`). Empty by default |
| `GuestApps` | the grant to other apps: their devices reach the module's data of their own account through the general sync (`?app=`) and through the route groups mapped with `ForApp(routes, AppId, guests: true)` (the Drive's whole API for `write`, `calc`, `show`, `sync`, `pdf`; the contact pictures for `mail`). Empty by default. A group mapped without `guests` (the default) stays the app's own: 403 for a guest (ThixCalendar's handover, sync now, event change). `ForApp` lets guests through only while the module's app is on; the business layer checks it with `Actor.MayUse(AppId)`, which honours the grant, or `Actor.IsOwnApp(AppId)` for what only the app itself does |
| `ReadingGuestApps` | the read-only grant: their devices may read the module's data (the general sync's changes and wait, the GET and HEAD routes of a group mapped with guests), never change it (the contacts and their pictures for `calendar`). Empty by default; `Actor.MayRead(AppId)` |
| `ReviewSyncChange` | only for a web client of the general sync: asked for every pushed item that would replace an item there already (not older, not a `cloud-` collection; also over a tombstone, and for the module's own pages), in the SDK's `SyncEntry`; null = not applied, the writer gets the item as it is (`applied: false`, `current`), as when a newer change was there; otherwise the item to store: its `Data` and `ContentHash` are stored, the collection, key, time, delete and source stay the push's. Decides from the two items alone. The pushed item by default; ThixNote (`NoteService.ReviewChange`): a protected note becomes plain text only with `"unprotected": true` (`AcceptsChange`), and the marker stays on the note while it stays plain – a plain push without it over a plain note with it is stored with it, every other field as pushed (`CarryUnprotectedMarker`) |
| `DbContexts` | the `DbContext` types the module brings (registered by it in `AddServices`, on `IModuleDatabase.ConnectionString`). Each keeps its tables **and** its migration history in a schema of its own, never `public` (`HasDefaultSchema("<schema>")`, `MigrationsHistoryTable("__EFMigrationsHistory", "<schema>")`); the host refuses one that does not. Its migrations are made in the module's repository; the host runs them at start-up after its own (`ModuleHost.MigrateModulesAsync`). One database, one backup. Empty by default |
| `FileHandlers` | the kinds of files the module opens (an editor, a viewer), docs/OFFICE-IN-MATCLOUD.md: `FileHandler(Id "<app>.<name>", Label, Extensions (lower case, no dot), Actions View/Edit/Create, OpenPath under Home, Icon, Rank, NewLabel, NewExtension)`. A file source lists them for a file ("Öffnen in …", the click opens the highest `Rank`; its own preview counts as 0) through `ICloudFiles`; the start refuses a handler that is not well-formed and two handlers of one id (`CloudFiles.Problems`). Empty by default. Since 1.3 |
| `FileSource(services)` | the files the module offers to other modules' handlers (the Drive): an `ICloudFileSource` (`InfoAsync`, `OpenReadAsync`, `SaveAsync` with If-Match → `CloudFileSave` Success/Changed/Fail/Missing, `CreateAsync` into a folder or next to a file; since 1.6 `FilesAsync(actor, CloudFileQuery)` the person's files of some extensions used last first or found by name, and `HomeAsync` the place of a new file), made on the request's services; only the host calls it, with the person in the browser; it checks its own rights on every call. Null by default. Since 1.3 |
| `DriveApps`, `DriveOf(services, account, app)` | the grant of the module that keeps the files (the Drive) to the **modules** of other apps, and the account's own drive for one of them (`ICloudDrive`): folders, files with If-Match, rename, move, trash, the feed of changes – also without the person in the browser (MatNote keeps the notes as files, MatNote docs/DRIVE.md). Says nothing about the devices of these apps (`GuestApps`). Only the host calls it. Empty and null by default. Since 1.7 |
| `AddServices` | its services (a business layer, a worker, its `DbContexts`); the host services are registered before |
| `ConfigurePages` | conventions of its pages, if any (a route prefix for the pages of a library another host serves at another base path, an anonymous page); every page stays under `Home`. Nothing by default |
| `MapEndpoints` | its device routes (`IDeviceRoutes.ForApp(routes, AppId)`: protocol header, valid token, a device of this app, the app switched on) under `/api/v1/<app>/…`, and what its pages fetch under `/live/<app>/…` (`RequireAuthorization`). The host services are in `routes.ServiceProvider` |
| `MaintainAsync` | the hourly housekeeping (retention …), with a scope of the host |
| `DeleteDataAsync` | removes everything an account keeps in the app (account deleted, or "Daten in der Cloud löschen"), with a scope of the host |
| `UsageAsync`, `TotalUsageAsync` | items, size and last change for one account / for all (the overview, the apps, the administration: numbers only, never the data), with a scope of the host |

The last four take the request's services (`IServiceProvider`): a product module resolves its own `DbContext` and the host services from them;
MatCloud's own modules take MatCloud's `AppDbContext` (`services.Db()`), which is the caller's context (`ModuleHost.ServicesFor(db)`). Only
MatCloud's own modules may keep tables in MatCloud's one model: they implement `IBuiltInCloudModule` (`MatCloud.Core`, adds `ConfigureModel`).

Beside it: `Actor` (who acts: a person in the browser or a device of one app, with the grants of the modules to the device's app in `GuestOf` /
`ReadingGuestOf`; `MayUse`, `MayRead`, `IsOwnApp`, `Source`), `Outcome` / `Outcome<T>` (`Success`, `Fail(message, field)`, `Missing`),
`NotAllowedException` (403 with its German message on a device route), `AppUsage`, `SyncEntry` / `SyncWrite` (the item of the general sync),
`AppPage` (the `ViewData` keys of the layout), `ModuleSdk` (`Major`).

### The host services a module may ask for

Registered by the host before `AddServices` (`ModuleHost.AddModuleHost`); a module takes them by injection, from `routes.ServiceProvider`, or from
the scope its housekeeping, erasure and usage get.

| Service | Lifetime | What |
|---|---|---|
| `ICloudAccounts` | scoped | `Current` (the `Actor` of this request: the person in the browser, or the device of a device route; null outside a request), `FindAsync(id)`, `FindManyAsync(ids)` (names of members, authors, assignees), `FindBySignInNameAsync(name)` (exact, case ignored), `FindToShareWithAsync(typed)` (the one active account a person means when sharing – how it matches is the host's decision: today the exact sign-in name, an e-mail of the account later; never a list of all accounts). A product keys its people by the account id |
| `ICloudAppSwitch` | scoped | `IsEnabledAsync(appId)`, `SwitchedOffText(appId)` (a switched-off app: 404 in the browser, 403 for devices) |
| `IDeviceRoutes` | singleton | `ForApp(routes, appId, guests)` (the guard of MatCloud's device tokens; its errors are MatCloud's error JSON `{ message, field }`), `ActorOf(http)` (the device of the request) |
| `IRevisionSignals` | singleton | the long polls of the streams, shared by the host and every module: `Stream(app, user)`, `Next`, `Notify` (after the commit), `WaitAsync`. The host notifies a stream when it deletes an app's data. One instance of the server, in memory |
| `IModuleShell` | singleton | `Layout` (`_Layout`: `Layout = shell.Layout` in the module's `_ViewStart`), `Language` (`de`), `TimeZone`, `PublicUrlAsync(http)` (the public address for links, device sign-ins, the subject of a push; null outside a request without one) |
| `IModuleDatabase` | singleton | `ConnectionString` of the host's PostgreSQL, for the module's own `DbContexts` (never log it) |
| `IModuleFiles` | singleton | `DirectoryOf(appId)`: the folder of the app in the host's data volume (`<data>/<app id>`, e.g. the contact pictures under `contacts/photos`), made at the first ask, in the volume's backup; only an app of the contract. Since 1.1 |
| `IGeneralSync` | scoped | the general sync for a module's pages: `ItemsAsync`, `LatestAsync`, `WaitAsync`, `PushAsync`, `ChangeAsync` (under the stream's lock), `UsageAsync`, `TotalUsageAsync`, `DeleteAsync`; the same rules as a device's push (last writer wins, the module's review, revisions, the long polls woken); throws `NotAllowedException` |
| `ICloudFiles` | scoped | files one module offers and another opens (`CloudFiles.Host`): `HandlersForAsync(name, action)` and `CreatorsAsync()` (of the apps that are on, the default first), `OpenUrlAsync(actor, file, name, handlerId?)` (the handler's `OpenPath?file=<token>`: Data Protection, bound to the person, the file and the handler, 12 h), `Resolve(token, actor, app)` (the handler reads its `?file=` back; null for another person, module or a forged token), `InfoAsync`, `OpenReadAsync`, `SaveAsync(…, ifMatch, app)`, `CreateAsync`, since 1.6 `FilesAsync(actor, CloudFileQuery(extensions, search, limit))` (every source whose app is on, used last first, at most 100) and `HomeAsync(actor)` (`CloudFilePlace`: where a new file goes, the top of My Drive) – passed to the offering module's `ICloudFileSource` while its app is on. The browser only: a device's actor is refused (`NotAllowedException`). Since 1.3 |
| `ICloudStorage` | scoped | the space of an account (its **plan**, docs/CONTRACT.md "Plans"): `OfAsync(userId)` → `CloudStorage(UsedBytes, QuotaBytes?, PlanName)` – what the account keeps in the whole cloud (every app, its backups) and the plan's space (null: no limit); `ProblemAsync(userId, bytes)` → the German message (answer 507) or null. A module that stores files asks before it takes more and shows this space where it shows its own; the host already refuses an upload larger than 256 KB on its device routes (`ForApp`) and under `/live` and its pages that would not fit, but only the module knows the size of an upload in pieces. Since 1.5 |
| `ICloudDrives` | scoped | the own drive of an account for the work of a module (`CloudDrives`): `OpenAsync(userId, app)` → `ICloudDrive`, or null while the Drive or the app is off, without the grant (`DriveApps`), for an account that is gone or switched off. Ask again for every piece of work (a scope each), so the switches count at once. What is written and larger than 256 KB is weighed against the space of the account's plan (`Full`). A module asks only for an account whose person switched that on. Since 1.7 |

The look stays the host's: a module's pages wear MatUi (its Razor helpers come from the package `MatUi`, MatDesign `docs/RAZOR.md`; the host's
layout links `/_content/MatUi/css/matui-razor.css`) and the host's layout, set `ViewData` by `AppPage` (`Title`, `PageSub`, `Crumbs`, `Width`,
`PageClass`, `OwnHead`), and wear the brand of their app (`AppBrands`, below). Data Protection, `IHttpClientFactory`, `IConfiguration` and logging
are ASP.NET Core's and come from the container as usual.

## A module from a product's repository

How a product (MatDo first, then Clip, Calendar, Contacts …) builds its module. MatCloud's side of it (taking the package) is step 4 of
PRODUCT-MODULES.md section 6.

1. **Projects in the product's repository**: the web side as a Razor class library (`src/<Product>.Web`: data, business layer, pages, app API, its
   scripts under `wwwroot`, served at `_content/<Product>.Web/`), and the adapter (`src/<Product>.CloudModule`): `<Product>Module : ICloudModule`, which
   turns MatCloud's `Actor` into the product's own actor at the edge, registers the library's services and its `DbContext`, maps its routes and answers
   usage and erasure. The library knows nothing of MatCloud (not even the SDK); only the adapter does.
2. **The adapter references the SDK only, and only at compile time**:

   ```xml
   <PackageReference Include="MatCloud.Modules" Version="$(MatCloudModulesVersion)" PrivateAssets="all" />
   ```

   `PrivateAssets="all"`: the package is not a dependency of the adapter's package – MatCloud supplies the assembly (its own project). Never a
   reference to `MatCloud.Core`, `MatCloud.Contract` or the host: the start refuses it. The product's `nuget.config` maps `MatCloud.Modules` to the
   `matthix` source (`https://nuget.pkg.github.com/Real-TTX/index.json`, credentials from `NUGET_AUTH_TOKEN`), as MatCloud does for the domain packages.
3. **Its own storage**: a `DbContext` in a schema of its own (`matdo`), with its history there, its migrations made in the product's repository,
   registered in `AddServices`:

   ```csharp
   services.AddDbContext<MatDoDb>((sp, o) => o.UseNpgsql(sp.GetRequiredService<IModuleDatabase>().ConnectionString,
       npgsql => npgsql.MigrationsHistoryTable("__EFMigrationsHistory", "matdo")));
   ```

   and named in `DbContexts => [typeof(MatDoDb)]`. People are keyed by MatCloud's account id (`Actor.UserId`, `CloudAccount.Id`).
4. **Routes**: the device API under `/api/v1/<app>/…` behind `ForApp` (`IDeviceRoutes` from `routes.ServiceProvider`), live updates (SSE, long polls)
   under `/live/<app>/…` with `RequireAuthorization`; a route with a secret of its own in the address (a webhook) maps `AllowAnonymous` and checks it.
   Pages under `Home`, with `ConfigurePages` for a prefix where the library's pages carry routes without it.
5. **Published together**: the product's workflow publishes `<Product>.Web` and `<Product>.CloudModule` with one version (tag
   `<Product>.Module/v<x>`); a new major of the SDK needs one release of each.
6. **MatCloud takes it by a version property**: `<MatDoModuleVersion>` in MatCloud's `Directory.Build.props` (like `MatDoDomainVersion`), a
   `PackageReference Include="MatDo.CloudModule" Version="$(MatDoModuleVersion)"` in `src/MatCloud/MatCloud.csproj`, the package id in `nuget.config`'s
   source mapping, the module in `InstalledModules` (`src/MatCloud/Modules.cs`) and its brand in `AppBrands`. Nothing else of the product is written
   here.

**The rules and their tests** (`tests/MatCloud.Tests/ModuleRuleTests.cs`; PRODUCT-MODULES.md section 1a):

1. MatCloud references a product module only as a package, by its `…ModuleVersion` property; `src/Apps` holds only the (shrinking) list of
   MatCloud's own modules; no file of a product module is copied in (no namespace of it in `src`).
2. No module code of a product here: the host serves no page or partial at the path or route of one of the product's (read from the compiled Razor
   items of both), and never a file under `wwwroot/_content`.
3. The adapter references nothing of MatCloud but `MatCloud.Modules` of this major (`CloudModules.Problems`, refused at start-up); a module's own
   `DbContext` keeps its tables and its history in a schema of its own (`ModuleHost.SchemaProblem`).
4. The contract never learns a product: `MatCloud.Modules` references only .NET and ASP.NET Core, holds no page, no base class, no app name and no
   app id; its version is its own and its assembly version names its major.

## MatCloud's own modules (`src/Apps`, until they move)

A Razor class library under `src/Apps/MatCloud.Apps.<Name>` that references `MatCloud.Core` and implements `ICloudModule` – or `IBuiltInCloudModule`
when it keeps tables in MatCloud's one model (Drive: `ConfigureModel`, extension members `db.<Things>`, the migrations in the host:
`dotnet ef migrations add <Name> -p src/MatCloud -o Data/Migrations`). Its business layer is static and takes the `AppDbContext` and the `Actor`; its
pages use `AppPageModel` (MatUi's `UiPageModel` plus `Db`, `Me`, `Actor`), MatUi's Razor helpers (package `MatUi`, MatDesign `docs/RAZOR.md`:
`@using MatUi.Razor`, `@addTagHelper *, MatUi`) and `Pages/_ViewStart.cshtml` (`Layout = "_Layout"`); it is referenced in
`src/MatCloud/MatCloud.csproj` and listed in `InstalledModules.Install()`. These (six at first; Calendar and Contacts have moved) stay as they are (Do, Drive and Note: fixes only) until each moves into
its product's repository: the files move (their history stays in MatCloud's log), the namespace changes, the adapter replaces the references to
`MatCloud.Core` with the SDK's host services and a `DbContext` of its own, MatCloud takes the package, and the project leaves `src/Apps` (and the list
in `ModuleRuleTests`).

## The look of the app

The pages under `Home` wear the brand of their app, not MatCloud's (`MatCloud.Core/Web/AppBrands.cs`): the app's logo and word mark above the menu
("Mat**Note**", "MatCloud" small below it, a link back to the overview), its logo and name in the switcher, `<html data-app="matnote">` – so buttons,
the current menu item and links take the app's accent (`app.css`, `[data-app="matnote"] { --mat-app-accent: … }`) –, "Notizen · MatNote" as the title
of the tab, its favicon, and `Home/manifest.webmanifest` (`AppManifests`), so that the app can be installed on its own (it opens at `/Note`). A module
taken in adds its app to `AppBrands`, copies its logos from the app's repository to `src/MatCloud/wwwroot/img/apps` and sets its accent in `app.css`
(white text on it at least 4.5:1; ThixCalendar's icon colour `#EA580C` reaches 3.6:1, so the web uses its darker fill `#AE410C`). That is the host's part,
not module code.

## Moving an app from the general sync to a module

An app keeps its id; the module's `DeleteDataAsync` / `UsageAsync` take over. A module with an API of its own has no general sync – except its
`SyncCollections`; the old items of other collections stay readable (a push into them is refused) until the module has moved them into its own
storage and removes them (PRODUCT-MODULES.md section 5: at the first start, old items read only for 90 days).

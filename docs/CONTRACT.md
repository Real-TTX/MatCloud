# The contract of MatCloud with the Thix apps

What a Thix app (ThixClip, ThixNote, …) needs to talk to MatCloud. The source of truth is `src/MatCloud.Contract` (C#): routes, types, limits, JSON
options and the client `MatCloudClient`. An app **copies** it:

```
node tools/contract-copy.js <folder of the app's project that compiles it>     # e.g. ../ThixNote/src/ThixNote.Core
```

It writes `<folder>/MatCloud/**.cs` (first line `// MatCloud.Contract <version> – a copy from MatCloud, do not edit here`) and `matcloud.version` (the
version, then the SHA-256 of each copied file with LF line ends). The app's tests hold the copy to `matcloud.version` (a test like ThixClip's
`The_copy_of_MatCloud_is_unchanged`). Never edit the copy: change the contract here, then copy it into every app again.

The version (`MatCloudContractVersion` in `MatCloud.Contract.csproj`) only goes up and names one content: a change that lands on `main` after a
higher number takes the next free one, even if a lower one had been announced for it. So **1.15.0 does not exist**: it was announced for ThixCleaner,
the store ticket landed first as 1.16.0 (already copied into ThixLauncher, today MatLauncher), and the app id `clean` (ThixCleaner) came with **1.17.0**. The app id `sense` (ThixSense) came with **1.18.0**, the app id `bar` (ThixBar) with **1.19.0**, the app id `glide` (ThixGlide) with **1.20.0**, the app id `paper` (MatPaper) with **1.21.0**, the app id `bill` (MatBill) with **1.22.0**, mail for every app (`Mail/`) with **1.23.0**, the app id `desk` (MatDesk) with **1.24.0**, the new description of `desk` (saved connections and groups instead of favourites, no MatRemote) with **1.25.0** (the cloud itself did not change: the collections `computers` and `groups` need no registration), the app id `do` (MatDo) with **1.26.0**, the display names MatPhoto, MatPaper, MatDo, MatBill, MatDesk and MatGate (the desktop clients carry the name of their Mat web app, Matthix.Apps docs/NAMING.md; ids, data and tokens unchanged) with **1.27.0**, the display name MatLauncher of `launcher` (ThixLauncher was renamed on 12.12.2026, the id stays) with **1.28.0**, backups for every app (`Backups/`) with **1.29.0**, the app ids `matbill` and `matpaper` (MatBill and MatPaper as web apps on a server, connected through MatPlatform's `MatCloudConnection`: mail and backups, their own ids so that their backups never mix with those of the desktop apps `bill` and `paper`; devices with the platform `server`) with **1.30.0**, the app id `office` (MatOffice's editors as a module of MatCloud that open the Drive's files, docs/OFFICE-IN-MATCLOUD.md; no device app) with **1.31.0**, the display names MatDrive of `drive` and MatLauncher in the texts of the contract (ThixDrive and ThixLauncher renamed on 13.12.2026; ids, routes and data unchanged) with **1.32.0**, the feed of changes of the Drive (`DriveContract.Changes`, `ChangesWait`, `DriveChangePage`, `DriveChange`, `DriveChangesWait`, `MatCloudClient.GetDriveChangesAsync` / `WaitForDriveChangesAsync`; served by MatDrive.Module 1.4.0, for MatDrive Desktop) with **1.33.0**, sharing of the Drive (`DriveContract.Shares`, `Links`, `Link`, `People`, `Person`, `DriveShares`, `DriveLink`, `DriveLinkRequest`, `DriveSharePerson`, `DriveShareRequest`, `DriveShareRoleRequest`, `DriveShareRole`; MatDrive's own devices only), `DriveItem.WebUrl` and more of a version (`modifiedAt`, `origin`, `createdBy`, `keepForever`; `MatCloudClient.GetDriveSharesAsync` …; served by MatDrive.Module 1.5.0, for MatDrive Desktop) with **1.34.0**, the app id `git` (ThixGit, the Git client: its repositories with the folder per computer, profiles and hosting accounts, never a token) with **1.35.0**, the app id `matgame` (MatGame, the Mat games on a server: its server signs its players in with the sign-in in the browser, reads the account and signs the device out at once; nothing in the general sync) and `AccountInfo.userId` (the id of the account, which stays when an administrator renames the user name; null from an older cloud) with **1.36.0**, the display name MatNote of `note` (ThixNote renamed MatNote Desktop on 16.12.2026, the desktop client of MatNote; the id `note`, routes and data unchanged) with **1.37.0**, the app id `matnote` (a MatNote server that keeps the notes of a person as files in their Drive: a guest of the Drive, `DriveContract.GuestApps`, MatDrive.Module 1.7.0) with **1.38.0**, the app id `tapsale` (TapSale, the till; its data in the module `tapsale` of its product, nothing in the general sync) with **1.39.0**, the app id `shred` (ThixShred erases hard disks and SSDs; it puts the certificates of the erased disks as PDFs into the Drive of its account: a guest of the Drive, `DriveContract.GuestApps`, MatDrive.Module 1.10.0; nothing in the general sync) with **1.40.0**, the app ids `biz` (MatBiz for Windows and macOS: signs its devices in and finds its server through them; in the general sync only the list of its connections, never a key or a password) and `matbiz` (MatBiz as a web app on a server, connected through MatPlatform's `MatCloudConnection`: mail and backups, an id of its own so that its backups never mix with those of `biz`; devices with the platform `server`) with **1.42.0** (**1.41.0** is the app id `talk`, which landed on `main` first), the app id `data` (ThixData, Access files and SQLite on Windows and macOS: opens and saves its databases in the Drive of its account, a guest of the Drive, MatDrive.Module 1.10.3; nothing in the general sync) with **1.43.0**. **1.44.0** brings `talk` (1.41.0, `main` only until then) and the ids of `dev` together; no other change. The app id `pixel` (MatPixel, the image editor with layers for Windows and macOS: opens and saves its pictures in the Drive of its account, a guest of the Drive, `DriveContract.GuestApps`; in the general sync the settings of its editor, collection `editor` with the key `settings`, and its `connections`) came with **1.45.0**. The bridge (`Bridge/BridgeContract.cs`, below) and the app ids `matdrive` (MatDrive (Server)) and `matfile` (MatFile (Server)), web apps on a server like `matbiz`, came with **1.46.0**. The app id `family` (MatFamily, the family organizer: its module comes from its product, its apps use `/api/v1/family`, MatFamily docs/APP-API.md; nothing in the general sync) came with **1.47.0**.?

Contract **1.41.0** registers `talk` for MatTalk Desktop. Its optional voice profile sync uses the general sync of the signed-in account. The desktop encrypts the profiles before sending them. This registration gives no access to the Drive and adds no meeting routes.

Contract **1.47.0** registers `family` for MatFamily (its module comes from its product); on `main` it is without **1.46.0**, the bridge. **1.48.0** is both together.

Contract **1.50.0** registers `matmail` for MatMail, the mail client. In the general sync it keeps `accounts` (never a password or a key), `signatures`,
`templates` and `views`; mail stays on the device and with its provider. ThixMail stays `mail`.

Contract **1.51.0** registers `study` for MatStudy, the planner for school and studies (its module comes from its product, `/api/v1/study`).

Contract **1.52.0** registers `health` for MatHealth, the health diary for people and pets (its module comes from its product, `/api/v1/health`).

## Rules

- JSON, camelCase, enums as text, nulls left out (`CloudContract.Json`). Errors: `ApiError { message, field }` with a German message.
- Every answer carries `X-MatCloud-Protocol: 1`; an app that sends a higher version gets 400 ("Diese App ist neuer als die MatCloud …").
- A **device** is one app on one computer. It signs in for exactly one app (`app`: an id of `CloudApps`) and its token reads and writes only the data of
  that app of its account. `401`: the token is unknown or the device was removed (the app signs out). `403`: the app is switched off by an
  administrator, or the route belongs to another app.
- **The one exception is a grant of a module, explicit and on the server** (`ICloudModule.GuestApps`, read-only `ReadingGuestApps`; see ThixContacts below for ThixMail and ThixCalendar): the Drive lets the devices of ThixWrite,
  ThixCalc and ThixShow (`DriveContract.GuestApps`) call its routes and reach the Drive of THEIR account. Nothing else is loosened: a device of
  ThixClip or ThixNote gets 403 at the Drive, a device of the Drive 403 at the routes of ThixClip. While the Drive is switched off, the office apps
  get 403 there too (their own sign-in, account and general sync keep working).
- The user agent names the app and its version: `ThixNote/1.1.42 (windows)`; the cloud shows the version with the device.

## Sign-in

| Route | What |
|---|---|
| `POST /api/v1/devices/login` | `DeviceLoginRequest { userName, password, deviceName, platform, appVersion, app }` → `DeviceLoginResponse { token, deviceId, account }`. 401 wrong name/password, 403 app off, 400 bad device name / unknown app; 10 attempts a minute per address (429). The same device name + platform + app signing in again replaces its old entry. Only local accounts have a password. |
| `POST /api/v1/devices/link` | the **sign-in in the browser** (every account, also one of MatIdentity): `DeviceLinkRequest { deviceName, platform, appVersion, app }` → `DeviceLinkStart { code: "ABCD-EFGH", verificationUrl, pollToken, expiresInSeconds: 600, intervalSeconds: 2 }`. The app shows the code and opens `verificationUrl` (`<public address>/Connect?code=…`). |
| `POST /api/v1/devices/link/poll` | `{ pollToken }` → `DeviceLinkPollResponse { state: Pending \| Approved \| Denied \| Expired, login? }`. `Approved` carries the `DeviceLoginResponse` exactly once. `MatCloudClient.WaitForLinkAsync` polls until it is decided. |
| `POST /api/v1/devices/handoff` | only a device of `launcher`: `DeviceHandoffRequest { app, appVersion }` → `DeviceHandoffStart { pollToken, expiresInSeconds: 86400 }`, a sign-in for another app on the launcher's computer, already confirmed (see below). 403 for any other device, 400 (`field` = `app`) for the launcher itself, an unknown app or one that is switched off. |
| `POST /api/v1/devices/logout` | ends the token (204) |
| `GET /api/v1/account` | `AccountInfo { userName, displayName, deviceName, app, serverVersion, userId }` (`userId` since 1.36.0: the account for good; a user name can be renamed) |

### The hand-over of MatLauncher

MatLauncher signs in once; every app it installs is signed in too, without a browser:

1. Before it runs the app's setup, the launcher asks `POST /api/v1/devices/handoff` and leaves the answer for the app with
   `CloudHandoff.Write(app, new DeviceHandoff(serverUrl, pollToken, userName, expiresAt))`: one file per app in the local application data of the
   user (`%LOCALAPPDATA%\Thix\MatCloud\handoff\<app>.json`, `~/Library/Application Support/Thix/MatCloud/handoff/<app>.json`, only the user may read
   it). When the cloud cannot be reached, the app is installed anyway, just without the hand-over.
2. At its start, while it is not connected, the app looks for it (`CloudHandoff.Find(app)`: null when there is none, an expired or unreadable one is
   removed) and fetches its token with `MatCloudClient.RedeemHandoffAsync(handoff)` (the poll of the browser sign-in; the device is made now, with the
   launcher's device name and platform). It removes the file (`CloudHandoff.Remove`) when it got the token or null (used or expired), and keeps it
   when the cloud could not be asked (the next start tries again).
3. The hand-over works once and for a day; an app started later signs in as usual. Tests set `CloudHandoff.Folder` to a folder of their own.

## Der Store der Thix-Apps (contract 1.16.0)

The store of the Thix apps on thixapps.de (the MatCMS plugin thix-store) offers **personal apps** to signed-in accounts of MatLauncher. It must know
**who** is signed in, but never sees a device token: MatCloud vouches for the account with a short **ticket** that the store checks with MatCloud's
public key. MatCloud knows nothing of apps, grants or GitHub. The binding description of all three parts is MatLauncher `docs/PERSONAL-APPS.md`
(§4 ticket, §8 MatCloud); types in `Store/StoreContract.cs`, the call in `Store/MatCloudClient.Store.cs`.

| Route | What |
|---|---|
| `POST /api/v1/store/ticket` | only a device of `launcher`: `StoreTicketRequest { audience: "thixapps-store" }` → `StoreTicket { ticket, expiresAt, issuer }` (`Cache-Control: no-store`). 400 (`field` = `audience`) "Diesen Store kennt die MatCloud nicht." for another audience; 401 as every device route; 403 "Nur MatLauncher holt Anmeldungen für den Store." for a device of another app, 403 while `launcher` is switched off; 503 "Für persönliche Apps braucht die MatCloud eine öffentliche Adresse (Administration › System)." without a public address, and "… eine öffentliche Adresse mit https:// …" for an `http://` one, "Der Signaturschlüssel der MatCloud lässt sich gerade nicht lesen. …" while the active key cannot be read; 429 "Zu viele Anfragen an die MatCloud. Bitte in einer Minute noch einmal versuchen." above 30 a minute per address. |
| `GET /.well-known/jwks.json` | anonymous, without the protocol header, `Cache-Control: public, max-age=300`: `{"keys":[{"kty":"EC","crv":"P-256","x","y","kid","use":"sig","alg":"ES256"}]}` – every key that is prepared, active or retired (at most 5: the active, the prepared, then the retired ones retired last), never a private part. Answers also before the setup and during a forced password change. |

**The ticket** is a compact JWS (RFC 7515), ES256 (ECDSA P-256, SHA-256), every part base64url without padding, the signature `r‖s` (IEEE P1363,
64 bytes), at most 4096 characters. Header `{"alg":"ES256","kid":"…","typ":"JWT"}`; claims in this order: `iss` (the public address of MatCloud:
`MAT_PUBLIC_URL`, else Administration › System – never the address of a request –, without a trailing slash, `https://` only), `aud`
(`"thixapps-store"`), `sub` (`<installation>:<user id>`: 32 hex digits made once per database, then the id of the account), `name` (display name,
else user name, ≤ 100 characters), `preferred_username`, `iat`, `exp` (= `iat` + 300), `jti`. A bearer proof for five minutes: the launcher keeps it in
memory only, sends it in a JSON body over HTTPS, never in an address, never in a log, never after a redirect, and only to a store that knows the issuer.

**The keys:** one `SystemSetting` per key, `Store.SigningKey.<kid>` = `{ state: next|active|retired, createdAt, retiredAt?, x, y, privateKey? }`
(the PKCS#8 under Data Protection, purpose `MatCloud.Store.SigningKey`, the keys in `/data/keys`; deleted when the key is retired); `kid` = the JWK
thumbprint of RFC 7638. Exactly one key signs. Made at the first need (a ticket or the page). An active key whose private part cannot be read is
**never retired on its own** (a key ring that failed to load once, or two instances without a shared `/data/keys`, would cost the key for good): the
ticket route answers 503, the log has an error (once per key), the page a warning – a restart with the keys back is enough; if they are lost, the
administrator presses "Neuen Schlüssel erzeugen" (the unreadable keys are retired without their private part, a new one signs at once) and replaces
the entry in the store. **At most 5 keys** – the store refuses an entry with more, and with it its whole setting: "Neuen Schlüssel vorbereiten" refuses
a sixth key (first remove retired ones), a key made anew lets the oldest removable retired keys go, the entry and the JWKS never carry more than 5.

**The entry for the store:** Administration › Store (`/Admin/Store`) shows `{"issuer":"https://cloud.example.com","keys":[…]}` to copy into the
setting "Vertrauenswürdige MatClouds" of thix-store; the store never fetches the JWKS itself. **Rotation without an outage:** "Neuen Schlüssel
vorbereiten" (a `next` key, published, not signing) → replace the entry in the store → "Vorbereiteten Schlüssel aktivieren" (`next` → `active`, the old
one `retired` without its private key) → "Ausgemusterte Schlüssel entfernen" (10 minutes after retiring at the earliest; tickets live 5) → replace the
entry again. **Emergency** (a private key or a backup of database + `/data/keys` may be in other hands): first remove the `kid` (or the whole entry)
in the store – every ticket of it is worthless at once –, then prepare, activate, remove retired keys here and copy the new entry into the store.
A new address of MatCloud changes `iss`, a new database the installation id: for the store these are new accounts (their old grants do not move).

## Mail (contract 1.23.0) – every app

A service of the platform, not of a module: **every signed-in device of every app** may send a mail in the name of its account (an invoice of MatBill,
a document of MatPaper) without SMTP settings of its own. No grant, no code per app here; the concept for the whole family is MatDesign `docs/CLOUD.md`.

| Route | What |
|---|---|
| `GET /api/v1/mail` | `MailStatus { available, senderAddress, maxRecipients, maxMessageBytes, dailyLimit, sentToday, monthlyLimit?, sentMonth, note? }` for the account. `available: false` = this cloud has no mail server or an administrator stopped the account (`note` says why, German): the app does not offer "über MatCloud" |
| `POST /api/v1/mail/send` | `MailMessage { to[], cc?, bcc?, subject, text, html?, senderName?, replyTo?, attachments? [{ fileName, contentType, content (base64) }] }` → `MailSent { id, sentAt }` |

- **From** the cloud's sender address with `senderName` (the company; null = the display name of the account): `"Muster GmbH" <cloud@example.com>`. **Reply-To**
  is `replyTo` (the company's address). Never from the company's own address: its SPF and DKIM would fail. A header `X-MatCloud-App: <app>` names the app.
- **Limits** (`MailContract`): at most 50 recipients (to, cc and bcc; the administrator may set fewer: `maxRecipients` of the status), 20 MB per mail (the texts
  and the decoded attachments), 20 attachments, a subject of 300 characters in one line, a sender name of 100. **Administration › Mail › Grenzen** sets per account
  24 hours (default 200) and 30 days (default none), all accounts together in 24 hours (default none) and the recipients per mail; **Administration › Benutzer**
  gives one account its own 24 hours / 30 days or stops it (table `MailLimit`; no row = the defaults). Rolling windows; a refused mail counts too.
- **Answers:** 400 with `field` (`to[1]`, `subject`, `attachments[0].fileName` …), 413 too large, 403 the account is stopped, 429 a limit (24 hours, 30 days or the whole
  cloud), 503 no mail server ("Diese MatCloud versendet
  keine Mails …"), 502 the mail server refused it (its words in the message). 401/403 as every route (an app switched off cannot send).
- **How the cloud sends:** through **MatSMTP** when a broker bound `mail.smtp` (the `MATSMTP_*` variables; MatCloud consumes it optionally), else through the server
  of **Administration › Mail** (server, encryption, port, user, password under Data Protection, sender address, the limits, the accounts with their numbers, a test mail), else not at all.
- **Records:** every mail is a line of **Konto › Gesendete Mails** (when, app, device, recipients, subject, attachments, size, accepted or refused with the reason),
  for 90 days (the housekeeping removes older ones). The text and the attachments are never stored or logged. The administration sees numbers only.
- **The client:** `MatCloudClient.GetMailStatusAsync`, `SendMailAsync` (a refusal is a `CloudException` with the German message and the field).
- **In the app** (the order of MatDesign `docs/CLOUD.md`): the server of its library when it can send (MatBill → MatBill), else MatCloud when `available`, else its own
  SMTP, else the mail program; the app says where a mail goes.

## Plans – the space of an account (13.12.2026)

Every account has a **plan** (Tarif): the space for **everything** it keeps in the cloud – the data of every app (the general sync and every module,
an app switched off too) and its backups –, like the space of a phone's cloud. **Free (1 GB) is the default** of every account without a plan of its
own (made by an administrator, registered, or through MatIdentity); **for now only an administrator gives an account another plan** (Administration ›
Tarife: plans with a name and a space in GB or no limit, one is the default; Administration › Benutzer › the account › Speicher). The migration made
Free and Unbegrenzt and gave the administrators of then Unbegrenzt. The person sees the space on the overview and under Speicher.

- **507** with `{ "message", "field": "quota" }` (German: used, space, plan) for an upload that does not fit: a backup (counting what it pushes out as
  free), a push of the general sync with more than 256 KB of data, any POST/PUT/PATCH larger than 256 KB on a module's device routes (`/api/v1/<app>/…`)
  and in the browser (`/live/…` as JSON, a page as the error page "Speicher voll"). Smaller requests and every delete pass, so a full account can still
  tidy up. A module that stores files also asks itself (`ICloudStorage`, docs/MODULES.md) – the only way to weigh an upload in pieces.
- An app shows the 507's message as it is and offers to delete something; nothing is lost on the device.

## Backups (contract 1.29.0) – every app

A service of the platform like mail: every signed-in device of every app keeps backups of its data in its account, without a module and without code
per app here (`Backups/BackupContract.cs`, `MatCloudClient.Backups.cs`). A device reaches only the backups of **its own app** in its account (no grant
widens it), but those of **every device** of that app: a new computer restores what the old one backed up.

| Route | What |
|---|---|
| `GET /api/v1/backups` | `BackupList { items [BackupInfo], usedBytes, quotaBytes?, keep }`, the newest first. `BackupInfo { id, name, size, createdAt, deviceName, encrypted, sha256, ownDevice }` |
| `PUT /api/v1/backups/{name}?keep=&encrypted=` | the bytes (`application/octet-stream`, streamed, up to 2 GB in one request) → **201** `BackupInfo`; `sha256` (lower-case hex) is of the bytes as they arrived |
| `GET /api/v1/backups/{id}` | the bytes (404 unknown, or of another app or account) |
| `DELETE /api/v1/backups/{id}` | 204 |

- **Keeping:** after an upload only the last `keep` (1–10, default 10) of this app **and device** stay; the oldest go. The backups fit into the plan of the account (above, "Plans") and into their own limit: the space for backups of an account (all apps)
  is `MATCLOUD_BACKUP_QUOTA_GB` (default 10, 0 = none). An upload that does not fit, counting what it pushes out as free, is **507**; `quotaBytes` of the
  list is the smaller of the two (what the backups take now plus what is free).
- **Answers:** 400 with `field` `name` (empty, longer than 150, `/ \ : * ? " < > |` or control characters) or `keep`, 400 when fewer bytes came than
  announced, 413 above 2 GB, 507 the space is full; 401/403 as every route (an app switched off backs nothing up).
- **Encryption** is the app's: it may encrypt before the upload and says so (`encrypted=true`); the cloud stores the bytes as they come and never sees a password.
- **Where:** files in the volume, `<data>/backups/<user id>/<app>/<id>.bin` with `<id>.json` (name, device, size, SHA-256) – no table, no migration.
  **Speicher › the app › Sicherungen** lists them for the account (download, delete); deleting the app's data or the account removes them. An
  administrator sees no backups of other accounts.
- **The client:** `ListBackupsAsync`, `UploadBackupAsync(name, stream, ct, keep, encrypted)`, `DownloadBackupAsync(id, destination, ct)`,
  `DeleteBackupAsync(id, ct)`; a refusal is a `CloudException`.

## The bridge (contract 1.46.0) – MatDrive and MatFile on a server

An app at home becomes reachable at `https://<name>.<bridge domain>` without an open port: it holds a tunnel to MatCloud, which forwards the visitors. The
whole design with the app's side is MatDesign `docs/BRIDGE.md`; the types are `Bridge/BridgeContract.cs`. Only the apps `matdrive` and `matfile` (others
403), on where `MATCLOUD_BRIDGE_DOMAIN` is set and MatCloud knows its own address (`MAT_PUBLIC_URL` or Administration › System), for administrators and accounts with „Brücken erlauben“ (Administration › Benutzer).

| Route | What |
|---|---|
| `GET /api/v1/bridge` | `BridgeStatus { available, domain?, name?, address?, connected, reason? }` of this device |
| `PUT /api/v1/bridge` `{ name }` | takes the name or renames the bridge (the tunnel ends, the app connects again) → `BridgeStatus`; 400 `field name` (rules, reserved), 409 `field name` (taken, or in use by another device of the account), 403 (not available, five bridges already, too many names) |
| `DELETE /api/v1/bridge` | 204, also without a bridge |
| `GET /api/v1/bridge/tunnel` | WebSocket, the control connection: 401, 403, 409 (this device has no bridge), 400 (no WebSocket) |
| `GET /api/v1/bridge/tunnel/{id}` | WebSocket, a stream: 404 when nobody waits for the id or it is another device's |

- **Names:** 3–40 of `a-z 0-9 -` (stored in lower case), no dash at the ends, no `--` at the third and fourth place, not reserved. A name given back – by hand,
  by a rename or with its account – stays held for the account for 365 days. The name of a device that was removed can be taken by the next device of the
  account: **a new sign-in is a new device**, so the app sends its name again.
- **Control connection** (JSON as text, unknown types are ignored): the server sends `{"type":"ping"}` every 30 s, the app answers `{"type":"pong"}` (none for
  90 s: the server closes), and `{"type":"open","id":"<32 hex>"}`: within 10 s the app opens the stream. A second control connection of the device replaces
  the first (close status 1008).
- **Stream:** one HTTP/1.1 connection as binary messages. A close frame (1000) is the end of one direction, 1011 says the app's own server does not answer.
- **What the app gets:** `Host` and `X-Forwarded-Host` = the public name, `X-Forwarded-Proto`, `X-Forwarded-For` with one address; what a visitor sends of these
  (and of `Forwarded`, `X-Real-IP`, `X-Original-*`) is dropped. `Domain` is taken out of `Set-Cookie`. No limit of the size; 10 minutes without a byte end a request.
- **Limits:** 128 streams per bridge, 256 per account, 2,048 in all (503). One visitor (an address, with IPv6 its /64) runs 32 requests at once on a bridge and
  256 on all; up to 128 more wait at most 10 s, then 503. The body of a request keeps the lowest rate of Kestrel (240 bytes/s), an answer has none. Not connected, unknown: the same page (502); not picked up in time: 502 or 504.
- **The end:** the bridge given back, the device signed out or removed, the account deactivated, deleted or without the right, the app switched off – the
  tunnel and every stream of it end at once.
- **The operator:** wildcard DNS and a wildcard certificate for `*.<bridge domain>`, a proxy that keeps the `Host` (or sends `X-Forwarded-Host`), passes WebSockets
  and buffers neither way. The bridge domain should be a domain of its own: a bridged page can set cookies for the whole domain above it (Administration ›
  Brücken warns). Two bridges share theirs as well until the domain is on the Public Suffix List.

## The general sync (every app without a module)

| Route | What |
|---|---|
| `GET /api/v1/sync/changes?since=&limit=` | `SyncChangeSet { items, latest, hasMore }`: everything of the app above `since` in revision order (tombstones included), at most `limit` (≤ 200) and about 8 million characters; ask again while `hasMore` |
| `GET /api/v1/sync/wait?since=&timeout=` | long poll (≤ 30 s): `{ latest }` as soon as the app's data of the account has a revision above `since` |
| `POST /api/v1/sync/push` | `SyncPushRequest { items }` (≤ 200, each data ≤ 2,000,000 characters, body ≤ 32 MB) → `SyncPushResponse { results, latest }`; a bad item refuses the whole push (400, `field` = `items[i].key` …) |

An item: `collection` (`[a-z0-9][a-z0-9._-]{0,63}`: a kind of thing, "notes"), `key` (1–200 characters, no control characters: one thing, usually a
GUID), `data` (text the app defines: JSON, a note, base64 of encrypted bytes — the cloud does not read it, except a module's review below),
`contentHash` (optional), `updatedAt` (the change on the device), `isDeleted`; set by the cloud: `source` (the device), `revision`.

- **Last writer wins** by `updatedAt`: a push older than what the cloud has is not applied; its result has `applied: false` and `current` = the item that
  won (the app takes it). A delete is a write too: it leaves a tombstone (no data); a later write brings the item back.
- Every change takes the next number of one sequence while the app's data of the account is locked, so "everything above N" never misses a change.
- Tombstones are kept a year (every device has seen them by then).
- Collections that begin with `cloud-` are written by MatCloud only (a module that syncs on the server): a device reads them; its push into one is not
  applied (`applied: false`, `current` = the item as it is).
- A module that is a web client of the general sync reviews every push that would replace an item it has (`ICloudModule.ReviewSyncChange`; the only
  place the cloud looks into `data`): it may keep the item as it is (answered as above) or amend the data that is stored (the push is applied; its
  key, time and source stay). **ThixNote** (`notes` = `{ path, content | bytes, unprotected? }`): a protected note (`bytes`, `.txts`) becomes plain text
  (`content`, or a path not ending `.txts`) only when the push carries `"unprotected": true` – ThixNote sets it only on the one push of a deliberate
  "Schutz aufheben". Without it (an old plain copy of a device that was offline while the note was protected elsewhere) the push is not applied and the
  device gets the protected note. A delete, a change or rename of a protected note, protecting a plain note and plain changes follow the last writer.
  **The marker stays on the note while it stays plain:** the cloud keeps only the latest state of a note, so when the note is changed after the marked
  push (on a device, in the browser, renamed), a plain push without the marker over a plain note with it is stored with `"unprotected": true` added
  (every other field as pushed, `contentHash` unchanged: ThixNote hashes the text only). A device that was away therefore still sees the marker and
  takes the plain version as an unprotect instead of keeping its protected copy apart. Protecting the note again (the bytes are stored as pushed) or
  deleting it (a tombstone has no data; a note written again starts without the marker) ends it. The marker may take the stored data up to
  `,"unprotected":true` (19 characters) over the 2,000,000 a device may push – dropped once, no later push would carry it again. ThixNote's JSON
  escapes every character beyond ASCII, so written again it is never longer; only data with unescaped characters that grows beyond that is stored
  as pushed, which ends the marker (a device that was away then keeps a protected copy apart, nothing is lost).
  No change of the contract: the field lives in the app's own data. Known and accepted: a protected note that was deleted is a tombstone without data,
  so a later plain write of an old copy brings it back as plain text (the rule "a later write brings the item back"; one push cannot carry the delete
  and the plain text of one key, `Validate` refuses a key twice). And a push carries no base: a "Schutz aufheben" of an older protected version
  that is later by time replaces a protected change made meanwhile on another device (the last writer wins, as for every change), and with the
  carried marker every device then takes the plain version, also after later plain changes.
  **Release order:** a ThixNote without the marker cannot unprotect a note the cloud has protected once this rule runs: its push is refused, and
  ThixNote versions before the marker do not take the refusal back (the note stays plain on that device only and its push is refused again every
  round). So MatCloud with this rule is deployed only after the ThixNote release that sends the marker has reached the devices.

## MatDo (the module `do`): the pages write the items the apps write

MatDo's apps (ThixDo on Windows and macOS, MatDo for iPhone) keep the account's cloud list in the general sync (ThixDo docs/FORMAT.md › MatCloud:
`projects`, `labels`, `tasks` keyed by the record's id, `settings/settings`, `libraries`). Since the module `do` MatCloud's pages (`/Do`) read and write
the same items; nothing changed for the devices (no new route, no new field). What the browser writes:

- the record's JSON in ThixDo's format (compact, camelCase, no nulls), every property it does not know kept as it came; `revision` raised by one,
  `updatedBy` = `MatCloud`, `updatedAt` = the item's `updatedAt` = now, or 1 ms after the item it replaces when a device's clock was ahead (so the merged
  change wins); `contentHash` = SHA-256 hex of the compact text, as ThixDo computes it; `source` = `Web`.
- every change is made under the lock of the account's stream from the records as they are then: the task page sends the fields it showed and merges per
  field (a field the person changed wins, every other field stays what a device wrote; CONCEPT.md › Conflicts); a check-off, a reopen, a new comment
  start from the current record. The rules are MatDo's own code (the package MatDo.Domain: `TaskRules`, the parser).
- the first task into the inbox of a list that has none writes the inbox `projects/inbox` stamped 1970-01-01, so the inbox of any device wins over it.
- deleting is a tombstone (a task with its sub-tasks, a project with its tasks); a label deleted is taken out of its tasks.
- a record of a higher `formatVersion` is shown, never written.
- the board and the calendar change only what ThixDo changes for them: a card put down gets a `sectionId` (its sub-tasks too; a sub-task moved on its own
  loses `parentId`) and the `sortOrder` of its column; a task dropped on a day gets exactly that `dueDate` (time and `recurrence` stay), on "Ohne Datum"
  it loses `dueDate`, `dueTime` and `recurrence`; the switch of the view writes the project's `view` (the inbox's too).

## ThixClip (the module `clip`)

## MatDrive (the module `drive`, contract 1.4.0) – also for ThixWrite, ThixCalc, ThixShow

The files and folders of an account (`Drive/DriveContract.cs`, the calls in `Drive/MatCloudClient.Drive.cs`). Devices of `drive`, `write`, `calc` and
`show` may call these routes (see the rules above); every item has a stable `id` (a number that never changes, also when it is renamed or moved),
a file has versions and an `eTag` (`"<version id>"`) that names the current one.

| Route | What |
|---|---|
| `GET /api/v1/drive/items?parentId=&sort=&descending=&offset=&limit=` | `DriveListing { folder, ancestors, items, total, offset, limit }`: a folder (no `parentId`: the top), folders first, `sort` = `Name` \| `Modified` \| `Size` \| `Type`, `limit` ≤ 500 |
| `GET /api/v1/drive/items/{id}` | `DriveItem` with `ancestors` (the folders above it) |
| `GET /api/v1/drive/search?q=&offset=&limit=`, `GET …/recent?limit=`, `GET …/starred`, `GET …/trash` | `DriveItemPage { items, total, offset, limit }`; recent = what the account opened or saved last, in any app |
| `GET /api/v1/drive/quota` | `DriveQuota { usedBytes, quotaBytes?, trashBytes, olderVersionsBytes, maxFileBytes, maxSimpleUploadBytes, chunkBytes }` |
| `POST /api/v1/drive/folders` | `DriveFolderRequest { parentId?, name }` → 201 `DriveItem` |
| `POST …/items/{id}/rename` · `/move` · `/copy` | `{ name }` · `{ parentId? }` · `{ parentId?, name? }` → `DriveItem` (copy: 201; the bytes are shared, not copied) |
| `POST …/items/{id}/trash` · `/restore`, `DELETE …/items/{id}` | into the trash (30 days) · back (into its folder, else the top; a taken name gets a number) · for good (only from the trash, else 409) |
| `POST` / `DELETE …/items/{id}/star` | star / unstar (204) |
| `GET …/items/{id}/content` | the bytes of the current version, streamed; `ETag`, `Last-Modified`, `Range` (206/416) and `If-None-Match` (304) |
| `PUT …/items/{id}/content` | a new version, the body is the file (≤ 64 MB); **`If-Match` is required**: the ETag the app opened, or `*` |
| `POST /api/v1/drive/files?parentId=&name=&onConflict=Fail\|Rename` | a new file, the body is the file (≤ 64 MB) → 201 `DriveItem` |
| `POST /api/v1/drive/uploads` | `DriveUploadRequest { size, parentId?, name?, onConflict, itemId?, ifMatch? }` → 201 `DriveUploadState { id, size, received, chunkBytes, expiresAt }`: larger files in pieces; every check runs here first |
| `PUT …/uploads/{id}/chunk?offset=`, `GET …/uploads/{id}`, `POST …/uploads/{id}/finish`, `DELETE …/uploads/{id}` | a piece (≤ 16 MB, from `received` on; a piece again is fine) · how much arrived (resume) · done → `DriveItem` · give up |
| `GET …/items/{id}/versions`, `GET …/versions/{v}/content`, `POST …/versions/{v}/restore` | `DriveVersionList` (`number`, `size`, `eTag`, `sha256`, `createdAt`, `source` = the device, `app`) · the bytes of one · it becomes current again as a new version |
| `GET /api/v1/drive/changes?cursor=&limit=` (1.33.0) | `DriveChangePage { cursor, hasMore, reset, changes: [{ id, removed, item }] }`: what changed in the account's own Drive since the cursor (none or `"0"`: the live tree), by change number, each item once per page; `removed` (`item: null`) = trash, deleted, moved out; `limit` ≤ 1000 (500). The cursor is an opaque string (`"4711"`, `"4711:4720"` while the newest changes are younger than 5 s: they come again); `reset: true` (`cursor: "0"`, no changes) = list again from the start. A child can come before its parent. |
| `GET /api/v1/drive/changes/wait?cursor=&timeout=` (1.33.0) | `DriveChangesWait { changed, cursor }`: at once when there is something beyond the cursor, else `changed: false` after `timeout` seconds (≤ 90, default 55); a sync client keeps one open |
| `GET …/items/{id}` (1.34.0) | also `webUrl`: the item in the browser (a folder in the explorer, a file on its page, a folder in the trash in the trash) |
| `GET …/items/{id}/versions` (1.34.0) | each version also `modifiedAt` (merged saves move it), `origin` (`upload`, `app`, `webdav`, `office`, `editor`, `restore`, `copy`), `createdBy` (the person's name), `keepForever`; the bytes of a version carry `Last-Modified` = `modifiedAt` |
| `GET …/items/{id}/shares` (1.34.0, **MatDrive's own devices only**: a guest app gets 403) | `DriveShares { webUrl, links: [DriveLink], people: [DriveSharePerson], canShare }` of an item of the account's own Drive outside the trash (404 otherwise) |
| `POST …/items/{id}/links`, `PUT …/links/{linkId}`, `DELETE …/links/{linkId}` (1.34.0) | `DriveLinkRequest { password?, removePassword, expiresAt?, allowUpload, allowDownload, note? }` → 201 / 200 `DriveLink { id, url, hasPassword, expiresAt, allowUpload, allowDownload, note, visits, downloads, createdAt }` · PUT = the whole state (a password left out stays) · 204; 400 `allowUpload` on a file, `expiresAt` in the past, `password` < 6 |
| `POST …/items/{id}/people`, `PUT …/people/{shareId}`, `DELETE …/people/{shareId}` (1.34.0) | `DriveShareRequest { email, role: Viewer\|Editor }` → 201 `DriveSharePerson { id, email, name, role, createdAt }` (the exact sign-in name; 404 nobody, 409 shared already, 400 the account itself; a mail when the server sends mail) · `{ role }` → 200 · 204 |

Status codes: 400 a bad value (`field`: `name`, `parentId`, `offset` …), 403 another app or the Drive switched off, 404 not found (also an item of
another account: nothing can be probed), **409** the name is taken (case-insensitive) or a folder would go into itself, **412** `If-Match` is not the
current version, 413 too large (`MATCLOUD_DRIVE_MAX_FILE_MB`, default 2 GB; a single request 64 MB), 428 `If-Match` is missing, **507** the quota of
the account is full. 409 and 412 carry a `DriveConflict { message, field, current }` (an `ApiError` plus the item as it is now).

Names are refused, never changed: no `/ \ : * ? " < > |`, no control characters, not `.`/`..`, no space or dot at the end, none of Windows' reserved
names (`CON`, `NUL`, `COM1` …), at most 255 characters. Items are reached by id, never by a path.

**Opening and saving a document** (ThixWrite, ThixCalc, ThixShow with `MatCloudClient`):

```csharp
var recent = await client.GetDriveRecentAsync(ct);                                   // "Zuletzt verwendet"
var listing = await client.ListDriveFolderAsync(folderId, ct);                      // browse; null = the top
var etag = await client.DownloadDriveFileAsync(item.Id, fileStream, ct);             // open: keep the ETag
try
{
    item = await client.SaveDriveFileAsync(item.Id, document, etag, ct);           // save: a new version, the new item.ETag
}
catch (DriveConflictException conflict) when (conflict.IsChangedMeanwhile)         // 412: somebody saved in between
{
    // "Überschreiben":         await client.SaveDriveFileAsync(item.Id, document, conflict.Current!.ETag!, ct);
    // "Als Kopie speichern":   await client.UploadDriveFileAsync(item.ParentId, item.Name, document, DriveNameConflict.Rename, ct);
}
var created = await client.UploadDriveFileAsync(folderId, "Angebot.docx", document, DriveNameConflict.Fail, ct);   // save as (409: name taken)
```

`UploadDriveFileAsync` and `SaveDriveFileAsync` send up to 64 MB in one request and larger files in pieces of 8 MB (a broken piece is sent again after
asking how much arrived); a stream that cannot seek is spooled to a temporary file first. `DownloadDriveFileAsync` streams into the given stream.

## ThixContacts (the module `contacts`, contract 1.5.0) – also for ThixMail and ThixCalendar

The contacts live in the general sync of the app `contacts` (`Contacts/ContactsContract.cs`): collection `contacts` (key = a GUID, data =
`ContactData` as JSON: `prefix`, `givenName`, `middleName`, `familyName`, `suffix`, `nickname`, `displayName`, `company`, `department`,
`jobTitle`, `emails`/`phones`/`urls` = `[{ label, value }]`, `addresses` = `[{ label, street, postalCode, city, region, country }]`,
`birthday`/`anniversary` = `yyyy-MM-dd` or `--MM-dd`, `notes`, `photoId`, `categories`, `isFavorite`; fields an app does not know are kept)
and `contact-groups` (`ContactGroupData { name, members: [keys], notes }`). Labels: `ContactLabels` (`work`, `home`, `other`, `mobile`, `main`,
`work-fax`, `home-fax`, `pager`, `blog`, `profile`) or a label of the user's own. Pictures are not in the items:

| Route | What |
|---|---|
| `POST /api/v1/contacts/photos` | the bytes of a JPEG, PNG, GIF or WebP (≤ 5 MB) → `ContactPhotoInfo { id, contentType, size }`; `id` = SHA-256 hex, the value of `photoId` |
| `GET /api/v1/contacts/photos/{id}` | the bytes (404 when the account has none) |

**The grants (1.5.0).** The general sync takes `?app=<id>` (`SyncContract.AppParameter`; `MatCloudClient.GetChangesAsync(app, …)`, `WaitAsync(app, …)`,
`PushAsync(app, …)`): a device of `mail` reads and writes `contacts` and `calendar` of its account (and uploads pictures), a device of `calendar` reads
`contacts` (changes, wait, pictures – a push or an upload is 403). Every other combination is 403, also while the target app is switched off. The
grant covers the general sync and the picture routes only: the routes of ThixCalendar's own (`Connections`, `Disconnect`, `SyncNow`, `EventChange`)
stay for devices of `calendar` – a device of `mail` gets 403 there.

## ThixCalendar (the module `calendar`, contract 1.3.0)

ThixCalendar keeps its data in the general sync (`settings`, `accounts`, `calendars`, `events`, `answers`; types in `Calendar/CalendarContract.cs`).
An online account has a **sync mode** (`CalendarAccountItem.syncMode`): `Computers` (every computer signs in itself, as before 1.3.0 – also when it is
missing) or `Cloud` (MatCloud keeps the sign-in, protected, and syncs on the server, also while no computer runs). The default for new accounts is
`CalendarSettingsItem.defaultSyncMode` (missing = `Cloud`). For a `Cloud` account MatCloud writes `cloud-accounts` (state: `Connecting`, `Ready`,
`SignInRequired`, `Failing`), `cloud-calendars` (the provider's calendars, key = `CalendarKey(account, remoteId)`) and `cloud-events` (one item per
occurrence, −14 … +120 days, key = `EventKey(calendarKey, remoteId)`).

Only a device of `calendar`: `PUT /api/v1/calendar/connections` (`CalendarHandover { account, kind, userName, refreshToken, url }` → `CalendarCloudAccount`:
MatCloud keeps the account in step from now on; the device forgets its own sign-in), `POST /api/v1/calendar/connections/remove` (`{ account }`, 204: back to
the computers, MatCloud forgets the sign-in and removes its items), `POST /api/v1/calendar/sync` (`{ account }`, 202: sync now), `POST /api/v1/calendar/events`
(`CalendarEventChange { event, data, delete }` → `CalendarEventChangeResult { event, data }`: an event of a `Cloud` account is changed at Microsoft /
Google first, then in `cloud-events`). Refresh tokens must be of ThixCalendar's registration (`CalendarContract.MicrosoftClientId`, `GoogleClientId`).

Only a device of `clip`: `GET/PUT /api/v1/clip/settings` (`ClipSettings { retentionDays }`: 1, 7, 30, 90, 365 or 0 = forever, for the whole account),
`GET /api/v1/clip/changes?since=&limit=` (`ClipChangeSet { clips, latest, hasMore, retentionDays }`), `GET /api/v1/clip/wait`, `POST /api/v1/clip/push`
(`ClipPushRequest`/`ClipPushResponse` with `mergedInto`, `isDeleted`, `needsImage`), `PUT/GET /api/v1/clip/{syncId}/image` (PNG ≤ 25 MB),
`GET /api/v1/clip/{syncId}/thumbnail`. Rules: deleting wins; the same content (SHA-256 of the UTF-8 text / the PNG) under another SyncId is merged;
images go up after their entry; the retention is an account setting (favourites and pinned clips stay).

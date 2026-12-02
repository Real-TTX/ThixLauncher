# Persönliche Apps – verbindliche Schnittstellen (MatCloud · thix-store · ThixLauncher)

Stand 01.12.2026, überarbeitet nach der Prüfung (§11). Diese Datei ist die **eine Quelle** für die drei Umsetzungen, die parallel entstehen:

| Repository | Worktree / Branch | Was dort entsteht |
|---|---|---|
| MatCloud | `MatCloud-store-ticket`, `feature/store-ticket` | das Store-Ticket (Route, Signaturschlüssel, JWKS, Admin-Seite), Contract **1.16.0** |
| matcms-websites (Projekt-Plugin `thix-store`) | `matcms-websites-thix-store/_plugins/thix-store`, `feature/thix-store-2` | thix-store **2.0**: Konten, persönliche Apps, Freigaben, drei Routen für den Launcher, Verwaltung |
| ThixLauncher | `ThixLauncher-personal-apps`, `feature/personal-apps` | `CatalogService`, `StoreApi`, `ReleaseSignature`, Feed-Art `Store`, Cache, Status „Nicht mehr freigegeben“, UI, `tools/release-signing.js` |

Was hier steht, gilt wörtlich: Routen, JSON-Namen, Fehlercodes, Regeln für Felder, Texte. Wer davon abweichen muss, ändert zuerst diese
Datei. Jedes Repository folgt außerdem seiner eigenen `CLAUDE.md` (Bauen, Testen, Konventionen); UI-Texte Deutsch, Code und Bezeichner Englisch.

## 1. Entscheidungen des Eigentümers (bindend)

1. Persönliche Apps gibt es nur für Angemeldete: der ThixLauncher ist bei der MatCloud angemeldet, der Eigentümer gibt einzelnen Konten
   weitere Apps frei.
2. **Quelle der Wahrheit** für persönliche Apps und Freigaben ist das Plugin `thix-store` auf thixapps.de (MatCMS-Skript-Plugin) mit seiner
   Verwaltung. Die MatCloud beweist nur, **wer** angemeldet ist (das Ticket).
3. Persönliche Apps erscheinen **nur im ThixLauncher**, nie auf der Website: `/apps`, `/apps/<Kurzname>`, die Blöcke `thix_hero` und
   `thix_apps`, die Sitemap und `docs/catalog.json` zeigen weiter nur die öffentlichen Apps. Keine Besucher-Anmeldung auf der Website.
4. **Wirklich geschützt:** persönliche Apps liegen in **privaten** GitHub-Repositories. Nur der Store hält ein GitHub-Token (geheime
   Einstellung) und gibt einem berechtigten Launcher eine kurzlebige Download-Adresse und die SHA-256. Der Launcher bekommt **nie** ein
   GitHub-Token; die SHA-256 wird vor jedem Setup geprüft wie heute.
5. **Entzug:** eine installierte App bleibt, startet und lässt sich entfernen, bekommt aber keine Updates mehr; der Launcher zeigt
   „Nicht mehr freigegeben“ und entfernt nie etwas ungefragt.
6. **Granularität v1:** Sichtbarkeit je persönlicher App (Entwurf | Nur freigegeben | Alle Angemeldeten) und Freigaben je Konto. Gruppen
   kommen später (das Datenmodell lässt Platz dafür, §5.2).
7. **Eingebaute Apps** (Ergänzung 02.12.2026): auch die öffentlichen Apps des Katalogs bekommen in der Verwaltung des Stores eine Regel –
   Sichtbarkeit (Öffentlich | Alle Angemeldeten | Nur freigegeben | Ausgeblendet), Freigaben je Konto und erlaubte Systeme (§12).

## 2. Rollen und Vertrauensgrenzen

| Teil | Weiß | Weiß nie |
|---|---|---|
| MatCloud | Konto, Gerät (Token des Geräts der App `launcher`), privater Ticket-Schlüssel, Installationskennung | Apps, Freigaben, GitHub |
| Store (thixapps.de) | Aussteller + öffentliche Ticket-Schlüssel je Aussteller, Konten (Aussteller + `sub` + Name), Apps, Freigaben, GitHub-Token | Geräte-Token, Passwörter, den privaten **Release-Schlüssel** |
| CI der privaten Repositories | den privaten Release-Schlüssel (GitHub-Secret `THIX_RELEASE_SIGNING_KEY`) | Konten, Freigaben |
| ThixLauncher | Geräte-Token (DPAPI / Keychain wie heute), Ticket (nur im Speicher), Katalog seines Kontos (Cache auf Platte), die **öffentlichen** Release-Schlüssel (einkompiliert) | GitHub-Token, privaten Schlüssel, Repository-Namen persönlicher Apps |
| GitHub | private Repositories mit Release-Kanälen wie die öffentlichen Apps | wer im Launcher angemeldet ist |

**Was der Store kann und was nicht.** Der Store entscheidet, *wer* eine persönliche App sieht und lädt (Sichtbarkeit, Freigaben, kurzlebige
Adressen). Er kann **keinen Code auf einem Rechner ausführen lassen**: der Launcher installiert ein Paket nur, wenn dessen Beschreibung
(App, Kanal, Version, System, Dateiname, SHA-256) mit einem einkompilierten Release-Schlüssel signiert ist (§4.7), den nur die CI der
privaten Repositories hält. Ein übernommener Store kostet Verfügbarkeit und Geheimhaltung (Namen, Konten, Freigaben), nicht die
Integrität der Pakete. Die Restrisiken stehen in §10.

Das Ticket ist ein **Bearer-Nachweis für fünf Minuten**: wer es hat, gilt für den Store so lange als dieses Konto. Es wird nur über HTTPS im
JSON-Körper geschickt (nie in einer Adresse), nie protokolliert, nie auf Platte geschrieben und **nie einer Weiterleitung nachgeschickt**
(§7.3). Der Launcher schickt ein Ticket nur an den Store, wenn der Store den Aussteller kennt (§3.1).

## 3. Abläufe

### 3.1 Katalog holen (nach der Anmeldung, beim Start, alle 6 h, „Nach Updates suchen“, „Jetzt abrufen“)

```mermaid
sequenceDiagram
    participant L as ThixLauncher
    participant C as MatCloud
    participant S as thix-store (thixapps.de)
    L->>C: POST /api/v1/store/ticket {audience:"thixapps-store"} (Bearer Geräte-Token)
    C-->>L: 200 {ticket, expiresAt, issuer}
    L->>S: GET /thix-store/api/v1/issuers (höchstens einmal je Stunde)
    S-->>L: 200 {issuers:[SHA-256 der Aussteller]}
    L->>L: SHA-256(issuer) in der Liste? sonst IssuerUntrusted – kein Ticket an den Store
    L->>S: POST /thix-store/api/v1/catalog {ticket, platform, launcherVersion, knownLogos}
    S->>S: Ticket prüfen (Aussteller, Schlüssel des Ausstellers, Signatur, aud, exp), Konto anlegen/aktualisieren
    S-->>L: 200 {account, apps[...], generatedAt}
    L->>L: jeden Eintrag streng prüfen, Cache + Logos schreiben, mit dem eingebauten Katalog zusammenführen
```

1. `CatalogService.RefreshAsync` (Worker-Thread) holt über `CloudService.StoreTicketAsync` ein Ticket samt `issuer`. Ein noch gültiges
   Ticket (bis 60 s vor `expiresAt`) wird wiederverwendet; ein Ticket reicht für den Katalog und alle Release-Abfragen eines Durchgangs.
2. Der Launcher holt die Liste der Aussteller des Stores (`GET …/issuers`, keine persönlichen Daten in der Anfrage, im Speicher 1 h) und
   vergleicht `SHA-256(issuer)` (UTF-8, hex klein). Steht der Aussteller nicht darin: Zustand `IssuerUntrusted`, **kein** Aufruf von
   `/catalog` oder `/release`, kein Name, kein Benutzername geht an den Store.
3. Der Store prüft das Ticket (§4.6), legt beim ersten Mal das Konto an (Tabelle `accounts`, §5.2) und antwortet mit den Apps, die das Konto
   sehen darf und die ein Paket für die `platform` haben; ein Logo nur, wenn der Launcher es noch nicht mit dieser SHA-256 hat (`knownLogos`).
4. Der Launcher prüft jeden Eintrag (§6), verwirft ungültige einzeln (Log-Zeile, kein Abbruch), schreibt den Cache (§7.5) und meldet
   `CatalogService.Changed`. Danach fragt `AppService.RefreshAsync` die Versionen ab – für persönliche Apps über `/release` **ohne**
   Download-Adresse (`download: false`).

### 3.2 Installieren und aktualisieren

```mermaid
sequenceDiagram
    participant L as ThixLauncher
    participant C as MatCloud
    participant S as thix-store
    participant G as GitHub API
    participant O as release-assets / objects.githubusercontent.com
    L->>C: POST /api/v1/store/ticket (nur wenn das gehaltene Ticket < 60 s gilt)
    C-->>L: {ticket, expiresAt, issuer}
    L->>S: POST /thix-store/api/v1/release {ticket, app, platform, channel, launcherVersion, download:true}
    S->>S: Ticket prüfen, darf das Konto die App sehen?
    S->>G: GET /repos/{o}/{r}/releases/tags/{channel}-channel (Bearer GitHub-Token, 5 min im Speicher)
    S->>G: GET /repos/{o}/{r}/releases/assets/{manifestId} (octet-stream, ohne Weiterleitung, 5 min im Speicher)
    G-->>S: 302 Location – Manifest dort ohne Token lesen
    S->>G: GET /repos/{o}/{r}/releases/assets/{packageId} (nur mit download:true; Location 2 min geteilt)
    G-->>S: 302 Location
    S-->>L: 200 {version, sha256, size, fileName, signature, signatureKey, url, urlExpiresAt, installer?}
    L->>L: Signatur der Release-Aussage prüfen (§4.7) – sonst keine Installation
    L->>O: GET url (ohne Authorization, ohne Weiterleitung, höchstens size Bytes)
    L->>L: SHA-256 prüfen, dann Setup wie heute (Hand-over zur MatCloud nur bei Erstinstallation)
```

`InstallAsync` fragt `/release` mit `download: true` **unmittelbar vor dem Download** (die signierte Adresse gilt nur Minuten) und nimmt nie
die Adresse eines früheren Aufrufs. Antwortet der Download mit 403 oder 404 (Adresse abgelaufen, `DownloadException.IsExpiredUrl`, §7.6),
fragt der Launcher **einmal** neu und versucht es noch einmal.

### 3.3 Entzug

Der Eigentümer nimmt eine Freigabe weg, stellt die App auf „Entwurf“ oder sperrt das Konto. Beim nächsten Katalog fehlt die App; ist sie
installiert, wandert sie im Cache nach `retained` und zeigt „Nicht mehr freigegeben“ (§7.7): Öffnen und Deinstallieren gehen, Updates nicht.
Eine Release-Abfrage, deren Antwort **gültiges JSON mit `"error":"app_not_available"`** ist, markiert die App sofort so (ohne auf den
nächsten Katalog zu warten). Jede andere Antwort (auch ein 404 ohne diesen Körper, etwa während das Plugin aus ist oder zurückgespielt wird)
gilt als „nicht erreichbar“. Nichts wird automatisch entfernt.

## 4. Ticket und Release-Signatur

### 4.1 Format des Tickets

Kompakte JWS (RFC 7515) mit **ES256** (ECDSA P-256, SHA-256): `BASE64URL(header) . BASE64URL(payload) . BASE64URL(signature)`.
Base64url **ohne** Auffüllung (`=`), JSON in UTF-8 ohne Leerzeichen. Die Signatur ist `r‖s` mit je 32 Bytes (IEEE P1363, 64 Bytes – in .NET
`DSASignatureFormat.IeeeP1363FixedFieldConcatenation`, nicht DER). Ein Ticket ist höchstens **4096 Zeichen** lang.

Header (genau diese Felder, in dieser Reihenfolge geschrieben):

```json
{"alg":"ES256","kid":"Wm9Yc3V4aWZxZ0l0b1ZlS2dUeU9lN2Q0bU1aQ3R3","typ":"JWT"}
```

Payload (Claims, in dieser Reihenfolge geschrieben):

```json
{"iss":"https://cloud.example.com","aud":"thixapps-store","sub":"3f9c0a7e5b1d4c2e8a6f9b0c1d2e3f4a:42","name":"Anna Beispiel","preferred_username":"anna","iat":1796112000,"exp":1796112300,"jti":"5c0f7c3e9a3b4f6e8f1d2a7b6c5d4e3f"}
```

| Claim | Inhalt |
|---|---|
| `iss` | die **öffentliche Adresse** der MatCloud: `MatPlatformSettings.AppPublicUrl` (`MAT_PUBLIC_URL`), sonst `SystemService.PublicUrlAsync` – **ohne** den Rückgriff auf die Adresse der Anfrage aus `DeviceEndpoints.BaseUrlAsync` –, ohne `/` am Ende. Muss mit `https://` beginnen. Leer oder `http://` → kein Ticket (503, §8.1). `/Admin/Store` zeigt genau diesen Wert. |
| `aud` | immer der String `"thixapps-store"` (`StoreContract.Audience`) |
| `sub` | `<Installation>:<User.Id>`: die Installationskennung der MatCloud (32 Zeichen hex klein, zufällig, einmal erzeugt, §4.2) und die `Id` des Kontos als Dezimalzahl. Innerhalb einer Datenbank kommt eine Id nie wieder (Konten werden nur weich gelöscht); eine neu aufgesetzte Datenbank hat eine neue Installationskennung, ihre Konten erben also keine alten Freigaben. |
| `name` | `User.DisplayName`, leer → `User.UserName` (auf 100 Zeichen gekürzt) |
| `preferred_username` | `User.UserName` |
| `iat` | Ausstellzeit, Unix-Sekunden (UTC) |
| `exp` | `iat + 300` (`StoreContract.TicketLifetimeSeconds`) |
| `jti` | `Guid.NewGuid().ToString("N")` – nur zur Zuordnung in Protokollen |

### 4.2 Schlüssel, `kid` und Installationskennung (MatCloud)

- **Ein `SystemSetting` je Schlüssel** unter `Store.SigningKey.<kid>` (Schlüssel ≤ 64 Zeichen: 17 + 43). Der Wert (JSON, ≤ 2000 Zeichen wie
  jede `SystemSetting.Value`): `{ "state": "active"|"next"|"retired", "createdAt", "retiredAt"?, "x", "y", "privateKey"? }`. `privateKey`
  ist das PKCS#8 des Schlüssels, mit Data Protection geschützt (Purpose `MatCloud.Store.SigningKey`, dieselben Schlüssel im Datenordner
  `/data/keys` wie das Cookie und `CalendarKeys`), Base64 (≈ 300 Zeichen). `x` / `y` sind die öffentlichen Koordinaten (base64url, je
  32 Bytes). **Beim Ausmustern wird `privateKey` gelöscht** (für die JWKS reichen `x`/`y`).
- **Installationskennung:** `SystemSetting` `Store.Installation` = 32 Zeichen hex klein (`RandomNumberGenerator`), beim ersten Bedarf
  erzeugt; ein zweites gleichzeitiges Anlegen scheitert am eindeutigen Index von `Key` und liest dann den gespeicherten Wert.
- `kid` = **JWK-Thumbprint nach RFC 7638**: SHA-256 über genau
  `{"crv":"P-256","kty":"EC","x":"<x>","y":"<y>"}` (ohne Leerzeichen), base64url.
- Fehlt beim ersten Bedarf (Ticket oder Admin-Seite) ein aktiver Schlüssel, erzeugt die MatCloud einen (`ECDsa.Create(ECCurve.NamedCurves.nistP256)`)
  im Zustand `active` – unter einer Sperre im Singleton `StoreSigningKeys`; danach wird neu gelesen. Gibt es (etwa nach zwei Instanzen)
  mehr als einen `active`, bleibt der mit dem frühesten `createdAt` aktiv, die anderen werden `retired`.
- Lässt sich ein geschützter Schlüssel nicht entschlüsseln, bleibt er **unverändert** (mit `privateKey`): Data Protection unterscheidet
  einen für immer verlorenen Schlüssel nicht von einem, der einmal nicht lädt. Ist es der aktive, gibt es kein Ticket – die Route antwortet
  `503` „Der Signaturschlüssel der MatCloud lässt sich gerade nicht lesen. Bitte später noch einmal versuchen oder die Administration
  fragen.“, die MatCloud schreibt je `kid` einen Fehler ins Log, und ein vorübergehender Fehler heilt bei der nächsten Anfrage von selbst.
  Die Admin-Seite markiert ihn „aktiv, nicht lesbar“ und bietet **„Neuen Schlüssel erzeugen“** an (nur Administratoren, mit Rückfrage, nur
  solange der aktive Schlüssel nicht lesbar ist): die unlesbaren Schlüssel werden `retired` (ohne `privateKey`), ein neuer signiert sofort,
  danach den Eintrag im Store ersetzen. Bei mehreren `active`/`next` bleibt der erste lesbare (sonst der erste).
- **Höchstens 5 Schlüssel** (`StoreJwk.MaxKeys`, wie die 1–5 des Stores): Eintrag und JWKS nennen höchstens 5 (aktiv, vorbereitet, dann die
  zuletzt ausgemusterten). „Neuen Schlüssel vorbereiten“ wird bei 5 Schlüsseln abgelehnt: „Der Store nimmt höchstens 5 Schlüssel je
  MatCloud an. Erst die ausgemusterten Schlüssel entfernen.“; „Neuen Schlüssel erzeugen“ entfernt dafür die ältesten entfernbaren.

### 4.3 JWKS und der Eintrag für den Store

`GET /.well-known/jwks.json` (anonym, ohne Protokoll-Header, `Cache-Control: public, max-age=300`, `application/json`): alle Schlüssel in den
Zuständen `next`, `active`, `retired`, nie `d`:

```json
{"keys":[{"kty":"EC","crv":"P-256","x":"…","y":"…","kid":"…","use":"sig","alg":"ES256"}]}
```

Erreichbar auch vor der Einrichtung und bei erzwungenem Passwortwechsel: `SetupRedirect.IsOpen` und `ForcePasswordChange` lassen
`/.well-known` durch (§8.1).

Der Store holt diese Adresse **nie** selbst. `/Admin/Store` zeigt zum Kopieren den **Eintrag für den Store**, der Aussteller und Schlüssel
zusammenbindet:

```json
{"issuer":"https://cloud.example.com","keys":[{"kty":"EC","crv":"P-256","x":"…","y":"…","kid":"…","use":"sig","alg":"ES256"}]}
```

### 4.4 Rotation (ohne Ausfall) und Notfall

1. Admin-Seite der MatCloud: **„Neuen Schlüssel vorbereiten“** → ein Schlüssel `next` (veröffentlicht, signiert noch nicht). Höchstens einer.
2. Der Administrator ersetzt den Eintrag dieser MatCloud in der Store-Einstellung `trustedIssuers` (jetzt zwei Schlüssel).
3. **„Vorbereiteten Schlüssel aktivieren“** → `next` wird `active`, der bisherige `active` wird `retired` (`retiredAt` = jetzt, `privateKey` gelöscht).
4. **„Ausgemusterte Schlüssel entfernen“** – erst 10 Minuten nach `retiredAt` möglich (Tickets leben 5 Minuten); danach den Eintrag im Store
   **erneut ersetzen**. Pflicht, nicht Kür: der Store kennt keinen Zustand eines Schlüssels; was in `trustedIssuers` steht, gilt.

Es signiert immer genau der eine `active`-Schlüssel.

**Notfall (privater Schlüssel oder ein Backup aus Datenbank + `/data/keys` kann in fremden Händen sein):** zuerst im Store den `kid` aus
`trustedIssuers` entfernen (oder den ganzen Eintrag) – damit ist jedes Ticket damit sofort wertlos –, dann in der MatCloud „Neuen Schlüssel
vorbereiten“ → „aktivieren“ → „Ausgemusterte entfernen“ und den neuen Eintrag in den Store übernehmen. Die 10-Minuten-Wartezeit gilt auch
hier (sie schadet nicht: der alte Schlüssel gilt im Store schon nicht mehr und kann ohne `privateKey` nicht signieren); sind schon 5
Schlüssel da, lässt sich erst nach ihr ein neuer vorbereiten. Die Status-Seite des Stores zeigt je `kid` „zuletzt benutzt“ (seit dem Start des
Plugins, im Speicher), so fällt ein fremder Gebrauch auf.

### 4.5 Uhren

Der Store lässt **60 Sekunden** Abweichung zu: gültig, solange `now ≤ exp + 60` und `iat ≤ now + 60`. Außerdem muss `0 < exp − iat ≤ 600`
sein (ein länger lebendes Ticket wird abgewiesen, auch wenn es richtig signiert ist). Die MatCloud setzt `iat` auf ihre Uhr (UTC, ganze
Sekunden). Der Launcher wertet das Ticket nicht aus; er verwendet es bis 60 s vor `expiresAt` aus der Antwort der MatCloud.

### 4.6 Was der Store prüft (in dieser Reihenfolge)

1. Ticket ist ein String, 1–4096 Zeichen, genau drei Teile mit `.`, jeder Teil gültiges base64url. Sonst `401 ticket_invalid`.
2. Header ist ein JSON-Objekt; `alg` ist genau `"ES256"` (also auch nie `none`/`HS256`); `kid` ist ein String; ein Feld `crit` führt zur
   Ablehnung; `jku`, `x5u`, `jwk` im Header werden ignoriert und nie abgerufen. Sonst `401 ticket_invalid`.
3. Payload ist ein JSON-Objekt mit einem String `iss`. **Noch ungeprüft** wird `iss` (ohne `/` am Ende, Ordinal) mit den Ausstellern aus
   `trustedIssuers` verglichen; fehlt er dort → `403 issuer_untrusted`. Aus einem solchen Ticket wird **nichts** gespeichert oder
   protokolliert (kein Konto, kein Name, kein `iss` im Log). Kein JSON-Objekt / kein `iss` → `401 ticket_invalid`.
4. Ein Schlüssel mit diesem `kid` steht **beim Eintrag dieses Ausstellers** (Auswahl nach (`iss`, `kid`)). Sonst `401 ticket_invalid`.
5. Signatur über die ASCII-Bytes `header.payload` mit `ECDsa.VerifyData(…, HashAlgorithmName.SHA256, DSASignatureFormat.IeeeP1363FixedFieldConcatenation)`;
   die Signatur muss genau 64 Bytes haben. Sonst `401 ticket_invalid`.
6. `aud` ist `"thixapps-store"` (ein String; ein Array, das ihn enthält, wird auch angenommen). Sonst `401 ticket_invalid`.
7. `iat`, `exp` sind ganze Zahlen; Zeitregeln aus §4.5. Abgelaufen → `401 ticket_expired`, sonst falsch → `401 ticket_invalid`.
8. `sub` entspricht `^[A-Za-z0-9._:-]{1,80}$`; `name`, `preferred_username` (optional) werden auf 100 Zeichen gekürzt, Steuerzeichen
   entfernt; `jti` ist ein String bis 64 Zeichen (nicht auf Wiederverwendung geprüft: das Ticket gilt bewusst mehrfach innerhalb seiner
   fünf Minuten). Sonst `401 ticket_invalid`.

Konto = (`iss`, `sub`). Ein **gesperrtes** Konto (§5.2) sieht keine persönlichen Apps (Katalog leer, Release `404 app_not_available`).
Nach Schritt 5 merkt sich der Store je (`iss`, `kid`) den Zeitpunkt der letzten Verwendung im Speicher (Status-Seite).

### 4.7 Die Release-Signatur (CI → Store → Launcher)

Der Store bürgt nicht für den Inhalt eines Pakets. Das tut eine Signatur, die die **CI des privaten Repositories** beim Veröffentlichen
schreibt und die der Store unverändert weiterreicht.

- **Schlüssel:** ECDSA P-256. Der private Schlüssel liegt nur als GitHub-Secret `THIX_RELEASE_SIGNING_KEY` (PKCS#8 PEM) in den privaten
  Repositories der persönlichen Apps – nie auf thixapps.de, nie in der MatCloud. Der öffentliche Schlüssel ist im Launcher einkompiliert:
  `ReleaseSignature.Keys` (Infrastructure, `kid` = RFC-7638-Thumbprint → `x`, `y`). Mehrere Schlüssel sind erlaubt (Wechsel mit einem
  Launcher-Update). Erzeugt wird das Paar mit `node tools/release-signing.js new` im ThixLauncher-Repository (gibt den PEM für das Secret
  und die C#-Zeile für `ReleaseSignature.Keys` aus; nichts davon wird ins Repository geschrieben). Ohne Schlüssel in `ReleaseSignature.Keys`
  installiert der Launcher **keine** persönliche App (Text §7.7). Seit dem 2. Dezember 2026 steht dort der Schlüssel `T24IS5yx…` des
  Eigentümers.
- **Aussage:** die UTF-8-Bytes dieser sieben Zeilen, mit `\n` verbunden, ohne `\n` am Ende:

  ```
  thix-release-v1
  <appId>
  <channel>
  <version>
  <platform>
  <fileName>
  <sha256 hex klein>
  ```

- **Signatur:** ES256 über die Aussage, IEEE P1363 (64 Bytes), base64url ohne `=`. Die CI schreibt sie ins Manifest des Kanals neben das
  Paket: `packages[platform] = { "file", "sha256", "signature", "signatureKey" }` (`signatureKey` = `kid`). `node tools/release-signing.js
  sign --app … --channel … --version … --platform … --file … --sha256 …` (Schlüssel aus der Umgebungsvariablen
  `THIX_RELEASE_SIGNING_KEY`) gibt beide Werte aus; die CI der privaten Repositories nimmt eine Kopie dieses Skripts.
- **Store:** reicht `signature` und `signatureKey` aus dem Manifest unverändert weiter (Form: base64url, 86 Zeichen; `kid` 43 Zeichen;
  fehlt eins → `github_failed`, Log „Manifest ohne Signatur“). Er prüft die Signatur nicht (er kennt keinen Release-Schlüssel).
- **Launcher:** baut die Aussage aus **seinen** Werten (`app.Id`, angefragter Kanal, `version` der Antwort, `UpdateService.PlatformKey`,
  `fileName`, `sha256`) und prüft sie mit dem Schlüssel `signatureKey` aus `ReleaseSignature.Keys`. Unbekannter Schlüssel oder falsche
  Signatur → kein Download, keine Installation, kein „Update verfügbar“ (`FeedException`, Text §7.7). Danach SHA-256 der Datei wie heute.

## 5. thix-store 2.0 (MatCMS-Skript-Plugin, thixapps.de)

`meta.json`: `"Version": "2.0"`, die Beschreibung ergänzt um „persönliche Apps für angemeldete Konten des ThixLaunchers (nur im Launcher,
nie auf der Website)“. Neue Dateien neben `store.csx`/`apps.csx` sind erlaubt (z. B. `personal.csx`, `ticket.csx`, `github.csx`,
`personal-admin.csx`, über `#load` in `plugin.csx`). Jeder neue Text steht in `TsText.Rows` **mit Deutsch und Englisch**.
Voraussetzung auf thixapps.de: ein MatCMS ab dem 10.11.2026 (Commit `bbe16620`, bringt `PublicRouteOptions.DuringMaintenance`) – §5.9.

### 5.1 Einstellungen (`b.Settings`)

| Schlüssel | Art | Label (de) | Vorgabe / Hilfe |
|---|---|---|---|
| `catalogUrl`, `cacheMinutes` | wie bisher | | unverändert |
| `personalEnabled` | Bool | „Persönliche Apps anbieten“ | `false`. Aus: alle drei Launcher-Routen antworten `503 store_not_configured`. |
| `trustedIssuers` | TextArea | „Vertrauenswürdige MatClouds“ | leer. Hilfe: „Den Eintrag für den Store von der Seite Administration › Store der MatCloud hier einfügen. Mehrere MatClouds als JSON-Array solcher Einträge.“ |
| `githubToken` | Secret | „GitHub-Token (nur Lesen)“ | Hilfe: „Fine-grained Token mit ‚Contents: Read-only‘ für die privaten Repositories der persönlichen Apps. Es verlässt diesen Server nie.“ |

`trustedIssuers` ist ein Eintrag `{"issuer","keys"}` (§4.3) oder ein Array davon. Regeln (sonst gilt die **ganze** Einstellung als fehlerhaft):
`issuer` beginnt mit `https://`, ohne `/` am Ende gespeichert, eindeutig; `keys` ist ein Array (auch `{"keys":[…]}` wird angenommen) mit
1–5 JWKs; jedes JWK hat `kty` `EC`, `crv` `P-256`, `x`/`y` je 32 Bytes, **`kid` gleich dem RFC-7638-Thumbprint** (ein fehlender oder
abweichender `kid` wird abgelehnt), kein `d`, `alg` fehlt oder ist `ES256`, `use` fehlt oder ist `sig`; kein `kid` doppelt beim selben
Aussteller.

Eingerichtet heißt: `personalEnabled` an, `trustedIssuers` fehlerfrei mit mindestens einem Aussteller, `githubToken` nicht leer. Fehlt etwas
→ `503 store_not_configured`. Die Einstellungen kann das Plugin nur lesen; die Status-Seite (§5.4) zeigt, was sie daraus liest
(„https://cloud.example.com: 2 Schlüssel – kid … (zuletzt benutzt …), kid …“ bzw. den Fehler).

### 5.2 Tabellen (`b.Data.Table`; nie gelöscht, nie umgetypt – nur ergänzen)

`accounts`

| Spalte | Typ | |
|---|---|---|
| `issuer` | Text, required | `iss` des Tickets |
| `subject` | Text, required | `sub` |
| `name` | Text | `name` (bei jedem Kontakt aktualisiert; Steuerzeichen entfernt, ≤ 100) |
| `user_name` | Text | `preferred_username` (ebenso) |
| `first_seen` | Timestamp, required | erstes gültiges Ticket |
| `last_seen` | Timestamp | höchstens einmal pro Minute geschrieben |
| `last_launcher_version` | Text | aus der Anfrage, nur wenn `^[A-Za-z0-9.+-]{1,40}$`, sonst nicht geschrieben |
| `last_platform` | Text | `win-x64` \| `osx-arm64` \| `osx-x64` |
| `blocked` | Bool, Default `0` | gesperrt: sieht keine persönlichen Apps |
| `note` | Text | Notiz des Administrators (≤ 500) |

UniqueIndex(`issuer`, `subject`). Ein Konto entsteht **nur** durch ein gültiges Ticket (kein Anlegen von Hand in v1). **Anlegen ohne
Wettlauf:** `FindAsync` → fehlt das Konto, `InsertAsync` in `try`/`catch`; scheitert das Einfügen (zwei gleichzeitige erste Anfragen, der
eindeutige Index), wird erneut gesucht und das gefundene Konto genommen – nie ein 500.

`personal_apps`

| Spalte | Typ | Regel (§6) |
|---|---|---|
| `app_id` | Text, required, unique | `id`; nach dem Anlegen nicht mehr änderbar |
| `short_name` | Text, required, unique | `shortName` |
| `name`, `tagline`, `description`, `icon` | Text | |
| `repository` | Text | `owner/name` des **privaten** Repositories (§6 `repository`); verlässt den Server nie; leer = noch nicht eingerichtet (dann bleibt die App `draft`) |
| `manifest_file` | Text | Vorgabe `<app_id>-update.json`; sicherer Dateiname, endet auf `.json` |
| `pattern_win_x64`, `pattern_osx_arm64`, `pattern_osx_x64` | Text | leer = kein Paket für dieses System |
| `windows_executable`, `windows_uninstall_key` | Text | |
| `windows_quiet_arguments` | Text | leer = Setup fragt selbst |
| `mac_bundle_name`, `mac_bundle_id` | Text | |
| `cloud_app` | Text | leer oder Kennung einer App der MatCloud |
| `logo_png` | Text | Base64 des PNG (§6) oder leer |
| `logo_sha256` | Text | SHA-256 hex klein der PNG-Bytes |
| `visibility` | Text, required, Default `draft` | `draft` \| `granted` \| `signed_in` |
| `updated_at` | Timestamp | jede Änderung |

(Keine Spalte für einen MSI-UpgradeCode: persönliche Apps haben in v1 keinen, §6.)

`grants`

| Spalte | Typ | |
|---|---|---|
| `account` | Int, required | `accounts.id` |
| `app` | Int, required | `personal_apps.id` |
| `granted_at` | Timestamp, required | |
| `granted_by` | Text | Name des Administrators (`ctx.User.Name`); leer (Operation aus Cloud/MCP) → `"Operation"` |

UniqueIndex(`account`, `app`). Wird eine App gelöscht, gehen ihre Freigaben in derselben Transaktion (`InTransactionAsync`). Gruppen
(später) bekommen eigene Tabellen `groups`/`group_members`/`group_grants`; `grants` bleibt.

`events` (Protokoll der Zugangsänderungen, nur Anhängen)

| Spalte | Typ | |
|---|---|---|
| `at` | Timestamp, required | |
| `actor` | Text | wie `granted_by` |
| `action` | Text, required | `grant` \| `revoke` \| `visibility` \| `block` \| `unblock` \| `app_delete` \| `app_restore` |
| `account` | Int | betroffenes Konto oder leer |
| `app` | Text | `app_id` oder leer |
| `detail` | Text | sprachneutral (≤ 200), angezeigt über Texte: `visibility` die Codes `granted → draft`, `app_restore` die Sichtbarkeit, `app_delete` die Zahl der Freigaben |

Sichtbarkeit für ein Konto K und eine App A: `A.visibility = signed_in` **oder** (`A.visibility = granted` **und** es gibt `grants(K, A)`),
und K ist nicht `blocked`. `draft` sieht niemand (auch nicht mit Freigabe).

### 5.3 Die Routen für den Launcher

`/store/api/…` ist **nicht** frei: das MatCMS-Plugin `matcms-store` belegt `/store/api/catalog`. Deshalb:

- `GET /thix-store/api/v1/issuers` – `b.Route(path, handler, new PublicRouteOptions { Methods = PluginMethod.Get, DuringMaintenance = true, DefaultLanguageOnly = true })`
- `POST /thix-store/api/v1/catalog` und `POST /thix-store/api/v1/release` – `new PublicRouteOptions { Methods = PluginMethod.Post, Webhook = true, DuringMaintenance = true, DefaultLanguageOnly = true }`.
  `Webhook = true`, weil nur so der rohe JSON-Körper ankommt (`ctx.Request.Body` / `Json()`), ohne Layout geantwortet wird und das
  Formular-Limit von 20 POST/min nicht greift; die Limits pflegt das Plugin selbst (§5.5).

POST-Anfrage: `Content-Type: application/json`, Körper ≤ **16 KB** (größer → `413 too_large`). Die **eigenen** Antworten des Plugins sind
`PluginResult.Json(…, status)` mit `Cache-Control: no-store` (bei `issuers`: `public, max-age=3600`). Kein CORS (der Launcher ist kein
Browser). Eine Methode, die die Route nicht nimmt, ist 404.

**Antworten des Hosts statt des Plugins:** MatCMS antwortet vor bzw. nach dem Handler selbst mit `text/plain` – `429 Too many requests`
(Webhook-Limit des Hosts, 600/min je Adresse), `413 Payload too large` (Körper > 1 MB), `500 Internal server error` (Ausnahme im Handler),
und während eines Zurückspielens kann jede Route ein allgemeines 404 liefern. Der Launcher wertet einen Körper nur, wenn er JSON mit
`error` ist; sonst zählt allein der Status (§7.3).

**Aussteller** – Antwort `200`:

```json
{"issuers":["b4c1…64 hex…"]}
```

SHA-256 (hex klein) über die UTF-8-Bytes jedes Ausstellers aus `trustedIssuers` (ohne `/` am Ende). Keine Adresse im Klartext.

**Katalog** – Anfrage:

```json
{"ticket":"eyJ…","platform":"win-x64","launcherVersion":"0.1.42-20261116","knownLogos":{"thixlab":"9f86d081884c7d659a2feaa0c55ad015a3bf4f1b2b0b822cd15d6c15b0f00a08"}}
```

`platform` ∈ `win-x64`, `osx-arm64`, `osx-x64` (sonst `400 bad_platform`). `launcherVersion` passt zu `^[A-Za-z0-9.+-]{1,40}$` (sonst wird
sie nicht gespeichert, kein Fehler). `knownLogos` (optional): ≤ 100 Einträge `id → sha256` der Logos, die der Launcher schon hat.
Antwort `200`:

```json
{
  "account": { "key": "1e0f…64 hex…", "name": "Anna Beispiel", "userName": "anna" },
  "generatedAt": "2026-12-01T10:00:00Z",
  "apps": [
    {
      "id": "thixlab",
      "shortName": "lab",
      "name": "ThixLab",
      "tagline": "Experimente, die noch nicht öffentlich sind",
      "description": "Erster Absatz.\nZweiter Absatz.",
      "icon": "flask",
      "windowsExecutable": "ThixLab.exe",
      "windowsUninstallKey": "ThixLab",
      "windowsQuietInstallArguments": "--update",
      "macBundleName": "ThixLab.app",
      "macBundleId": "info.schmoldt.thixlab",
      "cloudApp": null,
      "packagePatterns": { "win-x64": "^ThixLabSetup\\.exe$", "osx-arm64": "^ThixLab-macOS-arm64\\.zip$", "osx-x64": "^ThixLab-macOS-x64\\.zip$" },
      "logo": { "sha256": "9f86d081884c7d659a2feaa0c55ad015a3bf4f1b2b0b822cd15d6c15b0f00a08", "png": null },
      "updatedAt": "2026-11-30T18:12:00Z"
    }
  ]
}
```

- `account.key`: SHA-256 (hex klein) über UTF-8 `iss + "|" + sub` – die Kennung des Kontos für den Cache des Launchers (§7.5).
- `apps`: nur die für das Konto sichtbaren Apps (§5.2), die für `platform` ein Muster haben und ein `repository` haben, nach `name`
  sortiert, höchstens 100.
- Ein Feld ohne Wert ist `null` (nicht weggelassen); `packagePatterns` enthält nur Systeme mit Muster; `logo` ist `null` ohne Logo;
  `logo.png` ist `null`, wenn `knownLogos[id]` gleich `logo.sha256` ist, sonst Base64 des PNG.
- `repository`, `manifest_file`, Sichtbarkeit, Freigaben und andere Konten werden **nie** ausgeliefert.
- Leere Liste ist eine gültige Antwort (`"apps": []`), auch für ein gesperrtes Konto.
- Nebenwirkung: Konto anlegen/aktualisieren (§5.2).

**Release** – Anfrage:

```json
{"ticket":"eyJ…","app":"thixlab","platform":"win-x64","channel":"release","launcherVersion":"0.1.42-20261116","download":true}
```

`channel` ∈ `release`, `nightly` (sonst `400 bad_channel`). `download` (Bool, fehlt = `false`): nur mit `true` holt der Store eine
signierte Adresse. Antwort `200`:

```json
{
  "app": "thixlab",
  "version": "0.3.7-20261130",
  "buildNumber": 7,
  "channel": "release",
  "publishedAt": "2026-11-30T17:55:00Z",
  "fileName": "ThixLabSetup.exe",
  "size": 41234567,
  "sha256": "3a7bd3e2360a3d29eea436fcfb7e44c735d117c42d1c1835420b6b9942dd4f1b",
  "signature": "…86 Zeichen base64url…",
  "signatureKey": "Q2xhdWRlUmVsZWFzZUtleUtpZEV4YW1wbGUxMjM0NTY",
  "url": "https://release-assets.githubusercontent.com/github-production-release-asset/…",
  "urlExpiresAt": "2026-12-01T10:04:00Z",
  "installer": { "autostart": { "default": false } }
}
```

- `version`, `buildNumber`, `publishedAt`, `installer` aus dem Manifest des Kanals (dasselbe Format wie die öffentlichen Feeds:
  `UpdateManifest` des Launchers). `installer` nur, wenn das Manifest ein JSON-Objekt `installer` (≤ 8 KB) hat; sonst fehlt das Feld.
  `publishedAt` darf `null` sein; der Store gibt es nur weiter, wenn es ISO 8601 **mit Zeitzone** ist (sonst `null`, und „GitHub prüfen“
  zeigt einen Hinweis). Der Launcher nimmt ein unlesbares `publishedAt` ebenfalls als `null` und lehnt die Release deshalb nie ab.
- `sha256`, `signature`, `signatureKey` aus `packages[platform]` des Manifests (§4.7); `sha256` 64 Hex-Zeichen, **klein**. `size` aus dem
  Asset der GitHub-API.
- `url`, `urlExpiresAt` nur bei `download: true`, sonst `null`. `url` = die `Location` der GitHub-API (§5.6); `urlExpiresAt` = Zeitpunkt des
  Holens dieser `Location` + 4 Minuten (vorsichtig unter GitHubs ~5 Minuten).
- Nebenwirkung: `last_seen` des Kontos wie beim Katalog.

**Fehler** (Antworten des Plugins) – Körper `{"error":"<code>","message":"<deutscher Satz>"}`:

| Status | `error` | `message` | Wann |
|---|---|---|---|
| 400 | `bad_request` | „Die Anfrage ist ungültig.“ | kein JSON-Objekt, Feld fehlt oder falscher Typ, `app` passt nicht zu §6 |
| 400 | `bad_platform` | „Dieses System kennt der Store nicht.“ | |
| 400 | `bad_channel` | „Diesen Kanal kennt der Store nicht.“ | |
| 401 | `ticket_invalid` | „Die Anmeldung konnte nicht geprüft werden.“ | §4.6 |
| 401 | `ticket_expired` | „Die Anmeldung ist abgelaufen.“ | §4.6 Schritt 7 |
| 403 | `issuer_untrusted` | „Diese MatCloud ist für persönliche Apps nicht freigeschaltet.“ | §4.6 Schritt 3 |
| 404 | `app_not_available` | „Diese App ist für dein Konto nicht freigegeben.“ | unbekannt, Entwurf, nicht freigegeben, Konto gesperrt, ohne `repository` – **immer dieselbe Antwort**, damit nichts erraten werden kann |
| 404 | `no_build` | „Für dieses System gibt es in diesem Kanal noch keinen Build.“ | erst **nach** bestätigter Sichtbarkeit: kein Muster für `platform`, kein Release `<channel>-channel`, kein Manifest, Manifest ohne Paket für `platform` |
| 413 | `too_large` | „Die Anfrage ist zu groß.“ | Körper > 16 KB |
| 429 | `rate_limited` | „Zu viele Anfragen. Bitte in einer Minute noch einmal versuchen.“ | §5.5 (Grenzen je Adresse/Konto) |
| 502 | `github_failed` | „Der Store kann die App gerade nicht von GitHub laden.“ | GitHub 401/404 am Asset/5xx/Zeitüberschreitung, Manifest ungültig oder ohne Signatur, Dateiname passt nicht zum Muster, SHA-256 von Manifest und Asset-`digest` verschieden, `size` außerhalb 1 B–1 GiB, `Location` fehlt oder Host nicht erlaubt |
| 503 | `store_busy` | „Der Store ist gerade ausgelastet. Bitte später noch einmal versuchen.“ | §5.5 (Grenze für GitHub-Aufrufe, GitHub-Limit, `Retry-After` von GitHub) |
| 503 | `store_not_configured` | „Persönliche Apps sind im Store noch nicht eingerichtet.“ | §5.1 |

Die Prüfreihenfolge: Größe → Rate-Limit je Adresse → JSON → eingerichtet? → Ticket → Rate-Limit je Konto → Felder → Sichtbarkeit →
Rate-Limit für Adressen (`download: true`) → GitHub. Details zu einem 502/503 nur ins Plugin-Log (`ctx.Log`), nie in die Antwort.

### 5.4 Verwaltung (Admin › Thix-Store)

Der Abschnitt `b.Admin.Section("ts.nav", "ti-apps")` bekommt Tabs; Detailseiten ohne Tab gehören zum Tab, mit dessen Muster sie beginnen.
**Jeder Wert aus einem Ticket oder einer Anfrage** (`name`, `user_name`, `subject`, `last_launcher_version`, `issuer`) wird nur über
`Ui.*`-Bausteine oder `E()` (HTML-kodiert) ausgegeben, nie über `Ui.Html` oder von Hand gebautes HTML.

| Seite (`/admin/p/thix-store/…`) | Tab | Inhalt |
|---|---|---|
| `status` | „Status“ | wie bisher (öffentlicher Katalog) **plus** Karte „Persönliche Apps“: eingerichtet ja/nein mit Grund, je Aussteller die gelesenen Schlüssel (kid, „zuletzt benutzt“), Token gesetzt ja/nein (nie der Wert), GitHub-Aufrufe der letzten Stunde und `X-RateLimit-Remaining`, Zahl der Apps / Konten / Freigaben; Karte „Letzte Änderungen am Zugang“ (die neuesten 50 Zeilen aus `events`) |
| `apps` | „Persönliche Apps“ | Tabelle Name · Kennung · Sichtbarkeit · Konten (Zahl der Freigaben) · Geändert; Suche; Knopf „Neue App“ |
| `apps/new` | – | Formular (unten), „Anlegen“ / „Abbrechen“ |
| `apps/{id}` | – | Formular (unten); Karte „Logo“ (Ui.File, accept `image/png`, „Hochladen“, „Entfernen“, Vorschau 64 px); Karte „Konten mit Freigabe“ (Tabelle Konto · freigegeben am · von · Aktion „Entfernen“, darunter Auswahl eines Kontos + „Freigeben“); Karte „GitHub prüfen“ (Knopf: liest Release + Manifest für release/nightly und jedes System mit Muster, zeigt Version, Datei, Größe, SHA-256, ob eine Signatur da ist, oder den Fehler – holt **keine** signierte Adresse); mit Abstand „App löschen“ (Bestätigung; Freigaben gehen mit) |
| `accounts` | „Konten“ | Tabelle Name · Benutzer · MatCloud (Host des Ausstellers) · `sub` · Zuerst gesehen · Zuletzt gesehen · Launcher · Freigaben · Gesperrt; Suche |
| `accounts/{id}` | – | Kopf mit Name, Benutzer, Aussteller, `sub`, zuerst gesehen; Freigaben (Tabelle App · Sichtbarkeit · freigegeben am · von · „Entfernen“; Auswahl einer App + „Freigeben“; eine App im Entwurf trägt den Hinweis „Entwurf – noch für niemanden sichtbar“); Notiz; „Sperren“ / „Entsperren“ |

Die **Auswahl eines Kontos** zeigt je Konto „Name (Benutzer) · Host der MatCloud · sub · zuerst gesehen {Datum}“ – Name und Benutzer
wählt der Nutzer selbst, `sub` und Host nicht. Das Select der Sichtbarkeit trägt bei „Alle Angemeldeten“ den Hinweis: „Jedes Konto jeder
vertrauenswürdigen MatCloud – auch jedes, das die MatCloud über MatIdentity selbst anlegt.“

Formular einer App (Gruppen als Karten): **Allgemein** – Kennung (nur bei `new` editierbar), Kurzname, Name, Untertitel, Beschreibung
(TextArea), Symbol, Sichtbarkeit (Select: `draft` „Entwurf“, `granted` „Nur freigegeben“, `signed_in` „Alle Angemeldeten“), MatCloud-App
(optional); **GitHub** – Repository (privat), Manifest-Datei, Muster Windows (win-x64), Muster macOS Apple Silicon (osx-arm64), Muster macOS
Intel (osx-x64); **Windows** – Programmdatei, Deinstallations-Schlüssel, Argumente für die stille Installation; **macOS** – Bundle-Name,
Bundle-ID. Jedes Feld wird nach §6 geprüft, Fehler stehen am Feld; Speichern setzt `updated_at`; eine Änderung der Sichtbarkeit schreibt
eine Zeile in `events`, ebenso jede Freigabe, jedes Entfernen einer Freigabe, Sperren/Entsperren und Löschen. Sichtbarkeit `granted`/
`signed_in` verlangt ein `repository` und mindestens ein Muster.

**Kollisionen beim Speichern** (Ergänzung; die Wache, die zählt, ist die Regel des Launchers in §7.5): Eindeutigkeit von `app_id` und
`short_name` in der Tabelle; verboten sind die **reservierten** Werte aus §6 und für jede öffentliche App P aus `catalog.json`: `P.id`,
`P.shortName`, und – weil `catalog.json` die technischen Kennungen nicht enthält, nach der Namensregel der eingebauten Apps –
Deinstallations-Schlüssel gleich `P.name`, Programmdatei gleich `P.name + ".exe"`, Bundle-Name gleich `P.name + ".app"`, Bundle-ID mit
der Endung `"." + P.id` (jeweils ohne Groß/Klein). Ein `catalog.json` ohne diese Felder oder mit zusätzlichen Feldern wird toleriert.

### 5.5 Rate-Limits

- Host: für Webhook-Routen 600 POST/min je Adresse (MatCMS, nicht änderbar; Antwort `text/plain`).
- Plugin, feste Fenster in je einem `ConcurrentDictionary`. Ein Eintrag fällt weg, wenn sein Fenster abgelaufen ist (geprüft beim Zugriff
  und höchstens einmal je Minute über alle); **nie** werden alle Fenster auf einmal verworfen.
  - je Adresse (`ctx.Request.ClientIp`), alle Routen zusammen: **300/min** – nur ein Filter gegen grobe Last, **keine** Schutzgrenze: hinter
    einem Proxy mit `MatCms__Proxy__TrustAll=true` setzt der Absender die Adresse selbst (`X-Forwarded-For`). Hat die Tabelle 10 000
    Einträge mit laufendem Fenster, wird diese Grenze für neue Adressen übersprungen (nicht zurückgesetzt).
  - je Konto (`issuer|subject`, erst nach gültigem Ticket), `catalog` + `release` zusammen: **240/min** (≥ 2 × (1 + 100): zwei Durchgänge
    eines Launchers mit vollem Katalog passen hinein);
  - je Konto, `release` mit `download: true`: **10/min**;
  - **global**, jeder Aufruf mit dem GitHub-Token (Stundenfenster): **1500/h**; außerdem liest der Store `X-RateLimit-Remaining` und
    `X-RateLimit-Reset` jeder GitHub-Antwort: unter **500** verbleibenden Aufrufen, nach einem `403`/`429` von GitHub mit `Retry-After`
    oder `X-RateLimit-Remaining: 0` ruft er bis zum genannten Zeitpunkt GitHub nicht mehr mit dem Token. In beiden Fällen →
    `503 store_busy` (mit `Retry-After: <Sekunden>`, wenn `WithHeader` es erlaubt). Was aus dem Speicher (§5.6) kommt, geht weiter.
- Überschritten (Adresse/Konto) → `429 rate_limited`. Ein Launcher braucht pro Durchgang 1 + (Zahl seiner persönlichen Apps) Anfragen; die
  Abfrage der Versionen holt keine Adresse und kostet bei warmem Speicher (§5.6) keinen GitHub-Aufruf.

### 5.6 Die GitHub-Aufrufe des Stores

Ein eigener `HttpClient` mit `SocketsHttpHandler { AllowAutoRedirect = false, AutomaticDecompression = DecompressionMethods.None }`,
Timeout 10 s. Für jeden Aufruf an die API:

```
Authorization: Bearer <githubToken>
Accept: application/vnd.github+json          (für die Asset-Bytes: application/octet-stream)
X-GitHub-Api-Version: 2022-11-28
User-Agent: Thix-Store/2.0 (thixapps.de)
```

`{owner}/{repo}` stammt aus `repository` und erfüllt immer die Regel aus §6 (geprüft beim Speichern **und** vor jedem Aufruf), wird
nie aus einer Anfrage übernommen.

1. **Release des Kanals:** `GET https://api.github.com/repos/{owner}/{repo}/releases/tags/{channel}-channel`. 404 → `no_build`; 401/403 →
   `github_failed` (Log: „Token ungültig oder ohne Zugriff auf {repo}“), außer es ist ein Limit (§5.5). Aus der Antwort zählen `assets[]`
   mit `id`, `name`, `size`, `digest` (`"sha256:<hex>"`, kann fehlen), `state` (nur `uploaded`). Im Speicher 5 Minuten je (`repo`, `channel`).
2. **Manifest:** das Asset mit `name == manifest_file` → `GET https://api.github.com/repos/{owner}/{repo}/releases/assets/{id}` mit
   `Accept: application/octet-stream`. Erwartet `302` mit `Location` (Host-Regel wie unten); dann `GET <Location>` **ohne** `Authorization`
   (≤ 1 MB, JSON). Antwortet GitHub direkt mit `200` und Bytes, werden diese genommen. Im Speicher 5 Minuten je (`repo`, `channel`,
   Asset-`id`). Prüfen: `channel` des Manifests = angefragter Kanal; `version` vorhanden; `packages[platform].file` ist ein sicherer
   Dateiname (§6 Paketdatei) **und** passt zum Muster des Systems (ordinal, ohne `IgnoreCase`); `packages[platform].sha256` sind 64
   Hex-Zeichen; `signature`/`signatureKey` vorhanden und in Form (§4.7). Sonst `github_failed` bzw. `no_build` (kein Paket für das System).
3. **Paket** (nur bei `download: true`): das Asset mit `name == packages[platform].file` (fehlt → `github_failed`). Hat es `digest` und
   weicht dessen SHA-256 vom Manifest ab → `github_failed` (Log mit beiden Werten). `size` muss 1 B – 1 GiB sein. Dann
   `GET https://api.github.com/repos/{owner}/{repo}/releases/assets/{id}` mit `Accept: application/octet-stream`, ohne Weiterleitung →
   `302 Location` = `url` der Antwort. Die `Location` wird **2 Minuten** je (`repo`, Asset-`id`) im Speicher geteilt (auch zwischen Konten,
   aber **je Konto nur einmal**: fragt dasselbe Konto in diesem Fenster noch einmal – der eine Wiederholversuch des Launchers nach 403/404 –,
   holt der Store eine neue Adresse, die dann die geteilte ist; nur wenn GitHub gerade nicht liefert, geht die gespeicherte noch einmal raus;
   `urlExpiresAt` = Zeitpunkt des Holens + 4 min), **nie protokolliert** (nur der Host darf ins Log). Erlaubt ist nur `https`, Port 443,
   keine Benutzerinfo, Host **genau** `release-assets.githubusercontent.com` oder `objects.githubusercontent.com`; sonst `github_failed`.

Das Token steht nur in diesen Kopfzeilen an `api.github.com`: nie in einer Antwort, nie im Log, nie in einer Weiterleitung (deshalb
`AllowAutoRedirect = false`). **Testnaht:** keine Umgebungsvariable und keine Einstellung. Nur die Test-Assembly setzt per Reflection
`TsGitHub.UseTestGitHub(baseUrl, hourlyLimit)` (nach jedem Laden des Plugins; ein Neuladen vergisst es); angenommen wird nur eine
`http://127.0.0.1:<port>`- oder `http://localhost:<port>`-Adresse, und dann ist für `Location` auch genau diese Loopback-Adresse erlaubt.

### 5.7 Plugin-Operationen (Regel `plugins/OPERATIONS.md` von MatCMS)

Das Plugin hat jetzt eigenen Inhalt und beschreibt ihn mit `Plugin.Operation(new PluginOperationSpec(…), handler)` (deutsche Beschreibung,
Argumente mit Beispiel; Antwortform `{"status","message","data"?,"undo"?}`). **Alle** Operationen sind `PersonalData: true`: so bietet
MatCMS sie dem KI-Assistenten nie an (dessen Antworten gehen an ein fremdes Modell), und auch Lesen braucht in der Cloud mehr als den
Lese-Bereich. Technische Felder (`repository`, `manifest_file`, Muster, `windows_*`, `mac_*`, `cloud_app`) und die **Sichtbarkeit** ändert
nur das Formular der Verwaltung.

| Operation | Writes | PersonalData | |
|---|---|---|---|
| `personal-app.list`, `personal-app.read` | false | **true** | ohne `repository` |
| `personal-app.create` | true | **true** | nur `id`, `shortName`, `name`, `tagline`, `description`, `icon`; legt immer `draft` ohne Repository an |
| `personal-app.update` | true | **true** | nur `name`, `tagline`, `description`, `icon` |
| `personal-app.delete` | true | **true** | nimmt die Freigaben mit; `events`-Zeile |
| `account.list`, `account.read` | false | **true** | |
| `account.update` | true | **true** | nur `blocked`, `note`; `events`-Zeile bei Sperren/Entsperren |
| `grant.list` | false | **true** | je App oder je Konto |
| `grant.create`, `grant.delete` | true | **true** | `granted_by` = `ctx.User.Name`, leer → `"Operation"`; `events`-Zeile |
| intern: `personal-app.remove`, `personal-app.restore`, `account.restore`, `grant.remove`, `grant.restore` | true | **true** | `Internal = true`, für das Rückgängig (`account.restore` setzt `blocked`/`note` auf die vorigen Werte) |

### 5.8 Was die Website nie zeigt

`/apps`, `/apps/{name}`, `/apps/{name}/logo`, `/apps/{name}/bild/{n}`, die Blöcke `thix_apps` und `thix_hero`, die Sitemap und jede
Link-Auswahl lesen **ausschließlich** den öffentlichen Katalog (`CatalogAsync`), nie die Tabellen dieses Abschnitts. `/apps/<Kurzname
einer persönlichen App>` ist 404. Keine Seite und kein Fehlertext verrät, dass es persönliche Apps gibt. Kein Besucher-Login, kein
`RequireMember`.

### 5.9 Bereitstellung (Hinweis, nicht ändern)

Das heutige Ausrollen nach thixapps.de (`matcms-websites/thixapps/build/deploy-plugin.mjs`) zieht ein Backup der Live-Seite, ersetzt darin
den Plugin-Eintrag und spielt **das ganze Backup** zurück; die Zip für den Rückweg bleibt liegen. Das Skript wird in diesem Vorhaben
**nicht** geändert. Folgen und Ablauf:

- Alles, was zwischen Backup und Rückspielen geschrieben wird (neue Konten, `last_seen`, Freigaben, Apps, `events`), geht verloren – auch
  **Entzüge**: eine weggenommene Freigabe, eine Sperre oder ein Zurückstellen auf „Entwurf“ kommt als **Zugang** zurück. Ein Rückweg
  (Rollback) auf eine ältere Zip tut dasselbe über einen längeren Zeitraum.
- Ablauf: vor dem Ausrollen die Karte „Letzte Änderungen am Zugang“ (Status-Seite) notieren (außerhalb des Backups, etwa als Bildschirmfoto);
  während das Skript läuft nichts in der Verwaltung ändern; danach Status-Seite, Konten mit Sperre, Freigaben und Sichtbarkeit gegen die
  Notiz prüfen und jeden fehlenden Entzug **wiederholen**. Nach einem Rollback dasselbe.
- Vor dem ersten Ausrollen von 2.0 prüfen: die Tabellen (auch `logo_png`) und die Secret-Einstellung sind im Backup (laut plugin-system-v2
  „Plugin-Daten werden automatisch gesichert“); die Live-Seite läuft auf einem MatCMS ab Commit `bbe16620` (10.11.2026,
  `DuringMaintenance`).
- Die Backups (`*.zip`, git-ignoriert) enthalten jetzt Konten (Namen, Benutzernamen) und die Namen privater Repositories: auf dem
  Entwicklungsrechner wie persönliche Daten behandeln und alte Zips löschen.
- Läuft thixapps.de als Instanz der MatCMS.Cloud, ist ihr Host-Port bei `TrustAll` direkt erreichbar: prüfen, dass er aus dem Internet
  nicht erreichbar ist (die Limits des Plugins hängen ohnehin nicht an der Adresse, §5.5).

### 5.10 Tests (`_plugins/tests`, neue Datei `ThixStorePersonalTests.cs`)

Laufen in der ganzen MatCMS-Anwendung auf MatCMS **origin/main**: dafür ein losgelöster Worktree
`git -C C:/Users/Matthias/Desktop/Development/MatCMS worktree add --detach C:/Users/Matthias/Desktop/Development/MatCMS-pluginbase origin/main`
und `dotnet test _plugins/tests -p:MatCMSRoot=C:/Users/Matthias/Desktop/Development/MatCMS-pluginbase` (der MatCMS-Checkout selbst wird
nie geändert). Kein Test spricht mit dem echten GitHub: eine falsche GitHub-API als **Kestrel-Stub** (`WebApplication` auf
`http://127.0.0.1:0`, der Port danach gelesen) über `TsGitHub.UseTestGitHub` (§5.6) – kein `HttpListener` (HTTP.sys verlangt unter Windows ohne
Administrator eine URL-ACL). Die Tickets signiert der Test mit einem eigenen P-256-Schlüssel, dessen Eintrag (§4.3) er in `trustedIssuers`
setzt; die Manifeste signiert er mit einem eigenen Release-Schlüssel (der Store prüft sie nicht, gibt sie nur weiter).

Gemeinsame Hilfe: `PluginFixture.FilesJson()` baut `FilesJson` aus **jeder** `fixtures/thix-store/*.csx` außer `plugin.csx` (wie
`deploy-plugin.mjs`); `ThixStoreTests` wird darauf umgestellt (sonst lädt das Plugin wegen der neuen `#load`-Dateien nicht). Alle
Anfragen des In-Memory-Servers haben dieselbe Adresse (`ClientIp` = `""`): jeder Test lädt das Plugin am Anfang neu (`ReloadAsync`,
das setzt die statischen Limits zurück), sonst stören sich die Tests über die Grenzen aus §5.5.

Pflicht:
- Plugin lädt (Version 2.0); jeder Textschlüssel hat `de` und `en`; die Tabellen sind da.
- Einstellungen: `trustedIssuers` mit fehlendem/falschem `kid`, mit `d`, mit `alg` `HS256`, mit doppeltem `kid`, mit `http://` → nicht
  eingerichtet (503), Status-Seite nennt den Grund.
- Ticket: gültig → 200; falsche Signatur, unbekanntes `kid`, `kid` nur bei einem **anderen** Aussteller vorhanden, `alg` `none`/`HS256`,
  `crit`, falsches `aud`, > 4096 Zeichen, kaputtes base64url → `401 ticket_invalid`; `exp` vor 61 s → `401 ticket_expired`; `exp` vor 59 s
  → 200; `iat` 61 s in der Zukunft und `exp − iat = 601` → 401; fremder `iss` mit fremdem Schlüssel → `403 issuer_untrusted` und **kein**
  Konto angelegt.
- `GET …/issuers` → die SHA-256 der Aussteller, kein Klartext.
- Konto: entsteht beim ersten Katalog; zwei gleichzeitige erste Kataloge → beide 200, genau ein Konto; Name und `last_seen` werden
  aktualisiert; gesperrt → `apps: []` und Release 404; `account.key` = SHA-256(`iss|sub`).
- Katalog: `draft` nie (auch mit Freigabe); `granted` nur mit Freigabe; `signed_in` für jedes Konto; Filter nach `platform`; keine
  Felder `repository`/`manifest_file`/`visibility` in der Antwort; Feldnamen und Form genau wie §5.3; `logo.png` nur ohne passendes
  `knownLogos`.
- Release (falsches GitHub): `download: false` → `url` `null`, keine Anfrage an das Paket-Asset; `download: true` → 200 mit `url` =
  `Location`, `sha256` klein, `size`, `signature`, `signatureKey`, `installer`; zwei Downloads zweier Konten innerhalb von 2 min → eine
  Anfrage an das Asset, ein zweiter Download desselben Kontos → eine neue Adresse; die echten Hosts `release-assets.githubusercontent.com`
  und `objects.githubusercontent.com` werden angenommen; die falsche API sieht `Authorization` an der API und **keins** am Abruf der `Location`; nicht freigegeben → 404
  `app_not_available`, identisch zur unbekannten App; freigegeben ohne Muster für das System → `no_build`; kein `nightly-channel` →
  `no_build`; `digest`-Abweichung, Manifest ohne Signatur, GitHub 401, Dateiname passt nicht zum Muster (auch nur in Groß/Klein),
  `Location` mit fremdem Host (auch `raw.githubusercontent.com`) → 502.
- Limits: 11. Download-Anfrage eines Kontos in einer Minute → 429; globale Grenze erreicht bzw. `X-RateLimit-Remaining: 100` → 503
  `store_busy`, eine Abfrage aus dem Speicher geht weiter.
- `personalEnabled` aus oder Token leer → 503; Körper > 16 KB → 413.
- Verwaltung: Name `<script>alert(1)</script>` und `launcherVersion` `<b>` erscheinen auf `accounts` und `accounts/{id}` nur kodiert
  (`launcherVersion` wird gar nicht gespeichert); die Seiten `apps`, `apps/new`, `apps/{id}`, `accounts`, `accounts/{id}` antworten dem
  Administrator; Formularprüfung lehnt die Beispiele aus §6 und die reservierten/kollidierenden Werte (§5.4) ab; Logo: kein PNG / zu
  groß / nicht quadratisch → abgelehnt; jede Zugangsänderung schreibt eine Zeile in `events`.
- Öffentlich: `/apps`, `/apps/<kurz>`, die Blöcke und die Sitemap enthalten den Namen einer persönlichen App mit `signed_in` nicht;
  `/apps/<kurz der persönlichen App>` ist 404.
- Operationen: alle aus §5.7 vorhanden mit ihren Kennzeichen (alle `PersonalData`); `personal-app.update` mit `repository` → abgelehnt;
  anlegen → lesen → ändern → rückgängig kommt zum Anfang zurück; `grant.create` ohne Benutzer schreibt `granted_by` = `"Operation"`.

Der bestehende Test `ThixStoreTests` bleibt inhaltlich (er darf weiter GitHub fragen und überspringt sich ohne Internet), nimmt aber die
gemeinsame Hilfe für `FilesJson`.

## 6. Regeln je Feld (Store beim Speichern UND Launcher beim Lesen – gleiche Regeln)

Alle Texte: Unicode-Normalisierung nicht nötig, aber **keine Steuerzeichen** außer `\n` in `description`; führende/folgende Leerzeichen
werden entfernt. Regex-Prüfungen sind ordinal und ohne `IgnoreCase`, wo nicht anders gesagt – auch die **Paketmuster** persönlicher Apps
(der Launcher nimmt dafür eine eigene `Regex` ohne `IgnoreCase`; die öffentlichen Feeds bleiben bei `IgnoreCase`).

**Reserviert** (der Launcher selbst; immer verboten, ohne Groß/Klein): Kennung `thixlauncher`, `launcher`; Kurzname `launcher`;
Deinstallations-Schlüssel `ThixLauncher`; Programmdatei `ThixLauncher.exe`, `ThixLauncherSetup.exe`; Bundle-Name `ThixLauncher.app`;
Bundle-ID `info.schmoldt.thixlauncher` (auch Label seines LaunchAgents). Dazu jede Kennung, jeder Kurzname, Deinstallations-Schlüssel,
jede Programmdatei, jeder Bundle-Name und jede Bundle-ID einer eingebauten App (`AppCatalog`) – im Launcher genau geprüft (§7.5), im
Store nach §5.4.

| Feld (JSON) | Regel | Gültig | Ungültig |
|---|---|---|---|
| `id` | `^[a-z0-9]{2,32}$`; nicht reserviert | `thixlab` | `ThixLab`, `thix-lab`, `thixclip`, `thixlauncher` |
| `shortName` | `^[a-z]{1,30}$`; nicht reserviert | `lab` | `lab2`, `clip` |
| `name` | 1–40 Zeichen | `ThixLab` | leer |
| `tagline` | 0–120 Zeichen | | |
| `description` | 0–2000 Zeichen, reiner Text, `\n` erlaubt | | |
| `icon` | `^[a-z0-9-]{1,40}$`; leer → `apps`. Kennt MatDesktops Sprite den Namen nicht, zeigt die UI `apps` | `flask` | `Flask!` |
| `windowsExecutable` | `^Thix[A-Za-z0-9]{1,60}\.exe$`; nicht reserviert; Pflicht mit Muster `win-x64` | `ThixLab.exe` | `lab.exe`, `..\x.exe`, `ThixLauncher.exe` |
| `windowsUninstallKey` | `^Thix[A-Za-z0-9]{1,60}$`; nicht reserviert; Pflicht mit Muster `win-x64` | `ThixLab` | `ThixLab\..`, `Lab`, `ThixLauncher` |
| `windowsMsiUpgradeCode` | gibt es für persönliche Apps in v1 **nicht**: der Store liefert das Feld nie; liefert er es doch (nicht `null`), verwirft der Launcher den Eintrag | | jede GUID |
| `windowsQuietInstallArguments` | `null` oder ≤ 200 Zeichen, `^(--?|/)[A-Za-z0-9][A-Za-z0-9=._:-]*( (--?|/)[A-Za-z0-9][A-Za-z0-9=._:-]*)*$` (keine Anführungszeichen, `&`, `|`, `<`, `>`, `^`, `%`) | `--update`, `--update --quiet` | `--x & calc` |
| `macBundleName` | `^Thix[A-Za-z0-9]{1,60}\.app$`; nicht reserviert; Pflicht mit einem Muster `osx-*` | `ThixLab.app` | `Lab.app`, `ThixLauncher.app` |
| `macBundleId` | `^(info\.schmoldt\|de\.thixapps)\.[a-z0-9]{2,40}$` (ThixShot nutzt `de.thixapps`); nicht reserviert; **Pflicht** mit einem Muster `osx-*` (der Launcher erkennt ein Bundle nur, wenn dessen `CFBundleIdentifier` gleich ist, §7.6) | `info.schmoldt.thixlab` | `com.evil.x`, `info.schmoldt.thixlauncher` |
| `cloudApp` | `null` oder `^[a-z]{2,20}$`; der Launcher nimmt es nur, wenn `CloudApps.IsKnown(v)`, `v != "launcher"` und keine eingebaute App des Katalogs dieses `CloudApp` hat – sonst wird `cloudApp` als `null` behandelt (die App bleibt) | | `clip`, `launcher` |
| `packagePatterns` | Schlüssel nur `win-x64`, `osx-arm64`, `osx-x64`; Wert 3–200 Zeichen, beginnt mit `^`, endet mit `$`, kompiliert als .NET-Regex (`RegexOptions.CultureInvariant`, ohne `IgnoreCase`, Timeout 1 s); mindestens ein System | `^ThixLabSetup\.exe$` | `ThixLab.*` |
| Paketdatei (Manifest / `fileName`) | passt zum Muster des Systems **und** `ReleaseFeed.IsSafeFileName(name, allowMsi: false)` (`.exe`/`.zip`/`.dmg`; keine Ordner, kein `..`, < 200 Zeichen) | | `ThixLab.msi` |
| `repository` (nur Store) | `^[A-Za-z0-9-]{1,39}/[A-Za-z0-9._-]{1,100}$`, kein `..`, Name nicht `.` | `Real-TTX/ThixLab` | `a/../b`, `a/b/c`, `https://…` |
| `manifest_file` (nur Store) | sicherer Dateiname wie oben, endet auf `.json` | `thixlab-update.json` | `../x.json` |
| `logo` | `null` oder `{ "sha256", "png" }`; `png` ist `null` (Launcher hat es schon, nur erlaubt, wenn `knownLogos` diese SHA-256 nannte) oder Base64 eines PNG (Signatur `89 50 4E 47 0D 0A 1A 0A`, IHDR quadratisch, 64–512 px), ≤ **48 KB** Bytes; `sha256` = SHA-256 hex klein der Bytes und stimmt | | JPEG, 600 px, 100 KB |
| `account.key` | 64 Hex-Zeichen, klein | | |
| `updatedAt`, `generatedAt`, `publishedAt` | ISO 8601 mit Zeitzone; `publishedAt` darf `null` sein | | |
| `sha256` (Release) | genau 64 Hex-Zeichen, klein | | |
| `size` (Release) | ganze Zahl, 1 – 1 073 741 824 | | `0`, `-1` |
| `signature`, `signatureKey` (Release) | base64url ohne `=`, 86 bzw. 43 Zeichen; die Signatur prüft (§4.7) | | |
| `url` (Release) | `null` ohne `download`; sonst `https`, Port 443 (Standard), keine Benutzerinfo, Host **genau** `release-assets.githubusercontent.com` oder `objects.githubusercontent.com` | | `http://…`, `https://raw.githubusercontent.com/…`, `https://example.com/x.exe` |
| `version` (Release) | `AppVersion.Parse` liefert eine Version des angefragten Kanals | | |
| `launcherVersion` (Anfrage) | `^[A-Za-z0-9.+-]{1,40}$` | `0.1.42-20261116` | `<b>` |

Der Launcher verwirft nur den **einzelnen** ungültigen Eintrag (Log: Kennung und Feld, nie der Wert der Beschreibung); eine kaputte
Antwort als Ganzes (kein JSON, > **8 MB**, `apps` kein Array, `account.key` ungültig) gilt als „Store nicht erreichbar“. Bei ≤ 100 Apps mit
≤ 48 KB Logo (≈ 64 KB Base64) passt auch ein erster Katalog mit allen Logos.

## 7. ThixLauncher

### 7.1 MatCloud-Contract 1.16.0

Nach dem Stand von MatCloud (§8.2) kopieren:
`node C:/Users/Matthias/Desktop/Development/MatCloud-store-ticket/tools/contract-copy.js C:/Users/Matthias/Desktop/Development/ThixLauncher-personal-apps/src/ThixLauncher.Core`
(nie von Hand ändern). Neu sind `MatCloud/Store/StoreContract.cs` und `MatCloud/Store/MatCloudClient.Store.cs`; nebenbei kommt der Stand
von 1.12.0 mit (u. a. die App `komma`). `UiTests.The_copy_of_the_MatCloud_contract_is_unchanged` hält die Kopie an `matcloud.version`.

### 7.2 Modell

- `FeedKind.Store` – neu: „Eine persönliche App: die Builds liegen in einem privaten Repository, der Store auf thixapps.de nennt Version,
  Prüfsumme, Signatur und eine kurzlebige Download-Adresse.“
- `ThixApp`: `public bool IsPersonal => Feed == FeedKind.Store;`. Für persönliche Apps ist `Repository = ""`, `ManifestFileName = null`,
  `WindowsMsiUpgradeCode = null`, `Screenshots = []`, `ScreenshotFolder` unverändert; `PackagePatterns` aus dem Katalog. Alles, was
  `Repository` benutzt (`ProjectUrl`, `StoreService.PictureAsync`/`ChangesAsync`/`ChangesPage`, `ReleaseFeed`), fragt **nie** GitHub für
  eine persönliche App: die Bilder liefern keine (das Logo steht ein), die Änderungen eine leere Liste, `ProjectUrl` wird in der UI nicht
  gezeigt. Neu `ThixApp.LogoSha256` (`null` für eingebaute Apps) – so ändert auch ein neues Logo den Eintrag. Die record-Gleichheit von
  `ThixApp` hilft beim Vergleich nicht (`PackagePatterns`, `Screenshots` vergleichen nur Referenzen); deshalb gibt `CatalogService` für einen
  unveränderten Eintrag (gleiche kanonische JSON-Form) **dieselbe Instanz** zurück, und „geändert“ heißt in §7.7: eine andere Instanz.
- `AppStatus` bekommt am Ende `AppAccess Access = AppAccess.Public`:

```csharp
/// <summary>Why the launcher shows an app: every built-in app is public; a personal one comes from the store for the signed-in account.</summary>
public enum AppAccess
{
    /// <summary>A built-in app of <see cref="Business.AppCatalog"/>.</summary>
    Public,

    /// <summary>A personal app in the catalog of the signed-in account (fresh or from the cache of that account).</summary>
    Granted,

    /// <summary>Installed, but the store's latest catalog of the signed-in account does not have it (or the store said app_not_available): no updates.</summary>
    NoLongerGranted,

    /// <summary>Installed, but nobody can tell right now (signed out, another account, cloud or store not reached): no updates.</summary>
    Unverified,
}
```

### 7.3 `CatalogService` (Business, static) und `StoreApi` (Infrastructure, internal static)

```csharp
public enum PersonalCatalogState { Off, Loading, Ready, NotSupported, IssuerUntrusted, Unavailable }

/// <summary>The personal apps as the settings page shows them.</summary>
public sealed record PersonalCatalogStatus(PersonalCatalogState State, int Count, DateTimeOffset? FetchedAt, string Message);

public static class CatalogService
{
    public static event EventHandler? Changed;                       // any thread; AppService reconciles its list and raises AppService.AppsChanged
    public static PersonalCatalogStatus Status { get; }
    public static IReadOnlyList<ThixApp> KnownApps { get; }          // every valid cached entry (apps + retained), free of collisions (§7.5)
    public static AppAccess AccessOf(ThixApp app, bool installed);   // Public for built-ins; the table of §7.5
    public static string? LogoFile(string appId);                     // the cached PNG, or null
    public static string? LogoSha256(string appId);                   // for the logo cache of the UI (§7.7)
    public static Task RefreshAsync(bool manual = false, CancellationToken ct = default); // worker thread, single flight, never throws
    public static void MarkNoLongerGranted(string appId);             // the store answered JSON {"error":"app_not_available"}
    public static void ForgetUninstalled(IReadOnlySet<string> installedIds); // after each detection: retained entries not installed drop out
    public static Task LoadCacheAsync();                              // at start, before the first detection; worker thread
    internal static void ResetForTests();
}
```

- **Zwei Listen, kein Kreis:** `KnownApps` ist alles, was der Launcher kennt (gültige Einträge aus `apps` und `retained`). `AppService`
  erkennt, findet (`Find`), entfernt und startet über `AppCatalog.Apps` + `CatalogService.KnownApps` – so wird auch ein nur gecachter oder
  `retained`-Eintrag erkannt. Was **sichtbar** ist, filtert `AppService`: `AppService.Apps` = `AppCatalog.Apps` + `KnownApps` mit
  `Visible(app, installed)` nach §7.5, wobei `installed` aus dem eigenen Zustand von `AppService` kommt. `CatalogService` ruft **nie**
  `AppService` (kein statischer Kreis); `AccessOf` bekommt `installed` übergeben.
- `RefreshAsync`: nichts tun (Zustand `Off`), wenn nicht verbunden oder `AccessPolicy.IsCloudDisabled`. Automatische Aufrufe höchstens alle
  5 Minuten (`manual: true` umgeht das). Ticket holen (mit `issuer`) → Aussteller-Liste (§3.1; im Speicher 1 h, neu gefragt nach einem
  Fehler, bei `manual: true`, nach `IssuerUntrusted` und nach `403 issuer_untrusted`) → `SHA-256(issuer)` darin? sonst `IssuerUntrusted`
  und Ende → Katalog holen (Timeout **15 s**) → prüfen → Cache schreiben → `Changed`.
- `platform` im Katalog und in `/release` (und in der Release-Aussage, §4.7) ist `PersonalAppRules.StorePlatform`: der Schlüssel von
  `UpdateService.PlatformKey`, wenn er einer aus §6 ist; Windows auf einem anderen Prozessor (`win-arm64`) nimmt `win-x64` (der x64-Build
  läuft dort emuliert wie der Launcher selbst, der nur für win-x64 erscheint); sonst keiner – dann und bei `400 bad_platform`
  `Unavailable` bzw. `FeedError` mit „Persönliche Apps gibt es für dieses System nicht.“
- `knownLogos` nennt nur die Logos aus `apps` des Caches und nur, solange der Launcher als dessen Konto angemeldet ist (gleiche MatCloud,
  gleiches Gerät): eine Anfrage verrät nie die Apps eines anderen Kontos (auch nicht die `retained` eines früheren).
- Wer ruft: `AppCoordinator` beim Start (nach `LoadCacheAsync` und der ersten Erkennung), alle 6 h und nach einem Kanalwechsel jeweils
  **vor** `AppService.RefreshAsync`; nach einer Anmeldung und nach dem Abmelden (`CloudService.StatusChanged`); „Nach Updates suchen“
  (Bibliothek und Tray) und „Jetzt abrufen“ in Einstellungen › Cloud mit `manual: true`.
- `StoreApi.BaseUrl` = `https://thixapps.de` (fest einkompiliert). Nur zum Ausprobieren gegen ein lokales MatCMS: die Umgebungsvariable
  `THIXLAUNCHER_STORE_URL`, angenommen **nur** als `https://localhost[:port]` oder `https://127.0.0.1[:port]` – nie `http`: das echte
  Ticket der MatCloud geht dorthin, und jeder andere Benutzer des Rechners könnte zuerst auf dem Port lauschen. Kopfzeilen:
  `Content-Type: application/json`, `User-Agent: ThixLauncher/<Version> (<Plattform>)` wie `CloudService.UserAgent`.
- **Eigener Client:** `StoreApi` hat einen eigenen `HttpClient` mit `SocketsHttpHandler { AllowAutoRedirect = false,
  AutomaticDecompression = DecompressionMethods.None }` – für die Routen des Stores **und** für den Download persönlicher Pakete (§7.6).
  Jede 3xx-Antwort des Stores heißt `Unavailable` und `CloudService.ForgetStoreTicket()` (das Ticket ging an einen Host, der weiterleiten
  wollte; es wird nicht wiederverwendet). Tests: `StoreApi.HandlerForTests` (wie `ReleaseFeed.HandlerForTests`) mit `SampleStore`.
- JSON wird **ohne Reflection** gelesen und geschrieben (`JsonDocument` + Regeln aus §6, `Utf8JsonWriter`) – sicher unter dem Trimmen
  der Single-File-Ausgabe. Auch `installer` der Release-Antwort wird von Hand gelesen und geprüft (`StoreApi.ReadInstaller`; der Store
  reicht den Block aus dem privaten Repository ungeprüft weiter): ein Objekt; `desktopShortcut`, `autostart`, `automaticUpdates` je `null`
  oder `{"default": true|false}`; `fileTypes` `null` oder höchstens 32 Objekte `{"extension": "^\.[A-Za-z0-9]{1,16}$" (jede einmal),
  "name": ≤ 100 Zeichen, "default": true|false}`; Namen ohne Groß-/Kleinschreibung wie in den Manifesten, unbekannte Schlüssel zählen
  nicht. Ein anderer Block macht die ganze Antwort ungültig (`FeedError`). Ein Paketmuster, das nicht in 1 s entscheidet, passt nicht.
  Ein unerwarteter Fehler einer App beendet nie den Abgleich der anderen.
- Fehlerbehandlung der Store-Antworten (`StoreApi` wirft `StoreAnswerException : FeedException` mit `Status` und `Code` – `Code` nur, wenn
  der Körper JSON mit einem String `error` ist):

| Antwort | Folge |
|---|---|
| `401` mit `ticket_invalid` / `ticket_expired` | Ticket verwerfen, **einmal** mit neuem Ticket wiederholen; dann `Unavailable` |
| `403` mit `issuer_untrusted` | `IssuerUntrusted` (der Aussteller-Abgleich hat sich geirrt oder der Store wurde gerade umgestellt); die Aussteller-Liste wird verworfen |
| `404` mit `app_not_available` (Release) | `MarkNoLongerGranted(app)` |
| `404` mit `no_build` (Release) | wie heute „kein Build für dieses System“ (`Latest = null`) |
| `503` mit `store_not_configured` | `Unavailable` mit Meldung „Persönliche Apps sind im Store noch nicht eingerichtet.“ |
| `400` mit `bad_platform` | `Unavailable` (Katalog) bzw. `FeedError` (Release) mit „Persönliche Apps gibt es für dieses System nicht.“ |
| `429`, `503 store_busy`, 5xx, 3xx, Zeitüberschreitung, kein Netz, ungültige Antwort, **jede Antwort ohne JSON-`error`** (auch `text/plain` 429/500 des Hosts, ein 404 ohne Körper) | `Unavailable` (Katalog) bzw. `FeedError` (Release); der Cache gilt weiter |
| `413` (mit oder ohne JSON) | ein Fehler im Launcher: Log-Warnung, sonst wie `Unavailable` |

### 7.4 Das Ticket im Launcher (`CloudService`)

```csharp
/// <summary>A ticket of MatCloud for the store and its issuer (in memory only, reused until 60 s before it expires); null when not signed in,
/// the cloud is switched off by policy, the cloud does not answer or refuses. Never throws except for cancellation. At most 8 s.</summary>
public static Task<StoreTicket?> StoreTicketAsync(CancellationToken ct = default);
internal static void ForgetStoreTicket();   // after 401 or a redirect from the store, at sign-out
```

Aufruf: `client.RequestStoreTicketAsync(new StoreTicketRequest(StoreContract.Audience), ct)`. MatCloud-Antworten: 401 → abmelden wie
`CheckAsync`; 404 (ältere MatCloud) → `PersonalCatalogState.NotSupported`; 403/400/503 → `NotSupported` mit der Meldung der MatCloud im
Log; Netz, `408`, `429` (die Grenze der Ticket-Route) und jedes andere 5xx → `Unavailable` (vorübergehend: der Cache gilt, gewährte Apps
bleiben `Granted`). Das Ticket wird nie protokolliert und nie gespeichert.

### 7.5 Cache-Datei, Sichtbarkeit und Zusammenführung

Dateien im Datenordner (`AppPaths.DataDirectory`): `personal-apps.json` und die Logos `personal-apps/<id>.png`. Geschrieben atomar
(temporäre Datei + `File.Move(…, overwrite: true)`), auf einem Worker. Kein Ticket, kein Token, keine Adresse eines Downloads darin.

```json
{
  "version": 1,
  "serverUrl": "https://cloud.example.com",
  "deviceId": 17,
  "accountKey": "1e0f…64 hex…",
  "accountName": "Anna Beispiel",
  "fetchedAt": "2026-12-01T10:00:01Z",
  "apps": [ { "id": "thixlab", "shortName": "lab", "…": "jedes Feld wie im Katalog, aber statt logo: logoSha256", "logoSha256": "9f86…" } ],
  "retained": [ { "id": "thixbeta", "…": "…", "logoSha256": null } ]
}
```

- **Das Konto des Caches** ist (`serverUrl`, `deviceId` aus `AppSettings.Cloud`, `accountKey` aus dem Katalog). Der Benutzername zählt
  nicht (MatCloud vergibt ihn nach einem Löschen neu). „Angemeldet als Konto des Caches“ heißt: `serverUrl` und `deviceId` stimmen
  (jede neue Anmeldung ist ein neues Gerät); kommt ein Katalog mit anderem `accountKey`, ist es **ein anderes Konto**.
- `apps` = der zuletzt erfolgreich geholte Katalog dieses Kontos; `retained` = Einträge, die nicht (mehr) im Katalog stehen, aber beim
  Wechsel installiert waren.
- Beim Lesen wird jeder Eintrag erneut nach §6 (mit den reservierten Werten) und gegen die Kollisionsregel unten geprüft; was durchfällt,
  fällt **auch aus `retained`** weg. Eine unlesbare Datei gilt als leer (und wird beim nächsten Schreiben ersetzt).
- Nach einem erfolgreichen Katalog des Kontos K:
  - War der Cache für ein anderes Konto (anderer `accountKey`, `serverUrl` oder `deviceId`): alle seine `apps` wandern nach `retained`.
  - Ein Eintrag aus `apps`, der im neuen Katalog fehlt, wandert nach `retained`, wenn er installiert ist, sonst fällt er weg.
  - Ein Eintrag aus `retained`, der wieder im Katalog steht, verlässt `retained`.
  - `retained`-Einträge, die nach einer Erkennung (`AppService.HasDetected`) nicht installiert sind, fallen weg (`AppService` meldet das
    `CatalogService` über `CatalogService.ForgetUninstalled(IReadOnlySet<string> installedIds)` nach jeder Erkennung).
  - Logos: neu geschrieben, wenn `logo.sha256` sich ändert (die Antwort trägt dann `png`); Dateien ohne Eintrag werden gelöscht.

**Sichtbar** (`AppService.Apps`) und **Zugang** (`CatalogService.AccessOf(app, installed)`):

| Lage | Aus `apps` | Aus `retained` (und `apps` eines anderen Kontos) |
|---|---|---|
| angemeldet als Konto des Caches, letzter Katalog erfolgreich (`Ready`) | alle, `Granted` | nur installierte, `NoLongerGranted` |
| angemeldet als Konto des Caches, Store/Cloud nicht erreicht (`Unavailable`) | alle, `Granted` (Installation scheitert dann mit dem Text aus §7.7) | nur installierte, `Unverified` |
| abgemeldet, anderes Konto (vor oder nach seinem ersten Katalog, für die alten Einträge), `IssuerUntrusted`, `NotSupported`, Richtlinie `DisableCloud` | nur installierte, `Unverified` | nur installierte, `Unverified` |

`MarkNoLongerGranted` setzt eine App aus `apps` sofort auf `NoLongerGranted` (bis zum nächsten Katalog).

**Zusammenführung** (`AppService`): `AppService.Apps` = `AppCatalog.Apps` und danach die sichtbaren `KnownApps` (persönliche nach `id`
sortiert, erst `apps`, dann `retained`). Ein persönlicher Eintrag fällt aus `KnownApps` (Log einmal je Kennung), wenn er reserviert ist
(§6) oder mit einer **früheren** App der Liste in einem dieser Werte übereinstimmt (ohne Groß/Klein): `Id`, `ShortName`,
`WindowsUninstallKey`, `WindowsExecutable`, `MacBundleName`, `MacBundleId` (einen `WindowsMsiUpgradeCode` hat eine persönliche App nie,
§6). So kann eine persönliche App nie die Erkennung oder das Entfernen einer
eingebauten App oder des Launchers übernehmen. `AppCatalog` bleibt die eingebaute Liste; `AppCatalog.Find` bleibt für eingebaute Apps,
`AppService.Find(id)` sucht in `AppCatalog.Apps` + `KnownApps`. Alles, was heute über `AppCatalog.Apps` läuft (`All`, `Query`, `Count`,
Erkennung – mit `KnownApps` –, Refresh, `UpdateAllAsync`, `AppsPage`, `StorePage`, Tray), nimmt `AppService.Apps` bzw. für Erkennung
`KnownApps`; `WebCatalog` bleibt bei `AppCatalog.Apps` (nie persönliche Apps in `docs/catalog.json`).

`AppService.AppsChanged` (neu, jeder Thread): die Menge von `AppService.Apps` oder ein `ThixApp`-Wert darin hat sich geändert
(nach `CatalogService.Changed`, nach einer Erkennung, die die Sichtbarkeit ändert). Die Seiten gleichen damit ihre Karten ab (§7.7).

### 7.6 Feed-Art `Store`, Erkennung, Download

- `ReleaseFeed.LatestAsync(app, channel, platformKey, ct, StoreTicket? storeTicket = null, bool forDownload = false)` – neue Überladung;
  die Business-Schicht (`AppService`) holt das Ticket bei `CloudService` und gibt es hinein (Infrastructure ruft nie Business). Für
  `FeedKind.Store` geht es an `StoreApi.ReleaseAsync(app, channel, platformKey, ticket, download: forDownload)` (Timeout 15 s) und daraus
  wird `AppRelease(AppId, Version (mit buildNumber), PackageFile = fileName, DownloadUrl = url ?? "", Sha256 = sha256, Size = size,
  PublishedAt, ReleasePage = "", Installer = installer)`. Geprüft wird nach §6 (Dateiname gegen das Muster dieser App, ordinal; Host der
  Adresse; SHA-256) **und die Release-Signatur (§4.7)** – auch beim bloßen Versionsabgleich, damit nie ein „Update verfügbar“ ohne gültige
  Signatur erscheint. Ohne Ticket → `FeedException("Für persönliche Apps bitte bei der MatCloud anmelden.")`. Für `FeedKind.Store` ersetzen
  die Texte aus §7.7 die GitHub-Texte („Keine Verbindung zu GitHub.“ usw.).
- `AppService.RefreshAsync` fragt persönliche Apps nur bei `Access == Granted` (nicht bei `NoLongerGranted`/`Unverified`: dort
  `Latest = null`, also nie „Update verfügbar“), immer mit `forDownload: false`.
- `InstallAsync` einer persönlichen App: zuerst `Access == Granted` (sonst die Texte aus §7.7), dann **immer** frisch mit
  `forDownload: true` (nie `LatestOf(app)`), Signatur prüfen, Download mit `StoreApi.DownloadAsync(url, target, sha256, size, progress, ct)`:
  eigener Client aus §7.3 (keine Weiterleitung, keine Dekomprimierung, kein `Authorization`), die Adresse vorher noch einmal gegen §6
  `url` geprüft, Abbruch und Löschen der Datei, sobald mehr als `size` Bytes ankommen oder `Content-Length` größer als `size` ist;
  SHA-256 wie heute. Ein Status ≠ 200 wirft `DownloadException : FeedException` mit `StatusCode` (`IsExpiredUrl` bei 403/404);
  `ReleaseFeed.DownloadAsync` wirft dieselbe Ausnahme statt der allgemeinen. Bei `IsExpiredUrl` **einmal** neu `/release` und erneut.
  Hand-over zur MatCloud wie heute, wenn `CloudApp` gesetzt ist.
- **Erkennung persönlicher Apps:** Windows nur unter **HKCU** (`…\Uninstall\<WindowsUninstallKey>`), nie HKLM, nie Windows Installer;
  macOS nur, wenn `CFBundleIdentifier` in `Contents/Info.plist` gleich `MacBundleId` ist. Die Regeln stehen als reine Funktionen in
  `InstallInfo` (`UninstallHives`, `UsesWindowsInstaller`, `IsOwnBundle`, `CheckBundles`); `WindowsAppSystem`, `MacAppSystem` und
  `SampleAppSystem` rufen dieselben, Tests prüfen sie direkt.
- **Kein fremdes Bundle wird überschrieben (macOS):** Die erste Installation einer persönlichen App bricht ab, wenn am Ziel schon ein
  Bundle mit anderem `CFBundleIdentifier` liegt („Am Ziel liegt schon eine andere App …“), und jedes Paket muss ein Bundle mit
  `CFBundleIdentifier` = `MacBundleId` enthalten.
- `UninstallAsync` und `LaunchAsync` gehen für jeden Zugang (auch `NoLongerGranted`, `Unverified`); entfernt wird nur auf Wunsch.
- `UpdateAllAsync` und die automatischen Updates (`AppCoordinator`, `UpdateAppsAutomatically`) nehmen nur `Granted` – mit derselben
  Signaturprüfung wie jede Installation.

### 7.7 Zustände, Karten und Texte der UI (wörtlich)

**Karten zur Laufzeit:** `AppsPage` und `StorePage` legen ihre `AppCard`s nicht mehr nur im Konstruktor an. Bei `AppService.AppsChanged`
(auf den UI-Thread gepostet) gleicht jede Seite `_cards` mit `AppService.Apps` ab: fehlende Karten anlegen, verschwundene entfernen (die
Auswahl bleibt, sonst die nächste Karte bzw. keine), eine Karte, deren `ThixApp`-Wert sich geändert hat (Name, Untertitel, Symbol,
`LogoSha256` …), **neu bauen** (ein mit `control.Use(...)` gebundener Wert lässt sich nicht überschreiben). Dasselbe gilt für das große
Bild des Stores (`StoreService.Featured`, die Reihe ‹ n / m ›) und die Titelleiste. `AppDetailPage` geht zurück (wie „Zurück“), wenn ihre
App aus `AppService.Apps` verschwindet, und baut sich neu, wenn sich ihr Wert ändert.

**Logos:** `Ui.AppLogo(app)` nimmt für eingebaute Apps das Asset wie heute; für persönliche Apps die Datei aus `CatalogService.LogoFile`,
zwischengespeichert unter dem Schlüssel (`id`, `LogoSha256`), **nie** ein `null` zwischengespeichert; `CatalogService.Changed` leert die
Einträge persönlicher Apps. Das Dekodieren läuft wie bei `AppPicture` im Hintergrund, solange steht das Symbol `apps`.

| Wo | Wann | Text |
|---|---|---|
| Badge auf Kachel, Zeile, großem Bild, App-Seite (`StateBadge`, auch in der Bibliothek sichtbar) | `NoLongerGranted` | „Nicht mehr freigegeben“ |
| InfoBar der App-Seite | `NoLongerGranted` | „{Name} ist für dein Konto nicht mehr freigegeben. Die App bleibt installiert und lässt sich öffnen und entfernen, bekommt aber keine Updates mehr.“ |
| InfoBar der App-Seite | `Unverified`, abgemeldet | „Updates für {Name} gibt es nach der Anmeldung bei der MatCloud.“ |
| InfoBar der App-Seite | `Unverified`, sonst | „Ob {Name} für dein Konto freigegeben ist, lässt sich gerade nicht prüfen. Updates gibt es, sobald der Store wieder erreichbar ist.“ |
| Kopf der App-Seite (Chip neben dem Namen) | jede persönliche App | „Persönlich“ (Tooltip: „Für dein Konto freigegeben – nicht im öffentlichen Store“) |
| Tab „Details“, Zeile „Quelle“ | persönliche App | „Persönliche App über thixapps.de“ (kein GitHub-Link) |
| Tab „Änderungen“, „Mehr erfahren“, Projekt-Link | persönliche App | ausgeblendet |
| Fehler `InstallAsync` | abgemeldet | „Für {Name} bitte zuerst bei der MatCloud anmelden.“ |
| Fehler `InstallAsync` | `NoLongerGranted` | „{Name} ist für dein Konto nicht mehr freigegeben.“ |
| Fehler `InstallAsync` / Feed | Store/Cloud nicht erreicht, `store_busy`, `github_failed` | „Der Store ist gerade nicht erreichbar – {Name} kann später installiert werden.“ |
| Fehler `InstallAsync` / Feed | Signatur fehlt, Schlüssel unbekannt oder Signatur falsch (auch: `ReleaseSignature.Keys` leer) | „Das Paket von {Name} ist nicht richtig signiert und wird nicht installiert.“ |
| Fehler `InstallAsync` | Download zu groß / Adresse nicht erlaubt | „Der Download von {Name} wurde abgebrochen, weil er nicht zur Angabe des Stores passt.“ |
| Einstellungen › Cloud, Karte „Persönliche Apps“ | `Off` | „Melde dich an, um Apps zu sehen, die für dein Konto freigegeben sind.“ |
| | `Loading` | „Persönliche Apps werden abgerufen …“ |
| | `Ready`, n > 0 | „{n} persönliche Apps für dein Konto freigegeben.“ (Singular: „1 persönliche App für dein Konto freigegeben.“) |
| | `Ready`, n = 0 | „Für dein Konto sind noch keine persönlichen Apps freigegeben.“ |
| | `NotSupported` | „Diese MatCloud kennt persönliche Apps noch nicht.“ |
| | `IssuerUntrusted` | „Diese MatCloud ist für persönliche Apps nicht freigeschaltet.“ |
| | `Unavailable` | „Der Store ist gerade nicht erreichbar.“ (bzw. die Meldung aus §7.3) + „Zuletzt abgerufen: {Datum, Uhrzeit}“ wenn bekannt |
| | Knopf | „Jetzt abrufen“ (Symbol `refresh`, `AutomationProperties.Name` gleich) |

Persönliche Apps haben keine Bilder: die Kachel im Store zeigt das Logo (wie `AppPicture` ohne Bild). Sonst sehen sie aus wie jede App.

### 7.8 `SampleCloud` und `SampleStore`

- `SampleCloud` beantwortet `POST /api/v1/store/ticket` für Geräte der App `launcher` (sonst 403) mit einem **echt signierten** ES256-Ticket
  (eigener P-256-Schlüssel im Speicher, `iss` = `SampleCloud.Address` ohne `/`, `sub` = `"<32 hex>:7"`, `name` = `DisplayName`,
  `preferred_username` = `UserName`) und `issuer`; Zähler `TicketsIssued`; `TicketsSupported = false` antwortet 404 (ältere MatCloud).
  `TrustedEntry` gibt den Eintrag für den Store (§4.3).
- `SampleStore : HttpMessageHandler` (Infrastructure, internal): die drei Routen aus §5.3 mit derselben Prüfung des Tickets (§4.6) gegen
  die Einträge in `SampleStore.Trusted` (Vorgabe: `SampleCloud.TrustedEntry`); `Apps` (Einträge wie im Katalog), `Grants` (welche Apps das
  Konto sieht), `Revoke(id)`, `IsReachable`, `Releases[id]` (Version, Datei, Bytes; signiert mit `SampleStore.ReleaseKey`, den die Tests
  über `ReleaseSignature.KeysForTests` vertrauen); `url` zeigt auf
  `https://release-assets.githubusercontent.com/sample/<id>/<datei>` und **SampleStore beantwortet diese Adressen selbst** (der Download
  läuft über den Client von `StoreApi`). Fälle zum Einstellen: `UntrustedIssuer` (SampleCloud signiert mit einem **zweiten** Schlüssel und
  einem anderen `iss`, der nicht in `Trusted` steht – der echte Fall eines selbst betriebenen MatCloud), `RedirectTo` (antwortet 308 auf
  einen anderen Host), `PlainText429` (antwortet `text/plain` „Too many requests“), `Bare404`, `TamperedSha` / `UnsignedRelease` /
  `ForeignUrlHost` / `OversizedDownload`. Zähler `IssuerCalls`, `CatalogCalls`, `ReleaseCalls`, `Downloads`, `TicketsSeen` (die Tickets
  jeder Anfrage, nur im Speicher des Tests). Beispiel-Apps: `thixlab` (ThixLab, freigegeben, Windows + macOS, mit Logo) und `thixbeta`
  (ThixBeta, wird in Tests entzogen).

### 7.9 Tests, Self-Test, Snapshots

Tests (`dotnet test tests/ThixLauncher.Tests`, nie Netz, nie echte Apps):
- `PersonalCatalogValidationTests`: jede Zeile aus §6 mit den Beispielen „gültig“/„ungültig“; die reservierten Werte (`ThixLauncher`,
  `ThixLauncher.exe`, `ThixLauncher.app`, `info.schmoldt.thixlauncher`, `thixlauncher`) und `windowsMsiUpgradeCode` ≠ `null` →
  verworfen; ein ungültiger Eintrag verwirft nur sich; ein reservierter Eintrag in `retained` fällt beim Lesen des Caches weg.
- `ReleaseSignatureTests`: Aussage genau nach §4.7; gültig → angenommen; jedes der sieben Felder verändert → abgelehnt; unbekannter
  `signatureKey` → abgelehnt; leere `Keys` → abgelehnt; `tools/release-signing.js sign` und die C#-Prüfung passen zusammen (feste
  Testvektoren im Test, kein Node zur Laufzeit); jeder einkompilierte Schlüssel hat als `kid` seinen Thumbprint und 32 Bytes je
  Koordinate (gilt leer wie nach dem Eintragen des echten Schlüssels).
- `PersonalAppsTests` (SampleCloud + SampleStore + SampleAppSystem):
  Katalog nach der Anmeldung; Cache geschrieben und nach `ResetForTests` + `LoadCacheAsync` wieder da; ein Ticket für Katalog und
  Releases (`TicketsIssued == 1`), nach 401 genau ein neues; **`UntrustedIssuer` → `IssuerUntrusted`, `CatalogCalls == 0`, kein Ticket
  beim Store**; `RedirectTo` → `Unavailable`, genau eine Anfrage trägt das Ticket, das Ticket wird verworfen; `PlainText429` und `Bare404`
  → `Unavailable` bzw. `FeedError`, kein `NoLongerGranted`; Kollision mit eingebauter App (Id, Kurzname, Deinstallations-Schlüssel,
  Bundle-ID) → verworfen; Versionsabgleich holt keine Adresse (`download: false`); Installation fragt `/release` mit `download: true`
  direkt vor dem Download (auch wenn ein Refresh lief); `TamperedSha`, `UnsignedRelease`, `ForeignUrlHost`, `OversizedDownload` → keine
  Installation, keine Datei bleibt liegen; Download 403 → genau ein neues `/release`; Entzug → `NoLongerGranted`, Öffnen und Entfernen
  gehen, kein Update, nichts entfernt; Release JSON `app_not_available` → sofort `NoLongerGranted`; abgemeldet → nur installierte,
  `Unverified`, nicht installierte unsichtbar; **eine installierte gecachte App wird nach einem Neustart im abgemeldeten Zustand erkannt
  und sichtbar** (`KnownApps`); anderes Konto mit gleichem Benutzernamen (neues `deviceId`/`accountKey`) erbt kein `Granted`; Store nicht
  erreichbar → Cache gilt; ältere MatCloud → `NotSupported`; `UpdateAllAsync` und die automatischen Updates lassen
  `NoLongerGranted`/`Unverified` aus; `StoreService` fragt für persönliche Apps nie GitHub; Erkennung persönlicher Apps nur HKCU bzw. mit
  passendem `CFBundleIdentifier` (SampleAppSystem bildet das nach).
- `WebCatalogTests`: `docs/catalog.json` enthält keine persönliche App, auch wenn welche im Cache sind.
- `UiTests`: Store zeigt ThixLab mit Logo; eine Anmeldung fügt ThixLab im Store **zur Laufzeit** hinzu; ein Entzug einer nicht
  installierten App entfernt die Karte; eine Namens- oder Logo-Änderung baut die Karte neu; die App-Seite einer verschwundenen App geht
  zurück; Badge „Nicht mehr freigegeben“; App-Seite ohne Tab „Änderungen“; Einstellungen › Cloud zeigt die Texte aus §7.7; Kopie des
  MatCloud-Contracts unverändert (1.16.0).
- `UiThreadTests`: `CatalogService.RefreshAsync`, das Lesen des Caches und das Dekodieren der Logos laufen nicht auf dem UI-Thread.

Self-Test (`--self-test`, getrimmte Ausgabe): neue Prüfungen „store catalog (JSON)“, „store release (JSON)“ (mit
`Installer.Autostart.Default` hin und zurück), „personal apps cache (JSON)“ (Schreiben und Lesen), „release signature (ECDSA)“ und
„MatCloud ticket and a personal app (in memory)“ (SampleCloud + SampleStore: anmelden, Aussteller, Katalog, ThixLab installieren, Signatur,
SHA-256, entfernen).

Snapshots (`--snapshot docs/images`, Beispieldaten: angemeldet als Anna, ThixLab freigegeben und nicht installiert, ThixBeta installiert
und entzogen): neu `main-store-personal`, `main-detail-personal-revoked`; `main-settings-cloud` zeigt die Karte „Persönliche Apps“.
Bilder ansehen.

Doku: `CLAUDE.md` (Map: `CatalogService`, `StoreApi`, `ReleaseSignature`, `SampleStore`, `FeedKind.Store`, `AppAccess`,
`AppService.AppsChanged`, Cache-Datei, `tools/release-signing.js`, Snapshots, Contract 1.16.0), `README.md` (ein Absatz „Persönliche Apps“).

## 8. MatCloud

### 8.1 Route

`POST /api/v1/store/ticket` – in der Gruppe `device` von `DeviceEndpoints` (Protokoll-Header, Geräte-Token, App eingeschaltet), Rate-Limit
`store-ticket`: festes Fenster 30/min je Adresse; die 429-Meldung für diese Route: „Zu viele Anfragen an die MatCloud. Bitte in einer
Minute noch einmal versuchen.“ (`OnRejected` unterscheidet nach Route; die Anmeldung behält ihre Meldung).

| Status | Wann | `ApiError.message` / `field` |
|---|---|---|
| 200 | Gerät der App `launcher`, Konto aktiv | `StoreTicket { ticket, expiresAt, issuer }` |
| 400 | `audience` fehlt oder ist nicht `thixapps-store` | „Diesen Store kennt die MatCloud nicht.“ / `audience` |
| 401 | wie jede Geräte-Route | unverändert |
| 403 | Gerät einer anderen App | „Nur ThixLauncher holt Anmeldungen für den Store.“ |
| 403 | `launcher` ausgeschaltet | unverändert (`AppService.SwitchedOffText`) |
| 429 | Limit | siehe oben |
| 503 | weder `MAT_PUBLIC_URL` noch eine öffentliche Adresse gesetzt | „Für persönliche Apps braucht die MatCloud eine öffentliche Adresse (Administration › System).“ |
| 503 | die öffentliche Adresse beginnt mit `http://` | „Für persönliche Apps braucht die MatCloud eine öffentliche Adresse mit https:// (Administration › System).“ |
| 503 | der aktive Signaturschlüssel lässt sich nicht lesen (§4.2) | „Der Signaturschlüssel der MatCloud lässt sich gerade nicht lesen. Bitte später noch einmal versuchen oder die Administration fragen.“ |

Der Aussteller ist `StoreTicketService.IssuerAsync(db, platform, ct)` = `MatPlatformSettings.AppPublicUrl ?? SystemService.PublicUrlAsync`,
ohne `/` am Ende (§4.1) – **nicht** `DeviceEndpoints.BaseUrlAsync` (das fiele auf die Adresse der Anfrage zurück).

`SetupRedirect.IsOpen` und `ForcePasswordChange` lassen zusätzlich `/.well-known` durch (`path.StartsWithSegments("/.well-known")`).

Business-Schicht: `StoreTicketService` (static) mit `IssueAsync(AppDbContext db, Actor actor, StoreSigningKeys keys, MatPlatformSettings? platform, StoreTicketRequest? request, CancellationToken ct) → Outcome<StoreTicket>`
und für die Verwaltung `KeysAsync`, `StoreEntryAsync` (der Eintrag für den Store, §4.3), `PrepareKeyAsync`, `ActivateKeyAsync`,
`RemoveRetiredKeysAsync` (jeweils `UserService.RequireAdmin`). `StoreSigningKeys` ist ein Singleton wie `CalendarKeys` (Data Protection) und
liest/schreibt die Zeilen aus §4.2. Tickets und private Schlüssel werden nie protokolliert.

### 8.2 Contract 1.16.0 (genau so)

`src/MatCloud.Contract/MatCloud.Contract.csproj`: `<MatCloudContractVersion>1.16.0</MatCloudContractVersion>`. `ProtocolVersion` bleibt 1
(nur ergänzt).

`src/MatCloud.Contract/Store/StoreContract.cs`:

```csharp
namespace MatCloud.Contract.Store;

/// <summary>
/// The sign-in of ThixLauncher at the store of the Thix apps (thixapps.de): MatCloud vouches for the account with a short ticket (a compact JWS,
/// ES256) that the store checks with MatCloud's public key. Only a device of <see cref="CloudApps.Launcher"/> gets one; the store never sees a
/// device token. See ThixLauncher docs/PERSONAL-APPS.md.
/// </summary>
public static class StoreContract
{
    /// <summary>POST (only a device of <see cref="CloudApps.Launcher"/>): <see cref="StoreTicketRequest"/> → <see cref="StoreTicket"/>.</summary>
    public const string Ticket = "/api/v1/store/ticket";

    /// <summary>GET, anonymous: the public keys of the tickets as a JSON Web Key Set.</summary>
    public const string Keys = "/.well-known/jwks.json";

    /// <summary>The audience of a ticket for the store on thixapps.de (claim "aud").</summary>
    public const string Audience = "thixapps-store";

    /// <summary>The signature of a ticket: ECDSA P-256 with SHA-256.</summary>
    public const string Algorithm = "ES256";

    /// <summary>How long a ticket is valid (claim "exp" = "iat" + this).</summary>
    public const int TicketLifetimeSeconds = 300;
}

/// <summary>The store a ticket is for (<see cref="StoreContract.Audience"/>).</summary>
public sealed record StoreTicketRequest(string Audience);

/// <summary>A ticket for the store, when it ends and its issuer (claim "iss"); the launcher keeps it in memory and uses it until shortly
/// before, and sends it only to a store that trusts the issuer.</summary>
public sealed record StoreTicket(string Ticket, DateTimeOffset ExpiresAt, string Issuer);
```

`src/MatCloud.Contract/Store/MatCloudClient.Store.cs`:

```csharp
using System.Net.Http.Json;
using MatCloud.Contract.Store;

namespace MatCloud.Contract;

public sealed partial class MatCloudClient
{
    /// <summary>ThixLauncher: a ticket for the store (<see cref="StoreContract.Ticket"/>).</summary>
    public Task<StoreTicket> RequestStoreTicketAsync(StoreTicketRequest request, CancellationToken ct) =>
        SendAsync<StoreTicket>(HttpMethod.Post, StoreContract.Ticket, JsonContent.Create(request, options: CloudContract.Json), RequestTimeout, ct);
}
```

JSON (camelCase): Anfrage `{"audience":"thixapps-store"}`, Antwort
`{"ticket":"eyJ…","expiresAt":"2026-12-01T10:05:00+00:00","issuer":"https://cloud.example.com"}`.

### 8.3 Administration › Store (`/Admin/Store`, nur Administratoren, Eintrag in `_MenuAdmin` „Store“, Brotkrumen „Administration“ › „Store“)

- Erklärung in zwei Sätzen: „Der Store auf thixapps.de prüft mit diesem Schlüssel, wer im ThixLauncher angemeldet ist. Den Eintrag für den
  Store in die Einstellung ‚Vertrauenswürdige MatClouds‘ des Plugins Thix-Store kopieren.“
- Feld „Aussteller“ (der Wert aus §8.1, nur lesen) – ohne öffentliche Adresse oder mit `http://` ein Hinweis mit Link zu System (bei
  `MAT_PUBLIC_URL` ohne Link: „Die Adresse setzt die Plattform.“).
- Feld „Eintrag für den Store“ (`{"issuer","keys"}` aus §4.3, nur lesen, Kopieren-Knopf); darunter klein „Öffentliche Schlüssel (JWKS)“
  mit Link auf `/.well-known/jwks.json`.
- Tabelle der Schlüssel: kid · Zustand („aktiv“, „vorbereitet“, „ausgemustert seit …“) · erstellt.
- Aktionen (links, positiv zuerst): „Neuen Schlüssel vorbereiten“, „Vorbereiteten Schlüssel aktivieren“, mit Abstand „Ausgemusterte
  Schlüssel entfernen“ (erst 10 min nach dem Ausmustern aktiv). Nach jeder Aktion der Hinweis: „Eintrag im Store ersetzen.“
- Kasten „Notfall“: der Ablauf aus §4.4 in drei Sätzen.
- Ist der aktive Schlüssel nicht lesbar (§4.2): ein Warnhinweis und der Knopf „Neuen Schlüssel erzeugen“; in der Tabelle „aktiv, nicht
  lesbar“. „Neuen Schlüssel vorbereiten“ ist bei 5 Schlüsseln aus, der Hinweis nennt die Grenze.

### 8.4 Doku und Tests

Doku: `docs/CONTRACT.md` neuer Abschnitt „Der Store der Thix-Apps (contract 1.16.0)“ mit Route, Ticket (§4 kurz), JWKS, Eintrag für den
Store; `CLAUDE.md` (Map: `Store/` im Contract, `StoreTicketService`, `StoreSigningKeys`, Seite Admin/Store, `/.well-known` in
`SetupRedirect`).

Tests (`dotnet test tests/MatCloud.Tests`; die API-Tests brauchen `MATCLOUD_TEST_DB`, ohne sie laufen nur die Unit-Tests – das wird im
Bericht genannt):
- Unit: Ticket hat genau drei Teile, Header `{"alg":"ES256","kid":…,"typ":"JWT"}`, Claims und `exp − iat = 300`; `sub` =
  `<Installation>:<Id>`; die Signatur prüft mit dem veröffentlichten JWK (64 Bytes, P1363); `kid` = RFC-7638-Thumbprint des JWK;
  geschützter Schlüssel → zurückgelesen identisch; unlesbarer Schlüssel → bleibt mit `privateKey`, kein Ticket (503), erst „Neuen
  Schlüssel erzeugen“ mustert ihn aus und macht einen neuen aktiven; nie mehr als 5 Schlüssel im Eintrag, Vorbereiten bei 5 abgelehnt;
  Rotation `next` → `active`/`retired` (`privateKey` weg), `retired` erst nach 10 min entfernbar; **1 aktiver + 1 vorbereiteter + 3
  ausgemusterte Schlüssel speichern und zurücklesen** (jede Zeile < 2000 Zeichen); JWKS enthält `next`/`active`/`retired`, nie `d`;
  Aussteller: `MAT_PUBLIC_URL` vor der Datenbank, `/` am Ende entfernt, `http://` → 503.
- API: Launcher-Gerät → 200 (mit `issuer`) und das Ticket prüft gegen `/.well-known/jwks.json`; Gerät von `clip` → 403; ohne Token → 401;
  `launcher` ausgeschaltet → 403; falsche `audience` → 400 (`field` = `audience`); keine öffentliche Adresse → 503; JWKS anonym 200;
  **vor der Einrichtung: `GET /.well-known/jwks.json` → 200 JSON, kein 302**; `/Admin/Store` nur für Administratoren.

## 9. Reihenfolge bei paralleler Arbeit

1. **MatCloud** schreibt zuerst `src/MatCloud.Contract/Store/*` genau wie §8.2 und hebt die Version auf 1.16.0 (vor allem anderen), damit
   der Launcher kopieren kann. Bis dahin baut der Launcher gegen diese Datei (gleicher Code) und kopiert, sobald die Dateien da sind –
   nie von Hand angelegt.
2. Store und Launcher sind voneinander unabhängig: beide halten sich an §4–§6; `SampleStore` ist die Gegenprobe im Launcher, die
   Ticket-Tests des Plugins die im Store.
3. **Der Eigentümer** (nicht die Umsetzungen): erzeugt den Release-Schlüssel (`node tools/release-signing.js new`), legt das Secret
   `THIX_RELEASE_SIGNING_KEY` in den privaten Repositories an, lässt deren CI signieren (§4.7) und trägt den öffentlichen Schlüssel in
   `ReleaseSignature.Keys` ein. Bis dahin installiert der Launcher keine persönliche App; die Tests nehmen `KeysForTests`. (Erledigt am
   2. Dezember 2026: Schlüssel `T24IS5yx…` eingetragen; die Secrets der privaten Repositories legt der Eigentümer je App an.)
4. Niemand committet, pusht, wechselt Branches oder rollt aus.

## 10. Offene Risiken und Grenzen

1. **Ausrollen und Rollback setzen Tabellen zurück** (§5.9): Schreibvorgänge zwischen Backup und Rückspielen gehen verloren, **auch
   Entzüge** – ein Rollback kann Zugang wieder öffnen. Gegenmittel ist der Ablauf in §5.9; ob Plugin-Tabellen und Secret im Backup sind,
   vor dem ersten Ausrollen prüfen.
2. **Wechsel der öffentlichen Adresse der MatCloud** ändert `iss`: der Store kennt dann neue Konten, die alten Freigaben hängen am alten
   Aussteller. v1 hat keinen Umzug; Gegenmittel: Adresse nicht ändern oder Freigaben neu setzen.
3. **Neu aufgesetzte MatCloud-Datenbank:** neue Installationskennung, neue Schlüssel – die Konten sind für den Store neu (`sub` anders),
   alte Freigaben gehen auf niemanden über; der Eintrag im Store muss ersetzt werden.
4. **Bearer-Ticket**: wer ein Ticket abfängt, kann fünf Minuten lang die freigegebenen Apps dieses Kontos laden. Gemildert durch HTTPS,
   kurze Laufzeit, nie in Adressen/Logs, nie hinter einer Weiterleitung, nur an einen Store, der den Aussteller kennt. Kein Replay-Schutz
   über `jti` in v1.
5. **Vertrauen in die Pakete:** der Launcher installiert nur, was der Release-Schlüssel signiert (§4.7). Wer thixapps.de, ein anderes
   Plugin dort (MatCMS hat keinen Sandkasten), einen Administrator oder einen Schlüssel der MatCMS.Cloud übernimmt, kann Apps sichtbar
   machen, Freigaben ändern und Adressen umlenken, aber kein fremdes Paket installieren lassen. Was er **doch** kann: (a) einem Konto ein
   **älteres**, gültig signiertes Release als erste Installation geben (Updates gehen nie rückwärts); (b) die **unsignierten**
   Katalogfelder setzen – `windowsQuietInstallArguments` (nur harmlose Zeichen, an das signierte Setup), Deinstallations-Schlüssel,
   Programmdatei, Bundle-Name/-ID (begrenzt durch §6 und die Kollisionsregel; nur HKCU, nur passende Bundle-ID) – und damit z. B. eine
   andere persönliche App als installiert erscheinen lassen; (c) Namen, Konten und Freigaben lesen. Der private Release-Schlüssel ist so
   viel wert wie das GitHub-Konto des Eigentümers: er liegt als Secret in dessen privaten Repositories.
6. **Signierte GitHub-Adressen** gelten nur Minuten, und GitHub kann Host oder Format ändern: die Host-Liste (§6 `url`) ist genau; ein
   neuer Host braucht ein Update von Store **und** Launcher.
7. **Namensregel „Thix…“** schließt Apps wie KommasKorrektus aus; für sie müsste §6 erweitert werden (Store und Launcher zugleich).
8. **Mehrere MatClouds** kann der Store (`trustedIssuers` ist eine Liste); „Alle Angemeldeten“ heißt dann jedes Konto jeder dieser
   MatClouds, auch jedes, das eine MatCloud über MatIdentity selbst anlegt. Eine selbst betriebene MatCloud ohne Eintrag sieht
   „Diese MatCloud ist für persönliche Apps nicht freigeschaltet.“ und gibt dem Store nichts preis.
9. **Konten entstehen erst beim ersten Kontakt**: der Eigentümer kann erst freigeben, wenn der Launcher des Kontos einmal den Katalog
   geholt hat; danach sieht der Nutzer die App spätestens nach 6 h oder mit „Jetzt abrufen“. Name und Benutzername wählt der Nutzer
   selbst – vor dem Freigeben Host, `sub` und „zuerst gesehen“ ansehen.
10. **Plugin-Tests brauchen MatCMS origin/main** im Worktree `MatCMS-pluginbase`; der lokale MatCMS-Checkout ist 87 Commits zurück und
    bleibt unberührt.
11. **Logos inline**: ein Logo geht nur mit, wenn der Launcher es noch nicht hat (`knownLogos`); der erste Katalog trägt alle (≤ 48 KB je
    App, ≤ 100 Apps, passt in 8 MB).
12. **Schlüssel und Backups der MatCloud:** Datenbank + `/data/keys` zusammen reichen, um Tickets für jedes Konto zu prägen. Backups so
    schützen wie die MatCloud selbst; im Verdachtsfall der Notfall-Ablauf aus §4.4.
13. **Rate-Limits je Adresse** sind auf einer Instanz mit `TrustAll` fälschbar; geschützt wird über die Grenzen je Konto und die globale
    Grenze (§5.5). Ein freigegebenes Konto kann trotzdem bis zur globalen Grenze GitHub-Aufrufe verursachen; dann antwortet der Store für
    alle `store_busy`, bis die Stunde um ist (Sperren des Kontos hilft sofort).

## 11. Geprüfte Einwände

Jeder Einwand der Prüfung wurde am Code nachgesehen (ThixLauncher `feature/personal-apps`, MatCloud `feature/store-ticket`, MatCMS
`origin/main` `d5bc3be2`, Plugin `feature/thix-store-2`). Alle Belege trafen zu.

| # | Einwand | Ergebnis | Geändert |
|---|---|---|---|
| 1 | Store als ungebundener Vertrauensanker für Code | **angenommen** | Release-Signatur durch die CI der privaten Repositories, Schlüssel im Launcher einkompiliert, Store reicht nur durch (§2, §4.7, §5.3, §5.6, §7.6, §9.3); §10.5 neu geschrieben mit dem, was ein übernommener Store noch kann. Automatische Updates bleiben an, weil sie dieselbe Signaturprüfung durchlaufen. |
| 2 | Persönliche App kann fremde Software/den Launcher übernehmen | **angenommen** | reservierte Werte (§6), kein MSI-UpgradeCode für persönliche Apps in v1, Erkennung nur HKCU bzw. mit passendem `CFBundleIdentifier`, `macBundleId` Pflicht, Prüfung auch für `retained` beim Lesen (§6, §7.5, §7.6, §7.9) |
| 3 | Selbst betriebene MatCloud: 401 statt 403, Daten gehen an den Store | **angenommen** | `issuer` in der Ticket-Antwort (Contract), `GET /issuers` mit Hashes, Launcher ruft den Store nur bei bekanntem Aussteller; Store prüft `iss` ungeprüft zuerst und speichert/protokolliert dann nichts; SampleStore mit zweitem Schlüssel (§3.1, §4.6, §5.3, §7.3, §7.8, §8.2) |
| 4 | Schlüssel nicht an Aussteller gebunden, nie zurückgezogen | **angenommen** | `trustedIssuers` = Einträge `{issuer, keys}`, Auswahl nach (`iss`, `kid`), `kid` = Thumbprint Pflicht, kein `d`, nur ES256/sig, keine doppelten; Notfall-Ablauf statt „schadet nicht“; „zuletzt benutzt“ je kid (§4.3, §4.4, §4.6, §5.1, §8.3, §10.12) |
| 5 | Download-Adressen verbrauchen das GitHub-Budget | **angenommen** | `download`-Schalter (Versionsabgleich ohne Asset-Aufruf), `Location` 2 min geteilt, 10 Downloads/min je Konto, globale 1500/h, `X-RateLimit-*`/`Retry-After` → `503 store_busy` (§5.3, §5.5, §5.6, §5.10) |
| 6 | Operationen geben private Apps an KI/Lese-Schlüssel und ändern Technik | **angenommen** | alle Operationen `PersonalData: true`, Schreiben nur kosmetisch, Technik und Sichtbarkeit nur im Formular; Regel für `repository` (§5.7, §6) |
| 7 | Store-Client folgt Weiterleitungen mit dem Ticket | **angenommen** | eigener Client ohne Weiterleitung, 3xx → `Unavailable` + Ticket verwerfen, Test mit 308 (§7.3, §7.8, §7.9) |
| 8 | Host-Regel zu weit, kein Größenlimit | **angenommen** | genau zwei Hosts auf beiden Seiten, Port 443; Download ohne Weiterleitung und Dekomprimierung, Abbruch über `size` (1 B–1 GiB) (§5.6, §6, §7.6) |
| 9 | Entzüge kommen mit Backup/Rollback zurück | **angenommen, abgewandelt** | Tabelle `events` + Karte auf der Status-Seite, Ablauf vor/nach dem Ausrollen, Hinweis in §10.1 und zu den Zips. Die Liste „außerhalb des Backups“ ist eine Notiz des Eigentümers: `events` selbst liegt im Backup und wird mit zurückgespielt, deshalb vorher notieren (§5.2, §5.9). |
| 10 | Admin wählt Konten nach Werten des Nutzers; `sub` nach DB-Neustart wiederverwendet | **angenommen, abgewandelt** | Auswahl zeigt Host, `sub`, „zuerst gesehen“; Warnung bei „Alle Angemeldeten“. Statt einer neuen Spalte (Migration) je Konto: `sub` = `<Installationskennung>:<Id>` – Ids kommen innerhalb einer Datenbank nie wieder, eine neue Datenbank hat eine neue Kennung (§4.1, §4.2, §5.4) |
| 11 | Gespeichertes XSS in der Verwaltung | **angenommen** | `launcherVersion`-Regel, `platform` als Aufzählung, Ausgabe nur über `Ui.*`/`E()`, Test mit `<script>` (§5.2, §5.4, §5.10, §6) |
| 12 | Limit je Adresse hält nicht, Verdrängung setzt es zurück | **angenommen** | Grenze je Adresse nur noch Lastfilter, Ablauf statt Leeren, Schutz über Konto + global; Prüfung des Host-Ports in §5.9 (ob thixapps.de auf der MatCMS.Cloud läuft, ließ sich hier nicht feststellen) |
| 13 | Entzugssignal mehrdeutig | **angenommen** | `NoLongerGranted` nur bei JSON `app_not_available`; fehlendes Muster nach bestätigter Sichtbarkeit = `no_build` (§3.3, §5.3, §7.3) |
| 14 | Cache am Benutzernamen | **angenommen** | `account.key` (SHA-256 von `iss|sub`) im Katalog, Cache an (`serverUrl`, `deviceId`, `accountKey`) (§5.3, §7.5) |
| 15 | Sichtbarkeit hängt an sich selbst (Erkennung nur der sichtbaren) | **angenommen** | `KnownApps` für Erkennung/Find/Entfernen/Starten, Sichtbarkeit als Filter in `AppService`, kein Aufruf von `AppService` aus `CatalogService` (§7.3, §7.5) |
| 16 | Karten nur im Konstruktor | **angenommen** | `AppService.AppsChanged`, Abgleich der Karten, Neubau bei geändertem Wert, großes Bild und App-Seite; UiTests (§7.5, §7.7, §7.9) |
| 17 | `iss` aus der falschen Quelle; `http://` | **angenommen** | `AppPublicUrl ?? PublicUrlAsync`, ohne Rückgriff auf die Anfrage; eigener 503 für `http://` (§4.1, §8.1, §8.3) |
| 18 | Alle Schlüssel in einer 2000-Zeichen-Zeile | **angenommen** | eine Zeile je Schlüssel, `privateKey` beim Ausmustern gelöscht, Test mit 5 Schlüsseln (§4.2, §8.4) |
| 19 | `catalog.json` hat keine technischen Kennungen | **Variante (b) angenommen** | Store prüft Kennung und Kurzname exakt und die übrigen Werte nach der Namensregel der eingebauten Apps; die Regel des Launchers (§7.5) bleibt die Wache, die zählt. (a) abgelehnt: es würde öffentliche Website-Daten nur für eine Komfortprüfung erweitern. (§5.4) |
| 20 | `ThixStoreTests` lädt das Plugin nicht mehr | **angenommen** | gemeinsame Hilfe `FilesJson` aus allen `.csx` außer `plugin.csx` (§5.10) |
| 21 | `HttpListener` auf 127.0.0.1; gemeinsame Adresse in Tests | **angenommen** | Kestrel-Stub statt `HttpListener`; Neuladen des Plugins je Test (§5.10) |
| 22 | `/.well-known` hinter `SetupRedirect` | **angenommen** | `SetupRedirect.IsOpen` und `ForcePasswordChange` lassen `/.well-known` durch; API-Test (§4.3, §8.1, §8.4) |
| 23 | Download verliert den Status; `LatestAsync` ohne Ticket | **angenommen** | `DownloadException` mit `StatusCode`/`IsExpiredUrl`, Überladung mit Ticket, Store-Texte statt GitHub-Texten (§7.6) |
| 24 | `Ui.AppLogo` speichert `null` dauerhaft | **angenommen** | Schlüssel (`id`, `LogoSha256`), nie `null`, Leeren bei `Changed`, Dekodieren im Hintergrund (§7.7) |
| 25 | 100 × 64 KB passt nicht in 4 MB | **angenommen, abgewandelt** | `knownLogos` (Logo nur bei neuer SHA-256), Logo ≤ 48 KB (die größten eingebauten haben 34 KB), Grenze 8 MB. Eigene Logo-Route abgelehnt: `knownLogos` spart dieselben Übertragungen ohne dritte Ticket-Route. (§5.3, §6, §10.11) |
| 26 | Fehlerkörper nicht „immer“ JSON | **angenommen** | Host-Antworten benannt, Launcher wertet ohne JSON nur den Status, SampleStore-Fall `text/plain` 429 (§5.3, §7.3, §7.8) |
| 27 | `installer` braucht Reflection | **angenommen** | ausdrückliche Ausnahme mit `JsonSerializer.Deserialize<InstallerConfig>` wie bei den Manifesten, Self-Test hin und zurück (§7.3, §7.9) |
| 28 | Operation zum Ändern eines Kontos fehlt; `granted_by` leer | **angenommen** | `account.update` + internes `account.restore`; `granted_by` = `"Operation"` (§5.2, §5.7) |
| 29 | Wettlauf beim Anlegen eines Kontos | **angenommen** | Suchen → Einfügen in `try`/`catch` → erneut suchen; Test mit zwei gleichzeitigen Katalogen (§5.2, §5.10) |
| 30 | „Verwaltung“ statt „Administration“; `IgnoreCase` | **angenommen** | Texte „Administration › System/Store“; Paketmuster persönlicher Apps ordinal mit eigener `Regex` ohne `IgnoreCase`, öffentliche Feeds unverändert (§6, §8.1, §8.3) |
| 31 | Machbarkeit bestätigt | **kein Fehler** | Voraussetzung „MatCMS ab `bbe16620` (10.11.2026)“ in §5 und §5.9 ergänzt |

## 12. Die eingebauten Apps in der Verwaltung (Ergänzung vom 02.12.2026)

Der Eigentümer wollte nicht nur zusätzliche persönliche Apps, sondern auch die **eingebauten** Apps (die öffentlichen aus `AppCatalog` /
`docs/catalog.json`) verwalten: einzelnen Konten zuordnen („versteckt“), auf Systeme beschränken. Bis dahin lief alles allein über
`docs/catalog.json` auf GitHub. Diese Ergänzung ändert nichts an §1–§11; sie fügt eine Regel je eingebauter App hinzu.

### 12.1 Was gilt

- `docs/catalog.json` bleibt die **Liste** der eingebauten Apps und die Quelle ihrer Texte, Bilder und Feeds (die technischen Werte –
  Repository, Deinstallations-Schlüssel, MSI-Code, Bundle – bleiben im Launcher einkompiliert; der Store kann sie nicht ändern). Neue
  eingebaute Apps kommen weiter mit einem Launcher-Release; neue Apps **ohne** Launcher-Release sind persönliche Apps (§5, Sichtbarkeit
  „Alle Angemeldeten“ oder „Nur freigegeben“).
- Je eingebauter App kann der Store eine **Regel** halten: Sichtbarkeit und Systeme. **Ohne Regel** ist eine App öffentlich auf allen
  Systemen – der Katalog allein ergibt also genau den Stand von vorher (Rückfall und Importquelle).
- Sichtbarkeit: `public` „Öffentlich“ (jeder Launcher, auch ohne Anmeldung, und die Website) | `signed_in` „Alle Angemeldeten“ | `granted`
  „Nur freigegeben“ (Konten mit Freigabe) | `hidden` „Ausgeblendet“ (niemand). Eine unbekannte Sichtbarkeit in der Tabelle zählt als
  `hidden`. Ein gesperrtes Konto (§5.2) zählt wie keins.
- Systeme: Teilmenge von `win-x64`, `osx-arm64`, `osx-x64`; keins oder alle = jedes System. Linux gibt es nicht, weil weder der Launcher
  noch eine Thix-App für Linux gebaut wird; ein neues System braucht Store **und** Launcher zugleich.
- **Ausblenden ist keine Sperre:** die Builds der eingebauten Apps liegen in öffentlichen Repositories. Wirklich geschützt sind nur die
  persönlichen Apps (§1.4). Ein übernommener Store kann eingebaute Apps verstecken (Verfügbarkeit), aber nichts installieren lassen.
- Wer die App installiert hat, **behält** sie: sie bleibt in Bibliothek und Store sichtbar, startet, lässt sich entfernen und bekommt
  Updates wie bisher (die Pakete prüft weiter die SHA-256 des öffentlichen Feeds). Nur eine Erstinstallation wird abgelehnt.

### 12.2 Store (thix-store, `catalog-rules.csx`)

Tabellen (nur ergänzen, §5.2):

| Tabelle | Spalten |
|---|---|
| `catalog_rules` | `app_id` Text required unique, `visibility` Text required Default `public`, `platforms` Text (`win-x64,osx-arm64`; leer = alle), `updated_at` Timestamp |
| `catalog_grants` | `account` Int required (`accounts.id`), `app_id` Text required, `granted_at` Timestamp required, `granted_by` Text; UniqueIndex(`account`, `app_id`) |

Eine Regel, die wieder „Öffentlich auf allen Systemen“ ist, wird gelöscht (die Freigaben bleiben für später). Jede Änderung schreibt in
`events`: `visibility` (`public → granted`), `platforms` (`win-x64` bzw. `all`), `grant` / `revoke` mit `app` = Kennung.

Sichtbar für (Konto K oder niemand, System P): `Allows(P)` **und** (`public` **oder** K nicht gesperrt und (`signed_in` **oder**
`granted` mit `catalog_grants(K, App)`)).

Routen:

- `GET /thix-store/api/v1/public?platform=<P>` – ohne Ticket, **unabhängig** von der Einrichtung der persönlichen Apps (`personalEnabled`
  aus schadet nicht), `DuringMaintenance`, nur Standardsprache, Limit je Adresse wie §5.5. Antwort `200`, `Cache-Control: public, max-age=300`:
  `{"generatedAt":"…","hidden":["thixphoto"]}` – die Kennungen der Apps **mit Regel**, die ohne Anmeldung auf P nicht sichtbar sind,
  sortiert. Fehler: kein `platform` → `400 bad_request`, unbekanntes → `400 bad_platform` (Körper wie §5.3).
- `POST …/catalog` (§5.3) bekommt das Feld **`hidden`** (gleiche Form) für das Konto des Tickets und die `platform` der Anfrage.
- **Ohne GitHub-Token** (Abweichung von §5.1): `/issuers` und `/catalog` brauchen nur `personalEnabled` und eine vertrauenswürdige MatCloud;
  ohne Token bietet `/catalog` keine persönliche App an (`apps: []`, `hidden` wie immer) und nur `/release` antwortet `503
  store_not_configured`. So gehen Konten und Freigaben eingebauter Apps, bevor es private Repositories gibt; die Status-Seite sagt „Konten und
  die Regeln der eingebauten Apps sind eingerichtet. Persönliche Apps aus privaten Repositories brauchen noch das GitHub-Token.“

Website: `/apps`, `/apps/<kurz>`, Logo, Bilder, die Blöcke und die Sitemap zeigen nur eingebaute Apps ohne Regel oder mit `public`; die
Seite einer App zeigt nur die Downloads und Systeme, die ihre Regel erlaubt. Die Status-Seite und die Verwaltung lesen weiter den ganzen
Katalog.

Verwaltung: Tab **„Eingebaute Apps“** (`/admin/p/thix-store/catalog`, vor „Persönliche Apps“): Tabelle Name · Kennung · Sichtbarkeit ·
Systeme · Konten · Geändert (die Apps des Katalogs in seiner Reihenfolge, danach Regeln zu Apps, die der Katalog nicht mehr hat).
`catalog/{id}`: Karte „Sichtbarkeit und Systeme“ (Select, drei Häkchen; keins → „Mindestens ein System ankreuzen.“), Karte „Konten mit
Freigabe“ wie bei persönlichen Apps. Die Seite eines Kontos hat zusätzlich die Karte „Eingebaute Apps mit Freigabe“ (Aktionen
`catalog-grant` / `catalog-revoke`, Feld `app_id`); die Spalte „Freigaben“ der Kontenliste zählt beide Arten.

### 12.3 Launcher

- `StoreApi.PublicHiddenAsync(platform)` (GET, eigener Client wie §7.3, kein Ticket) und `StoreApi.ReadHidden` (fehlt das Feld: nichts
  versteckt – ein Store vor §12; keine Liste von Strings: Antwort ungültig; nur Kennungen `^[a-z0-9]{2,32}$`, höchstens 500).
- `CatalogService.RefreshAsync` fragt `/public`, wenn **nicht angemeldet** oder der Katalog des Kontos nicht `Ready` wurde (auch
  `IssuerUntrusted`, `NotSupported`, `Unavailable`), sonst gilt `hidden` des Katalogs. Gleiche Taktung wie §7.3 (automatisch höchstens alle
  5 Minuten).
- Gespeichert: `hidden` des Kontos in `personal-apps.json` (gehört zum Konto des Caches, §7.5), die Regeln ohne Anmeldung in
  `public-rules.json` (`version`, `platform`, `fetchedAt`, `hidden`). Antwortet der Store nicht, gelten die gespeicherten weiter; noch keine
  = nichts versteckt.
- Welche gelten (`CatalogService.IsHidden`, `HidesAny`): angemeldet als Konto des Caches mit einem geholten Katalog (und der Store vertraut
  der MatCloud) → die des Kontos; sonst die ohne Anmeldung (wenn für diese Plattform).
- `AppService.Apps` = die eingebauten und persönlichen Apps mit `CatalogService.IsVisible`: **installiert immer**; eingebaut, wenn nicht
  versteckt; persönlich wie §7.5. Bibliothek, Store, Kopfleiste und Tray nehmen diese Liste. `AppService.InstallAsync` lehnt die
  **Erst**installation einer versteckten eingebauten App ab: „{Name} wird auf diesem System gerade nicht angeboten.“
- `SampleStore`: `PublicHidden`, `AccountHidden`, `OmitHidden`, `HiddenNotAList`, `NoPublicRoute`, `PublicCalls`, `PublicPlatforms`. Tests:
  `BuiltInRulesTests`.

<p align="center"><img src="branding/png/thixlauncher-full.png" alt="ThixLauncher" width="460"></p>

# ThixLauncher

Der Launcher für die Thix-Apps unter **Windows und macOS**: installieren mit einem Klick, aktuell halten, starten – und
wieder entfernen. Dabei sind **KommasKorrektus** (Lektorat und Korrektorat; nur für Konten, denen der Store es freigibt), **ThixBar** (Widgets für Taskleiste und Menüleiste), **ThixCalc** (Tabellenkalkulation für Zahlen, Listen und Auswertungen), **ThixCalendar** (alle Kalender, keine verpasste Erinnerung), **ThixCleaner** (Computer reinigen und pflegen: alles vorher gesichert, protokolliert und mit einem Klick rückgängig), **ThixClip** (Zwischenablage-Verlauf), **ThixContacts** (Adressbuch für Kontakte und Kontaktgruppen), **ThixDock** (Docker für Windows und macOS: Container, Images, Volumes und Stacks), **ThixFlash** (USB-Sticks und SD-Karten erstellen: Windows- und Linux-Installer, Raspberry Pi, Unraid, Images von Windows bis Proxmox und TrueNAS herunterladen, Sichern und Wiederherstellen), **ThixFred** (Launcher für Programme und Befehle), **ThixGlide** (eine Maus und Tastatur für alle Computer, über den Rand des Bildschirms), **ThixGate** (Remote-Verbindungen: Remote Desktop, VNC und SSH), **ThixMail** (E-Mail, Kalender und Personen in einem Fenster), **ThixNote** (Notizen als Dateien), **ThixPaper** (Dokumente verwalten, Bibliothek auch auf der NAS oder in MatPaper), **ThixPdf** (PDFs ansehen, kommentieren, ausfüllen und unterschreiben), **ThixPhoto** (Fotos verwalten und entwickeln, Bibliothek auch auf der NAS oder in MatPhoto), **ThixScribe** (Schreibprogramm für Romane und Geschichten), **ThixSense** (Hardware-Monitor: alle Sensoren mit Minimum, Maximum und Durchschnitt, Kompaktansicht, Protokolle und Warnungen), **ThixShot** (Screenshots und Bildschirmvideos mit Zoom-Editor), **ThixShow** (Präsentationen mit Folien, Designs und Bildschirmpräsentation), **ThixSpace** (Speicheranalyse mit interaktiver Karte), **ThixSync** (Synchronisation und Backup zwischen Computer, NAS, Server und Cloud), **ThixTunnel** (SSH-Tunnel) und **ThixWrite** (Textverarbeitung für Dokumente, Briefe und Berichte).
Läuft im Infobereich bzw. in der Menüleiste, ohne Administratorrechte. Aufgebaut wie ein Store: die **Bibliothek** mit den
installierten Apps, der **Store** mit allen Apps – mit ihren Screenshots und Änderungen direkt aus ihren GitHub-Repositorys.

![Der Store: eine App groß, darunter alle Apps](docs/images/main-store-light.png)

## Screenshots

| Bibliothek (Startseite) | Seite einer App: Bilder von GitHub |
|---|---|
| ![Die installierten Apps als Kacheln, zuletzt „Apps hinzufügen“](docs/images/main-apps-light.png) | ![ThixClip mit Galerie](docs/images/main-detail-dark.png) |

| Bibliothek: Klick aufs Bild startet, Info und Stern in der Ecke, Favoriten oben | Store: ein Klick aufs Bild startet, der runde Knopf installiert |
|---|---|
| ![Unter dem Mauszeiger der Start-Knopf in der Mitte, Info und Stern oben rechts, der Favorit ThixClip in der Titelleiste](docs/images/main-apps-hover-light.png) | ![Im Store der Start-Knopf auf dem Bild von ThixFred, der Installieren-Knopf von ThixDock](docs/images/main-store-hover-dark.png) |

| Änderungen auf GitHub | Eine App installiert sich |
|---|---|
| ![Die neuesten Commits von ThixClip](docs/images/main-detail-changes-dark.png) | ![ThixNote wird installiert](docs/images/main-installing-light.png) |

| Bibliothek als Liste (umschaltbar oben rechts) | Store im Dunkeln |
|---|---|
| ![Die installierten Apps als Liste](docs/images/main-list-dark.png) | ![Der Store dunkel](docs/images/main-store-dark.png) |

| Bibliothek als kleine Kacheln: Icon und Name, Punkt = Update, Stern = Favorit | Kleine Kacheln: ein Klick aufs Icon startet, Rechtsklick für alles andere |
|---|---|
| ![Zwölf installierte Apps als kleine Kacheln](docs/images/main-apps-small-dark.png) | ![Unter dem Mauszeiger der Start-Knopf auf ThixFred](docs/images/main-apps-small-hover-light.png) |

| Vor dem Start: ein Update wartet | Deinstallieren fragt vorher |
|---|---|
| ![Update für ThixClip verfügbar: Aktualisieren und starten, Ohne Update starten, Abbrechen](docs/images/dialog-update-before-start-light.png) | ![ThixClip deinstallieren?](docs/images/dialog-uninstall-dark.png) |

| Einstellungen › Apps | Setup (Windows) |
|---|---|
| ![Kanal und automatische Updates](docs/images/main-settings-light.png) | ![Willkommen im Setup](docs/images/setup-welcome-light.png) |

| Einstellungen › Cloud: angemeldet | Anmeldung im Browser |
|---|---|
| ![Mit der MatCloud verbunden](docs/images/main-settings-cloud-light.png) | ![Der Code wartet auf die Bestätigung](docs/images/main-settings-cloud-code-dark.png) |

| Persönliche Apps im Store | Eine persönliche App, nicht mehr freigegeben |
|---|---|
| ![ThixLab groß im Store, ThixBeta mit „Nicht mehr freigegeben“](docs/images/main-store-personal-light.png) | ![Die Seite von ThixBeta mit dem Hinweis](docs/images/main-detail-personal-revoked-dark.png) |

## Installation

Fertige Builds gibt es unter [Releases](https://github.com/Real-TTX/ThixLauncher/releases):

- **Windows:** `ThixLauncherSetup.exe` – das Programm ist sein eigenes Setup und installiert sich pro Benutzer nach
  `%LocalAppData%\Programs\ThixLauncher` (ohne Administratorrechte), mit Startmenü, „Installierte Apps“, optional Autostart,
  Desktop-Verknüpfung und automatischen Updates. Entfernen über „Installierte Apps“ oder `ThixLauncher.exe --uninstall [--quiet]`.
- **macOS:** `ThixLauncher-macOS-arm64.dmg` (Apple Silicon) bzw. `-x64.dmg` (Intel) öffnen und ThixLauncher in
  „Programme“ ziehen.

**Ohne Fenster** (ThixInstall, Administratoren) – die Optionen des Setups als Argumente (MatDesign SETUP-05/08; was angeboten
wird, steht in `src/ThixLauncher.Core/installer.json` und im Update-Manifest unter `installer`):

```
ThixLauncherSetup.exe --quiet --desktop-shortcut=yes --autostart=no --automatic-updates=yes [--start]
ThixLauncher --configure --autostart=yes        # nur anwenden (auch macOS)
ThixLauncher.exe --uninstall --quiet
```

Nicht angegebene Optionen: bei der Erstinstallation der Standard, bei einem Update bleibt es, wie es ist. Ein falscher Wert
bricht mit Exit-Code 2 ab (Grund auf stderr und im Protokoll), ohne etwas zu installieren. Dateitypen verknüpft ThixLauncher keine.

Nightlies aus dem Branch `dev` stehen im Pre-Release `nightly-channel`.

## So funktioniert es

- **Die Apps** stehen im Katalog (`AppCatalog`): wo sie ihre Builds veröffentlichen und wie ihr Setup läuft. ThixLauncher
  liest bei jedem Start und alle 6 Stunden, was installiert ist und was der gewählte Kanal anbietet (Release oder
  Nightly) – direkt aus den GitHub-Releases der Apps:
  - **KommasKorrektus**, **ThixBar**, **ThixCalc**, **ThixCalendar**, **ThixCleaner**, **ThixClip**, **ThixContacts**, **ThixDock**, **ThixFlash**, **ThixFred**, **ThixGlide**, **ThixGate**, **ThixMail**, **ThixNote**, **ThixPaper**, **ThixPdf**, **ThixPhoto**, **ThixScribe**, **ThixSense**, **ThixShot**, **ThixShow**, **ThixSpace**, **ThixSync**, **ThixTunnel** und **ThixWrite:** das Manifest (`kommaskorrektus-update.json`, `thixcalc-update.json`, `thixcalendar-update.json`, `thixclip-update.json`, `thixcontacts-update.json`, `thixdock-update.json`, `thixflash-update.json`, `thixfred-update.json`, `thixglide-update.json`, `thixgate-update.json`, `thixmail-update.json`, `thixnote-update.json`, `thixpaper-update.json`, `thixpdf-update.json`, `thixphoto-update.json`, `thixscribe-update.json`, `thixsense-update.json`, `thixshot-update.json`, `thixshow-update.json`, `thixspace-update.json`, `thixsync-update.json`, `thixtunnel-update.json`, `thixwrite-update.json`) im Release
    `release-channel` / `nightly-channel`. Mehrere Apps aus einem Repository (ThixOffice) teilen sich diese Releases, jede mit
    eigenem Manifest. Eine App, die nur einzelne Releases veröffentlicht, liest ThixLauncher auch
    (`FeedKind.GitHubReleases`: `v…` für Release, Pre-Release `nightly-…` für Nightly, das Paket über seinen Dateinamen).
- **Versionen:** Ein Release ist neuer, wenn Major.Minor größer ist, sonst die Build-Nummer. So zählt ThixNote 1.1.1
  (neuer Workflow ab Build 1) als neuer als 1.0.5.
- **Sicher:** Jedes Paket wird vor der Installation per **SHA-256** geprüft (aus dem Manifest bzw. GitHubs Digest). Ein
  Paket ohne Prüfsumme wird nie installiert.
- **Installieren / Aktualisieren:** unter Windows läuft das Setup der App selbst, ohne Rückfrage
  (`--update`). ThixShot wird über sein MSI pro Benutzer installiert und aktualisiert. Ein Setup, das nachfragt, öffnet sich, und ThixLauncher wartet, bis es geschlossen ist. Unter macOS
  ersetzt ThixLauncher das App-Bundle in `/Applications` (bzw. `~/Applications`) und beendet eine laufende App vorher.
- **Installationsoptionen (SETUP-08):** Hat das Manifest einer App den Block `installer` (was ihr Setup anbietet), fragt
  ThixLauncher vor der **ersten** Installation dasselbe wie ihr Setup-Assistent – Desktop-Verknüpfung, Beim Anmelden starten,
  Updates automatisch installieren und je Dateityp „.md-Dateien mit … öffnen“, vorbelegt mit den Standards der App – und gibt die
  Antworten weiter: Windows `<App>Setup.exe --quiet --desktop-shortcut=… --autostart=… --automatic-updates=… --file-types=…|none`
  (dazu `--start`, wenn sie beim Anmelden startet), macOS nach dem Kopieren `<App>.app/Contents/MacOS/<App> --configure …`.
  Lehnt das Setup die Optionen ab (Exit-Code 2), zeigt ThixLauncher seinen Grund. Updates und Apps ohne den Block (ältere Builds)
  laufen wie bisher (`--update`); eine installierte App behält ihre Einstellungen.

  ![Installationsoptionen](docs/images/dialog-install-options-light.png)
- **Entfernen:** mit dem Deinstallationsprogramm der App (das stille, wenn es eines gibt). Die Daten der App bleiben.
- **Bibliothek** (Startseite): die installierten Apps als App-Kacheln mit großem Logo (oder als Liste – der
  Schalter neben der Suche, die Wahl bleibt), die letzte Kachel **„Apps hinzufügen“** öffnet den Store. „Updates“ im Menü ist die
  Bibliothek mit den Apps, für die es ein Update gibt. Solange Updates warten, bringt **„Alle aktualisieren (n)“** neben der Suche
  (auch Strg+U und das Tray-Menü) jede dieser Apps nacheinander auf den neuesten Stand; was nicht ging, steht danach mit Grund über
  den Apps. Wartet ein Update von ThixLauncher selbst, zeigt „Updates“ es darüber an.
- **Kacheln:** Ein Klick auf das **Bild** einer installierten App **startet** sie – unter dem Mauszeiger steht dort ein runder
  Start-Knopf in der Mitte; auch ein Doppelklick auf die Kachel und die **Leertaste** starten. Wartet ein Update, fragt ThixLauncher
  vorher (siehe **Starten**). Ein Klick auf Name und Text wählt die
  Kachel nur. Oben rechts in der Ecke (unter dem Mauszeiger, auf der gewählten Kachel): **Info** – die Seite der App, wie Enter –
  und der **Stern** für die Favoriten; die Tab-Taste erreicht beide auf der gewählten Kachel. Der Stern eines Favoriten bleibt
  immer zu sehen. Der Zustand steht als Plakette oben links („Update auf 0.1.12“, „Wird installiert“),
  während der Arbeit läuft der Fortschritt auf dem Bild – und ein Klick aufs Bild wählt die Kachel nur. Fehlt die Programmdatei
  einer installierten App, sagt es der Tooltip des Bildes. In der Liste startet das Logo; der Knopf rechts steht nur noch für
  Aktualisieren (Plaketten und Sterne aller Zeilen stehen untereinander).
- **Favoriten:** Der Stern (auf der Kachel, in der Liste, auf der Seite der App: „Zu Favoriten“ / „Favorit“) setzt eine
  installierte App in die **Titelleiste** und in das **Tray-Menü** – in der Reihenfolge, in der sie einen Stern bekam. Ohne
  Favoriten gibt es dort keine Starter. Eine entfernte App behält ihren Stern und ist nach einer neuen Installation wieder da.
- **Store:** eine App groß (zuerst die erste, die noch nicht installiert ist; ‹ › blättert durch alle) und darunter alle Apps als
  Kacheln mit ihrem ersten Screenshot. Eine noch nicht installierte App hat unten rechts den runden **Installieren**-Knopf
  (ein Klick, auch die Leertaste); eine installierte startet wie in der Bibliothek mit einem Klick auf ihr Bild. Ein Klick auf
  die übrige Kachel oder Info öffnet die **Seite der App**: ihre Screenshots (eins groß, die anderen zum Anklicken), Übersicht,
  **Änderungen** und Details, mit Installieren / Aktualisieren / Öffnen / Deinstallieren.
- **Funktionen einer App** (`ThixApp.Features`) stehen als kleine Chips auf ihrer Kachel, neben ihrem Namen und in der Übersicht
  ihrer Seite – der Tooltip sagt, was sie bedeuten: **Cloud** (synchronisiert über MatCloud auf allen Geräten – jede App, die sich
  bei der MatCloud anmeldet) und **MCP** (KI-Assistenten können die App über das Model Context Protocol nutzen – noch keine App).
  Eine App ohne Funktionen zeigt keine Chips. Auch die Website bekommt sie (`features` in `docs/catalog.json`).
- **GitHub, ohne Limit:** Die Screenshots kommen aus `docs/images` des Repositorys der App
  (`raw.githubusercontent.com/<repo>/main/docs/images/…`, im dunklen Design die `-dark`-Variante, sonst die helle), die
  Änderungen aus dem Commit-Feed des Branches des Kanals (`github.com/<repo>/commits/main.atom` bzw. `dev.atom`). Beides ist
  nicht die GitHub-API – deren 60 Anfragen pro Stunde bleiben den Releases. Bilder bleiben im Datenordner (`store/`) und werden
  höchstens einmal am Tag neu gefragt (mit ETag: unverändert = nichts geladen); ohne Verbindung zeigt der Store die gespeicherten.
  Welche Bilder eine App zeigt, steht im Katalog (`ThixApp.Screenshots`).
- **Starten:** mit einem Klick auf das Bild in der Bibliothek (oder im Store), über die Favoriten oben in der Titelleiste oder aus
  dem Menü des Tray-Symbols (ebenfalls die Favoriten). **Wartet für die App ein Update, fragt ThixLauncher vor dem Start:**
  „Aktualisieren und starten“ (installiert erst das Update, dann startet die neue Version), „Ohne Update starten“ oder „Abbrechen“.
  „Nicht mehr fragen“ schaltet die Frage ab, Einstellungen › Apps › „Vor dem Start nach Updates fragen“ wieder an. „Öffnen“ neben
  „Aktualisieren“ startet ohne Frage – die Wahl ist dort schon getroffen; unter der Richtlinie DisableAppChanges fragt er nicht.
- **Updates von ThixLauncher selbst (OTA):** aus dem eigenen Kanal (`thixlauncher-update.json`), optional als
  **Full-Auto-Update** ohne Rückfrage. Lokale Builds aktualisieren sich nicht. Danach startet ThixLauncher wieder: mit seinem
  Fenster, wenn das Update dort mit „Update installieren“ angestoßen wurde oder das Fenster offen war, sonst still im Tray bzw.
  in der Menüleiste.
- **MatCloud:** Unter Einstellungen › Cloud meldet sich ThixLauncher einmal bei der MatCloud an (im Browser mit Code oder mit
  Benutzername und Passwort). Jede App, die er danach **neu installiert**, ist gleich mit demselben Konto verbunden: vor ihrem Setup holt
  ThixLauncher bei der MatCloud eine Anmeldung für die App (`POST /api/v1/devices/handoff`) und legt sie für ihren ersten Start ab
  (`%LocalAppData%\Thix\MatCloud\handoff`, gilt einmal und einen Tag). Ist die MatCloud nicht erreichbar, wird die App trotzdem
  installiert und meldet sich später selbst an – die Cloud hält nie eine Installation auf. Abschaltbar mit „Neue Apps gleich verbinden“.
- **Persönliche Apps:** Ist ThixLauncher bei der MatCloud angemeldet, holt er vom Store auf thixapps.de die Apps, die der Eigentümer
  diesem Konto freigegeben hat – nur im Launcher, nie auf der Website. Die MatCloud bestätigt mit einem kurzen, signierten Ticket, wer
  angemeldet ist; der Launcher schickt es nur an einen Store, der diese MatCloud kennt. Die Pakete liegen in privaten Repositories: der
  Store nennt Version, SHA-256 und eine kurzlebige Download-Adresse, der Launcher bekommt nie ein GitHub-Token und installiert nur,
  was die CI dieser Repositories mit dem Release-Schlüssel signiert hat (`ReleaseSignature`, `node tools/release-signing.js`). Der
  Katalog liegt im Datenordner (`personal-apps.json`, Logos in `personal-apps/`), damit eine installierte persönliche App auch
  abgemeldet erkannt wird. Nimmt der Eigentümer eine Freigabe weg, bleibt die App installiert und startet, bekommt aber keine Updates
  mehr („Nicht mehr freigegeben“); entfernt wird nichts ungefragt. Einstellungen › Cloud zeigt den Stand, „Jetzt abrufen“ holt ihn neu.
  Die Schnittstellen stehen in [docs/PERSONAL-APPS.md](docs/PERSONAL-APPS.md).
- **Autostart** bei der Anmeldung (Windows: `HKCU\…\Run`, macOS: LaunchAgent) – unsichtbar im Tray.
- **Anwendung ins Tray minimieren** (Einstellungen › Allgemein, auch beim Installieren gefragt): an – Schließen legt ThixLauncher in den
  Infobereich bzw. die Menüleiste, auf dem Mac steht er nur bei offenem Fenster im Dock; aus – kein Symbol im Tray, Schließen beendet
  ThixLauncher, auf dem Mac ein normales Programm im Dock. Jede Thix-App hat diese Option; ThixLauncher fragt sie mit dem Standard der
  App vor der Installation (`minimizeToTray` in ihrer `installer.json`, `--minimize-to-tray=yes|no`).

### Tastenkürzel (macOS: ⌘ statt Strg)

| Kürzel | Aktion |
|---|---|
| Strg+1 / 2 / 3 | Bibliothek / Store / Updates |
| Strg+F | Suchen (im Store alle Apps, in der Bibliothek die installierten) |
| Strg+R oder F5 | Nach Updates suchen |
| Strg+U | Alle Apps aktualisieren |
| Enter | Seite der gewählten App (auf „Apps hinzufügen“: der Store) |
| Leertaste | Gewählte App starten (im Store: eine nicht installierte installieren) |
| Tab / Umschalt+Tab | Auf der gewählten Kachel zu Info, Stern und Installieren-Knopf (und zurück) |
| Esc | Zurück (von der Seite einer App dorthin, wo sie geöffnet wurde) / Fenster ausblenden |
| Strg+, | Einstellungen |
| Strg+B | Menü ein- und ausklappen |

### Richtlinien für Administratoren

Windows: `HKLM\SOFTWARE\Policies\ThixLauncher` (DWORD = 1), macOS: Konfigurationsprofil `info.schmoldt.thixlauncher`.

| Richtlinie | Wirkung |
|---|---|
| `LockConfiguration` | Die Einstellungen sind schreibgeschützt (Apps starten geht weiter, die Favoriten bleiben frei). |
| `DisableAppChanges` | Keine App wird über den Launcher installiert, aktualisiert oder entfernt. |
| `DisableUpdates` | ThixLauncher sucht und installiert keine eigenen Updates. |
| `DisableCloud` | ThixLauncher meldet sich nicht bei der MatCloud an und gibt keine Anmeldung an Apps weiter; persönliche Apps gibt es dann nicht (installierte bleiben, ohne Updates). |

## Aufbau

| Projekt | Inhalt |
|---|---|
| `src/ThixLauncher.Core` | Modelle, Business-Layer (nur statische Klassen: `AppService`, `AppCatalog`, `CatalogService` (persönliche Apps), `SettingsService`, `CloudService`, `UpdateService`, `InstallService`, `AccessPolicy` …), Release-Feeds (`ReleaseFeed`, der Store auf thixapps.de `StoreApi`, `ReleaseSignature`), der Vertrag der MatCloud (`MatCloud/`, Kopie aus MatCloud) und die Plattformen (`WindowsAppSystem`, `MacAppSystem`) |
| `src/ThixLauncher` | Avalonia-UI mit **MatDesktop** (Kopie aus MatDesign): Hauptfenster, Seiten, Tray, Setup, Selbsttest, Snapshots |
| `tests/ThixLauncher.Tests` | Business-Layer gegen GitHub und einen Computer im Speicher, UI headless gerendert |
| `branding` | Logo in vier Detailstufen (Icon, klein, Tray, Wortmarke) und alle gerenderten Größen |

Berechtigungen und Regeln prüft immer der Business-Layer (`AppService`, `SettingsService`), egal was die Oberfläche zeigt.

## Entwickeln

```
dotnet build ThixLauncher.slnx
dotnet test tests/ThixLauncher.Tests
dotnet run --project src/ThixLauncher                      # mit THIXLAUNCHER_DATA_DIR=<Ordner> als eigene Instanz
dotnet run --project src/ThixLauncher -- --snapshot docs/images   # alle Fenster als PNG, hell und dunkel
THIXLAUNCHER_LIVE_FEEDS=1 dotnet test tests/ThixLauncher.Tests --filter LiveFeedTests   # die echten Feeds lesen
cd tools && npm install && node render-icons.js            # Logo neu rendern
```

## Versionierung

| Kanal | Branch | Format | Beispiel |
|---|---|---|---|
| Release | `main` | `<major>.<minor>.<build>-<builddate>` | `0.1.42-20261116` |
| Nightly | `dev` | `nightly-<build>-<builddate>` | `nightly-43-20261116` |
| Local | alle anderen / lokal | `local-<builddate>` | `local-20261116` |

Major/Minor stehen in `Directory.Build.props`, die Build-Nummer ist die Laufnummer des Workflows
`.github/workflows/desktop.yml` (baut jeden Branch; `main` und `dev` veröffentlichen).

© Matthias Schmoldt

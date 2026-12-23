# Control-Laptop und Render-Nodes · 0.38

Seit 0.38 ergänzt [Node-Monitoring](NODE_MONITORING.md) laufende Statusdiagnose und kleine opt-in Vorschaubilder einer ausgewählten Ausgabe. Der Bildkanal hat eine separate gepinnte TLS-Verbindung, gehört ausschließlich zum aktuellen Controller und benötigt eine eigene Host-Freigabe. Bilder enthalten Output-Mapping/Master/Blackout; keine Desktop-Aufnahme oder latenzgarantierte Videoübertragung.

Seit 0.37 ergänzt die optionale [Media-Time-Erweiterung 1](NODE_MEDIA_TIME.md) gemeinsame fortlaufende Medienzeit und begrenzte Driftkorrektur für explizit gestartete Node-Cues. Sie verändert keine Betriebssystemuhr, Session-Datei oder lokale Wiedergabe bei Disconnect. Follow/Loop-Crossfade und globale Beat-/Übergangsphase bleiben in diesem Modus abgegrenzt.

Ab 0.31 benutzt die Node-EXE auch den gemeinsamen Show-/Fade-/A/B-/Cue-Pfad; ab 0.32 einschließlich Loop-Überblendungen und lokal gestarteter Cue-Folgen. Der Netzwerkvertrag bleibt Version 1: Die optionale Deployment-Erweiterung 1 ergänzt seit 0.34 Medien-/Set-Übertragung. Seit 0.35 ergänzt Cue-Erweiterung 1 gemeinsame Prepare/Ready/Go-Befehle. Timing-Erweiterung 1 ergänzt seit 0.36 Uhrmessung und koordinierte zukünftige Cue-Starts. Remote-A/B, gemeinsame Beat-Phase und Frame-Lock fehlen noch. Bestehende Remote-Clipstarts verwenden die lokal gespeicherte Fade-Dauer; der Node bereitet Cues lokal vor. Ein manueller Remote-Clipstart oder Stop cancelt über denselben Engine-Pfad eine laufende Cue-Folge. Verbindungsverlust stoppt lokale Wiedergabe und Follow nicht.

Ein zusätzlicher Modus neben der bisherigen lokalen Bedienung: Ein Control-Laptop verbindet sich mit bis zu acht Render-Rechnern. Jeder Node hat seine eigene Session, Medien, Decoder, GPU und Ausgabe. Unterschiedliche Bildschirmauflösungen sind dadurch voneinander unabhängig. Es werden kleine Steuerbefehle und Zustandsmeldungen übertragen, keine Videobilder.

## Bereits implementiert

- **Fluxelier.Node.exe** startet Hosting und ein lokales Ausgabefenster und zeigt **Host & output** mit Instanzname und IP/TCP-Port. Der Mixer bleibt für Session-/Medienverwaltung verfügbar; dies ist kein headless Dienst. Ohne Argumente dient der Rechnername als Instanzname. **Apply name** ändert den Namen auch während des Hostings, ohne Wiedergabe oder Layout-IDs zu ändern.
- **Nodes → Host & output** aktiviert oder beendet Hosting auch in der normalen App. Standardport: TCP 45777, IPv4. Der normale Start von **Fluxelier.exe** aktiviert kein Hosting. Erst das Öffnen des Nodes-Fensters beginnt eine lokale Discovery-Suche; **Search LAN automatically** schaltet sie aus.
- **Nodes → Control nodes → Find & pair a node** sucht laufende, sichtbare Nodes im LAN. Auswahl übernimmt IP und Port. Alternativ IP/Hostname und TCP-Port manuell eintragen. Anschließend den auf dem Node kopierten **Pairing code** einfügen und **Connect** wählen. Eine vollständige `vmix://`-Einladung wird weiterhin akzeptiert und enthält auch Adresse/Port.
- Discovery verbindet keine Nodes automatisch. Mehrere gekoppelte Nodes lassen sich auswählen; Gruppenbefehle gehen parallel an die ausgewählten Ziele. Jede Antwort wird einzeln ausgewertet: Ein ausgefallener Node verhindert nicht die Antworten der anderen.
- Pro Node: Layer-/Clip-Auswahl mit Namen, Start eines einzelnen Clips, Stop einer Ebene und deren Deckkraft. Für die Gruppe: Spalten 1–64, Stop all, Blackout/Show, vorgemerkte Starts abbrechen und Masterdeckkraft. Regler im Node-Fenster werden mit **Apply** übernommen; die lokalen Regler bleiben unmittelbar bedienbar.
- Status etwa einmal pro Sekunde: Session, laufende Clips, Master, Blackout, Startraster, Warteschlange, Decoderqualität, Ausgabefenstergröße in Pixeln, FPS und Wiedergabefehler. Seit 0.38 ergänzt ein eigener opt-in Bildkanal kleine Remote-Vorschaubilder in den Node-Karten. Die Vorschau im Hauptfenster gehört weiterhin zum lokalen Rechner.
- **Host & output** bietet auch ohne Hosting eine lokale Bildschirmwahl, Vollbild und erneutes Einlesen der Monitore. F11/Esc im Ausgabefenster funktionieren weiterhin. Output-Mapping unterstützt seit 0.33 eigene Canvas-Seitenverhältnisse, Slices und Profile.
- Verbindungsverlust stoppt oder startet keine lokale Wiedergabe. Es gibt keine automatische Wiederverbindung und kein Wiederholen unbestätigter Befehle. Neu verbinden zeigt den aktuellen Zustand, ohne Clips erneut zu starten.

## Beispiel: links 1080p, Mitte 4K, rechts 1080p

```powershell
.\Fluxelier.Node.exe --name "Left screen"
.\Fluxelier.Node.exe --name "Middle 4K" --port 45779
.\Fluxelier.Node.exe --name "Right screen" --no-discovery
# Gleicher Modus mit der normalen EXE:
.\Fluxelier.exe --node --name "Left screen"
```

Namen dürfen 1–96 Zeichen ohne Steuerzeichen enthalten. CLI-Ports: 1024–65535. Ungültige Optionen zeigen einen Dialog und öffnen keinen Host. Mehrere Instanzen auf einem Rechner brauchen verschiedene TCP-Ports; jede hat eine eigene Instanz-ID und Einladung. Namen, Endpunkte und Pairingdaten werden aktuell nicht in Sessions gespeichert. `--no-discovery` lässt manuelles Pairing aktiv.

1. Dieselbe App-Version auf allen Rechnern bereitstellen und FFmpeg auf jedem Render-Rechner separat einrichten. Auf jedem Node die gewünschte Session öffnen und ihre Medien prüfen.
2. Auf jedem Render-Rechner unter **Nodes → Host & output** den angeschlossenen Bildschirm auswählen und **Show output** verwenden. Der Bildschirm bestimmt die Ausgabefläche. Das Set wählt die Dateimedienqualität separat mit bis zu 3840 × 2160 bei 30 FPS. Generatoren und Shader werden in der Renderauflösung berechnet. [4K-Dateiquellen und Kamerafahrten](EFFECT_PARAMETERS.md#kamerafahrt-über-ein-bild-oder-video)
3. Einen Namen wie „Left“, „Middle“ oder „Right“ vergeben und **Start hosting** wählen, oder die Node-EXE verwenden. Die passende LAN-Adresse in **Network interface** auswählen; 127.0.0.1 ist nur für denselben Rechner. Windows-Firewallfreigaben werden nicht automatisch verändert.
4. **Copy pairing code** und den Code an den Control-Laptop übertragen. Er enthält Zugangsschlüssel und Zertifikat-Pin und gehört nur zu den gewünschten Bedienern. Auf dem Control-Laptop den gefundenen Node auswählen oder die IP manuell eingeben, Code einfügen und **Connect** wählen. Alternativ **Copy invitation** verwenden. Für die weiteren Nodes wiederholen.
5. Mit den Checkboxen die Ziele auswählen. **▶ 02** startet dort jeweils die zweite Spalte. Die Inhalte dieser Spalte dürfen je Node unterschiedlich sein. Die Ebene und der Clip eines einzelnen Nodes sind zusätzlich separat wählbar.
6. **Disconnect** trennt die Steuerung, lässt aber die Ausgabe weiterlaufen. **Stop hosting** auf dem Node beendet seinen Listener und widerruft die Einladung. Das Schließen des Nodes-Fensters lässt lokal aktiviertes Hosting bestehen; das Beenden der App beendet es.

Ein Node akzeptiert gleichzeitig einen Controller. Mehrere Bedienoberflächen mit Besitzübergabe sind noch nicht implementiert. Die bestehende lokale MIDI-Steuerung bleibt lokal; das Weiterleiten von Controller-Mappings an Remote-Nodes folgt später.

## Zeitlich koordinierte Starts

Seit 0.36 ergänzt **Timed Go** frische monotone Uhrmessungen, ein gemeinsames zukünftiges Arm/Commit-Datum, Countdown und bestätigte Owner-Terminabweichung. Die Betriebssystemzeit bleibt unangetastet. Veraltete/unsichere Messungen und verpasste Termine werden abgewiesen; Teilstarts bleiben bei Ausfällen möglich. [Bedienung, Schwellenwerte und Grenzen](NODE_TIMING.md).

## Gemeinsam vorbereitete Cues

Seit 0.35 bietet jede Node-Karte eine Cue-Auswahl. **Prepare selected cues** hält die Quellen auf allen ausgewählten Nodes bereit; **Go prepared cues** prüft die gesamte Gruppe nochmals und startet die unveränderten Pläne unmittelbar. Kein lokales Beat-Raster, keine Frame-Synchronisation oder verteilte atomare Zusage. Teilstarts und unbestätigte Antworten bleiben sichtbar, niemals automatisch wiederholen. [Bedienung und Besitzvertrag](NODE_CUES.md).

## Medienbereitstellung

Seit 0.34 kann der Controller Sets und Medien über [Node-Deployment](NODE_DEPLOYMENT.md) übertragen, prüfen und getrennt aktivieren. Alternativ müssen Medien bereits auf dem jeweiligen Node zugänglich sein. Session und Medien können mit gleicher relativer Ordnerstruktur kopiert werden. Alternativ sind normale Dateipfade auf eine freigegebene Ablage möglich, wenn jeder Render-Rechner darauf zugreifen kann. Unterschiedliche Laufwerkszuordnungen bei Bedarf über das vorhandene Relinking auflösen. **Media library → Missing only** hilft beim Prüfen fehlender Quellen.

Deployment schreibt nur in eigene, generierte Cachepfade; keine beliebigen Remote-Pfade oder Programmstarts. Eine gemeinsame Ablage ist noch kein Downloadcache: Ihre Verfügbarkeit und Leserate wirken sich auf jeden Decoder aus. Vor Ort gespeicherte Medien entkoppeln die Wiedergabe vom Storage-Netz; manuelle Kopien bleiben zusätzlich zum geprüften Pakettransfer möglich.

## Independent und Panorama

**Independent:** Ein eigener Inhalt beziehungsweise eine eigene Komposition pro Screen. Die Umsetzung in 0.12 ist der erste steuerbare Schritt dafür. Portable Medienpakete und eigene vorbereitete Cue-Zuordnungen sind verfügbar; dauerhaft benannte Controller-Gruppen bleiben offen.

**Panorama:** Seit 0.33 stehen gemeinsame Canvas, lokale Profil-Auswahl, Quellrechtecke und projektiver Vierpunkt-Warp bereit. [Outputs & mapping](OUTPUT_MAPPING.md) gilt für Desktop und Node gleichermaßen. Drei gleich große 16:9-Screens können gleich große logische Drittel bekommen, auch wenn die Mitte mehr Pixel besitzt. Profile können alternativ eigene Ebenen verwenden. Geometrie wird im Set/Paket mitgenommen und auf jedem Rechner lokal einem Monitor zugewiesen; seit 0.34 kann Deployment die Profile samt Medien übertragen und bei Aktivierung ein Profil auswählen. Edge Blending fehlt. Eine Profilauflösung ändert nicht den Windows-Anzeigemodus.

Für Panorama gehören zusätzlich eine gemeinsame Inhaltsversion und Zeitbasis dazu. Stand und weitere Schritte:

1. Die vorhandene Paketverteilung um deduplizierte Inhalte, Delta-Transfers und Cache-Verwaltung ergänzen. Vollständig geprüfte Pakete werden schon jetzt getrennt aktiviert.
2. Seit 0.35: Cue-Vorbereitung mit Rückmeldung aller vorgesehenen Nodes. Änderungen an Session oder Zielen machen alte Vorbereitungen ungültig; eine letzte gemeinsame Prüfung geht dem einmaligen Go voraus.
3. Seit 0.36: Uhrabgleich mit RTT/Offset/Unsicherheitsmessung und gemeinsamem zukünftigem Starttermin für vorbereitete Decoder. Seit 0.37: optionale gemeinsame Shader-/Videozeit und laufende Driftkorrektur. Fehlende Bereitschaft/zu späte Termine werden sichtbar abgewiesen; gemeinsame Follow-/Loop-Crossfade-Phase und Display-Genlock bleiben offen.
4. Die seit 0.34 als Paket bereitstellbare Canvas-/Slice-Geometrie mit Testmustern, unterschiedlichen DPI/Auflösungen und echtem Material auf mehreren Rechnern prüfen. Der Netzwerkstatus zeigt bislang nur das primäre lokale Ausgabefenster.

**Aktuelle Gruppenstarts sind nicht frame-synchron.** Gewöhnliche Clip-/Spaltenstarts folgen dem lokalen Immediate-/Beat-/Bar-Raster. Vorbereitete Node-Cues starten bei unmittelbarem Go sofort oder bei Timed Go zum abgeglichenen zukünftigen Termin und übernehmen ihre Decoder; beides synchronisiert keine Frames. Gleiche BPM allein synchronisieren weder Beat-Phase noch Videoframes. Genlock, Frame-Lock, automatische Failover-Ausgabe und lückenloses Panorama werden nicht zugesichert.

## Technische Grenzen und Lebenszyklus

Discovery verwendet IPv4-Multicast **239.255.77.77:45778/UDP**, TTL 1, auf aktiven IPv4-Schnittstellen. Ein Host antwortet auf Suchanfragen per Unicast mit Protokollversion, Anfrage-Nonce, Instanz-ID, Name und TCP-Port. Die Zieladresse wird aus dem UDP-Absender ermittelt. Weder Zugangsschlüssel noch Zertifikat-Pin werden öffentlich angekündigt; Namen und Discovery-Antworten sind unbestätigte Hinweise, keine Vertrauensentscheidung. Erst der separat kopierte Pin prüft den TLS-Endpunkt, bevor der Schlüssel gesendet wird. Grundlagen: [.NET Multicast-Mitgliedschaft](https://learn.microsoft.com/en-us/dotnet/api/system.net.sockets.udpclient.joinmulticastgroup?view=net-10.0).

Automatische Suchen erfolgen im sichtbaren Control-Tab etwa alle 6 Sekunden, einzelne Suchen dauern höchstens 1,2 Sekunden nach dem Senden. Maximal 64 Adressen, 256 Antwortpakete pro Suche, 1024 Bytes pro Paket. Antwortpakete sind nicht größer als Anfragen, der Host begrenzt Antworten zeitlich. Mehrere Netzwerkschnittstellen können denselben Node unter mehreren Adressen zeigen. Bei laufender Suche verfallen Einträge nach 15 Sekunden ohne Antwort; es gibt keine persistierte Geräteliste, Subnetz-/Portscans, automatische Kopplung oder Wiederverbindung. Schließen des Nodes-Fensters beendet die Suche und Controller-Verbindungen, aber nicht das ausdrücklich aktivierte Hosting.

Für Discovery muss das lokale Netz Multicast zulassen; Client-Isolation, VPNs, VLAN-Grenzen oder Firewalls können dies verhindern. Manuelle IP-Verbindungen benötigen nur den gewählten TCP-Port und den Pairingcode. Auf dem Node können **Allow LAN discovery** und **Refresh addresses** bedient werden; nach einem Wechsel der aktiven Netzwerkadapter Discovery aus-/einschalten, damit die Mitgliedschaften neu eingerichtet werden. Firewallregeln werden nicht automatisch angelegt. IPv6-Discovery ist noch nicht implementiert.

Seit 0.15 lassen sich komplette Sessions samt Medien als [`.mixpack` exportieren und lokal öffnen](SESSION_PACKAGES.md); seit 0.33 enthalten sie auch Ausgabeprofile/Panorama-Ausschnitte. Das ermöglicht den manuellen Transfer auf jeden Render-Rechner, beispielsweise per USB oder Dateifreigabe. Die Pakete enthalten keine Node-Einladungen; Hosting/Verbindung und Monitorwahl erfolgen weiterhin auf dem Zielrechner. Seit 0.34 ergänzt authentifiziertes Node-Deployment diesen manuellen Weg. Frame-Synchronisierung bleibt offen.

`VideoMixer.Network` ist eine eigene C#-Bibliothek mit Referenz auf Core; sie verwendet nur vorhandene .NET-Bibliotheken. TCP mit TLS 1.2/1.3, zufälliger 256-Bit-Zugangsschlüssel und SHA256-Pinning des pro Hosting-Start erzeugten Zertifikats. Einladung und Schlüssel werden nicht in Sessions oder Logdateien gespeichert. Keine Installation einer Zertifizierungsstelle, kein HTTPS-Proxy und keine Cloud. Windows benötigt für Schannel einen temporären Schlüsselcontainer; dieser wird durch das Zertifikatsobjekt verwaltet, ohne `PersistKeySet`. Hintergrund: [Microsofts SslStream-Hinweise](https://learn.microsoft.com/en-us/dotnet/core/extensions/sslstream-troubleshooting).

Das Protokoll hat eine eigene Version 1; das Sessionformat ist Schema 14. Authentifizierung geht jedem Engine-Zugriff voraus. Nachrichtenlängen, gleichzeitig angenommene Verbindungen und Wartezeiten sind begrenzt. Sequenznummern verhindern erneutes Ausführen derselben Nachricht innerhalb einer Verbindung. Ein Timeout kann bedeuten, dass ein Befehl bereits wirksam wurde, seine Bestätigung aber fehlt; deshalb wird er nicht automatisch wiederholt.

Ein Layout-Token wechselt bei Strukturänderungen und Sessionwechseln. Befehle mit altem Token werden abgewiesen und erhalten einen aktuellen Snapshot. Einzelclips adressieren stabile Layer-/Clip-IDs. Alle Engine-Zugriffe laufen auf dem UI-/Control-Besitzer; Netzwerkthreads rufen niemals GL auf. Ein Verbindungsfehler wird als Offline-Zustand sichtbar. Der Stand ist ein explizit gekoppelter LAN-Prototyp, kein headless Windows-Dienst; Übertragung und Aktivierung werden ausdrücklich ausgelöst.

## Prüfung

Automatisierte Tests verwenden echte TLS-Sockets über Loopback mit zwei unabhängigen Engine-Instanzen, keine externen Rechner. Abgedeckt: Pin/Schlüssel, exklusiver Controller, abgewiesene übergroße Frames/Sequenzwiederholungen, alte Layouts, identitätsbasierte Clips, lokales Startraster, parallele Ziele, Reconnect ohne Retrigger und Abschalten des Hosts ohne Stop der Wiedergabe. Der GPU-Test koppelt das tatsächliche Node-Fenster an den tatsächlichen App-Dispatcher und prüft Master, Spaltenstart und Blackout auf Vorschau und Ausgabe.

Physische Netzwerke, drei Rechner/Monitore, gemischte 4K-/1080p-Ausgaben, Paketverlust, Langzeitbetrieb und Panorama müssen separat geprüft werden. UI-Aufnahmen: `artifacts/nodes-control.png`, `artifacts/nodes-host.png` und `artifacts/faders-matrix.png`.

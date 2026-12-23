# Weitere Konzeptprüfung und öffentliche Nutzerwünsche · 10. November 2026

**Fortsetzung gegen 0.38:** [Elf zusätzliche Werkzeuge, elf geprüfte Diskussionen und zwanzig Umsetzungspakete](ALTERNATIVES_WORKFLOWS_AND_REQUESTS.md). Enthält Show-Control, Medienversionen/Proxies, Cue-Sets, Loop-Ende-Aktionen, Feedback und Bedienrechte. Die nachfolgende ursprüngliche Runde bleibt als Vergleich gegen 0.37 erhalten; Node-Monitoring ist inzwischen implementiert.

Ergänzung zur [Einzelanalyse von 18 Alternativen](ALTERNATIVES_DEEP_DIVE.md), nun gegen Fluxelier 0.37 geprüft.
Diese Runde vertieft 13 Produkte/Projekte und ergänzt HeavyM und NestDrop als Referenzen. Kostenfrei, kommerziell
und Open Source werden als Ideenquellen berücksichtigt. Es wurden öffentliche Herstellerdokumentation und
Originaldiskussionen gelesen, keine fremden Programme vollständig praktisch getestet und kein Code migriert.
Ein offenes Ticket ist kein Beweis, dass eine Funktion heute fehlt; Antworten und konkrete Release-Hinweise zählen.
Hersteller-Leistungsangaben werden nicht als eigene Messergebnisse übernommen. Kein Anspruch auf sämtliche Wünsche
in privaten Discords, geschlossenen Foren oder nicht erreichbaren Seiten.

## Neue und vertiefte Befunde

| Referenz | Belegter Ansatz | Bedeutung für Fluxelier / aktuelle Lücke |
|---|---|---|
| Millumin / MilluNode | Lokale und entfernte Ausgänge erscheinen im gleichen Arbeitsablauf; Node-Ausgabe lässt sich mit wählbarer Monitoringqualität beobachten. Medien liegen lokal, autonome Wiedergabe ist vorgesehen. Die Seite bezeichnet das Produkt weiterhin als Beta. [Hersteller](https://www.millumin.com/millunode/) | Nach Deployment und gemeinsamer Medienzeit bringt eine echte Node-Bildvorschau mehr Nutzen als weitere reine Statusfelder. Kleine, begrenzte Vorschaubilder und getrennte Anzeige von Verbindung, Medienbereitschaft und Ausgabezustand priorisieren. |
| TouchDesigner | Movie File In unterscheidet sequenzielle Wiedergabe von explizitem Index/Timecode. Diagnose umfasst aktuelle Bilder, Warteschlangen, Drops, CPU-Decoding und GPU-Upload. [Dokumentation](https://docs.derivative.ca/Movie_File_In_TOP) | 0.37 bindet kontinuierliche Medienzeit an vorhandene Decoder. Nächster Schritt: begrenzte Verlaufskurven für Clock-Fehler und Frame-Rückstand, später explizite Transport-/Timecode-Adapter. CPU-Zeit bleibt ausdrücklich von Display-Latenz getrennt. |
| Resolume | Mehrrechnerbetrieb über externe Protokolle wird beschrieben, samt Unterschied zwischen Playhead-Synchronisation und synchronem Frame-Ausgang. [Ausgänge](https://resolume.com/support/en/lots-of-outputs) | Unterstützt die Trennung zwischen gemeinsamem Medienablauf und Genlock. Für Panorama sind zusätzlich Edge-Blend, Ausgangsfarbkorrektur und praktische Monitor-/GPU-Tests nötig; 0.37 verspricht keinen identischen Scanout. |
| VDMX | OSCQuery kann Parameter mit Typen veröffentlichen, fremde Adressräume durchsuchen und passende Controls erzeugen; bidirektionales Verhalten hängt auch vom Gegenüber ab. [OSCQuery](https://docs.vidvox.net/vdmx/vdmx_oscquery) | Bestehende stabile ControlTarget-Adressen als Grundlage eines optionalen, dokumentierten OSC-/OSCQuery-Adapters verwenden. Lesen/Lernen/Feedback sichtbar machen, fremde OSC-Nachrichten niemals zu Deployment-/Dateirechten erweitern. |
| MadMapper | Mesh-/Bézier-Geometrie, Soft-Edge, Cue-Übergänge, Kalendersteuerung und Bildordner-Wiedergabe sind dokumentiert. [Funktionen](https://madmapper.com/madmapper/features) | Gegenüber unseren Quad-Slices fehlen vor allem Blend-Ränder, Gamma/Farbkorrektur pro Ausgang und freie Masken. Zuerst die häufigen Zweiprojektor-Fälle sauber lösen; 3D-/Scanner-/DMX-Systeme später separat. |
| Isadora | Blind Mode erlaubt das Bearbeiten inaktiver Szenen bei laufender Ausgabe; Background Scenes und getrennte Ein-/Ausblendzeiten ergänzen Cues. [Show Control](https://troikatronix.com/isadora/cueing-show-control/) | Clip-Audition existiert bereits. Ein kompletter Cue-Draft mit eigener Vorschau und explizitem Apply/Prepare wäre die passende Erweiterung. Dauerhaft laufende Hintergrundebenen brauchen eindeutige Ausnahmen bei Cue-Go. |
| Synesthesia | Presets können Scene-/Meta-/Media-Anteile getrennt ändern; Favoriten und Playlists kombinieren Szene und Preset. Controls besitzen Lock/Default/Random und Gruppen; Master-Helligkeit bleibt außerhalb von Looks. [Presets](https://app.synesthesia.live/docs/manual/presets.html), [Controls](https://app.synesthesia.live/docs/manual/controls.html) | Selektive Looks sind vorhanden. Nützlich wären geschützte Parametergruppen, kontrolliertes Randomisieren mit Undo und direkte Favoritenplätze. Zufall darf nicht ungefragt Opazität/Blackout oder Netzbefehle beeinflussen. |
| cables.gl | Standalone arbeitet offline mit lokalen Assets; Patch-Export enthält Ops und Assets, HTML-Export liefert eine verteilbare ZIP. [Standalone](https://cables.gl/docs/6_2_standalone/0_general/general), [Export](https://cables.gl/docs/6_2_standalone/4_exporting/exporting) | Reproduzierbare portable Shows und mitgespeicherte Versions-/Kompatibilitätsinformationen ausbauen. Einen kompletten Web-/Node-Editor einzubetten wäre ein eigenes Produktteil; vorerst deklarative Shader-Controls und sichere lokale Pakete. |
| UltimateVJ | Aktuelle Alpha-Dokumentation beschreibt eine zielgebundene Source-Auswahl mit Shader-Suche, Kategorien und gerenderten Vorschauen. Die frühere Library-/Collection-Oberfläche ist ausdrücklich nicht Teil der aktuellen Konsole. [Aktuelle Library-Seite](https://ultimatevj.com/docs/using-ultimate-vj/library-and-collections/) | Korrektur unserer früheren Einordnung: gespeicherte Collections bedeuten keine derzeit sichtbare Library-Funktion. Für uns bleiben Suchfilter/Favoriten sinnvoll; Clip-Inspektion, Vorschau und Live-Start sollen weiterhin unterscheidbar bleiben. |
| TiXL / Tooll3 | Ein konkreter offener Feature-Eintrag verlangt Letterbox mit Seitenverhältnis; siehe Ticket unten. | Kleine Fit/Fill/Stretch-/Seitenverhältnis-Presets mit sichtbarer Safe Area sind praxisnäher als ein sofortiger universeller Graph-Editor. |
| vimix | Nutzer diskutieren finale Shaderketten, fernsteuerbare Ausgänge und mehrere Eingabegeräte; Antworten zeigen teils bereits veröffentlichte Verbesserungen. Details unten. | Unsere Clip-/Layer-/Master-Ketten decken einen Teil ab. Frei programmierbare Input-Effekte und separate Output-Ketten fehlen; Geräteidentität und einheitliche Actions bleiben zentral. |
| HeavyM, neu | Sequenzen unterscheiden bearbeiteten und abgespielten Zustand. Autopilot kann nach Zeit/Beats oder Ende der ersten/letzten Quelle wechseln und Draft-Sequenzen überspringen. [Sequenzen](https://help.heavym.net/hc/en-us/articles/9172868530066-Module-1-the-Sequences) | Follow-Next/Jump existiert lokal. Sinnvoll: deaktivierte Entwurfs-Cues, EOF-basierte Folgeaktionen, Restzeit und ausdrücklich definierte Erstes-/Letztes-Medium-Regeln. Gemeinsame Node-Folgen erst mit koordiniertem Prepare und identitätsgebundener Deadline. |
| NestDrop, neu | Preset-Thumbnails, Live-Preview, Namenssuche, farbige Favoriten und mehrere Queue-Fenster. Spout verbindet die Ausgabe mit anderen Apps; MIDI/OSC gehören unterschiedlichen Editionen an. [Hersteller](https://nestimmersion.ca/nestdrop.php) | Schnelle visuelle Favoriten und Cue-Warteschlangen sind unabhängig umsetzbare UX-Ideen. Spout wäre eine wertvolle Windows-Integration, braucht aber eine eigene native Lizenz-/Interop-Prüfung. Keine Übernahme der Milkdrop-Presets oder Annahme, jede Funktion sei kostenlos. |

## Konkrete öffentliche Wünsche und ihr tatsächlicher Stand

1. **Finale Shader-/Output-Effektketten:** vimix #169, eröffnet 7. Mai 2025, am Abruf offen. Gewünscht werden
   mehrere finale Shader pro Display und adressierbare Uniforms, unter anderem für spezielle Panorama-Ausgaben.
   [Originalticket](https://github.com/brunoherbelin/vimix/issues/169). Für Fluxelier: zuerst Output-Farbkorrektur,
   danach begrenzte Output-FX; endgültiger Master/Blackout muss zuletzt bleiben. Ein Source-Shader ist noch kein
   Effekt mit Bild-Input. Diese Lücke nicht mit unserem bestehenden Shader-Import verwechseln.

2. **Letterbox mit direktem Seitenverhältnis:** TiXL #1161, 7. September 2026; offen, Projektstatus In progress,
   Milestone v4.4 am Abruf. Der Tickettext enthält darüber hinaus keine Spezifikation.
   [Originalticket](https://github.com/tixl3d/tixl/issues/1161). Für uns: 16:9/4:3/1:1/9:16 plus benutzerdefiniert,
   Fit/Fill/Stretch, Vorschau des Beschnitts und einheitliche Regeln für Bild, Video und Shader.

3. **Start/Stop von Streams per OSC/CLI:** vimix #170, 17. Mai 2025; formal offen. Der Maintainer beschreibt
   aber am 9. November 2025 eine Beta-Implementierung von OSC- und Kommandozeilenstart und sicherem Ressourcenbesitz.
   [Originaldiskussion](https://github.com/brunoherbelin/vimix/issues/170). Daher kein belegtes heutiges Fehlen!
   Die übertragbare Idee: explizite Zustände und gemeinsame Actions für UI, Controller und CLI; Fehler/Stop dürfen
   keine veralteten Handles wiederverwenden. Ein unbeaufsichtigter Installationsmodus wäre bei uns getrennt opt-in.

4. **Mehrere Controller und stabile Zuordnung:** vimix #219, 20. September 2026. Gemeldeter Mapping-Absturz,
   anschließend Zwei-Gamepad-Unterstützung; laut Maintainer am 4. Oktober in 0.9.2 behoben und geschlossen.
   [Originaldiskussion](https://github.com/brunoherbelin/vimix/issues/219). Kein offenes Defizit. Für Fluxelier:
   Geräteprofile/Port-Identität, sichtbare Konflikte und Reconnect-Pickup weiter ausbauen; zwei physische AKAI-Geräte
   anschließend real prüfen. Keine Aussage, synthetische Tests ersetzten Hardwaretests.

5. **Marker aus Schnittprogrammen übernehmen:** Isadora-Diskussion zu Timecode/Markern, erneut 19. August 2024
   aufgegriffen; eine Python-basierte Lösung wird als in Arbeit beschrieben. Das belegt Bedarf und einen
   Lösungsansatz, keine verifizierte aktuelle Release-Lücke.
   [Originaldiskussion](https://community.troikatronix.com/topic/2770/logged-timecode-markers/19?lang=en-US).
   Für unseren Demoscene-/Screensaver-Workflow sehr passend: zuerst einfache CSV-Marker in den bestehenden
   Ausschnitt-Draft laden, Bereiche prüfen, dann alle Clips atomar nach rechts einsetzen. XMP später separat.

6. **Resume ab letzter Position:** Ein aktueller VDMX-Forenindex enthält erneut dieses Thema, Detailzugriff war
   nicht zuverlässig erreichbar. Ein offizielles Tutorial dokumentiert die Funktion bereits seit 15. April 2014.
   [Offizielle Anleitung](https://vdmx.vidvox.net/tutorials/setting-a-movie-to-resume-last-playback-position).
   Deshalb ausdrücklich kein Beleg für ein fehlendes VDMX-Feature. Für Fluxelier wäre eine Platzierungsoption
   Restart/Resume sinnvoll; Bookmark und Decoderbesitz müssen getrennt bleiben, Laden darf niemals autoplay auslösen.

Der Resolume-Forenzugriff lieferte 403; daraus wird keine Liste vermeintlich fehlender Funktionen abgeleitet.
VDMX-Forenüberschriften zu Presets oder OSC reichen allein ebenfalls nicht zur Beurteilung einer Lücke.

## Empfohlene nächste Arbeitspakete

Die Reihenfolge ist unsere Bewertung nach Nutzen, vorhandenen Anschlussstellen und begrenzbarem Risiko, keine
Herstellerempfehlung. Nur gemeinsame Medienzeit/Driftkorrektur und zugehörige Diagnose sind in **0.37 umgesetzt**.
Fortschreibung 0.38: Das erste Paket ist als [begrenztes Node-Monitoring](NODE_MONITORING.md) umgesetzt (zwei kleine Bildqualitäten, Host-Freigabe, eigener TLS-Kanal, Status/Decoderdiagnose und 60 Messproben). Physischer LAN-/Mehrschirm-Lasttest bleibt offen. Die übrigen folgenden Pakete sind untersuchte Vorschläge, noch keine implementierten Fähigkeiten.

| Priorität | Paket | Konkrete Abnahme / Anschluss |
|---|---|---|
| 1 | Node-Monitoring und Health | Opt-in Vorschaubild mit Pixel-/FPS-/Bytebudget, neuestes Bild gewinnt, Timeout sichtbar. GL-Capture nur im Callback; Übertragung blockiert Live-Control nicht. Clock- und Decoderprobleme separat anzeigen. |
| 1 | Panorama fertigstellen | Soft-Edge, Gamma/Farbkorrektur je Profil, Safe Area/Fit-Presets; OutputMapping-Draft, Undo und finale Blackout-Reihenfolge erhalten. Zwei synthetische überlappende Ausgaben plus Vor-Ort-Kalibrierung. |
| 1 | Clip-Marker und Batch-Ausschnitte | CSV-Import mit Zeitformat-/Range-Validierung, benannte Marker, Preview; bestehender Excerpt-Draft, maximal 64 Plätze, ein atomarer Insert ohne Spill/Live-Seek. |
| 1 | Library schneller bedienen | Bestehende Namens-/Datei-/Herkunftssuche und Typfilter um Medien-Tags, Favoriten und zuletzt benutzt ergänzen; Auswahl, Vorschau und Launch getrennt halten. Ressourcen nicht duplizieren und gespeicherte Mehrfachplatzierungen nicht entfernen. |
| 2 | Gemeinsame Node-Folgeaktionen | Gemeinsame Medienzeit als Deadline; nächstes Prepare mit All-Ready-Barriere, eine Startentscheidung. Fehlende Bereitschaft cancelt statt nachzustarten; gleicher begrenzter Decoderpool. |
| 2 | Loop-Crossfade unter gemeinsamer Zeit | Eingehender Kopf und Loop-Phase auf dieselbe Uhr, Übergabe ohne Decoder-Neustart. Keine dritte Decoderinstanz; Tests an Loopgrenzen und bei Cue-Prepare-Konkurrenz. |
| 2 | OSC/OSCQuery und Operator-Panel | Stabile typisierte Adressen, beobachtbare Werte, Feedback ohne Schleifen, explizites Hosting; vorhandener Execute-/Pickup-/Takeover-Pfad. Kein offenes Remote-Dateisystem. |
| 2 | Cue-Drafts, EOF-Follow, Resume | Eigene Vorschau, deaktivierte Entwürfe, klare Restzeit, Quelle-Ende-Modi. Runtime-Bookmarks ohne Wiederbelebung durch Undo/load. Gemeinsame Zeit unterstützt erst explizit festgelegte Semantik. |
| 2 | Deklarative Shader-Controls / begrenztes ISF | Numeric/Choice/Color-Metadaten, Vorschau und atomare GL-Validierung. Nur dokumentierte Teilmenge; Multipass/Feedback separat budgetieren. Keine automatische Lizenzübernahme fremder Shader. |
| 3 | Live-Eingänge / Spout / Aufnahme | Separate Ressourcen-/Interop-/Lizenzprüfung, Disconnect-/Formatwechseltests, bounded Capture und Backpressure. NDI nicht als automatisch Open-Source-kompatible mitlieferbare Dependency voraussetzen. |
| 3 | Installationsmodus | Explizite Startkonfiguration, feste Show-/Output-IDs, Kalender und Watchdog; keine stille Änderung des normalen gestoppten Projektstarts oder automatische Wiederholung unbestätigter Netzwerkbefehle. |

Audioanalyse könnte später als reine Steuerquelle passen, bedeutet aber keine Audioausgabe und gehört nicht zu
diesem Auftragsteil. Vollständige 3D-/Node-Editoren, universelle Plugin-Hosts und komplexes DMX/PJLink würden Umfang
und Abhängigkeiten stark erweitern; sie bleiben getrennte Entscheidungen. Wir übernehmen Arbeitsabläufe und Ideen,
keine fremden Assets, Preset-Sammlungen oder Implementierungen.

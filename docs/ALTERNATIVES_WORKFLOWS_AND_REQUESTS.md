# Weitere Werkzeuge und Nutzerwünsche für Fluxelier

**Umsetzung ab 0.39:** F01 ist softwareseitig ergänzt: Soft-Edge/Blend-Gamma, RGB-/Gamma-Abgleich, Slice-Fit/Fill/Stretch und Safe-Area-Testbild. [Bedienung und Grenzen](OUTPUT_MAPPING.md). Physische Projektor-/Mehrrechnerprüfung bleibt offen. Die folgende Recherche dokumentiert ihren ursprünglichen Vergleichsstand 0.38; F02–F20 bleiben geplante Pakete.

Stand: **10. November 2026**, Abgleich mit **Fluxelier 0.38.0**. Fortsetzung der [ersten Einzelanalysen](ALTERNATIVES_DEEP_DIVE.md) und der [Recherche zu 0.37](ALTERNATIVES_UPDATE_2026_11.md). Diese Runde ergänzt **elf Werkzeuganalysen** und prüft **elf konkrete öffentliche Diskussionen** einschließlich Antworten. Kostenlose/Open-Source-Projekte, kommerzielle VJ-/Medienserver und ergänzende Steuerwerkzeuge dienen als Konzeptreferenzen. Keine Installation oder vergleichende Leistungsmessung fremder Programme, keine Code-/Asset-Migration.

Die Empfehlungen und Prioritäten sind unsere eigene Ableitung. Ein Ticket belegt zunächst einen berichteten Bedarf, nicht automatisch einen reproduzierten Fehler oder ein bis heute fehlendes Feature. Suchindizes waren teilweise älter als die Originaldiskussionen; maßgeblich sind die unten verlinkten Detailseiten. Private Communitys sind nicht abgedeckt. Das Resolume-Forum lieferte erneut 403, Vuos Wunschliste war nicht zugänglich und das WATCHOUT-Handbuch nicht abrufbar; daraus werden keine unbelegten Lücken abgeleitet. Die WATCHOUT-Analyse verwendet die erreichbare Herstellerseite.

## Ausgangslage: Was wir nicht neu erfinden müssen

Fluxelier hat bereits Clip-/Layer-/Master-Effektketten, Farbwahl, Clip-Poster und Ausschnitte, eigene Presets, acht Makros, XY, numerische Modulation und selektive Looks. A/B, vorbereitete Cues, lokale Follow-Aktionen, Loop-Fades, Output-Profile, Node-Deployment, gemeinsame Medienzeit und kleine Node-Vorschaubilder sind vorhanden. Ein Medienserver-Grundgerüst besteht also bereits.

Im Quellcode geprüft:

- [ShowModels.cs](../src/Fluxelier.Core/ShowModels.cs): bis 64 Cues; Follow nach Sekunden/Beats. Keine Cue-Sets, EOF-Bedingung oder bedienbare Liste aus Cue-Postern.
- [ClipPlayback.cs](../src/Fluxelier.Core/ClipPlayback.cs): In/Out, Loop/OnceHold/OnceClear und Loop-Fade. Keine allgemeine Geschwindigkeit, Reverse, Ping-Pong oder Resume-Platzierungsoption.
- [PerformanceModels.cs](../src/Fluxelier.Core/PerformanceModels.cs): ein Treiber je numerischem Ziel, selektive numerische Look-Werte; keine frei kombinierbaren Treiber oder verschachtelten Szenen.
- [MediaResources.cs](../src/Fluxelier.Core/MediaResources.cs): stabile Ressourcen bis 2.048 Einträge, jedoch keine Tags/Favoriten/Proxy-Varianten im Ressourcenmodell.
- [OutputModels.cs](../src/Fluxelier.Core/OutputModels.cs): stabile Profile/Slices und Quad-Warp, keine Soft-Edges oder Farbkorrektur je Ausgang.
- [ShaderChannels.cs](../src/Fluxelier.Desktop/Rendering/ShaderChannels.cs): vier lokale statische Kanäle mit eigener Breite/Höhe und `iChannelResolution`. Das ist noch kein allgemeiner ISF-Host oder frei programmierbarer Bild-Effekt.
- [EditHistory.cs](../src/Fluxelier.Core/EditHistory.cs) begrenzt Undo auf 100 Einträge; [Recovery.cs](../src/Fluxelier.Desktop/Sessions/Recovery.cs) taktet Recovery. Ein großes Set verursacht deshalb nicht automatisch das unten beschriebene fremde Undo-Problem. Serialisierungs-/Owner-Zeit unter Last bleibt messenswert.

## Elf zusätzliche Referenzen

### 1. Chataigne: Steuerung nachvollziehbar machen

**Belegt:** Der freie Open-Source-Steuerhub verbindet zahlreiche Protokolle. Die Projektdokumentation beschreibt Zustandsautomaten, zeitliche Abläufe, Variableninterpolation, eigene Dashboards, einen Parameterverlauf namens Detective und das Aufzeichnen/Abspielen von Eingabedaten mit Parrot. [Projekt](https://benjamin.kuperberg.fr/chataigne/en), [Funktionsbeschreibung](https://github.com/benkuper/Chataigne/blob/master/README.md).

**Für uns:** Bei einem Regler sichtbar machen: gespeicherter Wert, aktueller effektiver Wert, verantwortlicher Treiber und manuelle Übernahme. Ein begrenzter Diagnoseverlauf hilft, unerwartete Bewegungen zu erklären. Ein MIDI-Probenmodus könnte vorher aufgezeichnete Steuerdaten an einer isolierten Engine abspielen, um ein Show-Setup ohne angeschlossene Controller zu testen.

**Erster Umfang:** Detailansicht pro stabilem ControlTarget, 60 Sekunden begrenzter Verlauf, klare Schaltflächen für Übernahme/Freigabe. Später Probenaufzeichnung ausschließlich in einer getrennten Simulation; keine Wiederholung alter Node-Befehle. Protokolladapter sollen dieselben Actions verwenden. Kein zweiter universeller Patch-Editor nötig.

### 2. ossia score: Zeitablauf und Ereignisse verbinden

**Belegt:** Die nichtlineare Timeline kombiniert zeitlich geplante Abläufe mit zustandsähnlichen Verzweigungen. Cues können ausgewählte Parameterwerte erfassen oder vorhandene Cue-Werte gezielt aus dem aktuellen Zustand aktualisieren; externe Eingaben können Cues auslösen. [Nichtlineare Abläufe](https://ossia.io/score-docs/quick-start/non-linear-timelines.html), [Cues](https://ossia.io/score-docs/cues.html).

**Für uns:** Follow um gut definierte Bedingungen ergänzen: Ende eines bestimmten Clips, alle relevanten One-Shots beendet oder ein ausdrücklicher externer Trigger. Eine grafische Zustandsmaschine wäre später möglich; zuerst reichen verständliche Auswahllisten und eine Vorschau des nächsten Ziels.

**Erster Umfang:** stabile Ziel-IDs, sichtbare Bedingung/Restzeit und eine Entscheidung je Owner-Tick. Ein fehlendes Eingabegerät bedeutet keinen erfüllten Trigger. Gemeinsame Node-Folgen benötigen weiterhin Prepare/Ready/Termin und dürfen bei verpasster Bereitschaft nicht verspätet starten.

### 3. QLab: Schleifen musikalisch verlassen

**Belegt:** Devamp wartet bei Audio-/Video-Cues bis zum Ende der laufenden Schleife bzw. des Abschnitts, beendet dann die Wiederholung und kann einen folgenden Cue starten. Arm/Disarm sind eigenständige Cue-Aktionen; diese Funktionen benötigen eine Lizenz. [Devamp](https://qlab.app/docs/v5/other-cues/devamp-cues/), [Arm/Disarm](https://qlab.app/docs/v5/other-cues/arm-and-disarm-cues/).

**Für uns:** Ein Button **„Nach dieser Runde weiter“** ist bei Demoscene-Teilen und Screensaver-Loops sinnvoller als nur eine feste Sekundenfrist. Dazu Cue-Entwürfe deaktivieren können, ohne sie zu löschen. Das ergänzt unser bestehendes Prepare/Go und unterscheidet sich von quantisiertem Start auf den nächsten Beat.

**Erster Umfang:** zunächst lokale Video-/GIF-Cues mit ausdrücklich definierter Endmarke. Der nächste Cue muss rechtzeitig bereit sein; andernfalls sichtbar abbrechen. Abbruch, Stop und manuelle Starts löschen den Auftrag. Loop-Fade, One-Shot-Ende und gemeinsame Node-Zeit brauchen jeweils explizite Semantik, keine stille Näherung.

### 4. TouchOSC: Mapping als sichtbare Tabelle

**Belegt:** Eine sortierbare Übersicht zeigt konfigurierte MIDI-/OSC-/lokale/Gamepad-Nachrichten, exportiert CSV und springt zum betreffenden Control. Senden, Empfangen und erneutes Senden empfangener Werte sind getrennt; Feedback ist wegen möglicher Schleifen standardmäßig aus. [Mapping und Diagnose](https://hexler.net/touchosc/manual/editor-interface), [MIDI-Nachrichten](https://hexler.net/touchosc/manual/editor-messages-midi).

**Für uns:** APC/LPD8-Zuordnungen als durchsuchbare Tabelle und als Gerätebild anzeigen. Physische Position, Kanal/CC/Note, Zielname, Pickup-Richtung und Konflikt sollten gemeinsam sichtbar sein. Farben und Beschriftungen gehören zu bestätigten Zuständen, nicht nur zum zuletzt gedrückten Pad.

**Erster Umfang:** vorhandene MIDI-Verwaltung um Zielsuche, Konfliktfilter und beschriftete APC-/LPD8-Ansicht erweitern. Rückmeldungen nicht wieder als Eingabe auswerten. Die Matrix bleibt touchfreundlich; eine hardwaregetreue Darstellung ist eine zusätzliche Ansicht, keine Änderung ihrer Ebenenorientierung.

### 5. Bitfocus Companion: kleine Bedienoberflächen für eine konkrete Show

**Belegt:** Companion bietet virtuelle Web-Buttons, Statusfeedback, mehrere Geräte, mehrere Aktionen pro Taste, Verzögerungen und getrennte Press-/Release-Aktionen. Hardware ist nicht erforderlich; das Projekt bezeichnet sich als frei und Open Source. [Produkt und Funktionsumfang](https://bitfocus.io/companion).

**Für uns:** Ein aufgeräumtes Performance-Panel mit acht Makros, XY, Cue-Buttons, Master und Blackout. Für viele Einsätze reicht dieser Bildschirm statt der gesamten Matrix. Ein optionaler Adapter zu Companion wäre wertvoller als ein eigener Stream-Deck-Treiber für jedes Modell.

**Erster Umfang:** lokal konfigurierbare Seiten mit stabilen Action-/Parameterzielen. Später ein ausdrücklich aktivierter Remote-Adapter mit Zustandsfeedback. Beim Druck werden Ziele/Werte einmal auf dem Owner aufgelöst; eine Aktionsfolge darf nicht mitten im Ablauf auf eine neue Auswahl wechseln. Lokale atomare Aktionen und bestätigte Einzelbefehle an mehrere Nodes bleiben unterschiedliche Garantien.

### 6. PIXERA: Editierschutz und Ausgabeanalyse

**Belegt:** Clip-/Layer-/Timeline-Locks schützen vor Bearbeitungen, während Wiedergabe und Inspektion weiter möglich bleiben. Der Buffer Inspector bietet Histogramm, Waveform, Statistik und Farbanalyse. Multi-User unterscheidet sich ausdrücklich von mehreren Render-Clients und besitzt einen eigenen Abgleichsablauf. [Locks](https://help.pixera.one/en_US/timeline-/clip-timeline-layer-lock), [Buffer Inspector](https://help.pixera.one/en_US/livetab/buffer-inspector), [Multi-User](https://help.pixera.one/en_US/multiuser-and-backup/multi-user-setup).

**Für uns:** Ein **Performance-Modus** verhindert unbeabsichtigtes Verschieben, Löschen und Importieren, lässt aber Launch, Fader, Blackout und Inspektion verfügbar. Ein kleiner Bildanalysator könnte Übersteuerung, schwarze Flächen und unterschiedliche Ausgangsfarben schneller zeigen.

**Erster Umfang:** zunächst eine lokale Bearbeitungssperre mit klarer Anzeige und Tastatur-/Drag-Pfad-Abdeckung. Histogramm separat als Diagnose mit begrenztem Capture; kein Farbmessgeräte-Ersatz. Mehrere gleichberechtigte Controller sind ein späteres Architekturprojekt; nicht die heutige exklusive Node-Verbindung einfach freigeben.

### 7. SMODE: Feedback-Effekte und bewusste Medienaufbereitung

**Belegt:** Feedback kombiniert das aktuelle Bild mit dem vorherigen Ergebnis und lässt weitere Modifier in dieser Rückkopplung zu. Die Transkodierung bietet In/Out, Größen-/Fit-Optionen und Framerate-Neuinterpretation. [Feedback](https://doc.smode.io/reference/elements/compositing/2d/2dLayer/modifier/blur/feedback/index.html), [Transkodierung](https://doc.smode.io/userGuide/tutorialsAndHow-Tos/creatingAndCompositing/createAndComposite/2dCompositing/transcoding/transcode-a-video-file/index.html).

**Für uns:** Trails, Echo und kontrollierte Rückkopplung erweitern die Bildsprache deutlich. Daneben lohnt eine sichtbare Import-/Optimierungswarteschlange mit Kosten-/Auflösungsinformation und Abbruch. SMODEs Container-/Codec-Bezeichnungen sind keine Spezifikation für unseren Importer; Codec, Container und Decoderpfad müssen bei uns getrennt bleiben.

**Erster Umfang:** ein eigener begrenzter Feedback-Effekt mit Decay, Transform und Reset, festem VRAM-Budget je Instanz/Scope und definiertem Verhalten bei Bypass, Clipwechsel, Pause und Kontextverlust. Er benötigt persistente Bildhistorie und kann deshalb nicht einfach den seriell geteilten Bloom-Scratch benutzen. Framerate-Neuinterpretation nicht als verlustfreie Geschwindigkeitsänderung ausgeben.

### 8. Disguise: Medienversionen, Proxies und wiederverwendbare Arrangements

**Belegt:** Das Content-Management unterscheidet Versionen, Vorschau-Proxies und Ersatz einzelner Framebereiche. Fehlende bzw. falsche Medienversionen werden markiert. Looks sind wiederverwendbare Layer-Arrangements mit ausgewählten exponierten Parametern; sie sind nicht verschachtelbar. [Medienverwaltung](https://help.disguise.one/designer/content-management/content-management-overview), [Looks](https://help.disguise.one/designer/timeline-tracks-transports/looks).

**Für uns:** Einer stabilen Ressource Original, Proxy und geprüfte Version zuordnen. Der Control-Laptop kann kleine Proxies verwenden, Nodes die vorgesehenen Originale. Ein Änderungsdialog zeigt betroffene Platzierungen und In/Out-Konflikte. Später mehrschichtige Arrangements als neue Kategorie zusätzlich zu unseren bisherigen numerischen Looks.

**Erster Umfang:** Prüfsumme, Profil und Abmessungen je Variante; Variante explizit vorbereiten und übernehmen. Keine aktive Datei überschreiben, keine neue Version allein wegen ihres Dateinamens live schalten. Portable Pakete und Nodes müssen Original-/Proxy-Verwechslungen erkennen. Szenenvorlagen zunächst ohne Rekursion, mit unabhängigen Instanzwerten und ausdrücklichem Aktualisieren gemeinsamer Definitionen.

### 9. WATCHOUT: Rollen und Medienbereitschaft trennen

**Belegt:** Der Hersteller unterscheidet Producer als UI, Director für Showdaten/Synchronisierung, Runner für Ausgabe und Asset Manager für Medien. Der Asset Manager kann getrennt laufen und Medien vor der Verteilung optimieren. [Herstellerbeschreibung](https://www.dataton.com/watchout).

**Für uns:** Control, Render-Node und Medienablage als eigenständige Aufgaben verstehen, auch wenn sie anfangs im selben Programm leben. Auf dem Laptop zentral sehen, welcher Node welche Ressource in welcher Version bereits besitzt. Medienvorbereitung und Showaktivierung bleiben getrennte Schritte.

**Erster Umfang:** Deployment-Bereitschaft auf Ressourcenebene sichtbar machen; später nur fehlende unveränderliche Inhalte übertragen. Zentrale Ablage ist optional, lokale geprüfte Kopien bleiben für die Wiedergabe sinnvoll. Herstellerangaben zu unbegrenzter Auflösung/Synchronität sind kein Zielnachweis für Fluxelier. Unser 8,3-MP-Canvaslimit und die realen Decoderbudgets bleiben bis zu eigenen Messungen bestehen.

### 10. Magic Music Visuals: kleine Signaloperationen und visuelle Cue-Listen

**Belegt:** Playlists besitzen Reihenfolge, Übergänge, automatische Weiterschaltung und MIDI-/OSC-Bedienung. Bearbeitete Szene und Live-Szene können getrennt bleiben. Parameter-Modifier umfassen unter anderem Smooth, Peak, Step und Threshold. [Handbuch](https://magicmusicvisuals.com/downloads/Magic_UsersGuide.html).

**Für uns:** Reglerbewegungen glätten, Werte abstufen und Schwellen mit Hysterese auslösen. Ein zusammengesetzter Treiber könnte später Makro-Grundwert und rhythmische Modulation kontrolliert addieren/multiplizieren. Ein lesbarer Cue-Browser mit Bild, Note und Now/Next wäre direkt im Live-Betrieb hilfreich.

**Erster Umfang:** wenige typisierte mathematische Operationen in einem einzigen zuständigen Treiber; Limits und Neutralwert sichtbar. Die bestehende Ein-Treiber-Regel nicht durch mehrere konkurrierende Schreibzugriffe umgehen. Zufall mit Seed und bewusstem Apply, ohne automatisch Master/Blackout oder Netzwerkaktionen einzubeziehen. Konkrete aktuelle Wünsche folgen unten.

### 11. OBS Studio: vollständige Mischung vorab prüfen

**Belegt:** Studio Mode zeigt die bearbeitete Szene getrennt vom Programmbild und übernimmt sie erst mit Transition. Mehrere Übergangsarten und Schnellübergänge mit eigener Dauer sind dokumentiert. [Studio Mode](https://obsproject.com/kb/obs-studio-overview#studio-mode).

**Für uns:** Eine komplette kommende Cue-Mischung einschließlich Blending/A/B/FX ansehen können, während Program unverändert bleibt. Die bestehende Clip-Audition ist dafür eine Grundlage, aber kein Ersatz. Ein späterer lautloser Recorder oder eine Spout-Verbindung zu OBS ergänzt das Produkt sinnvoll.

**Erster Umfang:** bewusst gestartete Cue-Probe mit eigenem Engine-/Medien-/GL-Budget und deutlicher Trennung von Prepare und Go. Nicht automatisch eine zweite vollständige Mischung für jeden Cue rendern. Eine Aufnahme braucht zusätzlich begrenzte Encode-Warteschlange, Disk-Full-Abbruch und Finalisierung; das jetzige kleine Node-Monitorbild ist keine Aufnahmequelle in voller Qualität.

## Elf öffentliche Wünsche und Problemberichte mit geprüftem Stand

### W1 — Mehrere Playlists ohne schwarze Unterbrechung

**Magic, 24. Oktober 2026.** Gewünscht werden mehrere Cue-/Playlist-Sets, Bildkacheln und zusätzliche Übergänge. Entscheidend ist das Vorbereiten eines anderen Sets, während das aktuelle weiterläuft. Der Administrator erwägt am **2. November** eine Umsetzung nach 3.0; das ist keine bestätigte Auslieferung. [Originaldiskussion](https://magicmusicvisuals.com/forums/viewtopic.php?t=3595).

**Übertragbar:** Cue-Sets als Sammlung von Referenzen innerhalb eines geöffneten Fluxelier-Projekts. Wechsel des Browsers ändert keine Live-IDs oder Decoder. Ein projektübergreifender nahtloser Showwechsel wäre ein weiteres, deutlich größeres Vorhaben. Nicht dieselben Ressourcen automatisch duplizieren oder das aktuelle Set beim Browsen ersetzen.

### W2 — Mehrere Einflussgrößen auf einen Parameter

**Magic, 10. Oktober 2026.** Der Nutzer möchte Iterationsindex und frequenzabhängige Werte kombinieren. Am **2. November** zieht der Administrator zusätzliche Ausdrucksvariablen in Betracht; eine zweite Quelle sei komplizierter. Keine bestätigte Implementierung. [Originaldiskussion](https://magicmusicvisuals.com/forums/viewtopic.php?t=3586).

**Übertragbar:** ein zusammengesetzter, deterministisch ausgewerteter Treiber. Beispiel: `Grundwert + Makro × LFO`, anschließend begrenzen. Das erweitert unser Ein-Treiber-Modell, ohne zwei Besitzer auf denselben Zielwert schreiben zu lassen. Audioanalyse ist hierfür keine Voraussetzung und weiterhin eine getrennte Produktentscheidung.

### W3 — Bildgrößen bei Shadern erhalten

**Magic, 29. September 2026.** Gemeldet werden zugeschnittene/resampelte Bild-Inputs, besonders bei Atlanten und 360°-Material. Wichtig: Der Nutzer korrigiert am **4. Oktober** seine erste Aussage; ein Resolution-Modul **nach** dem Shader verbessert bestimmte Fälle. Der Administrator nennt exponierte IMPORTED-Dateiparameter als mögliche spätere Verbesserung. [Originaldiskussion](https://magicmusicvisuals.com/forums/viewtopic.php?t=3583).

**Übertragbar:** Rendergröße, Quellgröße und Datentexturgröße getrennt ausweisen. Fluxeliers vier statische Shaderkanäle liefern bereits ihre eigenen Texturabmessungen. Bei künftigem ISF/Bild-Input-Vertrag dürfen Atlanten und LUTs nicht unbemerkt wie gewöhnliche Videos eingepasst werden. Tests mit absichtlich ungleichen Seitenverhältnissen, Nearest-Filter und kleinen nicht quadratischen Texturen.

### W4 — Visuelle Farbwahl statt einzelner Float-Werte

**Magic, 15. September 2026.** Gewünscht wird eine visuelle RGB/RGBA-Palette für ISF-Parameter. Die gelesene Diskussion enthält keine Herstellerbestätigung oder Behebung. [Originaldiskussion](https://magicmusicvisuals.com/forums/viewtopic.php?t=3576).

**Bei uns teilweise vorhanden:** RGB-/Hex-Farbwahl und Effekt-Input-Picker. Sinnvolle Erweiterung: gemeinsame gespeicherte Paletten, zuletzt verwendete Farben, Alpha nur bei passenden Parametern und später dieselbe Bedienung für deklarierte Shaderfarben. Kein zweiter Farbdialog je Plugin.

### W5 — Gerätetrennung darf keine Aktion auslösen

**ossia #2224, 19. August 2026.** Ein externer Trigger konnte bei getrenntem Gerät auslösen. Das Ticket ist **geschlossen**; der Maintainer meldet am **16. Oktober „fixed in 3.9“**. Der Suchindex hatte noch einen offenen Zustand angezeigt. [Originalticket](https://github.com/ossia/score/issues/2224).

**Kein aktuelles fehlendes ossia-Feature behauptet.** Für Fluxelier ist es ein konkreter Regressionstest: Geräteverlust ist „nicht verfügbar“, weder Nullwert noch fallende Flanke noch Cue-Go. Reconnect rearmt Pickup und gibt keine alten Note-/Go-Ereignisse frei. Bestehende Node-No-Replay-Regeln bleiben Grundlage.

### W6 — Recovery darf die Live-Bedienung nicht zunehmend blockieren

**ossia #2264, 8. September 2026, offen am Abruf.** Beschrieben wird ein mit der Undo-Historie wachsender Sicherungsaufwand samt UI-Blockaden. Die Messwerte stammen vom Ticketautor, nicht von unseren Tests. [Originalticket](https://github.com/ossia/score/issues/2264).

**Bei uns anders gelöst:** begrenzte Undo-Historie und separate Recovery-Snapshots. Trotzdem sollten wir ein großes Set unter vielen Edits messen: Snapshot-Erstellung/Serialisierung, Owner-Reaktionszeit und Recovery-Dateigröße. Ein begrenztes Dateiformat allein garantiert keine kurze UI-Pause. Erst messen, dann gegebenenfalls einen unveränderlichen Snapshot im Hintergrund serialisieren.

### W7 — Fähigkeiten sind vorhanden, aber nicht auffindbar

**ossia #2227, 20. August 2026, offen am Abruf.** Ein Nutzer kann aus der Dokumentation nicht erkennen, ob mehrere Videos mischbar sind. Der Maintainer bestätigt GPU-Mixing am **21. August**, während er Netzwerk-Streaming in seiner Antwort noch einschränkt. [Originaldiskussion](https://github.com/ossia/score/issues/2227).

**Keine fehlende Mischfunktion!** Für Fluxelier: kleine nachvollziehbare Beispielszenen und eine Fähigkeitenanzeige für Quelle, Decoder, Shader und Node. „YouTube-Datei importieren“, „LAN-Bildvorschau“, „Live-Stream empfangen“ und „Program aufnehmen“ müssen als verschiedene Funktionen benannt bleiben.

### W8 — Projekte für Versionsvergleich und assistierte Bearbeitung öffnen

**Chataigne #328, 17. Juni 2026.** Gewünscht werden MCP-Bearbeitung und gut vergleichbare Projektdateien. Am **1. Oktober** für Chataigne 1 als **not planned geschlossen**; der Maintainer nennt MCP als mögliches späteres Thema für Chataigne 2. Keine ausgelieferte Zusage. [Originalticket](https://github.com/benkuper/Chataigne/issues/328).

**Übertragbar:** zuerst semantischer Projektvergleich und strukturierte Änderungsentwürfe: „diese vier Clips erhalten dieselbe Effektkette“. Später kann ein optionaler Adapter solche Entwürfe erzeugen. Bestehendes Sessionformat nicht sofort zerlegen; IDs, Versionsprüfung, eine Undo-Transaktion und explizites Apply behalten. Keine KI-Schicht, die ungefragt live startet, Medien lädt oder Netzbefehle ausführt.

### W9 — Bedienansicht muss zum tatsächlichen Gerät passen

**Companion #4577, 30. Oktober 2026, offen am Abruf.** Gewünscht werden größere bzw. passend proportionierte Buttons im Editor/Emulator. Ein Maintainer verweist auf modellbezogene Grid-Ansichten in 5.2; der Nutzer präzisiert danach seinen Präsentations-/Emulatorbedarf. Somit kein Beleg, dass gerätespezifische Darstellung generell fehlt. [Originaldiskussion](https://github.com/bitfocus/companion/issues/4577).

**Übertragbar:** getrennte Touch-/Performance-Ansicht und Hardware-Mapping-Ansicht. Für APC Mini MK2 und LPD8 MK2 klare Beschriftung, Banking und Faderbezug; die universelle UI muss nicht auf die physischen Pad-Proportionen schrumpfen. Layouttests bei kleinen Fenstern und hoher DPI, anschließend echte Hardwarebedienung.

### W10 — Begrenzte Bearbeitungsrechte statt alles oder nichts

**Companion #4584, 1. November 2026, offen am Abruf.** Gewünscht werden bearbeitbare freie Seiten, während der Rest einer Konfiguration geschützt bleibt. Ein Beitrag schlägt eine zweite Instanz als Zwischenlösung vor; der Autor hält diesen Weg für wechselnde Veranstaltungen für umständlich. Kein belegter eingebauter Abschluss. [Originaldiskussion](https://github.com/bitfocus/companion/issues/4584).

**Übertragbar:** zuerst lokale Bearbeitungssperre; später Rollen für Betrachten, Performen und Bearbeiten sowie freigegebene Panel-Seiten. Lokaler Fehlbedienungsschutz ist keine Authentifizierung. Ein Remote-Panel braucht Rechteprüfung am Owner/API, nicht nur ausgeblendete Schaltflächen. Der bestehende Node-Pairing-Key darf dadurch keine unbeschränkten Editorrechte erhalten.

### W11 — Aktionsfolgen müssen mit zusammenpassenden Werten arbeiten

**Companion #4595, 6. November 2026, offen und als Bug markiert.** Der Autor berichtet verzögerte lokale Variablen in Aktionsfolgen. Am **9. November** ist sein ursprünglicher Fall nach Neustart nicht reproduzierbar; er liefert jedoch einen ähnlichen Fall und eine sequenzielle Zwischenlösung. Der Thread enthält keine abschließende bestätigte Ursache. [Originaldiskussion](https://github.com/bitfocus/companion/issues/4595).

**Übertragbar:** ein Trigger erfasst eine konsistente Menge aus Zielen und Werten. Spätere Schritte verwenden diese oder ausdrücklich neu gelesene Werte, niemals zufällig eine Mischung beider. Fehlende Ziele und abgebrochene Abläufe sichtbar machen. Tests mit gleichzeitigem Slider-Edit, Zielwechsel und Disconnect; entfernte Mehrnode-Aktionen nicht als verteilte Transaktion ausgeben.

## Priorisierte Umsetzungspakete

Alle folgenden Punkte sind **Vorschläge, nicht ausgelieferte Features**. Aufwand ist relativ: **S** = begrenzte Oberfläche/Modellergänzung, **M** = mehrere Komponenten, **L** = neuer Laufzeit-/Renderer-/Protokollvertrag. Es sind keine Zeitzusagen. Persistente Ergänzungen benötigen eine bewusst geplante Schemamigration; das derzeitige Schema 14 wird durch diese Recherche nicht geändert.

| ID | Priorität / Aufwand | Paket | Erster überprüfbarer Umfang |
|---|---|---|---|
| F01 | 1 / M | Panorama vervollständigen | Soft-Edge/Gamma und einfache Farbkorrektur je Ausgang; Fit/Fill/Stretch und Safe Area. Zwei überlappende synthetische Ausgänge plus reale Kalibrierung; Master/Blackout bleiben zuletzt. Anschluss an Etappe D. |
| F02 | 1 / M | Cue-Browser und Cue-Sets | Bild/Listendarstellung, Abschnitte, Notizen, deaktivierte Entwürfe, Now/Next. Nur Referenzen auf vorhandene Clips; Auswahl/Umordnung ohne Decoderneustart. Thumbnail bewusst aus Probe erzeugen, nicht live starten. |
| F03 | 1 / M–L | EOF-/Loop-Ende-Aktionen | „Nach dieser Runde weiter“, Ende einer ausgewählten Quelle, klare Regeln für erstes/letztes Medium. Rechtzeitige Prepare-Prüfung, ein Start pro Tick, kein spätes Nachholen. Lokal beginnen. |
| F04 | 1 / S–M | Performance-Modus | Verschieben/Löschen/Import/Mapping-Edit sperren; Launch, Fader und Blackout verfügbar. Maus, Touch, Tastatur und Drag gleichermaßen prüfen. |
| F05 | 1 / M | Parameter- und Mapping-Inspektor | Authored/effective/driver/pickup sichtbar, Sprung zur verantwortlichen Zuordnung, begrenzter Verlauf. Kein Rendercallback schreibt History oder UI-Werte zurück. |
| F06 | 1 / M | Bibliothek und Marker | Zuerst Tags/Favoriten/Recent; danach CSV-Marker in den bestehenden Excerpt-Draft. Alle Bereiche vor atomarem Insert prüfen, 64-Slot-Limit, kein Spill oder Live-Seek. |
| F07 | 2 / L | Medienaufbereitung, Proxies und Versionen | Abbrechbare Warteschlange, Original unverändert, Variante mit Hash/Profil. Expliziter Austausch; Range-/Attributionsprüfung und getrennte Node-Bereitschaft. Keine Startup-Downloads. |
| F08 | 2 / L | Erweiterter Cliptransport | Restart/Resume zuerst, danach Geschwindigkeit, Reverse und Ping-Pong mit eigener Decoderstrategie. Pausenzustand, In/Out, Quantisierung und Medienuhr separat spezifizieren. Kein Framegenauigkeitsversprechen ohne geeigneten Pfad. |
| F09 | 2 / M–L | Feedback und zeitliche Effekte | Trails/Echo mit begrenzter eigener Bildhistorie, Decay/Transform/Reset. Kein Teilen persistenter History zwischen Effektinstanzen; Kontextverlust-/Bypass-/Clipwechseltests. |
| F10 | 2 / L | Shader-Controls und begrenztes ISF | Numeric/Choice/Color-Metadaten und klare Source-/Image-FX-Verträge. Quell-/Rendergrößen erhalten, Ressourcen paketieren; unsupported Buffer/Feedback weiter atomar ablehnen. |
| F11 | 2 / M–L | Morphing, Paletten und zusammengesetzte Treiber | Erst gespeicherte Paletten und A/B-Morph numerischer Looks; danach Add/Multiply/Smooth/Step in einem zuständigen Treiber. Fehlende Ziele bleiben fehlend; diskrete Werte nicht numerisch interpolieren. |
| F12 | 2 / M | Diagnose und Probe | Phasen-/Frame-Abstandsverlauf, begrenztes Histogramm, Ein-/Ausgabeereignisse und isolierter MIDI-Probenlauf. Capture-Kosten messen; keine GPU-/Displaylatenz aus CPU-Zeiten ableiten. |
| F13 | 2 / L | OSC/OSCQuery und Performance-Panel | Stabile typisierte Adressen, beobachtbare Werte, Feedback ohne Schleifen. Erst lokal, dann opt-in authentifizierter Panelzugang bzw. Companion-Integration. Legacy-OSC und gepinntes Node-Control bleiben getrennte Vertrauensbereiche. |
| F14 | 2 / L | Live-Quellen und App-Austausch | Spout und Kamera/Capture als getrennte Ausbauschritte; Formatwechsel, Senderverlust, Reconnect und GPU-Interop testen. Native Lizenz-/Architekturprüfung vor Paketwahl. |
| F15 | 3 / L | Vollständige Cue-Mischung vorab sehen | Eigene begrenzte Probe mit Blending/FX/A/B, deutlich von Program getrennt. Bestehende vorbereitete Decoder nicht heimlich für eine zweite Vollmischung vervielfachen. |
| F16 | 3 / L | Lautlose Program-Aufnahme | Expliziter Start, begrenztes Capture/Encoding, Framedrops sichtbar, Datei bei Fehler/Stop finalisieren. Node-Thumbnails nicht hochskalieren und als native Aufnahme ausgeben. |
| F17 | 3 / L | Wiederverwendbare Szenenbausteine | Mehrere Ebenen plus exponierte Makros als eigener Typ. Zunächst ohne Rekursion, stabile Definition/Instanztrennung und kontrollierte Versionsübernahme. Bestehende numerische Looks bleiben kompatibel. |
| F18 | 3 / M–L | Projektvergleich und Änderungsentwürfe | Semantischer Diff nach stabilen IDs, Preview betroffener Clips/FX/Outputs; atomisches Apply/Undo. Ein optionaler assistierter Editor kann später dieselbe API verwenden. |
| F19 | 3 / L | Installationsmodus | Explizite Startkonfiguration, Kalender, Diagnoseexport und definierter Rückfall auf lokal laufende Show. Normaler Projektstart bleibt gestoppt; kein automatisches Replay unsicher bestätigter Netzbefehle. |
| F20 | 3 / L | Beobachter, Zusammenarbeit und Ersatzsystem | Zunächst reine Beobachterrechte/Status; erst später Editierbereiche, Konflikte, Kontrollübergabe und Backup-Ausgabe. Keine zweite schreibende Control-Verbindung ohne neues Ownership-Konzept. |

## Welche Reihenfolge ich für Fluxelier empfehle

1. **Etappe D abschließen:** F01 sowie echte Mehrrechner-/Mehrschirmtests für den vorhandenen Node-Pfad. Die bereits geplanten gemeinsamen Follow-Aktionen und Loop-Fades unter geteilter Medienzeit behalten ihren eigenen Decoder-/Timingvertrag; sie verschwinden nicht hinter neuen Ideen.
2. **Bedienung im Live-Einsatz:** F04/F05, dann F02. Das stärkt Touch und AKAI-Bedienung und macht vorhandene Funktionen schneller nutzbar.
3. **Videoausschnitte und Showablauf:** F06/F03. Das passt direkt zu den Demoscene-/YouTube-Ausschnitten aus dem ursprünglichen Anwendungsfall.
4. **Kreativer Ausbau:** F09 und der überschaubare erste Teil von F11, danach F10. Erst eigene kleine Effekte, dann ein allgemeiner Shader-Vertrag.
5. **Medien und Integrationen:** F07/F13/F14. Hier vorher Ressourcen-/Sicherheits-/Lizenzverträge festlegen; C#/.NET bleibt der Ausgangspunkt, eine neue Sprache oder Game-Engine ist dafür nicht nötig.

Ergänzende kleine Generatoren wie Text/Countdown, Bildsequenz, Gradienten-/Palettenfelder und einfache Partikel sind plausibel, aber keine automatische Konsequenz der obigen Wünsche. Sie sollten mit eigenen nachvollziehbaren Presets, Source-Preview und Paketierbarkeit eingeführt werden. 3D-/XR-Stage-Simulation, vollständiger Node-Editor, universeller Plugin-Host, HDR-Produktionspipeline und automatische Audioanalyse sind größere eigenständige Vorhaben. Die Recherche begründet keinen Audioausgabe-Pfad.

## Abgrenzung und Prüfstrategie

Die attraktive Kombination für Fluxelier ist: **Matrix für spontanes Spielen, Cue-Sets für vorbereitete Shows, ein gemeinsamer Parameter-/Effektpfad und derselbe Renderer für lokal und Nodes**. Diese Oberflächen sollen dieselben Ressourcen und stabilen IDs nutzen. Für jeden Modus ein zweites Projektmodell einzuführen würde Bedienung, Undo und Medienbesitz unnötig widersprüchlich machen.

Bei einer späteren Umsetzung gelten die bestehenden Arbeitsvereinbarungen: unabhängiger MIT-Code, geprüfte kompatible Pakete, keine Übernahme fremder Presets/Assets, kein Lockfile-Drift, unveränderte Wiedergabe bei reinen Edits, GL nur im Callback. Neue persistente Daten werden migriert; bestehende Session-/Node-Garantien werden nicht rückwirkend umgedeutet. Jeder Implementierungsschritt erhält passende Core-/Protokoll-/Medien-/GPU-Prüfungen und einen neuen getesteten Desktop-/Node-Release.

**Diese Änderung ist ausschließlich Recherche und Planung.** Keine neue App-Funktion, Dependency, Schemaänderung oder Versionsnummer; Release 0.38.0 bleibt unverändert. Lokale Dokumentverweise und behauptete Anschlussstellen wurden geprüft. Die bereits vorhandenen Tests werden durch Literaturrecherche weder ersetzt noch als Nachweis für vorgeschlagene Funktionen verwendet.

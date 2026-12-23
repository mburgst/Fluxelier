# Node-Vorschaubilder und Statusüberwachung · 0.38

Die Control-UI zeigt den Zustand gepaarter Nodes und optional kleine Bilder eines ausgewählten Ausgabefensters. Desktop und Node verwenden denselben Renderer. Schema 14, Preset 2 und Control-Protokoll 1 bleiben unverändert; die optionale Monitor-Erweiterung hat Version 1.

## Bedienung

1. Auf dem Node unter **Nodes → Host & output** die Option **Allow output preview images for the paired controller** einschalten. Die Freigabe ist beim Start aus und wird beim Stoppen des Hosts zurückgesetzt; sie wird nicht gespeichert.
2. Auf dem Control-Laptop den Node wie bisher ausdrücklich mit Einladung und Zertifikat-Pin verbinden. Die Node-Karte zeigt Status und Diagnosedaten auch ohne Bilder.
3. **Preview images** einschalten und das gewünschte Ausgabefenster wählen. Gibt es bei der ersten Erkennung genau ein Fenster, ist dieses vorausgewählt. Bis zu vier lokale Ausgaben sind auswählbar; pro Node wird ein Bildstrom abgerufen.
4. Standard ist **160 × 90 · 1 fps**, optional **320 × 180 · 2 fps**. Das Bild enthält Komposition, Effekte, Output-Profil/Slices, Master und Blackout. Das Seitenverhältnis bleibt mit nötigenfalls schwarzen Rändern erhalten.

Im Host-Tab oder bei minimiertem Nodes-Fenster pausiert der Abruf. Nach drei Sekunden wird ein verbliebenes Bild abgedunkelt und als **STALE IMAGE** markiert. Eine geschlossene/ersetzte Ausgabe wird nie stillschweigend auf eine andere Fensterinstanz umgebunden. Nach Wiederöffnen die Ausgabe erneut wählen. Freigabeentzug löscht das Bild und deaktiviert den Abruf; erneute Freigabe schaltet Bilder nicht automatisch wieder ein. Nach einem Bildkanalfehler **Preview images** erneut einschalten. Keine automatische Control-Wiederverbindung oder Befehlswiederholung.

## Status und Messwerte

- Verbindung, Alter der letzten Control-Statusantwort und RTT der letzten Anfrage. Reine Transfer-Chunk-Bestätigungen und Vorschaubilder erneuern keine Statuswerte. RTT umfasst Netzwerk und Node-Bearbeitung, ohne lokale Warteschlange.
- Je Ausgabe: Abmessungen, Frames, FPS, Alter des letzten Rendercallbacks, CPU-Callback-Median/p95, Effektpässe und gekürzte Fehlermeldung.
- Bis acht native Decoder: Ebene/Clip, Frames, Pause/Ende/Fehler und Wartezeit auf die FFmpeg-Pipe. Erste Framezeit zusätzlich im Statusprotokoll.
- Bis 60 lokale Messproben je ausgewählter Ausgabe mit FPS-Spanne und höchstem CPU-p95. Auswahl-/Layoutwechsel setzt den Verlauf zurück. Keine persistente Telemetrie.

Statuspriorität: offline, Control-Antwort älter als 3 s, Ausgabe geschlossen, Renderer-/Decoderfehler, keine bzw. mehr als 2 s alte Output-Frames, Medienuhr im Holdover, Tracking-Phasenfehler über 100 ms oder Decoderabstand über 250 ms, schließlich weniger als 20 FPS bei laufender Ausgabe. Blackout ist ein normaler Zustand. Uhrdetails bleiben in der bestehenden Shared-Media-Time-Anzeige. Die Schwellen sind Bedienhinweise, keine Leistungsgarantien.

## Verbindung und Ressourcen

Monitor und Control nutzen getrennte TLS-Verbindungen am selben Port. Beide prüfen denselben Zertifikat-Pin und Einladungsschlüssel. Zusätzlich bindet ein nicht gespeichertes Monitor-Ticket den Bildkanal an genau die aktuelle Control-Verbindung. Höchstens ein Bildkanal pro Controller. Alte/fremde Tickets, falsche Reihenfolge, Version, Layout, Ausgabe oder Größen werden abgewiesen. Der Monitor akzeptiert keine Control-Befehle. Control-Disconnect beendet auch seinen Bildkanal; Bildkanalfehler stoppen weder Control noch lokale Wiedergabe.

Eine aktuelle Host-/Layoutprüfung geht jeder Aufnahme voraus. Engine-Arbeit läuft auf dem UI-Control-Owner; das asynchrone Warten auf GL blockiert diesen nicht. Projekt, Ausgabekonfiguration, Profil, Testmuster, Freigabe-Generation und Fensterinstanz werden vor/nach der Aufnahme geprüft. Veraltete/abgebrochene Bilder werden verworfen. Eine ausstehende Aufnahme pro Surface mit 750-ms-Frist, eine Anfrage pro Client und 2-s-Anfragefrist einschließlich eigener Warteschlange. Der Server begrenzt unabhängig von der UI auf höchstens 1 bzw. 2 Bilder/s. Nach 60 s ohne Anfragen läuft der Kanal ab; erneutes Einschalten startet einen neuen Bildkanal.

Der GL-Callback stellt die bereits gemischte Komposition abschließend in einer kleinen kontextlokalen Textur dar. Keine neuen Decoder, Wiedergabe-/Undo-Änderungen oder GL-Aufrufe im Netzwerkthread. Framebuffer/Textur werden bei gleicher Größe wiederverwendet, nach fünf Sekunden ohne Aufnahme in einem folgenden Rendercallback sowie bei Deinitialisierung freigegeben. Kontextverlust verwirft ausstehende Aufnahmen. UI-Bitmaps werden bei Ersatz, Abschalten und Schließen freigegeben.

Transport: begrenztes RGB24 in JSON/Base64, etwa 56 KiB je kleinem bzw. 225 KiB je großem Bild plus Metadaten/TLS. Maximal ungefähr 56 bzw. 450 KiB/s je Node. Antworten sind auf 256 KiB, Anfragen auf 2 KiB und exakte Größen begrenzt. Kein neuer Bildcodec, kein Paket und keine Speicherung empfangener Bilder.

## Grenzen und Prüfung

Reduzierte erneute Präsentation der GPU-Komposition, kein Desktop-Screenshot oder Nachweis tatsächlicher Displayausgabe. Feine Pixel-/Kalibriermuster können abweichen. Auch die kleine GPU-Rücklesung kostet Zeit; CPU-Callback-Werte enthalten diese Arbeit, messen aber weder GPU- noch Displaylatenz. Kein Full-HD-Streaming, Ton, Remote-Desktop, automatischer Prozess-Neustart oder automatische Fehlerbehebung.

Offline-Tests verwenden gepinnte TLS-Loopback-Verbindungen, blockierte Captures, Freigabe-/Layoutwechsel, alte Tickets und fehlerhafte Frames. GPU/UI prüfen generierte Videos/Shader, Mapping, Orientierung, Effekte/Master/Blackout, Ressourcenfreigabe, beide Bildgrößen, kompakte Bedienung und erhaltene pausierte Decoder. Physisches Mehrrechner-LAN, mehrere Displays unter Last, 4K-Medien und längerer Dauerbetrieb sind nicht nachgewiesen.

# Node-Deployment und Medienverteilung · ab 0.34

Der Control-Laptop verteilt ein eingefrorenes Set samt gesamter Medienbibliothek an ausgewählte gepaarte Nodes. Übertragung, Prüfung und Aktivierung sind getrennte Schritte. Die bisherige Ausgabe läuft beim Übertragen und Prüfen weiter. Erst eine ausdrücklich ausgelöste Aktivierung ersetzt das Set auf genau diesem Node und öffnet es **gestoppt**.

## Bedienung

1. Auf jedem Node **Host & output → Allow session deployment from the paired controller** aktivieren. Diese Freigabe wird nicht gespeichert und endet mit Stop hosting.
2. Wie bisher mit Adresse/Pairingcode und Zertifikat-Pin verbinden. Der Controller zeigt, ob die Gegenstelle Deployment-Version 1 unterstützt und freigibt. Ältere Nodes bleiben steuerbar.
3. Auf dem Control-Laptop das Set vorbereiten, Ziele auswählen und **Stage current set on selected nodes** wählen. Ein Snapshot wird einmal als portables Paket erstellt; bis zu zwei Transfers laufen gleichzeitig. Enthalten sind auch unplatzierte Bibliotheksmedien, Ausschnitte, Effekte, MIDI-Zuordnungen, Cues und Ausgabegeometrie. Spätere lokale Änderungen gehören erst zum nächsten Snapshot.
4. Fortschritt und Fehler stehen pro Node unter **Deployment & output profile**. **Staged … verified** bestätigt den vollständigen Empfang und die Paketprüfung. Fehler auf einem Ziel aktivieren keine anderen Ziele. **Cancel transfer** beendet die laufende Verteilung; bereits bereite Ziele bleiben einzeln sichtbar. **Discard staged set** verwirft deren Aktivierungsbereitschaft.
5. Pro Node das gewünschte Ausgabeprofil oder **Full canvas** wählen. Bei einem Presentation-Set zusätzlich einen Feed wählen. **Activate staged set** sichert die bisherigen Einstellungen und ersetzt das Set gestoppt. Das vorhandene primäre Ausgabefenster behält Monitor und Fensterzustand. Zusätzliche Ausgabefenster schließen beim Setwechsel. Profile und Feeds verwenden stabile IDs. Ohne offenes Ausgabefenster lokal **Show output** verwenden.
6. Clips oder Spalten in VJ ausdrücklich starten. Für Presentation **Play from slide** im zugewiesenen Feed verwenden. Jeder Node spielt seine Medien lokal ab. [Presentation](PRESENTATION.md)

Ändern sich Set, Layout oder gesteuerte Werte auf dem Node nach dem zuletzt angezeigten Zustand, wird Aktivierung abgewiesen. Die Antwort aktualisiert die Ansicht; erst ein erneuter bewusster Klick aktiviert den überprüften Zustand. Lokale Import-/Datei-/Speicher-/Recovery-Dialoge verhindern die Übernahme. Nach einem Verbindungsabbruch kann eine Aktivierung bereits erfolgt sein: Node prüfen und neu koppeln. Unbestätigte Befehle werden niemals automatisch wiederholt.

## Speicherung und Backup

Der Node schreibt ausschließlich unter `%LOCALAPPDATA%/VideoMixer/NodeDeployments`; der Pfad steht auch im Host-Panel:

- `Incoming/.transfer-<Zufalls-ID>/set.mixpack`: eigene temporäre Übertragungsdatei. Cancel, Fehler, Disconnect und Host-Ende entfernen nur diesen Job.
- `Packages/set-<Zufalls-ID>/`: vollständig validiertes, atomar veröffentlichtes Set samt lokalen Medien. Abgeschlossene Ordner bleiben auch nach Discard/Disconnect erhalten; bestehende Sets oder Backups können diese Quellen verwenden.
- `Backups/before-<Zeit>-<Zufalls-ID>.mix.json`: bisherige Einstellungen einschließlich ungespeicherter Änderungen, mit gestoppten Clips. Über **Open** wieder öffnen. Das Backup enthält Quellenreferenzen, keine zweite Kopie aller ursprünglichen Medien. Diese müssen erhalten bleiben.

Eine stale oder abgebrochene Aktivierung kann ein bereits fertig geschriebenes Backup hinterlassen. Fertige Pakete/Backups werden nicht automatisch gelöscht. Cache-Verwaltung, Quoten und Delta-/Hash-Wiederverwendung über mehrere Deployments folgen später. Für Empfang und Entpacken wird zusätzlicher freier Speicher benötigt. Der Sender bereinigt seinen eigenen temporären Paketordner nach der Verteilung.

## Protokoll und Grenzen

- Control-Protokoll 1 mit optionaler **Deployment-Erweiterung Version 1**. Die Fähigkeitsprüfung erfolgt nach authentifiziertem, gepinntem Pairing. Neue Pakete verwenden Session-Schema 19 und benötigen Fluxelier 0.53 oder neuer auf dem empfangenden Node. Presentation-fähige Nodes melden die auswählbaren Feeds eines geprüften Presentation-Pakets. Definitionen für Videoeingänge reisen mit dem Set. Der Node öffnet die Geräte erst auf einen ausdrücklichen lokalen Start. [Live-Eingänge](LIVE_INPUTS.md)
- Höchstens **2 GiB Archiv**, maximal 2 GiB minus 32 MiB Mediendaten pro Export/Import, 2.048 Dateien und 4 MiB Session. Blöcke bis 64 KiB, strikt fortlaufende Offsets und verbindungsgebundene Transfer-ID. Keine automatischen Retries, Wiederaufnahme oder Übernahme einer alten Transfer-ID nach neuem Pairing.
- SHA256 des gesamten Archivs sowie innere Hashprüfung für Session und alle Medien; vorhandene Paketprüfung gegen unerwartete Einträge, Typfehler, Pfadtraversal und Symlinks. Remote-Namen steuern keine lokalen Pfade. Keine URL-Abrufe, Installationen oder Remote-Prozessstarts; Originaldateien bleiben erhalten.
- Verifikation läuft im Hintergrund; Status und Live-Steuerung können zwischen Transferblöcken weiterlaufen. Blockantworten enthalten nicht jedes Mal die gesamte Clip-Matrix. Je Verbindung höchstens ein empfangener oder bereiter Job. Senderseitig zehn Minuten Verifikationsbudget, einzelne Deployment-Anfragen höchstens 45 Sekunden. Aktivierung samt Backup ist ein separater serialisierter Befehl.
- Änderungen an Größe/Zeitstempel der bereitgestellten Quellen verhindern Aktivierung. Veröffentlichte Cache-Dateien sind als unveränderlich zu behandeln. Letzte Projekt-/Revisionsprüfung und Engine-Übernahme erfolgen gemeinsam auf dem UI-/Control-Besitzer. Bis dahin werden keine neuen Decoder gestartet.
- **Verified** bestätigt Paketintegrität und lokale Verfügbarkeit, kein vollständiges Dekodieren, Shader-Kompilieren oder Vorladen erster Frames. FFmpeg bleibt auf jedem Rechner separat einzurichten. Rechte und Attributionen importierter Quellen bleiben erhalten.

Nach Aktivierung können seit 0.35 [gemeinsam vorbereitete Node-Cues](NODE_CUES.md) verwendet werden. Weiter offen: deduplizierter Inhaltscache/Delta-Transfers, Cache-Verwaltung, kontinuierliche Media-Zeitbasis/Frame-Synchronisation und Remote-Monitorverwaltung. Seit 0.36 sind [Uhrabgleich und terminierte Cue-Starts](NODE_TIMING.md) verfügbar. Tests verwenden ausschließlich Loopback und generierte Dateien; sie belegen keine physische LAN-Datenrate oder Mehrrechner-4K-Leistung.

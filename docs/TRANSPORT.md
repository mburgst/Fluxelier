# Beat- und Startsteuerung · 0.10

## Bedienung

Das globale Tempo liegt zwischen 30 und 300 BPM, Standard 120. Eine Tempoänderung erhält die aktuelle Beat-Phase. Tap misst bis zu sieben Intervalle aus acht Betätigungen, mittelt sie und richtet die Phase auf einen ganzen Beat aus. Zwei Taps reichen für die erste Schätzung. Sehr kurze Doppelimpulse werden ignoriert; eine Pause über 2,2 Sekunden beginnt eine neue Messfolge. `Sync 1` setzt den Moment auf den Anfang eines Vierer-Taktes und plant wartende Starts für die nächste Rastergrenze neu.

Das Raster ist Immediate, nächster Beat oder nächster Vierer-Takt. Die Beat-Uhr läuft dauerhaft, unabhängig von aktiven Clips, Pause und Blackout. Es gibt noch keine wählbare Taktart. Tempo und Raster sind globale Sessionwerte und keine Undo-Schritte. Die Phase selbst wird nicht gespeichert.

Spaltenknöpfe über der Matrix starten alle belegten Zellen der betreffenden absoluten Spalte. Leere Zellen lassen bereits laufende Clips weiterlaufen. Die Knöpfe scrollen zusammen mit ihren Kacheln. Erlernte MIDI-Spaltenziele adressieren die jeweilige absolute Slotnummer. Vollständig leere Spalten erzeugen keine Änderung.

## Zustandsvertrag

- `Core/BeatClock.cs` misst monotone Zeit über einen injizierbaren `TimeProvider`. Tempoänderungen setzen einen neuen Anker bei gleicher Phase; es wird keine Wanduhrzeit verwendet. Nächster Beat/Takt bedeutet stets die nächste Grenze, auch bei einer Anforderung genau auf einer Grenze.
- `Core/PerformanceTransport.cs` hält höchstens eine `QueuedLaunch` je Ebene: stabile Ebenen-ID, Clip-ID und Zielbeat. Ein späterer Clipwunsch ersetzt nur diese Ebene. Ein Spaltenstart ersetzt den gesamten bisherigen Startplan.
- Vormerken verändert weder ActiveSlot noch Pause, Wiedergabeuhr oder PlaybackRevision. `ChangeKind.Transport` aktualisiert Matrix, Anzeige und MIDI-LEDs, löst aber keine Decoder-Synchronisierung und keine Speichermarkierung aus. Bei tatsächlich ausgeführtem Start gilt der bestehende Playback-Pfad.
- `AdvanceTransport()` läuft ausschließlich beim Control-Besitzer. Alle fälligen Starts eines Durchlaufs erhalten denselben Wiedergabe-Zeitstempel und genau ein Playback-Ereignis. Ein verspäteter Aufruf startet jeden fälligen Clip einmal; es gibt keine nachholenden Mehrfachstarts. Ohne Vormerkungen entsteht kein Startplan-Snapshot pro Timer-Tick.
- `Desktop/TransportPanel.cs` ruft den Scheduler mit einem 16-ms-DispatcherTimer auf und aktualisiert die kleine Beat-Anzeige. Die ganze Matrix wird nicht mit jedem Tick erneuert. UI und MIDI verwenden dieselben Core-Befehle.
- Tempoänderungen erhalten die Zielbeats. Ein Wechsel zwischen Beat und Takt plant wartende Starts an der nächsten neuen Rastergrenze; Immediate führt sie sofort gemeinsam aus. Tap kann eine fällige Grenze erreichen und den Start freigeben.
- Stop einer Ebene löscht ihre Vormerkung sofort; Stop all löscht alle. Cancel queued lässt laufende Clips unverändert. Pause und Blackout löschen Vormerkungen nicht. Ein später ausgeführter Clipstart beginnt von vorne und hebt die Ebenenpause auf.
- Strukturänderungen prüfen die wartenden IDs vor der UI-Benachrichtigung. Einfügen, Verschieben und Undo innerhalb derselben Ebene erhalten den Bezug. Löschen, Entfernen der Ebene und Wechsel in eine andere Ebene verwerfen ihn. Undo stellt verworfene Startwünsche niemals wieder her. Laden einer Session leert den Plan und setzt die Phase zurück.

## MIDI und Persistenz

`ControlAction` ergänzt Tempo, TapTempo, LaunchColumn, CancelQueued und SyncBeat; bestehende numerische Befehlswerte bleiben gleich. Ein absoluter BPM-Regler bildet 0–1 linear auf 30–300 BPM ab. Schaltbefehle nutzen die vorhandene CC-Flankenerkennung; Note-Off startet nichts. Eigene Zuordnungen haben weiterhin Vorrang vor dem APC-Profil.

APC-LEDs erhalten optional denselben Startplan. Vorgemerkte Clips werden vorübergehend mit der bestehenden Farb-/Helligkeitsnachricht hell bernsteinfarben angezeigt; PadColor wird nicht verändert. Nach Start oder Abbruch gelten wieder die konfigurierten Farben und der normale Live-Status. Die physische LED-Darstellung muss am Gerät geprüft werden.

Seit Schema 5 werden `TempoBpm`, `LaunchQuantization` und Transport-MIDI-Ziele gespeichert. Das aktuelle Schema 6 ergänzt optionale MIDI-Werteabholung und Bankziele; Versionen 1–5 bleiben lesbar. Fehlende Transportwerte werden zu 120 BPM/Immediate. Vorhandene Ressourcen-IDs aus Schema 4 bleiben erhalten. Ungültige Zahlen, unbekannte Rasterwerte und Spalten außerhalb des Slotlimits werden abgewiesen. Startplan, Beat-Phase und Tap-Historie werden nicht serialisiert. Neu gespeicherte Sessions benötigen VideoMixer 0.10 oder neuer.

MIDI-BPM-Regler unterstützen die optionale Werteabholung. Ein neuer Tap-/UI-Tempo-Wert erfordert beim nächsten Reglereingang erneutes Abholen. Banknavigation ist per MIDI-Learn zuweisbar und erhält alle wartenden Starts. Details: [MIDI_CONTROL.md](MIDI_CONTROL.md).

## Prüfungen und Grenzen

`TransportTests` nutzt eine manuelle monotone Uhr für Grenzzeitpunkte, Tempo/Tap/Sync, spätes Tick-Verhalten, Spalten über 16 Core-Ebenen, Stop/Abbruch, Verschieben/Undo, Schema-Migration und MIDI. Eine echte FFmpeg-Decoderprüfung bestätigt, dass Vormerken und Abbruch die laufende Instanz erhalten und erst die Freigabe den Decoder ersetzt.

Die GPU-/UI-Prüfung betätigt die echten Controls, prüft Wartemarkierungen, unveränderte pausierte Pixel, Bank-Spalten, Freigabe durch den DispatcherTimer, beide GPU-Ausgaben, Stop, Session-Roundtrip und das Layout bei 1100 × 720. Kontrollaufnahmen: `artifacts/transport-queued.png` und `artifacts/transport-compact.png`.

Das Startraster quantisiert die Startbefehle. Bei gewöhnlichen Datei-Starts liefert FFmpeg das erste Bild anschließend asynchron. Unter Last kann der UI-Timer den Start später freigeben. Im Entwicklungsbuild verwenden Video- und GIF-Loops mit **Set tempo** das Session-BPM auch für die Dauer jedes Durchlaufs. Tempoänderungen erhalten die laufende Loop-Phase. [Clip-Wiedergabe](CLIP_PLAYBACK.md) · [Beat-Effekte](BEAT_EFFECTS.md)

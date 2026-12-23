# MIDI-Werteabholung und Zuordnungen · 0.10

## Bedienung

Im MIDI-Tab schaltet **Pick up faders / knobs** zwischen direkter Werteübernahme und Werteabholung um. Die direkte Übernahme bleibt Standard, auch für alte Sessions. Mit Pickup greift ein absoluter CC-Regler erst nach Erreichen oder Überqueren des aktuellen Zielwertes. Die letzte Eingabe zeigt Quelle, Ziel, Wartezustand und die nötige physische Bewegungsrichtung. Eine Invertierung wird in dieser Richtung berücksichtigt.

Die Funktion gilt für Master-/Ebenendeckkraft, Effekt-Amount, Wet/Dry und BPM einschließlich des vorhandenen APC-Profils. Note-Eingaben und Schaltfunktionen werden nicht abgefangen. Lernbewegungen erstellen ausschließlich eine Zuordnung. Danach gelten die gleichen Pickup-Regeln wie für das Standardprofil.

**Manage mappings…** zeigt ausschließlich erlernte Zuordnungen. Das feste APC-Profil ist kein gespeicherter Mapping-Eintrag. Die Liste links lässt sich nach Gerät, MIDI-Kanal/Nummer und dem benannten Ziel durchsuchen. Sie zeigt bis zu acht Zeilen je Seite. Wertebereich und Entfernen stehen rechts neben der Liste. **Undo**, **Redo** und **Close** bleiben unten sichtbar. Gerätekanäle werden für Menschen als 1–16 angezeigt, intern weiterhin als 0–15 gespeichert.

**MIDI…** am belegten numerischen Effektregler öffnet die Verwaltung gefiltert auf diesen Parameter. Die Liste zeigt je Eingang, ob Pickup wartet, freigegeben ist oder der wirksame Wert außerhalb des eingestellten Bereichs liegt. **MIDI direct** kennzeichnet die direkte Übernahme. **Show all mappings** öffnet die gesamte Liste. Mit **Lock edits** bleibt die Liste einsehbar. **F12** schaltet auch aus diesem Fenster Blackout.

Für kontinuierliche CC-Ziele lassen sich Minimum/Maximum zwischen 0 und 100 % und die Invertierung gemeinsam übernehmen. Die Werte beziehen sich auf den normalisierten Zielparameter. Beispiel: BPM-Bereich 25–75 % entspricht 97,5–232,5 BPM. Minimum darf Maximum nicht überschreiten. Ein gleiches Minimum/Maximum bedeutet einen konstanten Zielwert; Pickup gibt diesen nur frei, wenn die Software bereits dort steht. Ein Ziel außerhalb des Bereichs bleibt gesperrt, bis der Softwarewert oder Bereich angepasst oder Pickup ausgeschaltet wird.

Entfernen stellt das Geräte-Standardziel wieder her, falls eines existiert. Range-Änderung und Entfernen sind jeweils ein atomarer Undo-Schritt. Undo/Redo verwenden den gemeinsamen Verlauf und die bestehenden Sperren während Import/Drag/Dateidialog. Sie stellen keine früheren Live-Werte wieder her.

**Learn controls…** öffnet die Lernziele für Transport, Spaltenstart und Bankwechsel. **Cancel learn** bleibt oben im Tab erreichbar. Mit **Learn bank ‹ / ›** lernt man relative Banknavigation per Note oder CC-Schaltflanke. Die Navigation wechselt zwischen den vorhandenen Slotgruppen und hält am jeweiligen Ende an. Der Bankwechsel zeigt die Gruppe in der Matrix und aktualisiert das APC-Standardprofil. Die horizontale Scrollleiste verschiebt ausschließlich die Ansicht. Erlernte Spaltenstart-Ziele adressieren die jeweilige absolute Slotnummer.

## Beat-Schnellwahl

Öffne in **Clip timing** das Menü **MIDI Learn…** und wähle **Learn 4 beats** oder **Learn 8 beats**. Drücke danach ein MIDI-Pad oder einen CC-Taster. Ein Note-On oder ein CC-Wert ab 64 lernt die Zuordnung. Der Lernimpuls dient allein dem Zuordnen. Bei CC wird der Taster nach einer Freigabe unter 64 erneut scharf. Danach verwendet die Schnellwahl die gewohnte CC-Flanke oder einen neuen Note-On.

Die Zuordnung folgt dem aktuell ausgewählten Video- oder GIF-Loop im VJ-Set. Ein laufender Beat-Loop setzt beim Wechsel an der aktuellen Wiedergabeposition fort. Mit **Lock edits** bleiben die gelernten Taster für Loops in **Set tempo** verfügbar. Die Umschaltung ändert ausschließlich die Beatlänge und läuft außerhalb des Undo-Verlaufs. MIDI Learn und die Timing-Editoren auf dem Bildschirm sind gesperrt.

Die Zuordnungen erscheinen als **Selected loop · 4 beats** und **Selected loop · 8 beats** in **Manage mappings…**. Sessions und portable Pakete speichern die Zuordnungen und die gewählte Beatlänge. Zum Öffnen eines Sets mit diesen Zuordnungen ist ein Build mit den MIDI-Zielen erforderlich.

## Look-Morphing starten

**Perform → Morph → Learn MIDI start** lernt ein MIDI-Pad per Note-On oder einen CC-Taster ab Wert 64. Der Lernimpuls ordnet die Taste zu. Note-Off bzw. ein CC-Wert unter 64 gibt sie für den nächsten Start frei. Die Taste ist ein Auslöser, deshalb greift sie ohne Fader-Pickup. Sie startet das im Set gewählte Paar sofort von A nach B über vier Beats. Die Zuordnung funktioniert bei geschlossenem Perform-Fenster und mit **Lock edits**. Set und Paket speichern das MIDI-Ziel **Perform · Start look morph (4 beats)**. Zum Öffnen eines Sets mit dieser Zuordnung ist ein Build mit dem neuen MIDI-Ziel erforderlich. [Look-Morphing](PERFORMANCE_CONTROLS.md#look-morphing)

## Verarbeitung

- `MixerEngine.ApplyMidi(message, profileTarget)` wählt zuerst eine erlernte Zuordnung, andernfalls das vom Host aufgelöste Profilziel. `ApplyMappedMidi` bleibt als Variante ohne Profilziel verfügbar. Gerätebibliothek und APC-Protokoll bleiben außerhalb des Core.
- `Core/MidiControl.cs` verwaltet flüchtige Zustände nach Gerätebezeichnung, Nachrichtentyp, Kanal und Nummer. Ziel, Wertebereich und Invertierung sind Bestandteil der Zustandsidentität. Die Zahl der Pickup-Zustände ist auf 4.096 begrenzt; ein Überlauf verwirft bekannte Positionen, ohne Werte zu setzen.
- Eine noch nicht abgeholte CC-Eingabe löst weder Execute noch Changed noch einen Undo-Schritt aus. Der Host aktualisiert die Eingabeanzeige separat. Die laufende GPU-Ausgabe und Session-Speichermarkierung bleiben erhalten.
- Die Toleranz beträgt einen MIDI-Schritt des konfigurierten Wertebereichs. Die Kreuzungsprüfung arbeitet in der physischen Reglerposition. Nach Freigabe folgt der Parameter dem tatsächlichen Wert; es wird keine Glättung oder künstliche Rampe eingefügt.
- Vor jeder weiteren Eingabe wird der aktuelle Softwarewert mit dem zuletzt beobachteten/gesetzten Wert verglichen. Bei Abweichung durch Maus, anderen Controller, Tap, Undo oder andere Steuerung werden Freigabe und bisherige Kreuzungsposition verworfen. Erst die neue Bewegung kann den neuen Wert abholen. Die Anzeige beschreibt den letzten Eingang, keine kontinuierlich abgefragte Hardwareposition.
- Mapping-Änderungen, Laden und `ResetMidiInput()` nach Refresh verwerfen Pickup-Positionen und CC-Schaltzustände. Entfernte Effekt-/Ebenenziele werden bei Strukturänderungen aus dem Pickup-Zustand entfernt. Undo eines entfernten Ziels stellt keine Hardwarefreigabe wieder her.
- Bestehende CC-Flankenerkennung gilt auch für vorige/nächste Bank. Unbekannte Geräte-/Kanal-/Nummer-Kombinationen werden angezeigt, aber nicht ausgeführt. Ungültige Nachrichten oder nicht mehr existierende Lernziele werden abgewiesen. Es gibt höchstens 4.096 erlernte Zuordnungen.

## Persistenz und Prüfung

Schema 6 ergänzt `MidiPickupEnabled` und die beiden Bankaktionen; bestehende numerische Aktionswerte bleiben erhalten. Versionen 1–5 werden migriert. Schema-5-Tempo und Ressourcen-IDs bleiben erhalten. Die Werteabholung ist standardmäßig aus. Physische Positionen, Freigaben, Eingabeanzeige und Schaltzustände werden nicht gespeichert. Neue Sessions benötigen Version 0.10 oder neuer.

Beim Laden sind doppelte Eingangszuordnungen und ungültige Wertebereiche (nicht endlich, außerhalb 0–1 oder Minimum größer Maximum) Fehler. Solche Dateien wurden von der bisherigen Lernoberfläche nicht erzeugt; handbearbeitete Dateien müssen ggf. korrigiert werden. Ungültige Dateien ersetzen die laufende Session nicht.

`MidiControlTests` prüfen Warten/Kreuzung/Toleranz, Maus-/Mehrcontroller-Übernahme, Geräte-/Kanaltrennung, Invertierung, begrenzte/konstante Bereiche, alle kontinuierlichen Zielarten, Profilpriorität, Entfernen/Undo, Bankgrenzen, CC-Flanken, ungültige/stale Änderungen und Schema-Roundtrip. GPU-/UI-Tests durchlaufen dieselben Eingabehandler ohne echte Geräte, vergleichen wartende Pixel, prüfen die Wirkung auf Vorschau und Ausgabe sowie Lernen, Verwaltungsfenster, Suche/Seiten, Range-Apply, Entfernen/Undo und Sessionladen.

Es wurden keine neuen Pakete oder Hardwareprotokolle eingeführt. Physische LPD8-/APC-Tests, Reglertoleranz unter realem Rauschen, native Tastatur-/Touch-Bedienung und Controller-Wiederanschluss bleiben separat zu prüfen. Keine Unterstützung relativer Encoder, MIDI-Clock, motorisierter Fader, automatischen Hotplugs oder geräteübergreifend portabler Mapping-Dateien. Gleichnamige Geräte sind im bestehenden Namen-basierten Adressmodell nicht unterscheidbar.

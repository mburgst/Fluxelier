# Bearbeitung und Verlauf · 0.10

## Vertrag

Der Verlauf enthält höchstens 100 Bearbeitungsschritte und ist nicht Teil der Sessiondatei. Neue Bearbeitungen verwerfen den Redo-Zweig; fehlgeschlagene Operationen und reine Live-Steuerung tun das nicht. Laden und Demo-Initialisierung leeren den Verlauf. Core-Methoden bleiben synchron und werden vom einzigen UI-/Control-Besitzer aufgerufen.

Tempo, Startraster, Tap, Sync und vorgemerkte Starts gehören zur Live-Steuerung und erzeugen keine Undo-Schritte. Vormerkungen folgen stabilen Clip-IDs innerhalb derselben Ebene. Löschen, Ebenenwechsel und Stop verwerfen sie; Undo stellt verworfene Startwünsche nicht wieder her. Vormerken verändert laufende Decoder und PlaybackRevision nicht. Siehe [TRANSPORT.md](TRANSPORT.md).

Seit 0.10 sind MIDI-Wertebereiche/Invertierung und Entfernen einer Zuordnung atomare Bearbeitungsschritte. Sie erhalten aktuelle Parameter und Wiedergabe, verwerfen jedoch bekannte Hardwarepositionen und Schaltzustände, damit nach Undo erneut abgeholt wird. Die globale Pickup-Einstellung ist eine gespeicherte Live-Einstellung ohne Undo-Schritt. Das Verwaltungsfenster verwendet denselben Undo-/Redo-Verlauf und dieselben Import-/Drag-Sperren wie das Hauptfenster. Siehe [MIDI_CONTROL.md](MIDI_CONTROL.md).

Seit 0.6 umfasst ein Anordnungssnapshot auch die Ressourcenliste. Quellenimport und unbenutzte Quellen entfernen sind eigene Undo-Schritte. Einfügen aus der Bibliothek verändert die Ressourcen nicht; Undo der Platzierung lässt sie für eine spätere Verwendung bestehen. Direkter Matriximport registriert Quellen und Clips in einem gemeinsamen Schritt. Quellen-IDs sind persistent; die Laufzeit-Zwischenablage kann beim Einfügen in eine andere Session neue Ressourcenreferenzen erhalten.

Seit 0.7 ist Relinking ein eigener atomarer Pfad-Befehl. Er verändert alle Platzierungen der betroffenen Ressourcen, erhält aber deren tatsächliche Clip-/Effektobjekte. Undo/Redo schreibt ausschließlich die vorherigen/neuen Pfade und überschreibt keine inzwischen geänderten Live-Werte. Der Medienpool erfasst den Startpfad separat und erneuert nur betroffene aktive Decoder; dies startet deren Medienposition von vorne, erhält jedoch Pause und Ebenenuhr. Gestoppte Clips bleiben gestoppt. Eine Dateiauswahl mit unverändertem Pfad erzeugt keinen Verlaufsschritt.

`Core/EditHistory.cs` speichert gezielt Anordnungen, Effektketten und geänderte Werte. Anordnungen enthalten Kopien der Slotlisten, aber dieselben Ebenen-/Clip-Instanzen. Es werden keine vollständigen Projekte serialisiert und keine Video-/Bilddaten kopiert. Beim Wiederherstellen wird die aktuell laufende Clip-ID erneut innerhalb derselben Ebene gesucht. Wenn sie dort noch existiert, bleiben Uhr, Pause und PlaybackRevision unverändert. Entfernte, gestoppte oder über Ebenengrenzen verschobene aktive Clips werden nicht neu gestartet. Der Medienpool behält dadurch bei gleichbleibender Quelle seine Decoderinstanz.

Effektstruktur-Schritte behalten vorhandene Effektobjekte und IDs. Entfernte MIDI-Zuordnungen werden beim Undo wiederhergestellt, Redo verwendet dieselben damals erzeugten IDs. Live-Parameteränderungen an erhaltenen Objekten überleben reine Anordnungs-/Strukturschritte. Manuelle Amount-/Mix-/Bypass-Änderungen laufen über `EditEffect`; `Execute` bleibt für Launch/Stop und Live-/MIDI-Parameter ohne Verlauf. Manuelle Effektwerte werden beim Undo ausdrücklich auf ihren vorherigen Wert gesetzt, auch wenn inzwischen ein MIDI-Regler denselben Parameter verändert hat.

Regler-Schritte desselben Parameters werden zusammengefasst, solange zwischen zwei Änderungen weniger als eine Sekunde liegt. `EndEditGroup` trennt Gesten beim Loslassen; diskrete Strukturaktionen, Undo und Redo trennen ebenfalls. Clip-Blend-Modus, Padfarbe, Benennung und MIDI-Learn sind eigene Schritte. Master-/Ebenendeckkraft, Mute, Blackout, Pause, Banknavigation, Medienqualität und Sessionname sind bewusst keine Bearbeitungsschritte dieses Verlaufs.

## Clip-Zwischenablage

`Core/ClipEditing.cs` erstellt beim Kopieren unabhängige Momentaufnahmen der markierten Clips in ursprünglicher Slot-Reihenfolge. Jede Einfügung dupliziert erneut die Clip- und Effekt-IDs. Name, Blend-Modus, Padfarbe, Herkunft und Attribution bleiben erhalten; Quelldateien bleiben Referenzen auf dieselben Dateien. Keine Kopie übernimmt MIDI-Zuordnungen. Spätere Änderungen am Original beeinflussen die Zwischenablage nicht. Einfügen nutzt dieselbe atomare 64-Slot-Planung wie Import/Drag; keine Verteilung auf andere Ebenen.

Gruppenlöschen prüft alle IDs vor der Mutation. Stale Auswahlen werden vollständig abgelehnt. Undo stellt Referenzen und zugehörige Effekt-Mappings wieder her, aber keine frühere Wiedergabe. Die Zwischenablage ist anwendungsintern, kann wiederholt und auch nach dem Laden einer anderen Session verwendet werden; native Dateipfade werden nicht in die Windows-Zwischenablage geschrieben.

## Effekt-Presets

`Core/EffectPresets.cs` enthält acht eigene Rezepte (seit 0.24 einschließlich Soft glow und Neon halo) und ein unabhängiges Dateiformat (Version 2, `.vfx.json`; Version 1 bleibt lesbar). Es enthält ausschließlich Name, Reihenfolge, Effekttyp, Amount, Mix, Enabled, benannte Parameter und Ketten-Bypass; keine Clip-/Effekt-IDs, Pfade oder MIDI-Zuordnungen. Jede Anwendung erzeugt neue IDs. Replace ist inklusive Ketten-Bypass ein einzelner Undo-Schritt, Append erhält die bestehende Kette samt IDs und Bypass. Das 16-Stufen-Limit wird vor jeder Änderung geprüft.

Dateien sind auf 256 KiB begrenzt. Unbekannte Versionen/Typen, ungültige Zahlen und überlange Ketten werden abgewiesen. Export erstellt vor dem ersten Await eine Momentaufnahme und ersetzt die Zieldatei erst nach erfolgreichem Schreiben einer temporären Datei. Der UI-Import bindet sich vor dem Dateidialog an Projekt und Zieladresse; ein verschwundenes Ziel oder ein inzwischen anderes Projekt wird nicht verändert.

## Prüfung und nächste Schritte

Seit 0.26 ergänzt **Browse library…** eine persistente persönliche Bibliothek mit Tags, Favoriten, Archiv und isolierter GPU-Demovorschau. Bibliotheksaktionen sind von Session-Undo und Dirty-State unabhängig; Replace/Append behalten den bestehenden Bearbeitungsvertrag. [PRESET_LIBRARY.md](PRESET_LIBRARY.md).

Unit-/Medientests prüfen Verlaufslimit, Branching, keine Teiländerungen, unabhängige Kopien, Preset-Dateien, MIDI-IDs, Bypass, erhaltene Live-Werte und echte Decoderidentität bei Undo/Redo. GPU-Prüfungen vergleichen Bilder nach Preset/Undo und Umordnen/Undo, außerdem beide Ausgabeflächen und die UI-Befehle für Kopieren/Einfügen/Löschen.

Offen bleiben physische Maus-/Touch-Gesten der neuen Befehle, Dateidialogbedienung und dauerhaft gespeicherter Verlauf. Die gemeinsame Medien-/Ressourcenbibliothek ist seit 0.6 vorhanden. Der Effekteditor verwendet einen einzigen äußeren Scrollbereich; Presets sind einklappbar, damit die aktiven Stufen Platz behalten.

# Effekt-Preset-Bibliothek · 0.26

**Effects → ••• → Browse library…** öffnet die Bibliothek für die gewählte Clip-, Ebenen- oder Master-Kette. Die bisherige schnelle Auswahl und die direkten `.vfx.json`-Dateibefehle bleiben verfügbar.

## Finden und vergleichen

- Suche über Name, Tags und enthaltene Effekte; mehrere Suchwörter müssen alle vorkommen. Beispielsweise findet `soft bloom` das Preset **Soft glow**.
- Filter **All presets**, **Included**, **My presets**, **Favorites** und **Archived**. Favoriten stehen zuerst, danach alphabetisch.
- Zwei animierte GPU-Ansichten zeigen denselben wählbaren Demo-Generator vor und nach der Kette. Der Renderer berücksichtigt Reihenfolge, benannte Parameter, Amount, Wet/Dry, Stufen- und Ketten-Bypass einschließlich Mehrpass-Bloom.
- Diese Vorschau verwendet eigene Engines, Uhr und Medienverwaltung auf dem UI-Besitzer. Sie startet keine Live-Clips und bearbeitet keine Session. Sie zeigt einen Demo-Generator, nicht das gewählte Video oder den aktuellen Master-Mix. Beide Ansichten rendern getrennt; ihre Frames sind nicht synchron garantiert.
- Die Effektreihenfolge darunter zeigt den Bypass-Zustand, Amount und Wet/Dry pro Stufe. Ab 0.55.1 scrollt diese Liste separat. Demo-Auswahl, Favorit und Verwaltungsaktionen bleiben dabei sichtbar. **Close**, **Append** und **Replace** stehen in der festen Fußleiste mit 44 DIP hohen Schaltflächen.

## Eigene Presets

**Save current…** kopiert die aktuelle Zielkette beim Klick. Im folgenden Dialog Name (1–128 Zeichen) und bis zu acht durch Kommas getrennte Tags (je höchstens 32 Zeichen) vergeben. MIDI-Änderungen während des Namensdialogs verändern diese Momentaufnahme nicht. Jeder Speichervorgang erzeugt ein neues persönliches Preset mit eigener Bibliotheks-ID.

**Edit details…** ändert Namen und Tags eines persönlichen Presets. **Archive** blendet es aus; im Filter **Archived** lässt es sich mit **Restore** zurückholen. Archivierte Presets lassen sich betrachten und exportieren, erst nach Wiederherstellung anwenden. Eingebaute Rezepte können favorisiert und exportiert werden; sie werden nicht umbenannt oder archiviert. Zum Ableiten eines eigenen Rezepts die Kette anwenden, bearbeiten und als neues Preset speichern.

**Import…** liest `.vfx.json` (Format 1 oder 2) und speichert eine unabhängige Bibliothekskopie. **Export…** schreibt Format und Effektwerte des gewählten Presets; Bibliotheks-Tags, Favoriten, IDs und Archivstatus bleiben lokal. Keine Fremddatei wird beim Archivieren entfernt. Ein leerer Effektstapel ist zulässig; Replace mit diesem Preset leert die Zielkette.

## Übernehmen und Speichern

**Replace** ersetzt die Zielkette samt Ketten-Bypass. **Append** hängt Stufen an und erhält bestehende IDs, MIDI-Zuordnungen und Ketten-Bypass. Jede Übernahme ist ein Undo-Schritt und erzeugt unabhängige Effekt-IDs. Maximal 16 Stufen pro Kette; bei Überfüllung wird nichts verändert. Die Oberfläche bindet sich an das ursprüngliche Projekt und die konkrete Zielliste. Ein neu geladenes Projekt mit identischen IDs oder ein ersetztes Ziel kann nicht versehentlich bearbeitet werden. Eine gültige laufende Parameteränderung wird bei Append erhalten, bei bewusstem Replace durch das Preset ersetzt.

Bibliotheksaktionen speichern sofort in `%LOCALAPPDATA%\VideoMixer\effect-presets\library.json`. Der vorhandene Datenpfad bleibt aus Kompatibilitätsgründen VideoMixer benannt. Das reine Öffnen schreibt nichts. Bibliotheksformat 1 ist unabhängig von Session-Schema 9 und Effekt-Presetformat 2; Sessions und `.mixpack` enthalten angewandte Ketten, nicht die persönliche Bibliothek. Vor einem Rechnerwechsel einzelne Presets exportieren oder die geschlossene Bibliotheksdatei sichern. Bibliotheksänderungen gehören nicht zum Session-Undo und lösen keine Session-Speicherrückfrage aus.

Die Bibliothek ist auf 128 persönliche Einträge einschließlich Archiv und 4 MiB begrenzt. Validierung, temporäre Datei und atomare Ersetzung schützen abgeschlossene Dateien. Ein Schreib-Lock und Dateifingerabdruck erkennen konkurrierende Fluxelier-Instanzen: Bei Konflikt **Reload** verwenden und die Aktion wiederholen; keine automatische Zusammenführung oder stilles Überschreiben. Beschädigte/zu große Dateien blockieren persönliche Schreibaktionen bis zum erfolgreichen Reload; eingebaute Presets bleiben erreichbar. Keine automatische Reparatur oder Löschung. Schließen bricht noch nicht veröffentlichte Dateioperationen ab; bereits abgeschlossene Bibliotheksspeicherungen bleiben bestehen.

## Grenzen und Prüfung

Die animierten Vorschauen erzeugen zwei zusätzliche kleine GL-Kontexte; keine Aussage zur Mehrfach-4K-Leistung. Es gibt noch keine Vorschau eigener Medien, Preset-Automation, automatische Katalogsynchronisierung zwischen Nodes oder permanente Archivlöschung in der UI. Alle Inhalte und der Code dieser Erweiterung sind eigene MIT-Arbeit, ohne neue Pakete oder native Werkzeuge.

Offline-Tests prüfen Persistenz, unabhängige Kopien, Suche, Metadaten, Archiv, Limits, Abbruch, beschädigte Dateien, konkurrierende Writer und `.vfx.json`-Kompatibilität. GPU/UI-Tests verwenden eigene Video-Fixtures, tatsächliche Kontrollaktionen und Pixelproben: zwei isolierte Renderansichten, unveränderter pausierter Live-Decoder, Replace/Append/Undo, Kapazitätsgrenzen und ungültig gewordene Ziele. Native Datei-Picker und physische Touch-/Controllerbedienung werden nicht automatisiert nachgewiesen.

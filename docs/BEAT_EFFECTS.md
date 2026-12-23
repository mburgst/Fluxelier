# Beat pulse und Beat motion · 0.28

Eigene Implementierung der verbreiteten Idee tempoabhängiger Modulation. Keine übernommenen Programme, Effektshader oder Assets. Beide Effekte sind über die Effektsuche an Clip, Ebene oder Master einsetzbar, frei sortierbar und MIDI-erlernbar.

## Bedienung

- **Cycle:** ¼, ½, 1, 2, 4 oder 8 Beats pro vollständigem Durchlauf. BPM/Tap/Sync stammen aus dem vorhandenen Transport.
- **Waveform:** Sine, Triangle oder Gate. Der Zyklus beginnt am Maximum. Phase verschiebt ihn um 0–360°; Gate width ist der helle/aktive Anteil von 5–95% und wirkt nur auf Gate.
- **Beat pulse / Depth:** Tiefe 0 ist neutral; bei 100% reicht der Puls bis null. Brightness dunkelt RGB ab und hält Alpha; Opacity verändert vormultipliziertes RGB und Alpha gemeinsam und gibt darunterliegende Ebenen frei.
- **Beat motion / Travel:** Zoom von Originalgröße bis maximal 2×, Rotation bis ±90°, Pan X/Y bis ±50% der Bildbreite/-höhe. Der eingestellte Travel-Wert skaliert diese Auslenkung. Außerhalb des Bildes bleibt es transparent. Zoom beginnt groß und atmet zur Originalgröße; Pan/Rotation bewegen sich beidseitig um die Mitte.
- **Light Leak / Beat animation** (ab 0.67.0) verwendet dieselben Beat-Parameter für einen rotgoldenen Lichteinfall. Regle die Bewegung und das Pulsieren separat von der Gesamtstärke. [Light Leak](EFFECTS.md#light-leak-und-tilt-shift)
- Wet/Dry, einzelne Stufen und ganze Ketten lassen sich wie gewohnt mischen bzw. umgehen. Die vier mitgelieferten Beat-Presets sind eigenständige Rezepte in der Preset-Bibliothek.

## Implementierungsvertrag

`BeatModulation.Evaluate` ist rein und arbeitet mit double-Präzision. Der Renderer liest den Beat einmal pro GL-Frame und lädt nur den berechneten Wellenwert in die neuen eigenen Shader. Keine History-/Dirty-Ereignisse, keine Änderungen gespeicherter Effektwerte und keine pro Frame erzeugten Parameter-Dictionaries. Nulltiefe/-Travel und Wet/Dry=0 sparen den Pass. Keine zusätzlichen FBOs.

Tempoänderungen behalten die Phase; Tap/Sync richten sie nach den bestehenden Transportregeln aus. Alle Effektbereiche verwenden den globalen Session-Beat. Pausieren einer Quelle pausiert deren Bild/Zeit, nicht die Beat-Effekte. Die eigenständige Clip-Vorschau verwendet ihren eigenen Beat mit dem bei Öffnung übernommenen BPM; sie ist keine phasensynchrone Vorstufe des Livesignals. Preview und Live-Ausgabe rendern auf derselben Session-Uhr, ohne Frame-Synchronitätsgarantie. Netzwerk-Nodes haben weiterhin eigene Uhren.

Benannte Werte verwenden `EditEffect`/`Execute` und vorhandenes MIDI-Pickup. Kopien/Presets erhalten unabhängige Effekt-IDs und immutable Werte. Session-Schema 9 und Presetformat 2 bleiben unverändert; ältere Fluxelier-Versionen ohne diese Effekttypen können solche Sets/Presets nicht laden. Bestehende Strobe-Effekte behalten ihren zeitbasierten 1–20-Hz-Vertrag.

Kein allgemeiner LFO auf beliebigen Parametern, keine Audioanalyse, keine Netzwerk-Tempo- oder Hardware-MIDI-Clock-Synchronisation in dieser Erweiterung. Der allgemeine Modulatorgraph ist in [ALTERNATIVES_REVIEW.md](ALTERNATIVES_REVIEW.md) vorbereitet.

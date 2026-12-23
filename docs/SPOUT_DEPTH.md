# Spout und modellbasierte Tiefe

## Spout-Ein- und Ausgabe unter Windows

Im Hauptfenster **Live inputs… → Spout I/O…** öffnen. Unter **Spout input** einen Sender aus der Liste wählen oder seinen exakten Namen eingeben. **Place clip** fügt ihn am ausgewählten Matrixplatz ein. Ein lokaler Launch öffnet den Empfänger. **Retry input** wiederholt einen fehlgeschlagenen Empfang. Mehrere laufende Platzierungen desselben Senders nutzen einen gemeinsamen Empfänger. Bis zu vier Sender können gleichzeitig aktiv sein oder auslaufen.

Unter **Program output** den Sendernamen und 720p oder 1080p wählen und **Start sending** drücken. Der Stream enthält den gemischten Program-Canvas einschließlich Master-Effekten, Master-Fader und Blackout. Die Pixelauflösung ist unabhängig von der Größe des Program-Bereichs. Bei abweichendem Canvas-Seitenverhältnis füllen schwarze Ränder das 16:9-Bild. Projektionsprofile und deren Kalibrierung gelten für die jeweiligen gemappten Ausgaben. **Stop** entfernt den Sender. Ein gestarteter Sender bleibt beim Schließen des Spout-Dialogs aktiv und endet beim Schließen des Hauptfensters.

Die Windows-x64-Bridge verwendet SpoutDX 2.007.018 und D3D11-Freigabetexturen. Sie tauscht mit dem Avalonia-Renderer über einen begrenzten CPU-Transfer aus. Ein- und Ausgabe verarbeiten bis zu 30 Bilder/s. Die Eingabe unterstützt 8-Bit-RGBA/BGRA/BGRX bis 2.073.600 Pixel mit maximal 1920 Pixeln pro Seite. Das Teilen setzt kompatible Grafikadapter und dieselbe Windows-Sitzung voraus. Ausgabe und Empfänger gehören zur jeweiligen lokalen Fluxelier-Instanz.

Schema 23 speichert die Spout-Quelle als exakten lokalen Sendernamen und öffnet sie gestoppt. Im portablen Paket steht die Bindung im Set-Manifest. Die Matrix dient zum lokalen Starten von Spout-Clips im VJ-Modus.

## Modellbasierte Tiefeneffekte

Im Effektkatalog **Model depth** öffnen. Die Effekte können in Clip-, Ebenen- und Master-Ketten eingesetzt werden.

- **Depth Fog** färbt Bildbereiche ab einer relativen Entfernung ein. Dichte, Start, Verlauf und RGB-Farbe sind einstellbar.
- **Depth Focus** verwischt Bildbereiche vor und hinter dem gewählten Fokus. Fokusdistanz, Fokusbereich und Radius sind einstellbar.
- **Depth Map** macht die relative Tiefe als Graustufen sichtbar. Nahe Bereiche erscheinen heller.
- **Depth Mask** stellt Bildbereiche anhand derselben relativen Tiefenschätzung frei. Im Clip- oder Ebeneneffekt wird die Mischung darunter durch die transparenten Bereiche sichtbar. In der Master-Kette wirkt die Maske auf die gesamte Mischung.

### Vorder- oder Hintergrund freistellen

**Model depth → Depth Mask** in der gewünschten Effektkette hinzufügen. Mit **Keep** wählst du **Foreground** oder **Background**. **Depth cutoff** setzt die Grenze auf der relativen Skala von nah (0 %) bis fern (100 %). **Feather** regelt die Breite des weichen Übergangs um diese Grenze. Bei 0 % ist die Trennung hart. **Strength** und **Mix** dosieren die Freistellung. Für den Einstieg sind Vordergrund, eine Tiefengrenze von 50 % und ein Übergang von 15 % eingestellt.

Für eine Kamerafreistellung legst du den gewünschten neuen Hintergrund in der Mischreihenfolge unter die Kameraebene und setzt die Maske auf deren Clip oder Ebene. Wähle die Grenze im laufenden Bild. Die Tiefe wird relativ für das jeweilige Eingangsbild geschätzt und kann sich bei einer anderen Kameraposition, Bildkomposition oder Beleuchtung verschieben. Die Effektparameter werden mit Set und Preset gespeichert. Zum Öffnen eines gespeicherten **Depth Mask**-Effekts ist ein Build mit diesem Effekttyp erforderlich.

### Tiefenkarte und Ressourcen

Fluxelier wertet Depth Anything V2 Small lokal mit der vorhandenen ONNX Runtime aus. Das Modell verarbeitet das Bild am jeweiligen Effekt-Eingang. Die Auflösung der Inferenz beträgt typischerweise 224 × 126 Pixel bei 16:9. Die Abtastung läuft zeitversetzt mit einer begrenzten Warteschlange. Während Modellstart und fehlender aktueller Karte bleibt der Effekt-Eingang sichtbar. Bypass, Quellenwechsel, Blackout und Kontextabbau verwerfen die zugehörigen Karten. Die Skala bezieht sich auf die geschätzte Entfernung innerhalb des Bilds. Eingabepixel bleiben lokal.

Die mitgelieferte Modell- und Bridge-Datei werden beim Bauen lokal kopiert. Der Windows-x64-Build benötigt für die Bridge einen SSSE3-fähigen Rechner. Herkunft, Lizenz und Prüfsummen stehen in den [Drittanbieterhinweisen](../THIRD_PARTY_NOTICES.md).

## Prüfung

- `Fluxelier.exe --smoke-test <report.json> spout-depth` nutzt generierte Bilder, den SpoutDX-Transfer und das echte Modell. Geprüft werden Vorder-/Hintergrundmaske, weiche Transparenz über einer zweiten Ebene, Mix, Master, Blackout, Bildorientierung, Bypass und Signalverlust.
- `Fluxelier.Node.exe --smoke-test <report.json> show-rehearsal` prüft die kompakte Cue-UI, simulierte APC-Eingaben und die authentifizierte Node-Steuerung über Loopback. Falls eine zweite Anzeige vorhanden ist, wird dort das Node-Ausgabefenster geöffnet.

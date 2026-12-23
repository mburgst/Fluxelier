# Effektketten · Fluxelier

## Vertrag

Eine Quelle wird zuerst durch ihre Clip-Kette und danach durch die Ebenenkette geschickt. Anschließend wird sie mit Ebenendeckkraft und dem Blend-Modus des Clips in die Komposition gemischt. Bei aktivem A/B erhält jedes fertige Gruppenbild seine eigene Effektkette vor dem Crossfader. Outside-Ebenen kommen danach hinzu. Die Master-Kette bearbeitet die fertige Komposition, danach folgen Master-Deckkraft und Blackout. [Gruppeneffekte](SHOW_PLAYBACK.md#gruppeneffekte-bearbeiten)

Jede Kette enthält maximal 16 `EffectDefinition`-Instanzen. Die regulären Effekte laufen in Listenreihenfolge. Hand cutout verarbeitet die Kameraquelle vor den Ketten. Jede Instanz hat eine stabile ID, Typ, Enabled, Amount, Mix und benannte Parameter. Parameter sind normalisiert (0–1), nicht-endliche Werte werden abgewiesen. Ein deaktivierter Effekt oder Mix = 0 benötigt keinen Effekt-Durchlauf. Auch eine gesamte Kette lässt sich deaktivieren.

Clip-, Ebenen- und Gruppenketten gehören zu ihrer jeweiligen stabilen ID. Clipwechsel beeinflussen keine Ebenen-/Master-Kette. Bearbeitung eines inaktiven Clips startet ihn nicht. Änderungen an aktiven Ketten wirken live. Kopieren dupliziert Parameter und Reihenfolge mit neuen IDs. Entfernen eines Clips, einer Ebene oder einer Effektinstanz entfernt verwaiste MIDI-Zuordnungen.

## Zuständigkeiten

- `VideoMixer.Core/Effects.cs`: Katalog, normalisiertes Modell, Effektadressen.
- `VideoMixer.Core/MixerEffects.cs`: Hinzufügen, Entfernen, Reihenfolge, Kopieren und Ketten-Bypass.
- `VideoMixer.Core/EffectPresets.cs` enthält die eingebauten Rezepte. Preset-Dateiformat 2 liest auch Version 1 und unterstützt validiertes Laden/Speichern und atomare Anwendung.
- `VideoMixer.Core/EditHistory.cs`: Undo/Redo mit erhaltenen IDs und MIDI-Zuordnungen; manuelle Parameter über `EditEffect`, Live-/MIDI-Änderungen über `Execute`.
- `VideoMixer.Core/ProjectStorage.cs` validiert und speichert Schema 25 und migriert Schema 1–24. Benannte Effektparameter wurden in Schema 9 eingeführt. Beat pulse und Beat motion verwenden die Session-Beat-Uhr.
- `VideoMixer.Desktop/EffectRack.cs`: Editor für genau eine ausgewählte Kette. Die anderen Ketten bleiben aktiv.
- `VideoMixer.Desktop/Rendering/EffectShaders.cs`: eigene GLSL-Implementierungen, keine Drittanbieter-Shader.
- `VideoMixer.Desktop/Rendering/MixerSurface.cs`: Ausführung und Lebenszyklus der GPU-Ressourcen.

Der Renderer verwendet zwei wiederverwendbare Zwischenziele für die Effektstufen und zwei separate Kompositionsziele pro GL-Kontext. Zwischenziele enthalten vormultipliziertes RGBA. Farbeffekte rechnen mit geradem RGB und multiplizieren anschließend erneut mit Alpha; räumliche Effekte und Wet/Dry arbeiten auf vormultiplizierten Werten. Deckkraft wird erst beim Einmischen der Ebene angewandt. Shaderprogramme und Uniform-Locations werden gecacht. Texturen werden beim Größenwechsel neu angelegt und bei Kontextverlust neu erzeugt.

Clip- und Ebeneneffekte nutzen die jeweilige Wiedergabezeit der Ebene. Pause hält diese Uhr sowie Mediendecoder an; erneuter Launch setzt beides zurück. Gruppen- und Mastereffekte verwenden die kontinuierliche Kompositionszeit. Beide Ausgabeflächen nutzen dieselben Uhren und Decoder, haben aber eigene GL-Kontexte und Kompositionen; sie sind nicht frame-genau synchronisiert.

## Neue Effekte im Entwicklungsbuild

- **Alpha Contour** zeichnet Innen- und Außenkanten aus transparenten Bildbereichen. Farbe, Breite und weicher Rand lassen sich einstellen. Setze den Effekt hinter ein Keying, eine Maske oder eine Freistellung.
- **Directional Blur** verwischt entlang eines Winkels. **Radial Blur** arbeitet um einen verschiebbaren Mittelpunkt und bietet Zoom- und Drehunschärfe.
- **Color Curves** bietet je eine Kurve für Luma, Rot, Grün und Blau. Ziehe einen der fünf Stützpunkte vertikal im Diagramm oder stelle ihn am Regler ein. **3D LUT** lädt eine lokale `.cube`-Datei mit einer 3D-Tabelle von 2³ bis 33³. Farbwerte werden tetraedrisch interpoliert und in der Effektkette als SDR verarbeitet. Beide Effekte können die Korrektur über **Choose PNG mask…** auf einen Bildbereich beschränken.
- **Freeze** hält das erste Bild nach Aktivierung. **Beat Stutter** nimmt ein Bild pro Beat-Unterteilung auf und hält es für den eingestellten Anteil des Taktrasters. **Learn on/off** und **Learn** belegen Bypass und Regler per MIDI. **Motion Particles** schätzt die Richtung aus zwei verkleinerten Bildern und legt Partikel darüber. Die Richtung kann bei schnellen Wechseln oder texturarmen Flächen ungenau sein.
- **Custom filters → Import ISF filter…** übernimmt GLSL mit ISF-Header, einem Eingang namens `inputImage` und einem Renderpass. Unterstützt sind Float, Bool, Auswahlwerte und RGBA-Farbe. Die lokale Datei darf bis zu 32 KiB groß sein. Der Build prüft den Shader auf der GPU vor der Übernahme und speichert den Quelltext samt Metadaten in Session und Preset. Mehrpass-Shader, weitere Quellen, Audioeingänge und GLSL-Direktiven liegen außerhalb dieses Importformats. [ISF-Referenz](https://docs.isf.video/ref_json)
- **Position on image…** öffnet bei **Vignette** und **Tilt-Shift** ein Standbild des Effekteingangs. Die Griffe ändern Mittelpunkt und Radius beziehungsweise Lage, Breite und Winkel des Schärfebands. **Apply** übernimmt die Position in einem Undo-Schritt.
- **Add…** gruppiert Einzeleffekte nach Kategorien und durchsucht Namen und Beschreibungen. Der Stern speichert lokale Favoriten. **Recent** zeigt die zuletzt hinzugefügten Stufen der laufenden App. Am Regler stehen gespeicherter Wert, wirksamer Wert, Treiber und MIDI-Pickup.

## Effektkatalog mit 81 Einträgen

### Displacement

Unter **Distortion & geometry → Displacement** mit **Choose map image…** eine lokale Bilddatei öffnen oder unter **Generator map…** einen eingebauten visuellen Generator auswählen. Die Karte wird auf das Eingangsbild angepasst. Ihr Rotkanal steuert den horizontalen, ihr Grünkanal den vertikalen Abtastversatz. Bei Bildkarten liegt der Neutralpunkt für beide Kanäle bei 128. Transparente Bereiche einer Karte dämpfen den Versatz bis auf null. Außerhalb des Eingangsbilds wird der nächstgelegene Randwert verwendet.

**Strength** regelt den maximalen Versatz pro Achse. Bei 100 % sind es bis zu 20 % der kürzeren Bildseite, der Startwert ist 25 %. **Wet / dry** mischt das verzerrte Bild mit dem Original. Die Abtastung verschiebt Farbe und Alpha gemeinsam. Generatoren werden direkt im Effekt ausgewertet und folgen der Uhr der Effektkette. **Clear** entfernt die Map. Die Auswahl der Map ist rückgängig zu machen und der Stärkeregler unterstützt MIDI und numerische Treiber.

PNG, JPEG, BMP, WebP und das erste GIF-Bild können als Bildkarte dienen. Fluxelier reduziert die Karte bei Bedarf auf höchstens 512 Pixel an der längsten Seite und ein komprimiertes Budget von 10 KiB. Sets, portable Pakete und Effektpresets enthalten die vorbereitete Karte bzw. den Generatornamen. Zum Öffnen einer gespeicherten **Displacement**-Stufe ist ein Build mit diesem Effekttyp erforderlich. Der Effekt arbeitet in einem GPU-Pass. Bildtexturen werden in ihrem GL-Kontext nach der aktiven Nutzung freigegeben.

### Color Replace

**Color Replace** ersetzt eine per Pipette gewählte Quellfarbe durch eine Zielfarbe. **Tolerance** setzt den Bereich der vollständigen Ersetzung, **Feather** den weichen Übergang zur Originalfarbe. Der Einzelpass erhält die bestehende Transparenz. [Pipette und Bedienung](MASKS_COLOR.md#selektiver-farbersatz)

### Depth Mask

**Model depth → Depth Mask** stellt den Vorder- oder Hintergrund transparent frei. **Depth cutoff** setzt die Grenze zwischen nah und fern, **Feather** glättet den Übergang. Der Effekt verwendet die vorhandene lokale Tiefenschätzung am Eingang der gewählten Effektstufe. [Bedienung und Tiefenkarte](SPOUT_DEPTH.md#vorder--oder-hintergrund-freistellen)

### Luma Mesh

Füge **Luma Mesh** im Tab **Effects** über **+ Add…** einem Clip, einer Ebene oder dem Master hinzu. Die Helligkeit des Eingangs hebt die Knoten eines perspektivischen Rasters an. **Render mode** wechselt zwischen Drahtgitter und gefüllter Oberfläche. Die übrigen Regler gelten in beiden Modi.

| Regler | Wirkung |
| --- | --- |
| **Strength** | Mischt das Ergebnis von 0 bis 100 % ein. |
| **Render mode** | **Wireframe** zeichnet die Rasterkanten. **Surface** füllt die Zellen mit der Quellfarbe und schattiert das Relief. |
| **Grid density** | Stellt unter **Parameters** 8 bis 48 Gitterzeilen ein. Die Zahl der Spalten folgt dem Seitenverhältnis und ist auf 96 begrenzt. |
| **Height** | Steuert unter **Parameters** den Höhenunterschied zwischen Schwarz und Weiß von 0 bis 55 % der Bildhöhe. Bei 0 bleibt das Raster flach. |
| **Tilt** | Neigt unter **Parameters** die Rasterebene von 0° bis 80°. Bei 0° blickst du frontal auf die Ebene. |

Ein GPU-Pass zeichnet das Relief in ein vorhandenes reduziertes Effektziel. Ein zweiter mischt Eingang und Relief mit vormultiplizierter Transparenz. Im Flächenmodus bestimmt ein Tiefenpuffer, welche Dreiecke bei einer Überlappung sichtbar sind. Vollständig transparente Aussparungen geben weiter hinten liegende Dreiecke frei. Die sichtbare Fläche übernimmt das Quell-Alpha. Im Drahtgitter bleiben die Bereiche zwischen den Linien bei voller Einmischung transparent. 0 % Strength, 0 % Wet / dry und Bypass überspringen beide Pässe.

Die Regler unterstützen Undo und MIDI-Learn. Numerische Regler lassen sich mit einem Driver verbinden. Ältere Luma-Mesh-Einstellungen öffnen im Modus **Wireframe**. Sets, Pakete und Presets mit gespeichertem **Render mode** benötigen Fluxelier 0.71.0 oder neuer. Sie verwenden Set-Schema 20 und Presetformat 2.

[Gemeinsame Renderziele](BLOOM.md#renderpfad-und-grenzen) · [Konzeptreferenz Mosh-Pro](https://moshpro.app/guides/effects/#luma-mesh)

### Pixel Sorting

Füge **Pixel Sorting** im Tab **Effects** über **+ Add…** einem Clip, einer Ebene oder dem Master hinzu. **Strength** mischt den vollständigen Effekt ein. Unter **Parameters** stehen drei Einstellungen zur Verfügung.

| Regler | Wirkung |
| --- | --- |
| **Sort direction** | **Horizontal** sortiert von links nach rechts, **Vertical** von oben nach unten. In jeder Strecke folgen dunklere vor helleren Bildzellen. |
| **Brightness threshold** | Sortiert ab der gewählten Helligkeit. Dunklere und vollständig transparente Zellen begrenzen die Strecken. |
| **Max streak length** | Begrenzt die Strecke auf 1 bis 20 % der jeweiligen Bildachse. |

Der Effekt ermittelt Reihenfolge und Grenzen auf einem Raster von höchstens 320 × 180 Zellen und versetzt die zugehörigen Bildbereiche bei der Rückmischung aus der Quelle in voller Auflösung. Der Renderer verwendet für Helligkeit und Sortierung die zwei vorhandenen reduzierten GPU-Ziele. Pro aktiver Stufe laufen bis zu drei GPU-Pässe. 0 % Strength, 0 % Wet / dry und Bypass überspringen alle Pässe. Sets, Pakete und Effekt-Presets mit Pixel Sorting benötigen Fluxelier 0.69.0 oder neuer. Sie verwenden Set-Schema 20 und Presetformat 2.

[Konzeptreferenz Glitch Lab](https://play.google.com/store/apps/details?id=com.ilixa.glitch) · [Konzeptreferenz Mosh-Pro](https://moshpro.app/guides/effects/#pixel-sort)

### Retro Palette

Füge **Retro Palette** im Tab **Effects** über **+ Add…** einem Clip, einer Ebene oder dem Master hinzu. **Strength** mischt den Look ein. Bei voller Stärke und vollem Wet/Dry liegen alle deckenden Pixel am Ausgang dieser Stufe auf der gewählten Palette. Die Stufe erhält das Eingangs-Alpha.

| Palette | Feste Farben in Fluxelier |
| --- | --- |
| **IBM EGA** | 16 Farben der BIOS-Standardpalette einschließlich Braun. [IBM EGA](https://bitsavers.trailing-edge.com/pdf/ibm/pc/IBM_Personal_Computer_Seminar_Proceedings/PC_Seminar_V02_N11_198411.pdf#page=7) |
| **Commodore 64 · PAL** | 16 RGB-Referenzfarben nach Philip Timmermanns Pepto-PAL-Annäherung für den analogen VIC-II. [Pepto PAL](https://raw.githubusercontent.com/VICE-Team/svn-mirror/main/vice/data/C64/pepto-pal.vpl) · [Timmermann zur Berechnung](https://www.pepto.de/projects/colorvic/) |
| **ZX Spectrum** | Acht Farbtöne bei normaler und erhöhter Helligkeit mit gemeinsamem Schwarz. In dieser sRGB-Darstellung entsprechen die Kanalstufen 205 und 255. [Sinclair BASIC Programming](https://worldofspectrum.org/ZXBasicManual/zxmanchap16.html) |
| **IBM CGA · Mode 4** | Schwarz mit hellem Cyan, Magenta und Weiß. Diese Auswahl entspricht Palette 1 mit hoher Intensität. [IBM Color/Graphics Monitor Adapter](https://bitsavers.org/pdf/ibm/pc/cards/Technical_Reference_Options_and_Adapters_Volume_2_Apr84.pdf#page=52) |
| **Amstrad CPC** | Die 27 Hardwarefarben als RGB-Gitter mit drei Stufen pro Kanal. [Amstrad Firmware Guide, Anhang V](https://www.cpcwiki.eu/imgs/e/ef/S968ap05.pdf) |
| **Game Boy · DMG** | Vier Helligkeitsstufen in den Grüntönen einer festen LCD-Annäherung. [Nintendo Game Boy Programming Manual](https://files.nekoblog.org/uploads/pdf/39999184-GameBoy-Programming-Manual.pdf#page=46) |
| **Sega Master System** | 64 Farben des Master-System-VDP als RGB-Gitter mit vier Stufen pro Kanal. [Sega Master System VDP](https://www.smspower.org/Development/SMSOfficialDocs) |

Unter **Parameters** wählt **Dithering** zwischen **Off**, drei geordneten Bayer-Rastern (2 × 2, 4 × 4 und 8 × 8), **Clustered dots** für gruppierte Rasterpunkte und **Random** für ein räumlich stabiles Zufallsmuster. **Dither strength** beeinflusst, wie häufig Zwischenfarben durch die zweite Palettenfarbe im Muster dargestellt werden. **Dither cell size** skaliert das Raster relativ zur Bildhöhe von 1 bis 12 Pixeln bei 1080p.

#### Eigene Paletten

Im Entwicklungsbuild nach 0.71.0 öffnet **Custom palette…** den Paletteneditor. Gib einen Namen und 1 bis 32 Farben als `#RRGGBB` oder `#RGB` ein. Die Farbfelder zeigen beim Tippen den jeweiligen Farbton. **Save and apply** speichert die Palette lokal und wendet sie auf den Effekt an. **Apply** übernimmt die aktuellen Farben für dieses Set. **Use system palette** schaltet zur zuvor ausgewählten Systempalette zurück. Die Dithering-Regler stehen in beiden Fällen unter **Parameters**.

Über **Effects → ••• → Retro palettes…** erreichst du dieselbe Bibliothek auch ohne ausgewählten Effekt. Wähle eine gespeicherte Palette, ändere Name oder Farben und bestätige mit **Save palette**. **Delete…** fragt vor dem Löschen des ausgewählten Eintrags nach. Sets, portable Set-Pakete und Effekt-Presets speichern Name und verwendete Farben in der Effektstufe. Sie behalten ihre Farben auch nach einer Umbenennung oder Löschung in der Bibliothek. Anwenden und Rückkehr zur Systempalette sind jeweils ein Undo-Schritt.

Unter **Export → Selected palette…** speicherst du einen Eintrag als `.palette.json`. **Export → Palette package…** schreibt die angehakten gespeicherten Paletten gemeinsam als `.palettepack.json`. Öffne auf dem anderen Rechner **Import…** und wähle die Datei. Ein Paket wird vollständig übernommen, wenn alle Einträge Platz haben. Bei Namenskollisionen erhalten die importierten Paletten einen Nummernzusatz wie **Ink (2)**. In der lokalen Bibliothek unter `%LOCALAPPDATA%/VideoMixer/retro-palettes/library.json` ist Platz für 128 Paletten.

#### Paletten automatisch erstellen

Öffne **Custom palette… → Generate…**. Mit **From image…** wählst du eine lokale PNG-, JPEG-, BMP-, WebP- oder GIF-Datei. Bei einem GIF wird das erste Bild gelesen. **Capture frame** übernimmt das Videobild am Eingang der gewählten Effektstufe in der Program-Vorschau. Das funktioniert auch bei pausierter Wiedergabe. Die Bibliothek unter **Effects → ••• → Retro palettes…** bietet die Erstellung aus einer Bilddatei.

Mit **Colors** wählst du die gewünschte Anzahl von 1 bis 32 Farben. **Original** und **With palette** zeigen dieselbe Aufnahme nebeneinander. **Zoom** vergrößert beide Ansichten von 100 bis 800 %. Ziehe bei vergrößerter Ansicht mit der linken Maustaste in einem der beiden Bilder, um denselben Ausschnitt bis an die Bildränder zu verschieben. **Center** zentriert beide Ansichten bei der gewählten Vergrößerung. Darunter kannst du **Dithering method**, **Dither strength** und **Dither cell size** ausprobieren. Die Zellgröße wird wie im Effekt in Pixeln bei 1080p angezeigt. Die Ergebnisansicht berechnet das Raster in der Aufnahmeauflösung. Häufige, deckende Farben erhalten bei der Analyse mehr Gewicht. Bei weniger verfügbaren Farben zeigt die Vorschau die vorhandenen Farbfelder an.

**Use colors** übernimmt die Farbfelder und deine Dithering-Änderungen in den Entwurf. **Save and apply** speichert die benannte Palette in der Bibliothek und übernimmt die Farben samt geänderter Dithering-Regler in einem Undo-Schritt in den Effekt. Die Dithering-Einstellungen werden mit dem Effekt im Set gespeichert. Die benannte Bibliothekspalette enthält ihre RGB-Farben.

Die Analyse arbeitet mit einer Aufnahme von höchstens 512 Pixeln an der längsten Seite. Bilddateien dürfen bis zu 64 MiB groß sein und bis zu 40 Megapixel enthalten. Die Bibliothek speichert die ermittelten RGB-Farben mit ihrem Namen.

Die Farbzuordnung und das Dithering laufen in einem GPU-Pass. 0 % Strength, 0 % Wet / dry und Bypass überspringen die Stufe. Die Systempaletten sind ab Fluxelier 0.69.0 verfügbar, eigene Farben ab dem Entwicklungsbuild nach 0.71.0. Beide verwenden Set-Schema 20 und Presetformat 2.

### Slit Scan

Füge **Slit Scan** im Tab **Effects** über **+ Add…** einem Clip, einer Ebene oder dem Master hinzu. Der Effekt teilt das Bild in 64 Streifen. An der Startkante zeigt er das aktuelle Bild. In der gewählten Richtung folgen Streifen aus zunehmend älteren Bildständen.

| Regler | Wirkung |
| --- | --- |
| **Strength** | Mischt den gesamten Effekt von 0 bis 100 % ein. |
| **Direction** | **Left to right** und **Right to left** ergeben senkrechte Streifen. **Top to bottom** und **Bottom to top** ergeben waagerechte Streifen. Die erste Kante zeigt jeweils den jüngsten Stand. |
| **Time span** | Wählt die maximale Zeitspanne von 0 bis 2 Sekunden. Beim Hinzufügen beträgt sie 1 Sekunde. Eine kürzere Zeitspanne hält schnelle Bewegungen enger zusammen. |

Der Verlauf füllt sich während der Wiedergabe. Solange eine angeforderte Bildzeit vor der ältesten verfügbaren Aufnahme im Zeitfenster liegt, verwendet der Streifen diese älteste Aufnahme. Dazwischen werden benachbarte Aufnahmen anhand ihrer Zeitstempel überblendet. Änderungen an Richtung oder Zeitspanne nutzen den vorhandenen Verlauf direkt. Clip- und Ebeneneffekte halten diesen Verlauf bei pausierter Quelle. Master-Effekte folgen der laufenden Renderer-Zeit.

Pro Effektzweig und GL-Kontext verwendet Slit Scan eine RGBA8-Textur mit bis zu 25 Bildkacheln von höchstens 240 × 135 Pixeln. Zwischen Aufnahmen liegen mindestens 1/12 Sekunde. Pro Frame läuft ein Pass zum Mischen der Streifen und bei neuer Aufnahme ein weiterer in reduzierter Auflösung. Der Verlauf folgt der gemeinsamen Lebensdauer der [zeitbasierten Effekte](#trails-echo-und-feedback). 0 % Strength, 0 % Wet / dry, Time span 0 und Bypass geben die Textur frei. Sets, Pakete und Effekt-Presets mit Slit Scan benötigen Fluxelier 0.68.0 oder neuer. Sie verwenden Set-Schema 20 und Presetformat 2.

[Konzeptreferenz TimeSlicer Camera](https://apps.apple.com/us/app/timeslicer-camera/id6753163891) · [Konzeptreferenz Mosh-Pro](https://moshpro.app/guides/effects/#slit-scan)

### Light Leak und Tilt-Shift

Wähle im Tab **Effects** den Clip, die Ebene oder den Master. Suche unter **+ Add…** nach **Light Leak** oder **Tilt-Shift**. **Strength** mischt den vollständigen Effekt von 0 bis 100 % ein. **Wet / dry** und Bypass funktionieren wie bei anderen Effekten.

**Light Leak** überlagert einen weichen rotgoldenen Lichteinfall am linken Bildrand. Unter **Parameters** verstärkt **Beat animation** die Bewegung und das Pulsieren von 0 % (statisch) bis 100 % (volle Modulation). **Cycle** wählt ¼ bis 8 Beats pro Durchlauf. **Waveform**, **Phase** und **Gate width** formen die Bewegung. Die Animation verwendet BPM, Tap und Sync der Session und läuft bei pausiertem Quellbild weiter. Der prozedurale Shader erhält das Eingangs-Alpha. [Session-Beat](BEAT_EFFECTS.md) · [Konzeptreferenz 8mm Vintage Camera](https://apps.apple.com/de/app/8mm-vintage-camera/id406541444)

**Tilt-Shift** hält ein Band scharf und zeichnet die Umgebung mit einem weichen Übergang unscharf. Unter **Parameters** verschiebt **Band position X** die Mitte von links nach rechts und **Band position Y** von oben nach unten. **Band angle** dreht das Band von −90° bis +90°, mit 0° als waagerechtem Band. **Band width** misst die Breite relativ zur kürzeren Bildkante. Vier Pässe verwenden die zwei reduzierten GPU-Ziele aus Bloom für Weichzeichnung und Rückmischung. In der unscharfen Zone werden Farbe und Alpha gemeinsam gefiltert. [Gemeinsame Renderziele](BLOOM.md#renderpfad-und-grenzen) · [Konzeptreferenz Snapseed](https://support.google.com/snapseed/answer/3113907?hl=en)

0 % Strength, 0 % Wet / dry und Bypass überspringen alle zugehörigen Pässe. Die Regler stehen für Undo und MIDI-Learn zur Verfügung. Sets, Pakete und Effekt-Presets mit einer der beiden Stufen benötigen Fluxelier 0.67.0 oder neuer. Sie verwenden Set-Schema 20 und Presetformat 2.

### Selektive Farbkorrektur mit HSL

Füge **HSL Color Mixer** im Tab **Effects** für Clip, Ebene oder Master hinzu. Unter **Color ranges** wählst du Rot, Orange, Gelb, Grün, Cyan, Blau, Violett oder Magenta. Die Anzeige zeigt jeweils **Hue** (−60° bis +60°), **Saturation** und **Lightness** (je −100 % bis +100 %). Die neutrale Reglermitte entspricht 0. Die Korrekturen aller eingestellten Farbbereiche wirken gleichzeitig.

Für gedämpftes Grün wähle **Green** und senke **Saturation**. Wechsle dann zu **Blue** und senke **Lightness** für dunkleres Blau. Orange lässt sich dabei neutral lassen. Benachbarte Bereiche überblenden weich anhand des ursprünglichen Farbtons. Nahezu graue Bildteile erhalten entsprechend ihrer Farbigkeit eine schwächere Korrektur.

**Skin-tone protection** dämpft bei Werten über 0 % die Korrektur in warmen Rot- bis Gelborange-Tönen. Das Gewicht richtet sich nach dem Farbton und gilt auch für ähnlich gefärbte Objekte. **Strength** dosiert die gesamte Stufe. Die Regler unterstützen MIDI-Learn, Driver und Undo. Sets und eigene Presets speichern ihre Werte.

Die aktive Korrektur verwendet einen GPU-Pass auf den vorhandenen Effektzielen und übernimmt das Eingangs-Alpha. Mittige HSL-Regler, 0 % Strength, 0 % Wet / dry und Bypass überspringen den Pass. Sets, Pakete und Effekt-Presets mit dieser Stufe benötigen Fluxelier 0.59.0 oder neuer, auch auf Render-Nodes. Sie verwenden Set-Schema 19 und Presetformat 2.

### Objektiv-Looks

Wähle im Tab **Effects** den Clip, die Ebene oder den Master. Suche nach **Vintage Glass** oder **Anamorphic Streaks** und klicke **+ Add**. Die beiden Presets findest du unter **Effects → ••• → Browse library…** mit dem Suchwort **lens**.

- **Vintage Glass** gewichtet leichte Unschärfe, Vignette und rot-blaue Farbsäume mit zunehmendem Abstand zur Bildmitte. Der Farbfilter verwendet einen GPU-Pass und übernimmt das Eingangs-Alpha.
- **Anamorphic Streaks** zieht aus hellen Bildstellen schmale, kühle Streifen nach links und rechts. Die Helligkeit fällt mit dem Abstand ab. Der Schein kann über transparente Bereiche reichen. Die Stufe verwendet die Helligkeitsauswahl aus Bloom, drei horizontale Filterdurchläufe und eine Rückmischung auf den vorhandenen Zielen. [Gemeinsamer SDR-Renderpfad](BLOOM.md#renderpfad-und-grenzen)

**Strength** mischt den vollständigen Look von 0 bis 100 % ein. **Learn** und **Drive** binden den Regler an MIDI bzw. numerische Modulatoren. Bypass, 0 % Strength und 0 % Wet / dry überspringen alle zugehörigen Pässe.

Sets, Pakete und Presets mit diesen zwei Effekttypen benötigen Fluxelier 0.58.0 oder neuer, auch auf Render-Nodes. Sie verwenden Set-Schema 19 und Presetformat 2.

### Foto-Looks und Halation

Wähle im Tab **Effects** den Clip, die Ebene oder den Master. Suche nach dem Namen und klicke **+ Add**. Die drei Foto-Looks stehen auch unter **Effects → ••• → Browse library…** mit dem Suchwort **photo** bereit.

| Look | Wirkung |
| --- | --- |
| **Golden Hour** | Wärmt vor allem die Lichter und mildert den Kontrast. |
| **Matte Editorial** | Hebt die dunklen Töne an, dämpft Weiß und entsättigt die Farben. |
| **Bleach Bypass** | Vertieft die Schatten, betont helle Töne und lässt nur einen Teil der ursprünglichen Farbe stehen. |

**Strength** mischt den vollständigen Look ein. 0 % zeigt den Eingang, 100 % den vollen Look. Jede Stufe verwendet einen GPU-Pass und erhält das Eingangs-Alpha. **Learn** und **Drive** binden Strength an MIDI bzw. numerische Modulatoren.

**Halation** legt einen rotorangenen Saum um helle Kanten. Unter **Parameters** wählt **Threshold** die Helligkeit aus, **Transition** regelt den weichen Übergang und **Radius** bestimmt die Ausdehnung bis 3,5 % der Bildhöhe. Der Effekt zieht den lokalen Anteil der Lichter vom unscharfen Lichtsignal ab. Dadurch bleibt der Saum in der Umgebung der Lichter und kann über eine transparente Kante hinausreichen. Er verwendet vier Pässe und dieselben beiden reduzierten Ziele wie Bloom. Bypass, 0 % Strength, 0 % Wet / dry und Radius null überspringen alle Halation-Pässe. [Gemeinsamer SDR-Renderpfad](BLOOM.md#renderpfad-und-grenzen)

Sets, Pakete und Presets mit diesen vier Effekttypen benötigen Fluxelier 0.57.0 oder neuer, auch auf Render-Nodes. Sie verwenden Set-Schema 19 und Presetformat 2.

### Fluid warp, Image / text mask, Relief light und HUD Scanner

- **Fluid warp** biegt Schrift, Konturen und Texturen mit einem bewegten zweidimensionalen Feld. **Strength** dosiert den Versatz. Unter **Parameters** ändert **Structure size** die Größe der Falten bezogen auf die kürzere Bildkante. **Speed** regelt die Zyklen pro Sekunde. Bei 0 Hz steht das Feld still. Die Bewegung folgt der jeweiligen Clip-, Ebenen- oder Master-Uhr. Die drei Regler können über **Learn** und **Drive** an MIDI bzw. numerische Modulatoren gebunden werden. [Number One / Another One bei 3:42](https://www.youtube.com/watch?v=TaEoAJw_0Zc&t=222s)
- **Image / text mask** öffnet über **Choose PNG…** eine lokale Maske. Wähle **Alpha** für eine PNG mit transparentem Hintergrund oder **Luminance** für helle Schrift und Formen auf dunklem Grund. **Feather** macht den Rand weich, **Keep → Outside** invertiert die Maske. Die PNG-Fläche sitzt zentriert und in ihrem Seitenverhältnis. **Clear** entfernt die Maske und gibt den Eingang frei. [Sokia bei 0:47](https://www.youtube.com/watch?v=ilHnGKGPsy8&t=47s)
- **Relief light** berechnet Schatten und Glanz aus den Helligkeitskanten im Eingang. **Strength**, **Light direction** und **Highlight sharpness** formen das Licht. Das Eingangs-Alpha bleibt erhalten. [Ziphead bei 1:13](https://www.youtube.com/watch?v=Y_lm0cZOkeA&t=73s)
- **HUD Scanner** liegt unter **Set → Add content** in der Generatorauswahl. Wähle einen leeren Slot mit höherer Ebenennummer als das Motiv und klicke **Add generator**. Ringe, Skalenstriche und Scannerarm liegen auf transparentem Grund. Der Arm dreht sich einmal pro acht Beats, ein Ring pulsiert auf jedem Beat. Der Takt folgt dem Set-Tempo auch bei pausierter Quelle. [Sokia bei 1:57](https://www.youtube.com/watch?v=ilHnGKGPsy8&t=117s)

Die drei Effektstufen stehen an Clip, Ebene und Master zur Verfügung und benötigen je einen Pass auf vorhandenen GPU-Zielen. Null Stärke, Null Mix und Bypass überspringen den Pass. Ohne gewählte PNG wird die Maskenstufe ebenfalls übersprungen.

Die Maske speichert Alpha und alpha-gewichtete Helligkeit mit höchstens 512 Pixeln an der längsten Kante. Komplexe Masken werden weiter verkleinert, bis die komprimierte Abdeckung in die Effektdatei passt. Der Import akzeptiert PNGs bis 64 MiB und 40 Megapixel. Set, Paket und Preset tragen die Abdeckung mit. Import und Clear sind einzeln rückgängig zu machen. Jeder GL-Kontext lädt die gerade verwendeten Masken als kleine Zweikanaltexturen, verwendet sie erneut und gibt ungenutzte Texturen frei.

Sets, Pakete und Presets mit diesen Stufen oder dem Generator benötigen Fluxelier 0.56.0 oder neuer. Set-Schema 19 und Presetformat 2 bleiben erhalten.

### Contour lines, Beat multi-echo und Partikellinien

- **Contour lines** interpretiert die Bildhelligkeit als Höhe und zeichnet Linien an den Stufen gleicher Helligkeit. **Density** setzt die Zahl der Stufen, **Line width** die Breite bezogen auf 1080p. **Scan strength** dosiert den Lichtstreifen von links nach rechts. **Scan rate** bestimmt die Durchläufe pro Sekunde und parkt den Streifen bei 0 Hz in der Bildmitte. Der Effekt erhält das Eingangs-Alpha und nutzt einen GPU-Pass. [Sokia bei 0:23](https://www.youtube.com/watch?v=ilHnGKGPsy8&t=23s)
- **Beat multi-echo** mischt bis zu drei frühere Bildstände über den aktuellen Eingang. **Spacing** wählt das Raster von ⅛ bis 2 Beats, **X offset per echo** staffelt die Kopien zur Seite und **Opacity per step** bestimmt, wie stark jede ältere Kopie verblasst. Für Tanzsilhouetten lässt sich ein Keying-Effekt davor einsetzen. [Ziphead bei 2:50](https://www.youtube.com/watch?v=Y_lm0cZOkeA&t=170s)
- **Image to particles** zeichnet ab **Link strength** über 0 % Linien zwischen Paaren aus dem ursprünglichen Punktraster. **Link reach** bestimmt, bis zu welcher Entfernung die auseinanderdriftenden Punkte verbunden bleiben. Die Linien übernehmen Farbe und Transparenz von beiden Enden. Bei Link strength 0 % erscheint die bisherige Punktdarstellung. [Ziphead bei 0:24](https://www.youtube.com/watch?v=Y_lm0cZOkeA&t=24s)

Beat multi-echo nimmt pro beobachtetem Beat-Intervall höchstens ein Bild auf. Der aktuelle Stand und die drei früheren Stände belegen vier Kacheln einer RGBA8-Textur bis 480 × 270 pro Effektzweig und GL-Kontext. Pro Bild läuft ein Durchgang zur Rückmischung, plus ein Durchgang bei neuer Aufnahme. Pausierte Quellen halten ihre Historie. Änderungen am Abstand, ein zurückgesetzter Beat oder übersprungene Intervalle leeren die Folge. Quellwechsel, Bypass, Kontextverlust und Blackout verwenden die gemeinsame Historienverwaltung.

Partikellinien nutzen einen zusätzlichen Zeichenpass auf demselben reduzierten Ziel wie die Punkte. Pro Punkt gibt es höchstens zwei Kandidaten für eine Verbindung. Ein vollständig transparenter Endpunkt unterdrückt die Verbindung. Scan und Partikeldrift folgen der Clip-, Ebenen- oder Master-Uhr. Die Beat-Abstände des Echos folgen dem Set-Tempo.

Sets, Pakete und Presets mit Contour lines, Beat multi-echo oder gespeicherten Werten für die Partikellinien erfordern Fluxelier 0.55.0 oder neuer, auch auf Render-Nodes. Sie verwenden Schema 19 und Presetformat 2.

### Prismatic shards, Light rays und Image to particles

Die drei Effekte stehen über **Effects → + Add…** an Clip, Ebene und Master zur Verfügung. Zusätzliche Regler öffnen sich unter **Parameters**.

| Effekt | Einstellung und Wirkung |
| --- | --- |
| **Prismatic shards** | **Offset** versetzt schräge Segmente gegeneinander. **Shard size** ändert das Raster. **Color fringe** trennt Rot und Blau an den Kanten der Segmente. Bei 0 % Offset fügt sich das Bild zusammen. |
| **Light rays** | **Ray strength** dosiert den Lichtfächer. **Highlight threshold** wählt die hellen Bereiche. **Ray length** bestimmt die Reichweite. **Light origin X/Y** positionieren den Ursprung von links und von oben. Helle Bereiche können Strahlen über die Alphakante hinaus erzeugen. |
| **Image to particles** | **Scatter** blendet das Eingangsbild in eine bewegte 2D-Punktwolke über. Die Punkte übernehmen Farbe und Alpha des Eingangs. **Density**, **Dot size** und **Drift rate** steuern Raster, Punktgröße und Bewegung. Ein PNG mit Alpha oder vorgeschaltetes Keying liefert eine Silhouette. Bei 0 % Scatter erscheint das Originalbild. |

Für MIDI **Learn** neben **Offset** wählen und den gewünschten Regler bewegen. Für einen regelmäßigen Puls **Drive** neben **Offset** öffnen, **LFO**, **Sine** und **Beats** wählen, **Cycle** auf 1 sowie **From** auf 0 und **To** auf etwa 0,8 setzen und **Apply driver** drücken. Die Session-Beat-Uhr läuft auch bei pausiertem Clip weiter. Eine manuelle Änderung oder MIDI nach der Werteabholung übernimmt den Regler. **Resume driver** gibt ihn wieder an den LFO. [Performance-Steuerung](PERFORMANCE_CONTROLS.md)

Prismatic shards benötigt einen GPU-Pass. Light rays wählt in verkleinerter Auflösung Highlights aus, tastet sie mit 24 gewichteten Abfragen in Richtung des Lichtursprungs ab und mischt die Strahlen im dritten Pass zurück. Image to particles zeichnet höchstens 11.520 Punkte je Stufe und mischt sie über Wet / dry mit dem Eingang. Die Verarbeitung braucht zwei Pässe für Punkte oder drei mit Partikellinien. Beide Mehrpass-Effekte teilen die zwei reduzierten RGBA8-Ziele (höchstens 960 × 540) mit Bloom. Die Stufen arbeiten ohne Bildhistorie. Bypass, Wet / dry bei 0 % oder der jeweilige Hauptregler bei 0 % überspringen alle Pässe.

Sets, portable Pakete und Effekt-Presets mit einer dieser Stufen benötigen Fluxelier 0.54.0 oder neuer, auch auf Render-Nodes. Sie verwenden Schema 19 bzw. Presetformat 2. Die Bildideen stammen aus [Number One / Another One von CNCD und Fairlight](https://www.youtube.com/watch?v=TaEoAJw_0Zc).

### Hand cutout

Eine Webcam oberhalb eines Hintergrundclips starten und **Hand cutout** in der Clip- oder Ebenenkette aktivieren. Das gleichnamige Preset verwendet 100 % **Coverage** und **Opacity**. Die Freistellung folgt einer lokal erkannten Hand anhand von 21 Punkten. Eine gefüllte Handfläche und geformte Finger ergeben die Maske. Außerhalb der erkannten Form bleibt der Kamera-Clip transparent. **Coverage** beeinflusst die Abdeckung an den Konturen. **Opacity** steuert die Deckkraft des Ausschnitts.

Der Kamera-Key läuft vor den übrigen Clip- und Ebeneneffekten. Bei mehreren aktiven Hand-Stufen für dieselbe Kameraquelle hat die erste Stufe in der Clip-Kette Vorrang, dann die Ebene. Die Auswertung verwendet die erste geeignete laufende Kamera und teilt dasselbe ausgewertete Kamerabild mit Vorschau und Ausgabe. Bei verdeckten oder am Bildrand abgeschnittenen Fingern kann die modellbasierte Kontur von der realen Handkante abweichen. Beim Start, bei fehlender Erkennung und bei Inferenzfehlern bleibt der aktive Kamera-Key transparent. Der Tooltip des Live-Status zeigt den Zustand an.

Die mitgelieferten CPU-Modelle werden erst für einen aktiven Kamera-Key geladen. Die Analyse verwendet höchstens ein laufendes Modellpaar und greift bei jedem Durchlauf auf das jeweils letzte Kamerabild zu. Bilder und Handpunkte bleiben während des Betriebs im Arbeitsspeicher. Das Auswertungsmodell benötigt unter Windows das Microsoft Visual C++ Redistributable für x64. Sets und Presets mit dieser Stufe benötigen Fluxelier 0.51 oder neuer. [Lizenz- und Modellnachweise](../THIRD_PARTY_NOTICES.md)

### Gradient map und Frame difference

**Gradient map** färbt Schatten, Mitteltöne und Lichter nach Helligkeit ein. Unter **Parameters** lassen sich die RGB-Farben aller drei Bereiche und der Helligkeitspunkt der mittleren Farbe einstellen. Der Effekt braucht einen GPU-Pass und erhält Eingangs-Alpha. **Copper dusk** und **Glacier ink** sind zwei vorkonfigurierte Looks. [Konzeptreferenz: Notch Tritone](https://manual.notch.one/2026.2/en/docs/reference/nodes/post-fx/colour/tritone/?versionRedirect=2026.1)

**Frame difference** vergleicht das Eingangsbild mit der vorherigen Stichprobe auf demselben Raster. **Change threshold** blendet geringe Änderungen aus, **Transition** steuert den weichen Übergang. **Motion matte** zeigt die Änderung in Graustufen. Bei Datei-, Shader- und Masterketten gibt **Motion cutout** die Farbe an veränderten Stellen aus und macht unveränderte Stellen transparent. [Konzeptreferenz: Notch Frame Difference](https://manual.notch.one/2026.2/en/docs/reference/nodes/post-fx/image-processing/frame-difference/?versionRedirect=2026.1)

Sets und Presets mit diesen beiden Typen benötigen Fluxelier 0.50 oder neuer, auch auf Nodes.

**Motion cutout auf einer Webcam** vergleicht neue Bilder in Clip- und Ebenenketten mit einer Referenz der Kameraansicht. Halte den Bereich beim Einschalten oder nach einem Wechsel für etwa anderthalb Sekunden frei. Der Effekt schätzt gemeinsame Farb- und Helligkeitsverschiebungen, glättet kleine Löcher und übernimmt die Kameraansicht nach rund fünf Sekunden gemessener Ruhe als neue Referenz. Ein länger still gehaltenes Objekt kann dadurch in den Hintergrund übergehen. Bewegen sich Gesicht, Kamera oder Gegenstände im Raum, kann der Effekt diese Änderungen als Vordergrund erfassen. Zum bewussten Neueinlernen den Effekt kurz aus- und einschalten.

Bei wiederholtem Rendern desselben Kamerabilds und bei Pause hält die Maske. Sie bleibt im GL-Kontext und nutzt zwei bisherige Halbauflösungs-Ziele und ein kleines Raster für die Ruhe-Erkennung. Die Master-Kette vergleicht zeitlich abgetastete Bilder der gesamten Komposition.

#### Bewegte Motive vor statischem Hintergrund

**Motion cutout + hands** kombiniert die Bewegungsmaske einer Live-Kamera mit der gefüllten Form einer lokal erkannten Hand. Wähle dafür **Output → Motion cutout** und **Camera hand fill → On** oder verwende das Preset. Richte eine fest montierte Kamera auf einen möglichst gleichbleibenden Hintergrund und halte diesen beim Start etwa 1,35 Sekunden frei. Die Referenz bleibt danach fest, damit auch langsame Bewegungen und kurz stillstehende Motive sichtbar bleiben. Bei einem neuen Hintergrund den Clip neu starten oder die Stufe aus- und wieder einschalten. Der kombinierte Kamera-Key verarbeitet das abgestimmte Bild vor den übrigen Effekten. Bei fehlender Handerkennung bleibt die Bewegungsmaske verfügbar.

Bei Video- und GIF-Dateien setzt das Preset **File reference → Static background**. Der Effekt verwendet je Renderfläche das erste Bild beim Start der Stufe als feste Referenz. Öffne die Ausgabe vor dem Clipstart und setze den In-Punkt auf ein Bild mit freiem Hintergrund. Das passt zu einer Aufnahme mit fester Kamera und möglichst gleichbleibendem Hintergrund. **Previous frame** vergleicht stattdessen mit der vorherigen Stichprobe. Beide Zusatzparameter stehen ab 0.51 bereit.

Mit 0.51.1 berücksichtigt das Preset Farbunterschiede unabhängig von der Helligkeit und rechnet am Rand den Anteil der Referenzfarbe aus dem Vordergrund heraus. Eine lokale Personenerkennung ergänzt die Maske, wenn die Stufe direkt das Video oder GIF verarbeitet. Sie untersucht die erste geeignete laufende Quelle anhand des jeweils letzten dekodierten Bildes und liefert die Maske passend zu genau diesem Bild. Die Hintergrundreferenz trägt die Freistellung auch bei nicht verfügbarer Personenerkennung, bei vorgelagerten Effekten oder während einer Loop-Überblendung. Modell und Auswertung bleiben lokal. [Modellnachweis](../THIRD_PARTY_NOTICES.md)

Ab 0.51.2 prüft das Preset nach der Maskenfüllung erneut, ob Farbe und relative Sättigung zum farbigen Referenzhintergrund passen. Dadurch kann auch dessen beschattete Fläche zwischen Arm und Körper transparent bleiben. Deckkraft und Randübergang folgen weiterhin den Einstellungen des Presets.

### Trails, Echo und Feedback

Die Effekte sind unter **Effects** verfügbar. Starte mit **Light trails**, **Step echo** oder **Spiral feedback** in der Preset-Bibliothek.

| Effekt | Verhalten |
| --- | --- |
| **Trails** | Helle Bildanteile früherer Frames bleiben sichtbar und klingen mit der gewählten Halbwertszeit aus. |
| **Echo** | Mischt ein gespeichertes früheres Eingangsbild bei. Der Effekt aktualisiert die Stichprobe in Abständen von 0,1 bis 1 Sekunde. |
| **Feedback** | Mischt das vorherige Ergebnis mit dem aktuellen Eingang. Zoom, Drehung und Drift formen die Wiederholung. |

Trails und Feedback bieten eine Halbwertszeit von 0,1 bis 2,5 Sekunden. Die Historie eines Clip- oder Ebeneneffekts folgt seiner Wiedergabezeit. Master-Effekte verwenden die kontinuierliche Renderer-Zeit. Bei Quell- oder Bereichswechsel, Retrigger, Größenwechsel und Blackout wird die betroffene Historie verworfen. Bypass und Mix 0 geben unbenutzte Bilder frei. Fade-Zweige besitzen getrennte Historien.

Pro GL-Kontext können bis zu acht Effektzweige eigene Historien führen. Trails, Echo, Feedback und Frame difference nutzen je zwei RGBA8-Ziele in halber Auflösung, begrenzt auf 480 × 270. Das Grundbudget für diese Historien umfasst knapp 8 MiB pro Kontext. Beat multi-echo nutzt innerhalb dieses Budgets ein Ziel gleicher Maximalgröße. Slit Scan belegt je Zweig höchstens rund 3,1 MiB und erreicht bei acht aktiven Zweigen insgesamt knapp 25 MiB. Der Webcam-Cutout ergänzt je aktivem Zweig ein 20 × 13 großes Raster. Für Trails, Echo, Feedback und Motion matte läuft ein GPU-Pass für das Ergebnis und bei neuer Stichprobe ein zweiter in reduzierter Auflösung. Der Webcam-Cutout aktualisiert Referenz, Raster und Maske in reduzierter Auflösung. Für die Statistik verwendet er ein Pixel eines vorhandenen Zwischenziels. Darüber hinausgehende Effektzweige geben das Eingangssignal durch und melden die Grenze. Der Renderer arbeitet mit vormultipliziertem Alpha. Die Bildhistorie bleibt zur Laufzeit im jeweiligen GL-Kontext. Trails, Echo und Feedback benötigen Fluxelier 0.42 oder neuer, auch auf Nodes.

### Retro-Effekte und Filmlooks

Unter **Effects** stehen die fünf neuen Effektstufen auf Clip-, Ebenen- und Master-Ebene bereit. Der Filter **retro** unter **Effects → ••• → Browse library…** zeigt die neuen Rezepte zusammen mit **CRT lines**.

| Effekt | Einstellung und Wirkung |
| --- | --- |
| **CRT** | Röhrenwölbung, Scanlines, Phosphormaske, Rasterdichte und Randabfall. **Studio CRT** bietet einen Ausgangspunkt. |
| **VHS** | Zeilenversatz, Farbverschmierung, wanderndes Tracking-Band und Aussetzer. **Worn tape** verstärkt den abgenutzten Bandlook. |
| **1-bit dithering** | Geordnetes 4×4-Dither mit Schwellwert, Zellgröße und zwei RGB-Farben. Bei Mix 100 % hat die Effektstufe zwei Ausgabefarben. **Two-tone print** verwendet dunkles Petrol und warmes Papierweiß. |
| **Film grain** | Größe, Schattendosierung, farbiges Korn und Änderungsrate. Eine Rate von 0 hält das Muster fest. |
| **Film look** | Tonwertkurve, Fade, Sättigung, Wärme getrennt für Schatten und Lichter sowie gewichtetes Schwarzweiß. **Cool slide**, **Faded negative** und **Silver print** kombinieren die Farbkorrektur mit Filmkorn. |

**Pixelize** kombiniert **Pixelate** mit Farbstufenreduktion. In der Effektsuche finden beide Schreibweisen die Rasterstufe. Die fünf neuen Effekte verwenden je einen GPU-Pass auf vorhandenen Zwischenzielen. VHS und Filmkorn folgen der Zeit ihres Clip-, Ebenen- oder Master-Kontexts. Die Filmlooks verwenden eigene analytische Kurven. Bei der Verwendung neuer Effekttypen benötigen Sets und Presets Fluxelier 0.41 oder neuer, auch auf Nodes.

### VHS Glitch

Füge **VHS Glitch** über **Effects → + Add…** einem Clip, einer Ebene oder dem Master hinzu. Der Effekt simuliert einen kurzen Tracking-Ausfall. Das Bild rollt vertikal aus dem sichtbaren Bereich, horizontale Streifen springen seitlich und helle Störstriche liegen über dem Bild. Zwischen den Ausfällen kehrt das saubere Bild zurück. Als Ausgangspunkt für den kräftigen Look aus dem Intro findest du **Tracking failure** unter **Effects → ••• → Presets**. [Videoreferenz ab 0:02](https://www.youtube.com/watch?v=vdSFpNo9Yzs&t=2s)

| Regler | Wirkung |
| --- | --- |
| **Strength** | Mischt den gesamten Glitch ein. |
| **Picture roll** | Steuert den vertikalen Bildsprung. Bei 100 % kann die Bildinformation kurz vollständig ausfallen. |
| **Horizontal tear** | Steuert den seitlichen Versatz von Zeilen und breiteren Streifen. |
| **Tape static** | Dosiert helle Punkte und kurze horizontale Störstriche. |
| **Color bleed** | Mischt verschobene Farbe und farbige Störlinien am Rand des Signalbands ein. |
| **Burst rate** | Wiederholt die Störung mit 0,25 bis 2 Hz. |
| **Start delay** | Verschiebt den ersten Ausfall um bis zu vier Sekunden auf der jeweiligen Effektzeit. |

Clip- und Ebeneneffekte folgen der Wiedergabezeit des aktiven Clips. Beim Pausieren friert der Glitch dort mit ein. Auf dem Master läuft er mit der Rendererzeit weiter. Der Effekt zeichnet in einem GPU-Pass auf vorhandene Ziele und erhält das Eingangs-Alpha. Die Regler stehen für MIDI-Learn zur Verfügung. Sets und Presets mit **VHS Glitch** benötigen einen Build mit diesem Effekttyp, auch auf Nodes.

### Retro- und Glitch-Presets

Alle fünf Looks sind unter **Effects → ••• → Presets** und in **Browse library…** verfügbar. Wähle die Effektkette eines Clips, einer Ebene oder des Masters.

| Preset | Effektkette und Look |
| --- | --- |
| **VHS Tracking Intro** | **VHS → VHS Glitch → CRT**. Leichter Bandlook, dann ein kräftiger Bildsprung mit dunklem Signalausfall und hellen Störstrichen. Auf einem frisch gestarteten Clip setzt der erste Ausfall nach 2,6 Sekunden ein. |
| **Tube Monitor** | **Film grain → CRT**. Feines Rauschen, sichtbare Scanlines, Phosphormaske und Röhrenwölbung. |
| **RGB Fringes** | **RGB shift → Chromatic aberration**. Seitlich versetzte Farbkanäle und zusätzliche Farbsäume am Bildrand. |
| **Pixel Tear** | **Pixel Sorting → RGB shift**. Helle Bildbereiche ziehen waagerechte Streifen mit einem leichten Farbversatz. |
| **Beat Skip** | **Beat Stutter → Slit Scan**. Hält das Bild auf halben Beats kurz fest und verschleppt es in waagerechten Zeitstreifen. |

### Schwarzweiß, Vignette und Filmkorn

- **Film look** wandelt das Bild bei **Monochrome** 100 % mit getrennten Gewichtungen für Rot, Grün und Blau in Schwarzweiß um. **Tone curve contrast** und **Fade** formen die Tonwerte. **Silver print** ist ein fertiger Schwarzweiß-Look mit Filmkorn.
- **Vignette** dunkelt den Bildrand ab. Im Entwicklungsbuild steuern **Center X** und **Center Y** den Mittelpunkt, **Radius** den inneren Bereich und **Feather** die Breite des Übergangs. **Strength** dosiert die Abdunklung. Die Standardwerte entsprechen der bisherigen mittigen Vignette.
- **Film grain** bietet **Strength**, **Grain size**, **Shadow weighting**, **Color grain** und **Grain rate**. Für neutrales Korn stellst du **Color grain** auf 0 %.

Beat pulse, Beat motion und die Animation von Light Leak folgen dem Session-Beat, auch bei pausierter Quelle. Jede dieser Stufen rendert in einem Pass. [Parameter und Zeitvertrag](BEAT_EFFECTS.md)

Bloom verwendet seit 0.24 einen vierstufigen Mehrpasspfad. Zwei reduzierte RGBA8-Ziele pro GL-Kontext werden seriell mit Halation, Light rays, Anamorphic Streaks, Tilt-Shift, Pixel Sorting, Luma Mesh und Image to particles geteilt. Die Ziele haben etwa halbe Auflösung und sind auf 960 × 540 begrenzt. Nach einem Frame ohne aktiven Nutzer werden diese Ziele freigegeben. [Alpha-Vertrag und Grenzen von Bloom](BLOOM.md)

Alle Effekte lassen sich auf Clip, Ebene und Master kombinieren, umsortieren, umgehen und über Wet/Dry mischen. Die bisherigen Stufen behalten ihren Hauptparameter. Luma Key, Chroma Key und Transform ergänzen mehrere Zahlen-/Auswahlparameter; siehe [EFFECT_PARAMETERS.md](EFFECT_PARAMETERS.md).

| Familie | Implementiert | Hauptparameter / Verhalten |
| --- | --- | --- |
| Farbe | Desaturate, Invert, Brightness, Contrast, Saturation, Hue shift, Retro Palette | Entsättigung, Inversion, Gain, Kontrast, Sättigung, Farbrotation und Paletten mit Dithering |
| Tonwerte | Posterize, Threshold, Sepia, Solarize | Anzahl Tonstufen, Schwelle, Sepiastärke, kanalweise Solarisation oberhalb der Schwelle |
| Bildstruktur | Pixelate, Blur, Edge detect, Sharpen, Pixel Sorting | Blockgröße, einfacher Neunpunkt-Blur, Kantenstärke, Schärfung und sortierte Helligkeitsstreifen |
| Geometrie | Mirror, Zoom, Rotate, Kaleidoscope, Twirl, Wave distortion, Fluid warp, Luma Mesh | Spiegelung, Zoom, Winkel, Segmente, Wirbel, Wellen, bewegtes Verzerrungsfeld und perspektivisches Höhenraster |
| Optik | Vignette, RGB shift, Chromatic aberration, Vintage Glass, Anamorphic Streaks, Tilt-Shift | Randabdunklung, Farbtrennung, Glaslook, waagerechte Lichtstreifen und selektive Unschärfe |
| Raster / Zeit | Halftone, Scanlines, Strobe | Schwarzweiß-Punktraster nach Helligkeit, horizontale Linien, Blitzfrequenz |
| Beat-Animation | Beat pulse, Beat motion, Light Leak | BPM-synchrone Helligkeit, Bewegung oder Lichteinfall mit einstellbarer Wellenform, Phase und Zyklusdauer |
| Bildhistorie | Slit Scan | Senkrechte oder waagerechte Zeitstreifen mit bis zu zwei Sekunden Abstand zwischen erster und letzter Kante |
| Keying | Luma key, Chroma key | Helligkeits-/RGB-Schlüssel, weiche Kante, Invertierung; Chroma zusätzlich RGB-Farbe und Spill-Unterdrückung |
| Mehrparameter-Geometrie | Transform | X/Y-Position, Gesamt-/Achsskalierung, Drehung und Pivot; transparente Außenseiten |
| Maskierung | Shape mask, Image / text mask | Prozedurales Rechteck/Ellipse oder PNG-Abdeckung. Invertierung, weiche Kanten und Multiplikation mit Eingangs-Alpha |
| Licht | Bloom, Halation, Relief light | Weicher Schein, rotorangener Saum aus SDR-Highlights oder richtungsabhängiger Glanz und Schatten an Helligkeitskanten |

Die acht Erweiterungen in 0.4 verwenden ausschließlich eigene GLSL-Implementierungen. Chromatic Aberration unterscheidet sich vom vorhandenen RGB shift durch die radiale Trennung. Halftone stellt dunkle Flächen als größere schwarze Rasterpunkte dar und bewahrt die Eingangs-Transparenz. Scanlines dunkelt ein festes Linienraster ab. Twirl ist bei Amount 50 % neutral; Wave distortion folgt der jeweiligen Clip-/Ebenen- bzw. Master-Uhr. Pixel-/Rastergrößen orientieren sich überwiegend an einer normierten Bildhöhe; Antialiasing kann zwischen Vorschau und großer Ausgabe abweichen.

## Weitere umsetzbare Effektfamilien

Einschätzung anhand der bestehenden Renderarchitektur; folgende Funktionen sind noch nicht implementiert:

| Ausbau | Nötige Erweiterung | Sinnvolle Reihenfolge |
| --- | --- | --- |
| Größerer Gaussian Blur, weitere Glow-Varianten | Bloom-Mehrpasspfad seit 0.24 vorhanden; zusätzliche Qualitäts-/Auflösungsstufen benötigen eigene Tests | Der aktuelle Blur bleibt ein einfacher Filter; Bloom verändert ihn nicht |
| Motion Blur | Zeitlich gewichtete Mehrfachabtastung und eigene Lastmessungen | Auf den begrenzten zeitbasierten Effektpfad aufbauen |
| Eigene Effekt-Shader | Dokumentierter Eingangstextur-/Uniform-Vertrag, Versionierung, Diagnose, Grenzen für Ressourcen | Nach Mehrparameter- und Mehrpassmodell |

Diese Familien sind in C#/OpenGL grundsätzlich ohne zusätzliche kommerzielle Pakete darstellbar. Für hochwertige Ergebnisse brauchen sie die genannten Architekturarbeiten und jeweils eigene Pixel-/Leistungstests; sie sollten nicht als weitere Bedeutung eines einzelnen Amount-Reglers versteckt werden.

## Einen Effekt ergänzen

1. Einen neuen `EffectKind` am Ende des Enums ergänzen und einen Katalogeintrag mit verständlichem Parameter, neutralem Standard und Beschreibung hinzufügen.
2. Für Einzelpass-Effekte den GLSL-Zweig in `EffectShaders.Body` ergänzen. `ReducedEffectPipeline.cs` verwaltet die gemeinsamen Ziele für Bloom, Halation, Light rays, Anamorphic Streaks, Tilt-Shift, Pixel Sorting, Luma Mesh und Image to particles. Transparenz bewahren und GL im Kontextcallback ausführen. Bestehende Zwischenziele im nächsten Frame wiederverwenden.
3. Der Editor unterstützt den Katalogeintrag automatisch. Weitere Zahlen-/Auswahlparameter in EffectParameters mit stabilen Keys definieren; Uniforms und Editor werden daraus erzeugt. Ressourcenparameter brauchen einen eigenen Vertrag.
4. Erwartete Bildwerte oder räumliche Unterschiede in `EffectSmokeTest` ergänzen. Der vorhandene Test kompiliert jeden Katalogeintrag und prüft Bypass; spezifisches Verhalten braucht eine zusätzliche Pixelprüfung.
5. Den Effekt gezielt auf der GPU prüfen. Für ein gebündeltes Release läuft die vollständige GPU-Suite. README und Katalog aktualisieren, bei neuen Abhängigkeiten auch die Lizenzübersicht.

## Nächste Ausbaustufen

Seit 0.23 liest die Pipette ein begrenztes Standbild vor der gewählten Stufe im GL-Callback. PNG-Masken sind ab 0.56.0 verfügbar. [Formmasken, Farbdialog und Reset](MASKS_COLOR.md)

Benannte Preset-Dateien und Undo/Redo für Struktur-/manuelle Parameteränderungen sind seit 0.5 umgesetzt, einschließlich zusammengefasster Reglergesten. Presets lassen sich pro Scope ersetzen oder anhängen; Export/Import bewahrt Parameter und Bypass, erzeugt aber unabhängige IDs. Details: [EDITING.md](EDITING.md).

1. Seit 0.26: durchsuchbare persönliche Preset-Bibliothek mit Tags, Favoriten und isolierter Generatorvorschau ([PRESET_LIBRARY.md](PRESET_LIBRARY.md)). Vorschauen eigener Medien und Preset-Automation bleiben offen.
2. Zusätzliche Ressourcenparameter über den bestehenden Vertrag für benannte Effektwerte und stabile MIDI-IDs.
3. Ein gemeinsames GPU-Kompositionsergebnis für Vorschau und Ausgabe, Profiling mit 1/2/4/8 Videos und langen Ketten.
4. Eigene Effekt-Shader mit Eingangstextur, explizitem Uniform-Vertrag, Diagnose und Ressourcenlimits.

Diese Ausbaustufen sind geplant, noch nicht implementiert. Der aktuelle lokale `mainImage`-Import ist eine Quelle ohne Eingangstexturen und ersetzt keine Effekt-Plugin-Schnittstelle.

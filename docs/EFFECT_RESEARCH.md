# Resolume-Effekte und Umsetzung in Fluxelier

**Update 0.28:** 33 Effekte mit eigenen BPM-gesteuerten Beat-pulse-/Beat-motion-Stufen und vier Beat-Presets. Der breitere Vergleich schließt kostenlose und kommerzielle Alternativen ausdrücklich ein; Konzepte werden eigenständig umgesetzt, kein Fremdcode migriert. [Beat-Effekte](BEAT_EFFECTS.md), [Alternativen und weitere Umsetzung](ALTERNATIVES_REVIEW.md).

**Update 0.24:** Der Katalog enthält 31 Effekte inklusive eigener Formmasken und SDR-Bloom. Chroma Key besitzt eine Pipette auf seinem Eingangsbild, Hex-/RGB-Eingabe und Farbfelder. Importierte Bildmasken und Feedback bleiben offen. [Masken/Farbe](MASKS_COLOR.md), [Bloom und Grenzen](BLOOM.md).

**Grundlage 0.22:** Mehrere Zahlen-/Auswahlparameter mit stabilen MIDI-IDs sowie eigene Luma-Key-, Chroma-Key- und Transform-Stufen erweiterten den Katalog auf 29 Effekte. [Bedienung und technischer Vertrag](EFFECT_PARAMETERS.md). Die folgende Recherche beschreibt die Ausgangsbasis 0.21 und die weiteren Ausbauarbeiten; die Updates oben nennen den aktuellen Stand.

Recherche: 6. November 2026. Dies ist eine belegte Auswahl und eine technische Umsetzungsplanung, kein vollständiger Kompatibilitätskatalog. Resolume nennt mehr als 100 eingebaute Videoeffekte; die öffentliche Übersicht beschreibt vor allem deren Verwendung und Erweiterung, keine vollständige versionsgebundene Parameterliste. [Offizielle Effekt-Dokumentation](https://resolume.com/support/en/effects).

## Vorhandene Basis

Fluxelier 0.21 enthält weiterhin **26 eigene GLSL-Effekte** und 24 Clip-Blend-Modi. Bestehende Effekte: Desaturate, Invert, Brightness, Contrast, Saturation, Hue shift, Pixelate, Blur, Mirror, Zoom, Rotate, Kaleidoscope, Vignette, Posterize, Threshold, RGB shift, Edge detect, Strobe, Chromatic aberration, Halftone, Scanlines, Sepia, Solarize, Sharpen, Twirl und Wave distortion. Implementiert in `src/VideoMixer.Core/Effects.cs` und `src/VideoMixer.Desktop/Rendering/EffectShaders.cs`.

Alle Stufen sind auf Clip, Ebene oder Master einsetzbar, sortierbar, umgehbar und über Amount/Wet-Dry bedienbar. Es gibt keine Zusage, dass gleichartige Effekte dieselben Parameter, Formeln oder Pixel wie Resolume liefern. Diese Version ergänzt den Video-Transport und die folgende Planung; sie behauptet keine zusätzlichen fertigen Effekte.

## Belegte Beispiele und Aufwand

Die Einschätzung der Umsetzbarkeit in der rechten Spalte ist unsere technische Bewertung des vorhandenen C#/OpenGL-Renderers.

| Bei Resolume belegte Funktion | Stand in Fluxelier | Sinnvolle eigene Umsetzung |
| --- | --- | --- |
| Vignette, Hue Rotate | Vignette und Hue shift vorhanden | Parameter ausbauen: Mittelpunkt, Radius, Weichheit bzw. gezielte Farbkanäle. |
| Transform, Kaleidoscope | Zoom, Rotate, Mirror und Kaleidoscope vorhanden | Getrennte X/Y-Position, Skalierung, Drehzentrum und Segmentzahl. |
| PolkaDot | Halftone als verwandte Rastertechnik vorhanden | Eigener farbiger Punktraster mit Radius, Abstand und Rasterversatz. |
| Goo, Stingy Sphere | Twirl/Wave sind verwandte Verzerrungen, kein Ersatz | UV-Verzerrung, Kugelprojektion und animiertes Rauschen in eigenen Shadern. |
| Particle System | Noch kein Partikelsystem | Eigene Partikeldaten, zeitabhängige Simulation und GPU-Ausgabe; separate Funktion mit Ressourcenbudget. |
| Mask mit Bild-/Farb-/Alphakanal | Kein allgemeiner Maskeneffekt | Zweite Textur, Ressourcenreferenz und Kanal-/Invertierungswahl; Alpha korrekt vormultiplizieren. |

Diese Namen/Funktionen sind in Resolumes [offizieller Effektbeschreibung einschließlich Masken und Transformation](https://resolume.com/support/en/6/effects) beschrieben. Die ältere Dokumentationsversion belegt die Beispiele, keine vollständige Liste der aktuellen Version.

| Weitere belegte Funktion | Stand in Fluxelier | Sinnvolle eigene Umsetzung |
| --- | --- | --- |
| Chroma Key | Seit 0.22 eigener RGB-Keyer, seit 0.23 Farbpipette | RGB-Farbe, Toleranz, weiche Kante und einfache Spill-Unterdrückung vorhanden; Kantenverfeinerung offen. |
| Bloom | Eigener SDR-Bloom seit 0.24 | Helligkeitsauswahl, verkleinerte horizontale/vertikale Blur-Pässe und additive Rückmischung mit Alpha. Keine Zusage gleicher Parameter oder Bilder wie Resolume. |

Die offizielle [7.8-Veröffentlichung](https://resolume.com/blog/21137) nennt beide Effekte ausdrücklich. Die technische Planung oben leitet sich aus ihren üblichen Bildverarbeitungsaufgaben und unserer Renderarchitektur ab.

Resolume 7.28 ergänzt **Background Removal, Depth Estimation, Depth Blur, Depth Field, Depth Displace, Depth Pixelation und Depth Shift**. Dafür beschreibt der Hersteller Personen-Segmentierung und Tiefenschätzung. Das ist eine andere Aufwandklasse als ein einfacher Farbshader. [Offizielle 7.28-Veröffentlichung](https://resolume.com/blog/34630).

Für Fluxelier wären solche Funktionen grundsätzlich möglich, benötigen aber eine gesonderte Auswahl und Prüfung von Laufzeit, Modellen/Weights, Lizenzen, GPU-Unterstützung, Speicherbedarf und Latenz. Wir übernehmen dafür keine Resolume-Binärdateien, Modelle oder Assets. Keine neuen Abhängigkeiten oder Modell-Downloads wurden für diese Recherche installiert.

## Nächste Schritte im Projekt

1. **Mehrere Effektparameter:** Zahlen und Auswahlwerte samt Defaults, Validierung, Persistenz, unabhängigen Preset-Kopien und stabilen MIDI-Adressen sind seit 0.22 vorhanden. Die RGB-Werte erhalten seit 0.23 einen gemeinsamen Farbdialog mit Pipette. Eigene Ressourcenparameter folgen. Bestehendes Amount/Mix bleibt kompatibel.
2. **Erste Erweiterungen:** Luma Key, Chroma Key und erweiterter Transform sind seit 0.22 als eigene GLSL-Stufen vorhanden. Farbiges Punktraster und Bildmasken bleiben offen. Luma Key ist eine eigene Ergänzung, keine in dieser Recherche vollständig belegte Katalogbehauptung.
3. **Effekte mit mehreren Renderdurchläufen:** Bloom ist seit 0.24 mit vier Pässen, begrenzten Zwischenbildern und Freigabe bei Inaktivität umgesetzt. Alpha, Wet/Dry, Reihenfolge und Auflösungswechsel werden geprüft. Weitere Blur-Varianten, HDR und Qualitätsstufen sind mögliche Erweiterungen.
4. **Effekte mit Bildhistorie:** Feedback, Trails und Frame Delay als eigenständige geplante Effektfamilie. Sie benötigen persistenten Bildspeicher pro Effekt-ID und GL-Kontext, deterministisches Zurücksetzen bei Quelle/Sessionwechsel sowie klare Speichergrenzen. Der jetzige zustandslose Shaderpfad reicht dafür nicht aus.
5. **Partikel und Computer Vision:** Gesonderte größere Funktionen, erst nach Messung der Renderbudgets und Auswahl geeigneter offener Komponenten/Modelle.

Das bleibt in C# mit eigenen GLSL-Shadern möglich. Rust oder eine Game-Engine sind dafür nicht erforderlich. Für wirklich schwere Simulation/Inferenz kann später eine gezielte native Bibliothek sinnvoll werden; das ist keine Entscheidung für eine zweite allgemeine Render-Engine.

## Plugins und Abgrenzung

Resolume stellt ein [FFGL-Entwicklungsrepository](https://github.com/resolume/ffgl) bereit. Ein optionaler FFGL-Host wäre ein separates Projekt: native ABI, OpenGL-Kontextkompatibilität mit Avalonia/ANGLE/WGL, Parameterabbildung und Lebenszyklus müssen geklärt werden. Die Lizenz eines SDKs ersetzt nicht die Prüfung jedes einzelnen Plugins. Fluxelier lädt aktuell keine FFGL-/Wire-Effektdateien und enthält keine kommerziellen Resolume-Effekte. Der bestehende Import eigener GLSL-/Shadertoy-Quellen bleibt davon unabhängig.

Für die nächste Implementierungsrunde bieten importierte Bildmasken und Bloom direkten praktischen Nutzen. Sie bauen auf Keying, Transform und der vorhandenen Clip-/Ebenen-/Master-Struktur auf.

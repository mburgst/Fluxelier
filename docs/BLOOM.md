# Bloom · ab Fluxelier 0.24

Bloom verteilt helle Bildteile als weichen Lichtschein in ihre Umgebung. Er arbeitet auf dem Eingang seiner Position in der Effektkette: Clip → Ebene → Komposition → Master. Er kann mit Masken, Keying und anderen Effekten kombiniert und umsortiert werden. Jede Instanz hat unabhängige Werte, stabile MIDI-Ziele, Undo/Redo sowie Session-, Paket- und Preset-Persistenz.

## Bedienung

Im Tab **Effects** den gewünschten Scope wählen, nach **Bloom** suchen und **+ Add** drücken. Unter **Parameters · 3** stehen die zusätzlichen Regler:

| Regler | Verhalten |
| --- | --- |
| Glow strength | Stärke des hinzugefügten Scheins, 0–100 %. Bei 0 wird der gesamte Effekt übersprungen. |
| Threshold | Helligkeitsschwelle nach RGB-Luminanz. Nur hellere Pixel tragen zum Schein bei. 100 % schließt alle Pixel aus. |
| Transition | Weicher Anstieg oberhalb der Schwelle bis Threshold + Transition, begrenzt auf Weiß. 0 erzeugt eine harte Auswahl. |
| Radius | Maximale Ausdehnung des Unschärfekerns relativ zur Bildhöhe, 0–5 %. Der angezeigte Wert bleibt bei anderer Ausgabeauflösung gleich. |
| Wet / dry | Mischung mit dem unveränderten Eingang. 0 umgeht alle vier Bloom-Durchläufe. |

**Soft glow** ist ein einzelner breiter Bloom mit weicher Auswahl. **Neon halo** kombiniert Sättigung, Bloom und leichte chromatische Aberration. Beide stehen im oberen **•••**-Menü unter **Presets**. Replace ersetzt die gewählte Kette, Append hängt das Rezept an. Undo ist jeweils verfügbar.

Die Parametersektion bleibt beim Umsortieren, Hinzufügen oder Entfernen anderer Stufen aufgeklappt. Dieser Zustand gehört zur aktuellen Ansicht und wird nicht in der Session gespeichert.

## Transparenz und Reihenfolge

Der Schein darf vorhandene Alpha-Kanten erweitern. Vollständig transparente Pixel erzeugen keinen Schein, auch wenn ihre unsichtbare RGB-Farbe weiß ist. Die Ausgabe bleibt vormultipliziert und wird danach mit Ebenendeckkraft und Clip-Blend-Modus gemischt. Eine Maske **vor** Bloom begrenzt die leuchtende Quelle; eine Maske **danach** schneidet auch den entstandenen Schein ab. Master-Gain und Blackout bleiben nach sämtlichen Master-Effekten wirksam.

Die Rückmischung addiert den farbigen Schein zum Eingang, erweitert Alpha über die Vereinigung beider Deckungen und begrenzt RGB auf das resultierende Alpha. Wet/Dry mischt danach die beiden vormultiplizierten Ergebnisse. Es gibt keinen Bildspeicher über mehrere Frames, daher auch keine Nachbilder beim Clipwechsel oder Seek.

## Renderpfad und Grenzen

Vier GPU-Durchläufe: Helligkeitsauswahl in ein kleineres Ziel, horizontale und vertikale Unschärfe mit je 13 gewichteten Abtastungen, anschließend Rückmischung in voller Kompositionsauflösung. Der bisherige Blur bleibt unverändert. Die Passanzeige zählt für einen aktiven Bloom vier Durchläufe.

Je GL-Kontext teilen sich Bloom, Halation, Light rays, Anamorphic Streaks, Tilt-Shift, Pixel Sorting, Luma Mesh und Image to particles zwei RGBA8-Ziele in der Reihenfolge der Effektkette. Sie haben etwa die halbe Renderauflösung, höchstens 960 × 540 Pixel und zusammen rund 4 MiB. Der Renderer nutzt sie bei gleicher Größe wieder, ersetzt sie bei Größenwechsel und gibt sie nach einem Frame ohne aktiven Nutzer frei. Nach Kontextverlust legt er sie bei Bedarf neu an. Quell-, Kompositions- und Zwischenziele sind getrennte Lese- und Schreibziele. Alle GL-Aufrufe laufen in Kontext-Callbacks.

Halation nutzt dieselbe Helligkeitsauswahl und dieselbe separierbare Unschärfe. In der Rückmischung bestimmt die Helligkeit oberhalb des lokalen Highlight-Signals, wie viel rotorangener Saum hinzukommt. Damit behalten gleichmäßig helle Flächen ihren Farbton. [Halation-Regler](EFFECTS.md#foto-looks-und-halation)

Anamorphic Streaks verteilt die ausgewählten Lichter in drei Pässen ausschließlich horizontal. Die Kombination aus kurzen und längeren Abständen erzeugt einen durchgehenden, abklingenden Streifen. Bei der Rückmischung wird das lokale Highlight-Signal abgezogen und der Streifen kühl eingefärbt. [Objektiv-Looks](EFFECTS.md#objektiv-looks)

Tilt-Shift verkleinert den Eingang, filtert vormultiplizierte Farbe und Alpha horizontal und vertikal mit einem Dreiecksfilter und mischt die Unschärfe außerhalb des Schärfebands ein. Der Filter tastet an den Bildrändern die äußersten Pixel ab. [Tilt-Shift-Regler](EFFECTS.md#light-leak-und-tilt-shift)

Pixel Sorting nutzt die Ziele für Helligkeitsschlüssel und Zellverschiebungen. Der Sortierdurchgang bestimmt für jede Zelle ihren Rang innerhalb ihrer Strecke. Die Rückmischung verschiebt vormultiplizierte Bereiche des vollständigen Eingangs anhand dieser Ränge. [Pixel-Sorting-Regler](EFFECTS.md#pixel-sorting)

Luma Mesh tastet die Helligkeit an den Gitterknoten ab, projiziert das angehobene Raster perspektivisch und zeichnet Kanten oder Flächendreiecke in eines der reduzierten Ziele. **Surface** verwendet dort einen separaten 16-Bit-Tiefenpuffer in derselben reduzierten Auflösung mit höchstens rund 1 MiB pro GL-Kontext. Der Renderer gibt ihn nach einem Frame ohne aktiven Flächenmodus frei. Der zweite Durchgang mischt das Relief mit dem Effekt-Eingang. [Luma-Mesh-Regler](EFFECTS.md#luma-mesh)

Dies ist ein eigener **SDR-Effekt auf den vorhandenen 8-Bit-Farben**, keine HDR- oder physikalische Optiksimulation und keine pixelgleiche Resolume-Nachbildung. Sehr kleine Highlights können durch die Verkleinerung abgeschwächt werden; Vorschau und Ausgabe können an feinen Kanten abweichen. Auch Radius 0 behält die verkleinerte Helligkeitsauswahl und deren Interpolation. Breite/mehrfache Bloom-Ketten kosten zusätzliche GPU-Zeit; ein Leistungsnachweis für mehrere 4K-Videos steht aus.

Session-Schema 9 und Presetformat 2 bleiben erhalten. Dateien mit Bloom benötigen **Fluxelier 0.24 oder neuer**; ältere Versionen erkennen den neuen Effekttyp nicht. Importierte Bildmasken, HDR, Lens flares und zeitbasiertes Feedback sind damit nicht implementiert. Keine neuen Pakete, nativen Komponenten oder Downloads.

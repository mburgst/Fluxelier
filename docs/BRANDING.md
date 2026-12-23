# Fluxelier · Produktname und Icon

Seit 0.18 heißt das Produkt vorläufig **Fluxelier**. Das seit 0.17 vorhandene Motiv **Light ribbon** zeigt drei gefaltete Lichtflächen in Mint, Cyan und Violett auf einer dunklen Kachel. Es greift Ebenen, Bewegung und die vorhandene Mint-Palette auf. Das Icon bleibt unverändert.

Der Produktname steht zentral in `Directory.Build.props` (`Product`); die Oberfläche liest die Assembly-Metadaten. Desktop-Assembly und EXE heißen `Fluxelier`, ihre Avalonia-Ressourcen verwenden `avares://Fluxelier/`. Technische Namespaces und persistente Datenpfade bleiben `VideoMixer`, damit bestehende Sessions und Werkzeuge weiter funktionieren. Windows-Dateibeschreibung, Systeminfo und Release-Manifest nennen Fluxelier.

## Dateien und Einbindung

- Unverändertes erzeugtes Original: `src/VideoMixer.Desktop/Assets/Branding/light-ribbon-master.png` (1254 × 1254, RGBA).
- PNGs für 16, 20, 24, 32, 40, 48, 64, 96, 128 und 256 Pixel: `app-<Größe>.png` im selben Ordner.
- Windows-Icon mit allen zehn Größen: `app.ico` (32-Bit-DIBs bis 128 px, PNG für 256 px).
- `ApplicationIcon` bindet das ICO in die EXE ein. Der globale Avalonia-Style `:is(Window)` weist es auch abgeleiteten Fenstern zu. Seit 0.40 zeigt die Kopfzeile die Wortmarke mit einem Bernsteinbalken.
- Im Release liegen ICO und 256-Pixel-PNG zusätzlich unter `artwork/`.

`scripts/Build-Icons.ps1` erzeugt die Größen und das ICO aus dem vorhandenen Master erneut. Es skaliert und konvertiert das Format, ohne neue Gestaltung oder einen Netzwerkaufruf. Der normale Build verwendet die eingecheckten Exportdateien. Transparenz bleibt erhalten; Windows-LoadImage-Prüfung deckt alle nominalen Größen ab.

## Herkunft

Erstellt am 6. November 2026 mit dem integrierten **Imagegen**-Werkzeug (Built-in-Modus, kein CLI-/API-Key-Aufruf). Keine Referenzbilder. Das erzeugte Original bleibt unverändert erhalten. Die Projektgrafik wird unter der Projektlizenz MIT bereitgestellt. Dies ist keine Aussage zur markenrechtlichen Exklusivität des Motivs oder eines später gewählten Produktnamens.

## Verwendeter Prompt

```text
Use case: logo-design. Asset type: production Windows desktop application icon for an original live visual mixer / VJ instrument. Create ONE square icon asset, no presentation sheet, no lettering or words. The mark is a bold sculptural folded light-ribbon made of three interlocking broad planes, suggesting visual layers and a forward-moving play motion without using a generic play triangle. Strong asymmetric but balanced silhouette: a luminous mint-green upper plane (#77E7BB), a cyan middle plane, and a subtle violet lower plane; clear near-black negative-space separations. Subtle dimensional shading, crisp controlled edges, contemporary professional creative-software identity, restrained luminous color rather than bloom. Place the large mark centered on a deep charcoal (#101317) rounded-square tile with a very thin subtle rim. Tile occupies 94 percent of canvas, mark occupies 75 percent. Transparent canvas outside the tile's rounded corners. Designed to remain recognizable at 16, 24, 32 and 48 pixels: only three broad shapes, no hairlines, no details, no particles, no lens flares, no tiny facets, no camera or filmstrip, no letters, no watermark. Flat front view, no perspective tilted tile, no external cast shadow. Original visual identity, no existing product logos. 1024 by 1024 square.
```


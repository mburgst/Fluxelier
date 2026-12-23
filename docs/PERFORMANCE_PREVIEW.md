# Unabhängige Clip-Vorschau · 0.28

Im Clip-Inspector öffnet **Preview…** ein separates Fenster, während das Hauptfenster weiter bedienbar bleibt. Um einen anderen Clip ohne Start auszuwählen, den vorhandenen Select-Modus verwenden. Das normale direkte Auslösen per Kachel bleibt bestehen.

Die Vorschau unterstützt Generatoren, Bilder, Videos, GIFs sowie die vorhandenen lokalen GLSL-/Shadertoy-Importformate. YouTube-Clips sind nach dem Import lokale Videos. Automatisch eingepasste Dateiclips verwenden einen eigenen Decoder mit 360p-Qualität. Bei **Use original pixel size** liest der Vorschau-Decoder die Originalauflösung. Dazu übernimmt die Vorschau beim Öffnen die logische Canvas-Größe, den Ausschnitt und das Seitenverhältnis. Bei aktivem Output-Mapping rendert sie diese Ansicht mit einem Pixelbudget von 640 × 360 Pixeln. Video-/GIF-In/Out und Loop/OnceHold/OnceClear werden von der gewählten Platzierung übernommen.

**Pause/Resume**, **Restart preview** und **Include saved effects** wirken ausschließlich auf die Vorschau. Der Effektvergleich berücksichtigt den gespeicherten Bypass der Clip-, Ebenen- und Masterketten. Vorschau auf schwarzem Hintergrund, normal gemischt, volle Deckkraft; andere Ebenen, Clip-Blend gegen deren Inhalt sowie Live-Master-/Ebenenfader und Blackout sind hier nicht repräsentiert. Die echte Programmansicht bleibt dafür maßgeblich. Beat-Effekte folgen einer eigenen Vorschau-Uhr mit dem eingefrorenen BPM.

**Go live** startet den aktuellen Originalclip an seinem In-Punkt über den vorhandenen Launch-/Quantisierungspfad. Es übernimmt nicht die momentan sichtbare Previewposition. Einstellungen sind beim Öffnen eingefroren; erneutes Preview öffnet den aktuellen Stand. Go live verwendet die dann aktuellen Originaleinstellungen. Bei Projekt-/Clip-/Quellwechsel wird die Aktion gesperrt; same-layer Moves folgen der Originalinstanz. Cross-layer Moves oder ersetzte Clips sind ungültig.

## Ressourcen und Zuständigkeit

- `ClipAudition` bindet sich an Originalprojekt, Ebene, Clip und Quellenidentität, kopiert Look/Playback mit unabhängigen IDs und erzeugt eine eigene Engine. Kein Zugriff auf Live-Frame-/Decoderobjekte.
- Beide Engines werden ausschließlich vom UI-/Control-Besitzer bedient. Nur explizites Go live darf einen Befehl an die Live-Engine senden. Preview erzeugt keine Sessionhistorie/Dirty-Markierung.
- Ein Vorschaufenster zur Zeit. Vor einer neuen Instanz wird die vorherige geschlossen und deren `MediaPool.DisposeAsync` abgewartet, einschließlich bereits ersetzter Decoder. Close stoppt Timer und Engine, kündigt Medienarbeit und gibt GL-Ressourcen über den Kontext-Lebenszyklus frei.
- Natürliche Preview-EOF-Ereignisse werden nur in der privaten Engine verarbeitet. Fehler bleiben im Vorschaufenster sichtbar; keine automatischen Tooldownloads.
- Der Snapshot kopiert Einstellungen, nicht die Quelldatei. Externe Dateiveränderungen sind wie bei anderen lokalen Quellen sichtbar; nicht als eingefrorene Medienbytes verstehen.

Dies ist eine Abhör-/Audition-Analogie für stumme Visuals, kein zweites Live-Deck, kein Crossfader und kein Hintergrund-Preload für nahtlosen Decodertransfer. Die Trim-Zeitleiste bleibt die separate Funktion zum Scrubbing und Entwerfen von In/Out.

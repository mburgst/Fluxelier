# Formmasken und Farbpipette · 0.23

## Formmaske

Unter **Effects** nach `Shape mask` suchen und die Stufe zu Clip, Layer oder Master hinzufügen. **Parameters** aufklappen:

- **Shape:** Rectangle oder Ellipse.
- **Center X/Y:** Mittelpunkt von links/oben in Prozent der Bildbreite/-höhe.
- **Width/Height:** Größe relativ zum Ausgabebild. Für einen Kreis bei 16:9 muss die Breite in Prozent kleiner als die Höhe sein, etwa Width 45 %, Height 80 %.
- **Rotation:** −180 bis +180 Grad, mit Seitenverhältniskorrektur.
- **Feather:** weicher Übergang nach innen, bezogen auf die Bildhöhe; bei Ellipsen eine Näherung des Kantenabstands. Null erzeugt eine harte Kante.
- **Keep:** Inside erhält den Innenbereich, Outside kehrt die Maske um. Breite oder Höhe null ergibt eine leere Maske; invertiert wird das gesamte Bild erhalten.
- **Strength:** Stärke der Maskierung. **Wet/Dry** mischt die gesamte Effektstufe.

Masken multiplizieren die vorhandene Alpha-Transparenz. Auf Clip/Ebene werden darunterliegende Ebenen sichtbar, auf dem Master wird das fertig gemischte Bild maskiert; entfernte Bereiche erscheinen im Ausgabefenster schwarz. Die Position in der Effektkette ist relevant: Transform vor einer Maske verschiebt den Inhalt, Transform danach verschiebt das bereits maskierte Bild.

Seit 0.56.0 verwendet **Image / text mask** eine PNG als Alpha- oder Helligkeitsmaske. [PNG-Masken und Regler](EFFECTS.md#fluid-warp-image--text-mask-relief-light-und-hud-scanner)

## Chroma-Key-Farbe wählen

Bei einer **Chroma key**-Stufe auf **Choose color…** klicken. Der Dialog bietet Hexwerte (`#RRGGBB` oder `#RGB`), RGB-Zahlen 0–255, acht Farbfelder und eine Pipette auf einem eingefrorenen Bild.

Die Pipette liest das **Eingangsbild unmittelbar vor der ausgewählten Effektstufe**. Bereits vorgeschaltete aktive Effekte sind enthalten; die ausgewählte Keying-Stufe und spätere Effekte nicht. So ist Grün auch dann auswählbar, wenn der Keyer es bereits entfernt. Bei einer umgangenen Kette zeigt die Pipette das unveränderte Ketten-Eingangsbild. Pause wird nicht aufgehoben; laufende Wiedergabe läuft während der Farbauswahl weiter.

Das Standbild ist höchstens 512 Pixel breit und stammt aus dem Vorschau-Renderer, nicht aus einem Screenshot des Desktops oder der vollen Originaldatei. Klick/Touch berücksichtigt Seitenränder und die Bildausrichtung. Halbtransparente Bildpixel werden für die Farbauswahl entvormultipliziert; fast vollständig transparente Pixel (Alpha unter 8/255) werden abgewiesen, weil ihre Farbe unzuverlässig ist. Der abgetastete 8-Bit-RGB-Wert ist keine farbmetrische Originaldatei-/HDR-Messung.

**Refresh snapshot** liest das aktuelle Bild erneut. Ein inaktiver Clip oder eine stumme/auf null gesetzte Ebene hat keinen Live-Eingang; der Dialog erklärt das und erlaubt weiterhin manuelle Farbeingabe. Die Pipette startet keine Clips automatisch. Kein Screenshot wird gespeichert oder übertragen.

Alle Eingaben bleiben zunächst ein Entwurf. **Apply color** übernimmt R/G/B gemeinsam als einen Undo-Schritt; **Cancel**, Escape und Fensterschließen verwerfen den Entwurf. Eine inzwischen entfernte Effektstufe oder ausgetauschte Session verhindert die Übernahme. Undo der Farbe lässt spätere Live-Änderungen an Toleranz, Softness, Wet/Dry und anderen Reglern bestehen. Der Decoder und die Pause bleiben erhalten.

## Selektiver Farbersatz

Im Katalog **Color & grading → Color Replace** hinzufügen. Mit **Source color** die zu ersetzende Farbe per Pipette aus dem Eingangsbild aufnehmen. **Replacement color** öffnet denselben Farbdialog für die Zielfarbe. Beide Felder unterstützen Hex, RGB, Farbfelder und die Pipette. **Apply color** übernimmt jeweils eine Farbe als gemeinsamen Undo-Schritt.

**Tolerance** bestimmt den Bereich um die Quellfarbe, der vollständig durch die Zielfarbe ersetzt wird. Bei 0 % wird der passende 8-Bit-RGB-Wert getroffen. **Feather** legt fest, wie weit der weiche Übergang zur Originalfarbe über diese Toleranz hinausreicht. Bei 0 % ist die Grenze hart. **Wet / dry** dosiert den gesamten Effekt. Die Deckkraft der Pixel bleibt erhalten. Die Startwerte sind Grün als Quellfarbe, Magenta als Zielfarbe, 8 % Toleranz und 12 % Feather.

Die Regler für Toleranz, Feather und die einzelnen RGB-Kanäle lassen sich wie andere Effektparameter MIDI-Zielen und numerischen Treibern zuordnen. Set-Schema 24 und Presetformat 2 speichern die Parameter. Zum Öffnen einer gespeicherten **Color Replace**-Stufe ist ein Build mit diesem Effekttyp erforderlich.

## Effektsuche und Reset

**Find an effect…** filtert den Katalog nach Name und Beschreibung. Bei keinem Treffer ist Add deaktiviert. Bereits hinzugefügte Stufen und Wiedergabe bleiben unverändert.

**Reset** setzt Amount, Wet/Dry und alle benannten Parameter einer Stufe auf ihre Vorgaben zurück. ID, Position, On/Off-Zustand und MIDI-Mappings bleiben bestehen. Reset ist ein eigener Undo-Schritt; eine schon unveränderte Stufe erzeugt keine Historie. Werteabholung der MIDI-Regler verwendet danach wieder die aktuellen Zielwerte.

## Kompatibilität und Ressourcen

Schema 9 und Presetformat 2 bleiben unverändert. Die Farbauswahl schreibt die vorhandenen RGB-Parameter und bleibt damit zu Fluxelier 0.22 kompatibel. Sessions/Presets **mit Shape mask benötigen 0.23 oder neuer**; ältere Versionen kennen diesen Effekttyp nicht. Alle bisherigen Dateien bleiben lesbar, und portable Pakete nehmen Maskenparameter wie andere Effekte auf.

Auf dem Control-Besitzer wird höchstens eine Capture-Anfrage pro Renderer gehalten. Nur im GL-Callback wird die passende Eingangstextur in ein begrenztes temporäres Ziel kopiert und zurückgelesen. Textur/FBO werden sofort freigegeben, Dialog-Bitmaps bei Refresh/Schließen entsorgt; Abbruch und Zeitlimit entfernen die Anfrage. Inaktive Quellen melden Verfügbarkeit ohne den Live-Renderer als fehlerhaft zu markieren. Kein zusätzlicher Decoder, keine kontinuierlichen Readbacks und keine neuen Pakete, Modelle oder Downloads.

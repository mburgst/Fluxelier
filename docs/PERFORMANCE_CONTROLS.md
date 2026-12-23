# Perform · Fluxelier

**Perform** über der Clipmatrix öffnet acht Makros sowie die Tabs XY, Drivers, Looks, Gesture und Morph. Das Fenster kann während der Wiedergabe offen bleiben. **Drive** an einem numerischen Effektregler öffnet direkt dessen festes Ziel.

## Makros und XY

Die acht Makros haben stabile IDs, eigene Namen, einen manuellen Wert und einen Schalter für ihre Zielbindungen. Name bearbeiten und Enter drücken bzw. das Feld verlassen. **Learn** verbindet den Regler mit dem nächsten MIDI-Eingang. Beispielsweise lassen sich so die acht LPD8-Regler zuordnen. Eigene Zuordnungen haben weiterhin Vorrang vor Geräteprofilen; Bereiche, Invertierung, Entfernen und Pickup stehen in der bestehenden MIDI-Verwaltung zur Verfügung. Die APC-Fader-Belegung bleibt erhalten.

**Targets** zeigt zugeordnete Parameter mit Namen, From-/To-Bereich und fehlenden Zielen. Eine Bindung zum Bearbeiten auswählen oder mit × entfernen. Weitere Ziele über die Suche im Drivers-Tab wählen und mit Apply driver hinzufügen. Ein Makro kann bis zu 16 Ziele gleichzeitig steuern. Die Abbildung ist `From + (To − From) × Makrowert`; From > To invertiert den Bereich. Ausschalten des Makros lässt die manuellen Grundwerte seiner Ziele wirksam werden und entfernt keine Bindungen.

XY steuert zwei ausdrücklich gewählte, unterschiedliche Makros. **Use this pair** übernimmt die Zuordnung. X läuft von links nach rechts, Y von unten nach oben. Maus/Touch ziehen; Pfeiltasten ändern um 1 %, Shift um 10 %. Ein Ziehvorgang übernimmt beide Werte mit einem Undo-Schritt. Ein Projektwechsel verwirft alte Gestenziele. Bei kleinen Fenstern bleiben beide Bereiche unabhängig scrollbar; im normalen Fenster sind alle acht Makrofader sichtbar.

## Ein Treiber pro Ziel

Numerische Effektparameter einschließlich Amount, Wet/dry und benannter Zahlenparameter sowie Ebenen- und Masterdeckkraft können gesteuert werden. Auswahlfelder wie Maskenform, Clipstarts, Bypass-Schalter und Makros selbst sind keine Treiberziele. Dadurch gibt es keine rekursiven Makros oder Modulationszyklen. Namen und Inspector-Auswahl sind keine Zieladresse: Effekt-ID plus Parameter-Key bzw. stabile Layer-ID binden den tatsächlichen Wert.

**Drivers** bietet Manual, eines der acht Makros oder LFO. Apply driver ersetzt ausdrücklich den bisherigen Treiber des ausgewählten Ziels; diese Konfigurationsänderung ist ein Undo-Schritt. Ändert sich während der Bearbeitung Projekt, Zielinstanz oder bestehende Treiberzuordnung, wird der Entwurf abgewiesen. Fehlende Ziele bleiben sichtbar und gespeichert. Sie werden niemals anhand gleicher Namen auf neue Effekte umgebogen. Die Suche zeigt bis zu 200 passende verfügbare Ziele sowie zusätzliche fehlende Referenzen, insgesamt höchstens 220 Einträge; gezielt nach Ebenen-, Clip- oder Effektnamen suchen.

Der allgemeine LFO bietet Sinus, Dreieck, Sägezahn und Rechteck, From/To, Phase 0–1 und eine Zykluslänge von 0,125 bis 128 **Beats oder Sekunden**. Er folgt der Sessionuhr; eine pausierte Videoquelle pausiert diese Uhr nicht. Tempoänderungen erhalten die Beatphase. Seconds ignoriert BPM. Sync beat kann die Beatphase bewusst versetzen. Bis zu 64 LFO-Ziele sind möglich; an einem Ziel darf genau ein Makro oder LFO liegen, auch wenn dieser gerade deaktiviert ist.

**Grundwerte bleiben erhalten.** Der Renderer berechnet wirksame Werte einmal pro Frame, ohne gespeicherte Parameter oder Undo-History zu animieren. UI-Fader bleiben auf dem Grundwert. Perform zeigt Base und live/effective; gesteuerte Ebenen-/Masterfader zeigen Grundwert → wirksamen Wert, Effektregler zusätzlich ihren Treiber. Diese UI-Anzeigen werden langsamer aktualisiert als das Rendering.

Eine manuelle Änderung über Maus, Touch, erfassten MIDI-Pickup, Look-Recall, Reset oder RGB-Farbauswahl übernimmt die jeweils betroffenen Ziele. **Resume driver** gibt sie wieder frei. Übernahmemarken werden mit der Session gespeichert. Undo eines solchen Parameteredits stellt seinen vorherigen Wert und die betroffene Übernahmemarke wieder her; andere Live-Werte bleiben erhalten. Wartender MIDI-Pickup verändert weder Werte noch Treiberzuständigkeit. Bei bewegten Treiberwerten kann ein Controller den wirksamen Wert kreuzen; nach Übernahme gilt wieder die gewöhnliche Erkennung externer Änderungen und Reconnects.

## Selektive Looks

Im Looks-Tab Werte ausdrücklich anhaken, Namen vergeben und **Capture selected values** wählen. Filterwechsel behalten die Auswahl bei. Maximal 128 Werte pro Look und 32 Looks pro Session. Die Aufnahme friert **wirksame** Werte desselben Auswertungszeitpunkts ein; beispielsweise einen LFO-Zustand oder den momentanen Gesture-Makrowert. Neben normalen numerischen Zielen können auch Makrowerte gewählt werden.

**Recall selected** übernimmt die gespeicherten Werte unmittelbar als eine Bearbeitung und setzt deren direkte Treiber auf manuell. Alle Ziele müssen verfügbar sein. Recall steht außerhalb einer Gesture-Aufnahme zur Verfügung. Undo/Redo erhalten die aktuelle Clipwiedergabe einschließlich pausierter Decoder.

Looks gehören zur Session, nicht zur persönlichen `.vfx.json`-Preset-Bibliothek. Presets bleiben eigenständige Effektkopien ohne Performance-Bindungen. Neue Clipkopien bekommen weiterhin unabhängige Effekt-IDs; Bindungen springen nicht auf Kopien. Audition und gesammelte Clipausschnitte frieren die bei Öffnung wirksamen Clip-Effektwerte unabhängig ein. Die Clip-Audition friert zusätzlich Layer-/Master-Effekte ein, ohne Live-Makros oder LFOs in ihre private Engine zu übernehmen.

## Look-Morphing

Zwei Looks unter **Perform → Looks** speichern und unter **Morph** als **Look A** und **Look B** auswählen. **Use pair** übernimmt das Paar in das Set. Auch der Start mit **A → B in 4 beats** übernimmt das gewählte Paar. Der Fortschritt zeigt den Anteil von Look B. Bei 50 % liegt jeder gemeinsame Wert genau in der Mitte. Der Abgleich verwendet stabile Ziel-IDs einschließlich benannter Effektparameter. Ein Paar braucht mindestens ein gemeinsames Ziel und alle gemeinsamen Ziele müssen verfügbar sein. Ein Makrowert wirkt über seine regulären Bindungen. Direkt gemischte Ziele übernehmen die manuelle Kontrolle über ihre Treiber.

Mit **Learn MIDI fader** einen MIDI-CC-Regler zuordnen. Bereich, Invertierung und Pickup folgen den Einstellungen unter MIDI. Bei aktivem Pickup übernimmt der Regler beim Erreichen oder Kreuzen der aktuellen Faderposition. Der Bildschirmfader und ein übernommener MIDI-Fader können eine laufende Automatik jederzeit ablösen.

**A → B in 4 beats** startet sofort bei A und erreicht B nach vier Beats. Tempoänderungen ändern die Geschwindigkeit, während Tap und Sync die vergangene Zeit in Beats erhalten. Die Automatik läuft auch bei pausiertem Video und geschlossenem Perform-Fenster weiter. **Stop** hält den aktuellen Zwischenstand. Ein automatischer Durchlauf mit geänderten Werten lässt sich nach Abschluss oder Stop als ein Schritt rückgängig machen, wenn Performance Lock ausgeschaltet ist. Faderbewegungen laufen als Live-Eingaben. Ein direkter Eingriff an einem betroffenen Ziel, der Start einer Gesture-Aufnahme oder ein Undo/Redo beendet die Automatik.

Für den Start per Taste unter **Morph** auf **Learn MIDI start** klicken und ein MIDI-Pad oder einen CC-Taster drücken. Nach dem Loslassen startet der nächste Druck die Vier-Beat-Überblendung des im Set gewählten Paars, auch bei geschlossenem Perform-Fenster. Eine gedrückt gehaltene Taste löst einmal aus. Weitere Tastendrücke während eines laufenden Morphs lassen ihn weiterlaufen. Die Zuordnung wird mit dem Set gespeichert. In **Manage mappings…** erscheint sie als **Perform · Start look morph (4 beats)**.

**Save session** speichert das gewählte Paar in seiner A/B-Reihenfolge zusammen mit der MIDI-Zuordnung und den Parameterwerten. Beim Öffnen steht der Fader für dieses Paar sofort bereit. Seine Pickup-Position wird aus den gespeicherten Werten abgeleitet. Haben einzelne Regler nach der letzten Überblendung andere Werte erhalten, ergibt sich daraus die nächstliegende gemeinsame Faderstellung. Das Öffnen übernimmt die gespeicherten Werte und wartet auf eine neue Eingabe. Eine zuletzt laufende Automatik bleibt gestoppt.

**Clear pair** entfernt die Auswahl aus dem Set. **Stop all** deaktiviert das Paar für den laufenden Betrieb. **Use pair** oder ein neuer Druck auf die zugeordnete Starttaste aktiviert es erneut. Wird einer der beiden Looks gelöscht, entfällt auch die Auswahl. Fehlt ein gemeinsames Effekt- oder Ebenenziel, bleibt das Paar gespeichert und beide MIDI-Ziele warten auf ein verfügbares Paar. Nach Wiederherstellung des Ziels lässt sich das Paar wieder verwenden. Die Paar-Auswahl ist ab Set-Schema 25 verfügbar. Ältere Sets öffnen mit ihren gespeicherten Looks und MIDI-Zuordnungen und starten mit freier Paarauswahl.

## Gesture Looper

Ein ausgewähltes Makro über **4, 8 oder 16 Beats** aufnehmen. **Record from next bar** wartet auf die nächste Vierer-Taktgrenze. Danach Maus/Touch/MIDI bewegen. Die Aufnahme ist auf 32 Werte pro Beat begrenzt, maximal 512; nach der gewählten Länge ersetzt sie die zuvor gespeicherte Kurve als genau einen Undo-Schritt. Während der Aufnahme erzeugt die Bewegung dieses Makros keine zusätzlichen Edit-Einträge. Die letzte manuelle Reglerstellung bleibt bestehen. **Stop / cancel** verwirft eine unfertige Aufnahme und erhält die vorige Kurve.

**Play from next bar** spielt die gespeicherte Kurve mit linearer Interpolation und BPM-Synchronisierung in Schleife. Der gespeicherte manuelle Makrowert wird dabei nicht überschrieben. Manuelles Bewegen dieses Makros beendet seine Loop-Wiedergabe. Stop all, Projektwechsel, Undo/Redo der Kurve und Remove saved gesture stoppen bzw. verwerfen die Laufzeitaktivität; sie starten keine Aufnahme oder Wiedergabe erneut. Beim Laden werden Kurve und Einstellungen gelesen, aber **nicht automatisch abgespielt**. Schließen des Perform-Fensters lässt eine bereits gestartete Aufnahme oder Loop-Wiedergabe weiterlaufen; Stop / cancel bzw. Stop all beendet sie.

Die Aufnahme läuft auf dem Control-Timer. Verpasste Abtastpunkte werden mit dem zuletzt beim nächsten Timeraufruf verfügbaren Makrowert gefüllt; kein framegenauer Recorder und kein MIDI-Sequencer. Ein Looper für mehrere Spuren, Step-Sequencer, Overdub und musikalische Clip-/Loop-Übergänge sind nicht enthalten.

## Daten und Umsetzung

Die folgenden Performance-Felder wurden mit Schema 11 in Version 0.30 eingeführt. Seit Schema 12 gehört der A/B-Crossfader zu den numerischen Makro-, LFO- und Look-Zielen. [Show-Vertrag](SHOW_PLAYBACK.md).

Schema **11** speichert acht Macro-IDs/-Namen/-Grundwerte/-Bindungen, die XY-Zuordnung, LFO-Konfigurationen, manuelle Übernahmen, Looks und eine begrenzte Gesture-Kurve. `ControlTarget.MacroId` ergänzt die bisherigen Adressen; vorhandene null-key Amount-Targets bleiben unverändert. Schema 1–10 wird weiter gelesen, portable Pakete mit Schema 6–11 ebenfalls. Alte Sessions erhalten acht ungebundene Makros ohne Treiber/Looks/Kurve. Neu gespeicherte Sessions benötigen 0.30+. Presetformat 2, Quellressourcen, MIDI-Geräteidentität und Node-Protokoll 1 bleiben erhalten.

Treiberkonfigurationen, Look-Werte und Kurven verwenden immutable Collections. Zielverfügbarkeit wird auf dem Control-Owner bei Struktur-/Effekt-/Konfigurationsänderungen vorbereitet und als immutable Lookup vom Renderer gelesen. Nur benötigte Effekte erhalten aufgelöste Kopien; keine Rückschreibung in Projektwerte. GL-Pässe, vormultipliziertes Alpha und abschließendes Master/Blackout bleiben unverändert. Automationsphasen und laufende Aufnahme/Wiedergabe sind Laufzeitzustand.

Desktop und Node enthalten denselben Perform-/Renderpfad. Es gibt in 0.30 keine neuen Remote-Kommandos für Macro-/Look-/Gesture-Bedienung, keinen gemeinsamen Taktstart zwischen Rechnern und keinen Frame-Sync. Die bestehenden Remote-Fader können wie lokale manuelle Fader übernehmen. Ab 0.31 ergänzt [Show](SHOW_PLAYBACK.md) Medienvorbereitung, Clip-Fades, A/B und manuelle Cues. Erweitertes Node-Deployment und Synchronisierung bleiben getrennte Arbeit.
## Lokaler Audioeingang und OSC

**Perform → Audio analysis…** liest nach **Start input** einen ausdrücklich ausgewählten Windows-Audioeingang. Bass, Mitten und Höhen lassen sich jeweils einem Makro zuordnen. **Attack**, **Release** und **Input gain** regeln die Reaktion. Die Zuordnungen gelten für das geöffnete Analysefenster. **Stop input** oder Schließen gibt den Eingang frei. Fluxelier gibt kein Audio aus.

**MIDI → OSC…** bietet einen optionalen Listener auf `127.0.0.1`. Standardport ist 9000. OSC verwendet UDP. OSCQuery stellt auf demselben Port per HTTP den lesbaren Adressbaum und `/?HOST_INFO` bereit. Anzeigen der aktuellen Werte, WebSocket und automatische Suche gehören nicht zu diesem Umfang.

| OSC-Adresse | Argument |
| --- | --- |
| `/fluxelier/master` | Float 0–1 |
| `/fluxelier/layer/1/opacity` bis `/fluxelier/layer/8/opacity` | Float 0–1 |
| `/fluxelier/macro/1` bis `/fluxelier/macro/8` | Float 0–1 |
| `/fluxelier/blackout` | Ganzzahl 0 oder 1 |
| `/fluxelier/cue/go` und `/fluxelier/cue/cancel` | Ganzzahl 1 |
| `/fluxelier/clip/beats` | Ganzzahl 4 oder 8 für den ausgewählten Beat-Loop |

Die Anwendung verarbeitet Einzelmeldungen auf dem UI-Thread. Schließen des Fensters oder Laden eines anderen Sets beendet den Listener. [OSC 1.0](https://opensoundcontrol.stanford.edu/spec-1_0.html) · [OSCQuery](https://github.com/Vidvox/OSCQueryProposal)

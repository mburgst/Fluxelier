# Show · Fluxelier 0.32 / Etappe C

**Show** über der Matrix öffnet A/B, Ebenenrouting, Clip-Fades und eine Cue-Liste. Desktop und Node benutzen denselben Core, Medienpool und Renderer. Keine neue Dependency, keine fremden Übergangsshader, keine Audioausgabe.

## Cue-Probe und Wechsel am Loop-Ende

**Rehearse…** öffnet einen bewegten Probelauf für den bereiten Cue. Die Vorschau spielt lokale Kopien der aktuellen Clips ab In und lädt den nächsten Cue in separaten Decodern vor. **Rehearse Go** führt den Übergang in der Vorschau aus. Probelauf und Live-Show haben getrennte Wiedergabe. Die Vorschau verwendet 360p, bis zu acht laufende Ebenen und lässt lokale Kameraeingänge aus.

**Go after loop** hält den bereiten Cue bis zur nächsten Grenze eines laufenden Video- oder GIF-Loops. Die Aktion setzt einen getrimmten Loop ohne Loop-Fade voraus, dessen Ebene der Cue übernimmt. **Cancel** verwirft den Start. Änderungen an Quelle oder Bereich, ein manueller Start und fehlende Bereitschaft beenden die Vormerkung. Der Wechsel wird im nächsten UI-Takt ausgelöst.

## Performance-Schreibschutz

**Lock edits** oberhalb der Matrix zeigt im aktiven Zustand **Edits locked**. Der Schalter schützt Matrix, Medienbibliothek, Effekte, Clip-Timing, Cues, Ausgabeprofile, Set-Wechsel, MIDI-Mappings und Undo/Redo vor Änderungen. Beim Einschalten endet MIDI-Learn, und laufende Medienjobs mit geplantem Projekt-Commit werden abgebrochen. Bereits gespeicherte Medienkopien bleiben für spätere Importe im Cache.

Starts, Stop, Pause, Banknavigation, Fader, Makros, XY, Look-Aufruf und Cue Prepare/Go bleiben verfügbar, auch über ihre vorhandenen MIDI-Zuordnungen. Gelernte MIDI-Beat-Tasten bleiben für ausgewählte Loops mit **Set tempo** nutzbar. F12 ist im Hauptfenster, in Show und Perform sowie in den Ausgabefenstern erreichbar. Der Schalter gilt für die laufende Instanz. Beim Neustart ist die Set-Bearbeitung verfügbar. Booth view dimmt unabhängig davon die lokale Vorschau.

## A/B und Ebenen

**Enable A/B mixing** aktiviert zwei benannte Gruppen mit stabilen IDs. Jede Ebene kann **A**, **B** oder **Outside** zugeordnet werden. Der zusätzliche Crossfader läuft von A links nach B rechts; **Learn A/B** verwendet die vorhandene MIDI-Werteabholung. Die acht APC-Layerfader und der Masterfader behalten ihre Bedeutung. Makros, LFOs und selektive Looks können den A/B-Wert ebenfalls adressieren; Grundwert, wirksamer Wert und manuelle Übernahme folgen dem Perform-Vertrag.

Die Ebenen innerhalb einer Gruppe behalten ihre Reihenfolge, Deckkraft, Clip-/Ebeneneffekte und Blend-Modi. Die Kette von A bzw. B bearbeitet anschließend das vollständige Gruppenbild. Der Crossfader mischt diese beiden Ergebnisse linear mit vormultipliziertem Alpha. Outside-Ebenen liegen danach über dem A/B-Bild, wieder in ihrer Ebenenreihenfolge. Mastereffekte, Masterdeckkraft und Blackout folgen zuletzt. Ist A/B ausgeschaltet, gilt die globale Ebenenreihenfolge. Gruppenzuordnungen und Effektketten bleiben gespeichert.

Ein leerer Gruppenendpunkt ist transparent bzw. auf dem Programmausgang schwarz. Auch bei Crossfader 0/100 laufen die Clips beider Gruppen weiter.

### Gruppeneffekte bearbeiten

Im **Effects**-Tab des Inspectors **Group A** oder **Group B** auswählen. Jede Gruppe hat ihre eigene Kette mit bis zu 16 Stufen und einem eigenen **Chain on**-Schalter. Verwende den Effektkatalog oder die Presets wie bei einer Clip- oder Ebenenkette. Gelernte MIDI-Zuordnungen, Makros und Looks referenzieren die IDs der jeweiligen Effektstufen. Kettenbearbeitungen sind rückgängig zu machen und erhalten die laufende Wiedergabe.

Gruppeneffekte wirken im VJ-Modus bei aktivem **Enable A/B mixing**. Der Renderer verwendet für beide Gruppen die vorhandenen A/B- und Effektziele. Zeitbasierte Effekte erhalten je Gruppe und Ausgabekontext eine eigene begrenzte Historie. Wechsel von Gruppenmitgliedern oder ihrer Quelle bzw. ihres Bereichs setzen die betroffene Historie zurück. Bypass und Blackout geben sie frei.

## Cut und Fade beim Clipwechsel

**Fade · sec** pro Ebene: 0 bedeutet Cut, positive Werte bis zehn Sekunden einen linearen Fade. Ein Clipstart aus einer leeren Ebene bleibt direkt. Das vorhandene Startgrid bestimmt den Startbefehl; die Fade-Dauer wird in Sekunden gemessen, unabhängig von BPM oder einer danach pausierten Quelle.

Beim Wechsel bleiben der bisherige Clip und sein Decoder während des Fades erhalten. Sein Pausenzustand und seine Quellzeit werden übernommen. Der neue Clip startet normal bei In. Für beide Zweige gilt Quelle → Clip-FX → Ebenen-FX → jeweiliger Blend-Modus über demselben unveränderten Hintergrund. Erst diese beiden Ergebnisse werden überblendet. So stimmen auch bei unterschiedlichen Clip-Blends beide Endpunkte; die Masterkette läuft einmal danach.

Bei Video/Bild/GIF wartet der Fade-Anfang auf das erste neue Bild. Bis dahin bleibt das alte Bild bzw. die alte Quelle sichtbar. Bei einem Decoderfehler bleibt dieser Zustand begrenzt bestehen, bis der Bediener erneut startet oder stoppt; kein automatisches Zurückspringen auf eine andere Platzierung. Generatoren und Shader starten ihre Fade-Uhr mit dem Startbefehl. Shader werden erst im jeweiligen GL-Kontext kompiliert.

Ein erneuter Start während eines Fades ersetzt den auslaufenden Zweig durch den zuletzt gestarteten Clip. Er übernimmt **nicht** das bereits gemischte Zwischenbild; bei sehr schnellen Wiederholungen kann das sichtbar springen. Es entstehen keine Ketten aus immer mehr auslaufenden Decodern. Stop, Entfernen/Ebenenwechsel einer beteiligten Platzierung, Quellen-/Bereichsänderung, Qualitätswechsel und Projektwechsel verwerfen betroffene Übergänge. Undo startet sie nicht erneut. Ein Fade erhält die jeweils aktuellen Ebenen-/Masterwerte und Blackout.

Die bestehende Loop-/OnceHold-/OnceClear-Wiedergabe bleibt erhalten. Ohne aktivierte Loop-Überblendung können getrimmte Loops beim nativen Re-Seek das letzte Bild kurz halten. Mediengeschwindigkeit wird nicht an BPM angepasst.

## Loop-Überblendung pro Clip

**Clip → Trim… → LOOP FADE · SEC** aktiviert die Überblendung für Video oder GIF. 0 ist aus; erlaubt sind 0,1–5 Sekunden, höchstens die Hälfte des gewählten Bereichs und ausschließlich im Loop-Modus. Ein bekanntes Out ist erforderlich. Bei **To end of file** übernimmt Apply die mit ffprobe gelesene Dauer als expliziten Out-Punkt. Ohne lesbare Dauer Out manuell angeben. Der Wert gehört zur Platzierung, wird mitkopiert und auch im Ausschnitt-Sammel-Editor erhalten; die Quelldatei bleibt unverändert.

Während der Wiedergabe wird der nächste Durchlauf in einem eigenen Decoder bei In vorbereitet und pausiert. Ab Out minus Überblenddauer läuft dieser Kopf parallel zum Ende des aktuellen Durchlaufs. Die GPU mischt beide Quellbilder mit vormultipliziertem Alpha **vor** Clip-/Ebeneneffekten; diese Ketten laufen einmal über das gemischte Bild. Blend-Modus, A/B, Master und Blackout behalten ihre Reihenfolge. Die vorhandenen zwei Quell-Scratch-Targets reichen; zusätzlich benötigt jeder GL-Kontext nur eine Kopftextur. Nach dem Fade wird derselbe vorbereitete Decoder samt Frameobjekt aktiv. Es gibt keinen Prozessneustart an dieser erfolgreichen Loop-Grenze. Neue Kopfdecoder werden während des nächsten Durchlaufs vorbereitet; weder komplette Videos noch lange Framefolgen werden gepuffert.

Pause hält beide Durchläufe und den durch dekodierte Frames bestimmten Mischfortschritt. Ebenen-Playback-Revision, Effektuhr und History werden durch die Wiederholung nicht zurückgesetzt. Der Überlappungsbereich verkürzt die Wiederholperiode um die Fade-Dauer: 10 Sekunden Bereich mit 1 Sekunde Fade ergeben nach dem ersten Durchlauf ungefähr 9 Sekunden pro Wiederholung. Die vorhandene 30-FPS-Dekodierung bestimmt die zeitliche Auflösung.

Der zusätzliche Decoderplatz bleibt begrenzt: **Cue Prepare hat Vorrang vor einem noch pausierten Loop-Kopf.** Solange eine Cue-Vorbereitung oder ein Clip-Fade den Platz belegt, läuft der Clip gewöhnlich weiter, ohne Loop-Crossfade; dabei ist die alte Re-Seek-Pause möglich. Prepare unterbricht keinen bereits laufenden Loop-Fade, sondern meldet die Belegung. Automatische Folgeaktionen warten auf diesen Platz bis zu ihrer Deadline. Nach Freigabe wird wieder ein Loop-Kopf vorbereitet. **Show check & diagnostics** zeigt den aktuellen Loop-Status.

Stop, Projekt-/Quellen-/Bereichs-/Qualitätswechsel entfernen den Kopf. Dateiversionsänderungen verlangen einen erneuten Clipstart. Bei einem fehlgeschlagenen Kopfdecoder bleibt der normale Loop-Pfad aktiv, der Fehler wird angezeigt und erst ein erneuter Start/Bereichswechsel erlaubt einen neuen Versuch. Zu langsame Dekodierung kann das letzte gültige Bild halten; kein Echtzeit-/4K-/Scanout-Versprechen. Eine verkürzte oder beschädigte Datei kann trotz bekanntem Out früher enden; vorhandene Bilder werden gehalten bzw. überblendet.

## Cues anlegen und spielen

1. **Edit cue** öffnen, Namen und optional eine Bediennotiz eintragen. **New cue** im Play-Tab beginnt einen neuen Entwurf; **Edit selected / Reload selected** lädt einen gespeicherten Cue neu und verwirft die bisherigen Feldentwürfe.
2. Je gewünschter Ebene einen Clip wählen. **Skip** lässt deren laufenden Clip unangetastet. **Use live clips** übernimmt die aktuelle Auswahl; **Use selected column** nimmt die im Hauptfenster ausgewählte Spalte. Beide Aktionen bearbeiten nur den Entwurf.
3. Optional einen selektiven Look wählen. **Save cue** speichert bzw. aktualisiert den ursprünglichen Cue als einen Undo-Schritt. Maximal 64 Cues, jeweils ein Clip auf bis zu acht unterschiedlichen Ebenen, Namen bis 64 und Notizen bis 512 Zeichen.
4. Im **Play**-Tab einen Cue auswählen, **Prepare** drücken und die Bereitschaft pro Ebene prüfen. Ungespeicherte Feldänderungen müssen vorher gespeichert oder neu geladen werden.
5. **Go** bzw. das über **Learn Go** belegte MIDI-Pad gibt den Cue frei. Immediate startet sofort; Beat/Bar wartet auf das bestehende Raster. Alle betroffenen Clips werden durch ein gemeinsames Playback-Ereignis gestartet. Der optionale Look wird erst beim tatsächlichen Start angewandt und übernimmt nur seine erfassten numerischen Werte. Ein gewählter Makrowert beeinflusst dabei wie sonst seine Bindungen.

**Now** nennt den zuletzt gestarteten Cue. Ohne Follow-Aktion wird der folgende Listeneintrag ausgewählt, aber nicht automatisch vorbereitet oder gestartet. Previous/Next ändern nur die Auswahl; ↑/↓ sortieren die Liste mit Undo. **Cancel** verwirft Vorbereitung und vorgemerkten Cue. Stop all und Projektwechsel tun dasselbe. Ein normaler Clip-/Spaltenstart während eines vorgemerkten Cues cancelt den gesamten Cue. Ein Stop einer Ebene cancelt ebenfalls den vorgemerkten Cue; die übrige laufende Show bleibt bestehen.

Cues verwenden Layer-/Clip-IDs, keine Slotkoordinaten. Verschieben innerhalb derselben Ebene bleibt gültig. Gelöschte, ersetzte oder in eine andere Ebene verschobene Clips, geänderte Quellen/Bereiche/Qualität, geänderte Cue-Versionen und entfernte Look-Ziele machen die Vorbereitung ungültig. Eine neue fehlgeschlagene Prepare-Anfrage lässt keinen älteren Cue versehentlich scharf. Fehlende Referenzen bleiben in gespeicherten Cues sichtbar und werden nicht anhand gleicher Namen ersetzt.

Vor der Freigabe und nochmals am fälligen Rasterpunkt werden **alle** Ziele und die Medienbereitschaft geprüft. Bei einem Fehler findet kein Teilstart und keine teilweise Look-Anwendung statt. Während einer Gesture-Aufnahme ist Go gesperrt. Bereits vorgemerkte normale Starts auf den Cue-Ebenen werden beim Freigeben entfernt; unabhängige andere Ebenen bleiben unbeeinflusst. Undo von Cue-Konfigurationen stellt weder verworfene Starts noch Vorbereitungen wieder her.

## Cue-Bedienung im Hauptfenster

Im VJ-Modus steht die Cue-Bedienung auch bei 1100 × 720 direkt unter **Program**. **Now** zeigt den zuletzt gestarteten Cue. Mit **Next** wählst du einen gespeicherten Cue aus. Die Auswahl gilt gleichzeitig in **Show → Play**. In einem Set ohne Cues öffnet **New cue…** den Editor für den ersten Cue. Bei **Lock edits** öffnet **Open Show…** die Wiedergabeansicht.

**Prepare** bereitet den ausgewählten Cue vor. Der Status neben **Next** zeigt die Bereitschaft und nennt bei **Armed** oder **Queued** den betroffenen Cue. **Go** gibt den ausgewählten Cue frei, sobald er vorbereitet und bereit ist. Der Start folgt dem Launch-Grid. **Cancel** verwirft die Cue-Vorbereitung, einen vorgemerkten Cue-Start oder automatisches Follow. Laufende Clips und unabhängig vorgemerkte Clipstarts bleiben erhalten. **Blackout** und **F12** schalten Blackout ein oder aus. Die Cue-Aktionen sind auch mit **Lock edits** verfügbar.

Mit **Clip timing** änderst du unten rechts den ausgewählten Video- oder GIF-Clip. **Speed ×** regelt die manuelle Geschwindigkeit. Die Tasten **4 beats** und **8 beats** stellen einen Loop mit einem Klick auf die gewählte Länge im Set-Tempo um. Beim Wechsel zwischen Beatlängen läuft der Clip ab der aktuellen Position im Ausschnitt weiter. Die aktive Schnellwahl ist hervorgehoben. Andere Längen stellst du unter **Beat length** ein. Fehlt der Out-Punkt, liest Fluxelier die Quelldauer. Die Änderung ist rückgängig machbar. Ist der Clip in einem vorbereiteten Cue enthalten, braucht dieser erneut **Prepare**. **Lock edits** sperrt die Timing-Zeile. [Clip-Wiedergabe](CLIP_PLAYBACK.md#geschwindigkeit-und-beatlänge)

Wähle daneben **MIDI Learn… → Learn 4 beats** oder **Learn 8 beats** und drücke ein Pad oder einen CC-Taster. Danach wirkt der Taster auf den jeweils ausgewählten Loop. Auch bei **Lock edits** folgt die gelernte Schnellwahl der Auswahl eines Loops mit **Set tempo**. Die Wiedergabe setzt an der aktuellen Position fort. Das Lernen und die Bearbeitung über die Timing-Zeile sind im gesperrten Zustand deaktiviert. [MIDI-Steuerung](MIDI_CONTROL.md#beat-schnellwahl)

## Visueller Cue-Browser

**Show → Play** zeigt den zuletzt gestarteten Cue unter **Now**, die aktuelle Auswahl unter **Next · Selected** und die gespeicherte Abfolge mit Notizen. Unter der Liste stehen die Poster und die Bereitschaft der Ebenen des gewählten Cues. Fehlende Clips und Quellen erscheinen in der Detailansicht. **Go** in diesem Fenster setzt voraus, dass der ausgewählte Cue auch der vorbereitete und bereite Cue ist. Ein anderer vorbereiteter Cue bleibt sichtbar als **Armed**. Der bestehende MIDI-Befehl **Cue Go** richtet sich weiterhin an den vorbereiteten Cue.

**Prepare → Preview still** zeigt die Komposition als Standbild vor dem Ausgabe-Mapping. Sie verwendet die gehaltenen ersten Bilder der Cue-Clips und, soweit verfügbar, die aktuellen Bilder der weiterlaufenden Skip-Ebenen. Sie berücksichtigt den Cue-Look, die wirksamen Regler beim Öffnen, A/B, Deckkraft, Blend und räumliche Effekte. Die Vorschau zeigt einen harten Schnitt ohne Überblendung, Bildhistorie oder Program-Blackout. Fehlende aktuelle Frames werden angezeigt. Ein Auswahlwechsel oder eine ungültig gewordene Vorbereitung schließt das Standbild.

Die private Vorschau kopiert höchstens acht kleine Frames in den Arbeitsspeicher. Sie öffnet keine zusätzlichen Decoder oder Geräte. Sie verwendet bereits laufende Kameraquellen nur über deren vorhandenes Bild, schreibt keine Bilder auf die Festplatte und setzt weder Cue- noch Playback-Zeit zurück.

## Automatische Cue-Folgeaktionen

Im **Edit cue**-Tab unter **Automatic follow**: **Off** (Standard), **Next cue** oder **Jump to cue** wählen, Wartezeit und **Seconds / Beats** einstellen und mit **Save cue** speichern. Die gesamte Definition bleibt bis dahin ein Entwurf und wird als ein Undo-Schritt übernommen. Namen, Notizen, Clips, Look und Folgeaktion gehören zum selben Cue.

Eine Folge wird erst durch den tatsächlichen Start ihres Ursprungscues aktiviert, bei quantisiertem Go also erst am Rasterpunkt. Next löst dann den folgenden Listeneintrag zu einer festen Cue-ID auf; späteres Umsortieren verändert diesen bereits vorgemerkten Ziel-Cue nicht. Jump speichert die feste ID. Am Listenende endet Next; fehlende Ziele bleiben sichtbar und stoppen die Folge. Ein bewusster Sprung auf denselben Cue ist möglich. Kleinste Wartezeit: 0,1 Sekunden bzw. 0,25 Beats, maximal 86.400 Sekunden / 65.536 Beats.

Der Ziel-Cue wird automatisch vorbereitet, sobald seine Ebenen keine laufende Überblendung mehr besitzen. Erst an der Deadline werden alle Platzierungen, Quellen, Bereiche, Qualität, Cue-/Look-Identitäten und Medienbereitschaft erneut geprüft. Der Look wird gemeinsam mit dem tatsächlichen Start angewandt. Die Follow-Deadline wird **nicht nochmals am Launch-Grid quantisiert**. Beats folgen der Session-BPM; Sekunden bleiben unabhängig. Sync 1 cancelt einen laufenden Beat-Follow. Die Anzeige **AUTO → Ziel · Restzeit** zeigt das tatsächlich vorgemerkte Ziel, unabhängig von der zum Bearbeiten ausgewählten Cue.

Ist der Ziel-Cue an seiner Deadline noch nicht bereit, wird die ganze Folge abgebrochen und die Ursache angezeigt; es gibt keinen verspäteten automatischen Start. Eine verspätete Owner-Tick-Ausführung kann einen bereits bereiten Cue einmal auslösen, aber niemals mehrere verpasste Cues nachholen. Der nächste Follow zählt ab diesem tatsächlichen Start neu. Shaderbereitschaft behält die unten beschriebene Einschränkung: vorhandene Datei, keine vorgezogene GPU-Kompilierung.

**Cancel queued** verwirft seit 0.36 auch einen manuell vorbereiteten Cue einschließlich eines darauf aufbauenden Node-Termins. **Cancel**, **Cancel queued**, Stop, manueller Clip-/Spaltenstart, manuelle Pause, ein neues manuelles Prepare und Projektwechsel beenden die laufende Folge. Ungültig gewordene Quell-/Cue-/Look-Ziele und Gesture-Aufnahmen stoppen sie ebenfalls. Eine natürliche OnceClear-Leerung ist dagegen kein manueller Stop. Undo stellt Definitionen wieder her, startet aber keine verworfene Folge. Laden und Recovery beginnen ohne laufende Countdown-/Prepare-Zustände. Es gibt keine zufälligen Ziele, EOF-Trigger, Wiederholungszähler oder entfernte Follow-Befehle in dieser Version.

## Medienbudget und Bereitschaft

Prepare verwendet eigene Decoder und verändert weder laufende Decoder noch Playheads oder Session-History. Ein Video-/GIF-Decoder liest das erste Bild bei In und hält es pausiert. Go übernimmt genau diesen Decoder samt Frameobjekt, ohne erneuten Prozessstart. Seine native Pipe kann bereits weitere dekodierte Bytes enthalten; dies ist kein framegenaues Start- oder Scanout-Versprechen.

Pro Ebene existiert höchstens **ein aktiver und ein zusätzlicher** Decoder. Der zusätzliche Platz ist entweder als Cue vorbereitet, auslaufend oder für einen Loop-Kopf belegt. Während eines Fades kann für diese Ebene nicht nochmals vorbereitet werden. Für die acht Desktopebenen sind damit höchstens acht aktive und acht zusätzliche Quellen vorgesehen. Bilder verwenden ebenfalls diesen Medienpfad. Kürzlich abgebrochene Quellen werden beendet; neue native Prozesse warten auf die laufende Bereinigung. Ab 16 noch bereinigten Quellen werden weitere Decoderobjekte vorerst nicht erzeugt; der Control-Timer übernimmt anschließend nur den neuesten gewünschten Zustand. Ein Abbruchbatch kann diese Bereinigungsschwelle vorübergehend überschreiten, bleibt durch die vorhandenen Quellen begrenzt. Kein unbeschränkt wachsender Preload-Pool.

Ein Prepare-Status bindet Originalprojekt, Layer-/Clipinstanz, ResourceId, Quellpfad, In/Out/Mode, Qualität sowie Dateigröße/Änderungszeit. Dateiversionen sind Cache-Invalidierung, keine kryptographische Inhaltsprüfung. Nach Änderungen erneut Prepare wählen. Fertige erste Frames belegen keine vollständige Dekodierbarkeit bis EOF.

Generatoren benötigen keinen FFmpeg-Decoder. Bei Shadern bedeutet der ausdrücklich beschriftete Status nur vorhandene lokale Quelle; Shader-/Kanalvalidierung und tatsächliche GPU-Kompilierung erfolgen auf dem Ausgabepfad. Prepare ist hier keine GPU-Ready-Zusage. Keine Medien werden automatisch heruntergeladen, konvertiert oder auf Nodes verteilt.

Der Renderer benötigt für Fades/A/B drei zusätzliche RGBA8-Ziele in der jeweiligen Ausgabegröße. Diese werden pro GL-Kontext angelegt, zwischen Ebenen seriell wiederverwendet, bei Größenwechsel ersetzt und bei Inaktivität freigegeben. Quell-/Kompositions- und Bloom-Ziele bleiben getrennt; bei Kontextverlust werden die Handles verworfen. Während eines Fades sind zwei Clip-/Ebenenketten nötig; dadurch kann die Renderlast steigen.

## Speicherung und Grenzen

Schema **24** ergänzt die beiden Gruppeneffektketten samt Bypass. Ältere Sets erhalten zwei leere, eingeschaltete Effektketten mit den vorhandenen Gruppen-IDs, Namen und Ebenenzuordnungen. Vor Schema 12 ist A/B aus, alle Ebenen sind Outside, Fade ist Cut und die Cue-Liste leer. Vor Schema 13 sind Loop-Fade und Follow ausgeschaltet. Der Entwicklungsbuild liest Sessions 1–25 und Pakete 6–25. Neu gespeicherte Sets und Pakete benötigen einen Build mit Schema-25-Unterstützung, auch auf Nodes. Presetformat 2 und Node-Protokoll 1 gelten weiterhin.

Vorbereitung, auslaufende Quellen, fällige Cue-Starts Loop-Köpfe, Follow-Countdowns sowie Now/Next sind Laufzeitzustand. Laden/Recovery/portable Pakete starten nichts davon automatisch. Die neue Oberfläche benutzt den gemeinsamen Owner, History und MIDI-Pickup; reguläre Tests arbeiten ohne physische Controller und ohne echtes LAN.

Beatlange Fade-Kurven und zusätzliche Übergangstypen bleiben weitere Arbeit. Etappe D ergänzt [Mediendeployment](NODE_DEPLOYMENT.md) ab 0.34 und [gemeinsam vorbereitete Node-Cues](NODE_CUES.md) ab 0.35. Deren Go startet sofort statt auf dem lokalen Raster; vorhandene Follow-Aktionen laufen anschließend lokal weiter. Ab 0.36 ergänzt [Timed Go](NODE_TIMING.md) monotone Uhrmessung und gemeinsame zukünftige Node-Starttermine. Remote-A/B-Steuerung und Frame-Lock bleiben offen. Acht synthetische 360p-Quellen und zwei GL-Flächen sind Funktionsprüfungen, keine Zusage für acht reale 4K-Videos.

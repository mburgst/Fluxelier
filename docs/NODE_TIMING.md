# Uhrabgleich und koordinierte Node-Starts · 0.36

**Timed Go** erweitert die [vorbereiteten Node-Cues](NODE_CUES.md) um einen gemeinsamen zukünftigen Startzeitpunkt. Es gleicht monotone Uhren zwischen Controller und Nodes ab. Die Windows-Systemzeit wird weder gelesen noch verändert. Alle Ziele bleiben die bereits vorbereiteten stabilen Cue-/Clip-Instanzen; es werden keine zusätzlichen Decoder oder Render-Engines erzeugt.

## Bedienung

1. Auf Desktop und allen beteiligten Nodes **0.36 oder neuer** starten, koppeln und je Node den gewünschten Cue auswählen. Medien und Ausgabefenster wie bisher vorbereiten.
2. **Prepare selected cues** wählen und warten, bis alle Nodes Ready melden.
3. Unter **Timed start lead** 2, 3 oder 5 Sekunden Vorlauf wählen; Standard sind 3 Sekunden. **Measure clocks** zeigt optional vorab Zeitversatz, RTT, geschätzte Unsicherheit und Alter der Messung auf den Node-Karten. Eine fehlgeschlagene Messung wird nicht als brauchbarer Zeitabgleich angezeigt.
4. **Timed Go** nimmt immer fünf frische Messungen je Node, prüft den vorbereiteten Plan und reserviert auf jedem Node denselben zukünftigen Zeitpunkt in dessen eigener Uhr. Erst wenn alle Reservierungen bestätigt sind, sendet der Controller einmalig Commit. Der gewählte Vorlauf beginnt nach den Messungen. Es wird kein lokales Beat-/Bar-Raster zusätzlich angewendet.
5. **Armed** bedeutet reserviert, **Scheduled** bedeutet freigegeben und noch nicht gestartet. Die Gruppe zeigt die verbleibende Zeit. Erst der spätere Status **Started** bestätigt die tatsächliche Ausführung auf dem Control-Owner. Die Node-Karte zeigt die Abweichung dieses Aufrufs vom lokalen Solltermin in Millisekunden.
6. **Cancel preparation**, **Cancel queued**, lokales Show-Cancel/Stop, geänderte Teilnehmer oder ein erkannter Disconnect verwerfen noch ausstehende Starts. Bereits gestartete Clips werden dadurch nicht gestoppt. Ein neuer Versuch erfordert ein neues Prepare.

**Go prepared cues** bleibt für den bisherigen unmittelbaren Start verfügbar. Ältere Nodes können damit weiter bedient werden. Ein fehlgeschlagener oder nicht unterstützter Timed Go fällt niemals stillschweigend auf sofortigen Start zurück.

## Messung und feste Grenzen

Die optionale **Timing-Erweiterung 1** verwendet vier Zeitstempel pro TLS-Anfrage: Controller vor dem Senden, Node bei Eintritt auf seinen Control-Owner, Node nach Erzeugung des Status und Controller nach Lesen der Antwort. Das Warten in der clientseitigen seriellen Anfragewarteschlange gehört nicht zur RTT; Wartezeit bis zum Node-Owner und Antwortlesen sind konservativ in der Messung enthalten.

Mit `t1, t2, t3, t4` wird der Versatz Node minus Controller als `((t2-t1)+(t3-t4))/2` und die verbleibende Umlaufzeit als `(t4-t1)-(t3-t2)` geschätzt. Die gemessene Bearbeitungsdauer auf dem Node wird herausgerechnet. Von fünf Proben müssen mindestens drei höchstens 100 ms RTT besitzen; langsamere Ausreißer werden verworfen. Ungültige Zeitfolgen/NaN und widersprüchliche Offset-Intervalle verwerfen die Messung. Die gültige Probe mit der kleinsten RTT liefert den Offset. Ihre halbe RTT plus 1 ms bildet den Unsicherheitsansatz; zum Alter kommen 100 ppm als konservativer Zuschlag hinzu. Das ist keine gemessene Oszillatordrift und keine zugesicherte physische Genauigkeit.

| Grenze | Verhalten |
| --- | --- |
| Messalter bis zum Zieltermin höchstens 15 s | Alte Messungen werden nicht für neue Starts verwendet. |
| Geschätzte Unsicherheit höchstens 25 ms | Größere Unsicherheit verhindert Timed Go. |
| Arm mindestens 750 ms, maximal 10 s vor dem Node-Termin | Zu frühe/zu späte oder ungültige Reservierungen werden abgelehnt. |
| Commit mindestens 250 ms vor dem Node-Termin | Ohne rechtzeitiges Commit läuft Arm aus, ohne zu starten. |
| Controller benötigt nach Arm noch mindestens 500 ms Abstand zum Termin | Antwortbudget wird auf höchstens 1 s und den verbleibenden Spielraum bis 500 ms vor dem Termin begrenzt; auch Warten hinter anderen Anfragen zählt. |
| Owner-Takt nominell 16 ms, höchstens 100 ms Verspätung | Ein später bearbeiteter Termin endet als Missed. Kein Aufholen oder erneutes Triggern. |
| Maximal 16 Clock-Proben pro Verbindung | Neue Verbindungen übernehmen keine alten Mess-IDs oder Pläne. |

Der Controller friert Teilnehmer, Layouts, Cue-Versionen, Mess-ID, Unsicherheit und lokalen Zieltermin ein. Der Node prüft die Mess-ID aus seiner eigenen Verbindung; Arm und Commit müssen exakt dieselbe Schedule verwenden. Kein nachträgliches Verschieben des Termins durch erneute Messung. Status-/Befehlsprüfungen und der tatsächliche Start prüfen Plan, Medien, Ausgabe und Aufnahmezustand. Der wartende 16-ms-Takt prüft nur Zeit und vorgemerkte Owner-Änderungen; er liest nicht in jedem Tick erneut die Metadaten aller vorbereiteten Dateien. Verlust der Bereitschaft oder rückwärts laufende monotone Zeit während Arm/Scheduled verwirft den Termin dauerhaft; Undo belebt ihn nicht wieder.

## Verhalten bei Ausfällen

Vor Commit startet kein Node. Wird Arm abgelehnt, werden die anderen Reservierungen freigegeben. Bei fehlender Commit-Bestätigung oder späterem Teilnehmerausfall versucht der Controller ausstehende Termine zu canceln. Das bleibt **best effort**: Ein bereits erreichter Termin, eine getrennte Verbindung oder ein blockierter Owner kann eine rechtzeitige Rücknahme verhindern. Eine erfolgreiche Stornierung wird bestätigt; unbestätigte Befehle/Stornierungen bleiben **Unconfirmed**. Bereits gestartete Nodes melden weiterhin Started und werden nicht zurückgerollt.

Der Node verwirft seine Verbindungsvorbereitung, sobald er den Disconnect verarbeitet. Er kann einen Netzwerkausfall nicht erkennen, bevor dieser sichtbar wird. Daher garantiert auch Arm/Commit keine verteilte atomare Transaktion. Es gibt keine automatische Wiederverbindung, Wiederholung eines unsicheren Commit oder einen stillen Nachstart. Nach einem Teilstart den tatsächlichen Zustand aller Nodes prüfen.

**Koordinierte Startbefehle sind keine synchronisierten Videoframes.** Timing 1 allein synchronisiert den Start, keine kontinuierliche Medienzeit. Seit 0.37 ergänzt die separat aktivierbare [Media-Time-Erweiterung](NODE_MEDIA_TIME.md) gemeinsame Shader-/Generator-/Videozeit und laufende Driftkorrektur für einen klar begrenzten Cue-Modus. GPU-Callbacks und Display-Scanout bleiben unabhängig, ohne Genlock oder Frame-Lock. Die angezeigte Terminabweichung misst den Startaufruf auf dem Owner, nicht den ersten sichtbaren Frame. Gemischte Rechner/Grafikkarten/Monitore und echte Netzlast müssen vor Ort geprüft werden.

## Besitz und Kompatibilität

Control-Protokoll 1, Cue-Erweiterung 1, Schema 14 und Preset 2 bleiben bestehen. Timing wird erst nach authentifiziertem, gepinntem Pairing angeboten; Discovery transportiert keine Clock-Proben oder Tickets. Es gibt keine Betriebssystem-Zeitänderung und keine neue Dependency. Zeitmessungen, Deadlines, Arm/Commit und Messergebnisse sind Laufzeitzustand und werden weder in Session/Recovery noch in History gespeichert. Fader/Blackout bleiben live. Local Follow nach erfolgreichem Start gehört nicht mehr der Verbindung und überlebt deren Ende.

## Prüfung

Tests kombinieren deterministische Uhren mit unterschiedlichen Ursprüngen und echte TLS-Loopback-Verbindungen. Sie prüfen Offset-/RTT-Rechnung, asymmetrische Laufzeiten, Ausreißer, Alter/Unsicherheit, falsche Proben/Versionen, getrennte Arm-/Commit-Phasen, Stale-/Undo-/Cancel-Zustände, verpasste Deadlines und verlorene Antworten vor und nach tatsächlichem Start. Alte Nodes starten nicht ersatzweise sofort.

Der GPU-/UI-Lauf benutzt reale Controls, Uhrmessungen und den Owner-Timer mit generiertem Video: vorheriges rotes Bild bleibt während Scheduled pausiert, am Termin wird derselbe vorbereitete Decoder übernommen und die grüne Zielquelle auf Preview und Output geprüft. Cancel queued und Disconnect vor dem Termin verhindern Nachstarts. Aufnahmen dokumentieren Standard-/kompakte Ansicht und Zeitdiagnose. Diese Prüfungen belegen keine physische LAN- oder Mehrschirm-Synchronität.

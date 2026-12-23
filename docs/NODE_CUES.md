# Gemeinsam vorbereitete Node-Cues · seit 0.35

Seit 0.36 ergänzt [Timed Go mit Uhrabgleich](NODE_TIMING.md) einen ausdrücklich gewählten zukünftigen Starttermin. Die folgende Bedienung beschreibt weiterhin das unmittelbare **Go prepared cues**.

Seit 0.37 kann Timed Go zusätzlich [gemeinsame Medienzeit und laufende Driftkorrektur](NODE_MEDIA_TIME.md) aktivieren. Das ist eine separate Erweiterung mit eigener Bereitschafts-/Identitätsprüfung; Cue 1 allein ändert weiterhin keine laufenden Zeitachsen.

Ein Control-Laptop kann auf **1–8 gepaarten Nodes** jeweils einen vorhandenen Cue vorbereiten und die Gruppe ausdrücklich starten. Jeder Node darf einen anderen Cue und ein anderes Ausgabeprofil verwenden. Die bestehenden Video-/GIF-Bereiche, Clip-Fades und optionalen Looks bleiben Teil des lokalen Cues. Es gibt keine zusätzliche gespeicherte Gruppenkonfiguration und keinen Schemawechsel.

## Bedienung

1. Cues im **Show**-Fenster anlegen und das Set auf den Nodes öffnen oder über [Node-Deployment](NODE_DEPLOYMENT.md) übertragen und aktivieren. Das Ausgabefenster auf jedem Node öffnen. Desktop und Node benötigen für diese Funktion 0.35 oder neuer.
2. Unter **Nodes → Control nodes** ausdrücklich gepinnte Verbindungen herstellen und die Teilnehmer anhaken. Auf jeder Node-Karte unter **Group cue** den gewünschten Cue auswählen. Bei genau einem Cue wird dieser gewählt; mehrere Cues erfordern eine Auswahl. Gleiche Namen ersetzen keine IDs.
3. **Prepare selected cues** friert Verbindungen, Node-/Layout-/Cue-IDs und ein gemeinsames Ticket ein. Die bisherige Ausgabe läuft weiter. Je Node erscheinen Preparing, Ready oder ein Ablehnungsgrund. Videos/Bilder/GIFs halten ihren ersten Frame; die vorhandenen begrenzten Medienplätze werden wiederverwendet.
4. Erst wenn alle Teilnehmer bereit sind, wird **Go prepared cues** verfügbar. Der Klick fragt die gesamte Gruppe erneut ab. Ist ein Teilnehmer nicht bereit, wird kein Go versandt. Ist eine Vorbereitung ungültig, wird die restliche Gruppe freigegeben. Ein vorübergehend noch ladender Node lässt die Vorbereitung bestehen.
5. Nach erfolgreicher letzter Gruppenprüfung werden die Go-Anfragen parallel versandt. Jeder Node prüft seinen ursprünglichen Plan nochmals auf seinem Control-Owner und startet **sofort**, unabhängig vom lokalen Beat-/Bar-Startraster. Der vorbereitete Decoder wird übernommen. Ein Look wirkt erst beim tatsächlichen Start; bestehende Follow-Aktionen laufen danach lokal weiter.
6. **Cancel preparation**, geänderte Teilnehmerauswahl oder Disconnect geben nur die zugehörige Vorbereitung frei. Bereits laufende Clips und deren Deckkraft bleiben erhalten. Nach einem abgeschlossenen Versuch muss eine neue Vorbereitung ausdrücklich ausgelöst werden.

## Fehler und Grenzen

**Dies ist keine verteilte atomare Transaktion und keine Frame-Synchronisation.** Nach der letzten Gruppenprüfung kann ein Node ausfallen oder lokal verändert werden, während andere den Start bereits annehmen. Die UI zeigt deshalb pro Node **Started**, **Rejected** oder **Unconfirmed** und bei gemischtem Ergebnis einen deutlichen Teilstart-Hinweis. Unconfirmed heißt, dass Go ausgeführt worden sein kann. Es gibt weder Wiederholung noch automatische Wiederverbindung, Rollback oder Stop anderer Nodes. Den tatsächlichen Zustand vor einem neuen Prepare prüfen.

Bereitschaft bedeutet: gültige vorbereitete Ziele, vorhandener erster Medienframe beziehungsweise Generator-/Shaderquelle und geöffnete Ausgabe ohne aktuell gemeldeten Fehler. Shader werden wie bei lokalem Prepare erst auf der Ausgabe kompiliert. Ready garantiert weder fehlerfreie Shader-Kompilierung noch störungsfreie vollständige Videodekodierung. Beim unmittelbaren Go gibt es keine gemeinsame Startdeadline. Timed Go ergänzt den Clock-Abgleich und einen zukünftigen Termin; Genlock, Scanout- oder Follow-Synchronisation gibt es weiterhin nicht. Die lokalen Zeitachsen können auseinanderlaufen.

Eine laufende lokale Vorbereitung, Follow-Aktion, vorgemerkte Starts oder Gesture-Aufnahme blockieren remote Prepare; sie werden nicht übernommen. Lokaler Start/Pause/Stop, Layout-/Projektwechsel oder ungültig gewordene Cue-/Quell-/Bereichs-/Qualitäts-/Look-Identitäten entwerten das Ticket. Auch Undo belebt es nicht wieder. Remote-Vorbereitungen sind wegen des Layout-Tokens strenger als lokale: auch ein Verschieben innerhalb derselben Ebene verlangt erneutes Gruppen-Prepare. Gewöhnliche Fader-/Blackout-Änderungen bleiben live und werden nicht zurückgerollt. Ungültige Quellen bleiben bis Cancel/erneutem Prepare gesperrt; der Controller beendet eine offene Vorbereitung spätestens bei seiner nächsten Prüfung nach zwei Minuten.

## Technischer Vertrag

- Optionale **Cue-Erweiterung 1** auf authentifiziertem/gepinntem Control-Protokoll 1. Cue-Katalog mit maximal 64 stabilen IDs, begrenzten Namen, Ebenenzahl und Follow-Hinweis; kein Cue-Inhalt in untrusted Discovery. Alte Nodes bleiben normal steuerbar, bieten kein Prepare an.
- `CuePrepare`, `CueCheck`, `CueGo`, `CueCancel` tragen Ticket, Cue-ID, Erweiterungsversion und Layout. Cancel darf ein altes Layout zur Bereinigung überqueren, benötigt aber das passende Ticket/Cue-Paar. Unbekannte Tickets oder Versionen verändern keine bestehende Vorbereitung.
- Ein verbindungsgebundener Plan auf dem Control-Owner. Nach Disconnect wird die eigene Vorbereitung vor Annahme eines neuen Controllers freigegeben. Ein inzwischen lokal ersetzter Plan und eine nach erfolgreichem Go gestartete Follow-Aktion gehören nicht mehr dieser Verbindung.
- Lokale Cue-/Medienbudgets bleiben unverändert: höchstens ein zusätzlicher Decoder je Ebene, gemeinsam mit Loop-Kopf und Fade. Keine parallele zweite Medienengine, keine GL-Arbeit auf Netzwerkthreads. Dateiversionen und Medienbereitschaft werden über den bestehenden MediaPool geprüft.
- Alle Anfrage-/Antwortfolgen bleiben serialisiert und begrenzt. Go wird pro Gruppe höchstens einmal versucht; nach unsicherer Antwort keine Wiederholung. Keine Tickets, Pairingdaten, Bereitstellungen oder Laufzeit-Phasen in Session/Undo/Recovery. Schema 14 und Preset 2 bleiben unverändert.

## Prüfung

Offline-Tests verwenden zwei echte TLS-Loopback-Nodes: alle bereit, fehlende Frames, geschlossene/fehlerhafte Ausgabe, stale Layout/Cue/Projekt, Edit/Undo, manuelle Pause/Stop/Queue, Fremdtickets, lokale Vorbereitung, ablaufende Gruppen, Final-Commit-Ablehnung, Disconnect, Teilstart nach der Barriere und verlorene Go-Antwort. Erfolgreiche Follow-Aktionen bleiben nach Disconnect aktiv.

Der GPU-/UI-Test koppelt das reale Node-Fenster mit dem realen App-Dispatcher. Ein generiertes Video bleibt rot/pausiert während ein grüner Ausschnitt vorbereitet wird; Go übernimmt dasselbe native Frame-/Decoderobjekt und zeigt grüne Pixel auf Vorschau und Ausgabe. Cancel und Disconnect räumen nur vorbereitete Medien auf. Standard- und kompakte Fensteransichten werden aufgenommen. Dies prüft keine physische LAN-Latenz und keine Mehrrechner-/4K-Leistung.

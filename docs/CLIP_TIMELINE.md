# Visueller Ausschnitt-Editor · ab Fluxelier 0.25

Seit 0.27 verwendet **Create excerpts…** dieselbe Quellvorschau zum Sammeln mehrerer neuer Clipplatzierungen. Der ursprüngliche Bereichseditor bearbeitet weiterhin genau einen Clip. [Mehrere Ausschnitte erstellen](CLIP_EXCERPTS.md).

**Clip → Trim…** öffnet eine unabhängige Quellvorschau für Videos und GIFs, einschließlich bereits lokal importierter YouTube-Videos. Sie hilft beim Auffinden mehrerer Abschnitte derselben Datei. Die laufende Ausgabe bleibt dabei unverändert.

Ab Version 0.55.1 stehen Vorschau und Zeitleiste links neben den Trim- und Wiedergabeeinstellungen. In schmalen Fenstern liegen die Einstellungen darunter. Tastaturfokus scrollt das gewählte Feld ins Bild. **Cancel** und **Apply to clip** bleiben unten sichtbar.

## Ausschnitt auswählen

1. Die Vorschau startet am vorhandenen In-Punkt. Die Zeitleiste durchsucht die **gesamte Quelldatei**, auch außerhalb des bisherigen Clip-Ausschnitts. Gold markiert den gewählten Bereich. Der weiße Strich zeigt die Vorschauposition.
2. Den Schieber bewegen, die Schritte **±0.1 s / ±1 s** verwenden oder unter **Source position** einen Timecode bzw. Sekunden eingeben und **Go** oder Enter drücken.
3. Mit **Set In here** und **Set Out here** die jeweilige Position in den Entwurf übernehmen. Die normalen In-/Out-Felder bleiben direkt editierbar. **Go to In** zeigt den Anfang; **Before Out** springt ungefähr ein Quellbild vor das Ende.
4. **To end of file** verwendet das Dateiende; **Use whole video** setzt den Ausschnitt zurück. Der Out-Punkt bleibt ausschließlich. Am EOF-Marker wird deshalb eine Position kurz vor Dateiende angezeigt, nicht ein nicht existentes Bild nach dem Ende.
5. Loop oder eine der beiden One-shot-Arten wählen. Unter **Timing** die manuelle Geschwindigkeit oder bei einem Loop **Set tempo** einstellen. **Apply to clip** übernimmt Bereich, Modus und Zeitsteuerung gemeinsam als einen Undo-Schritt. **Cancel**, Escape oder Fensterschließen verwirft den Entwurf.

Die Vorschau zeigt das **Quellbild ohne Clip-/Ebenen-/Master-Effekte**. Der angezeigte Timecode ist die angefragte Suchposition, kein ausgelesener exakter Frame-Zeitstempel. Der Dialog spielt kein Video ab und enthält keine Audioausgabe. Beim schnellen Verschieben wird das vorherige Bild während des Ladens abgedunkelt; der Status nennt die neue Suchposition. Bei einem Fehler wird das alte Bild entfernt.

Die Zeitleiste zeigt und bewegt ausschließlich die Quellvorschau. Apply übernimmt die Einstellungen des ausgewählten Clips. Ein geänderter In-/Out-Bereich setzt die Wiedergabe am In-Punkt neu an. Änderungen der Geschwindigkeit oder der Beatlänge im jeweiligen Timing-Modus setzen an der aktuellen Wiedergabeposition fort. Pause bleibt erhalten. [Wiedergabe und Beatlänge](CLIP_PLAYBACK.md)

## Fehler und Änderungen während der Bearbeitung

Ungültige oder außerhalb einer bekannten Quelldauer liegende Bereiche deaktivieren Apply. Ohne lesbare Dauer bleibt die manuelle Bearbeitung möglich; Zeitleiste und Positionsknöpfe bleiben deaktiviert. Ein Fehler bei der Einzelbildvorschau verhindert keine gültige manuelle Eingabe. Weder Dauerabfrage noch Vorschau laden Werkzeuge nach.

Es gibt höchstens einen Bereichseditor in der Hauptoberfläche. Wird währenddessen eine andere Session geladen, der Clip ersetzt/verschoben, seine Quelle geändert oder sein Bereich anderweitig bearbeitet, wird der alte Entwurf nicht darübergeschrieben. Gleich gebliebene Clip-IDs in einer neu geladenen Session reichen nicht als Übernahmeberechtigung.

## Ressourcen und Grenzen

- Bestehendes separat installiertes FFmpeg/ffprobe, keine neuen Abhängigkeiten. Lokale Datei-/Pipe-Protokolle, keine URLs, Cookies, Netzwerkdownloads oder temporären Vorschaudateien.
- Einzelbilder mit maximal **512 × 288 RGBA**, Seitenverhältnis erhalten. Schnell aufeinanderfolgende Anfragen werden um 140 ms zusammengefasst. Pro Editor arbeitet höchstens ein Decoder, einschließlich Abbruch-/Prozessbereinigung.
- Acht zuletzt verwendete Bilder im Speicher, maximal 4,5 MiB RGBA-Pixeldaten. Das ist kein Limit für den gesamten FFmpeg-Prozess. Der Cache gehört nur zum geöffneten Dialog; bei externen Änderungen der Quelldatei den Dialog neu öffnen.
- Die neueste Position gewinnt. Verspätete oder abgebrochene Ergebnisse werden nicht angezeigt oder gecacht. Schließen bricht Abfrage/Dekodierung ab, leert Cache und Bitmap und wartet asynchron auf die Bereinigung. Ein einzelner Dekodierversuch hat acht Sekunden Zeitlimit.
- Gegen Suchfehler an GOP-/B-Frame-Grenzen wird bis zu eine Sekunde vor der Position gesucht und der Vorlauf beim Dekodieren verworfen. Die Methode ist anhand eigener FFV1-, MPEG-4/B-Frame- und GIF-Dateien geprüft; sie ist **keine Frame-/Subframe-Präzisionszusage** für beliebige VFR-/Codec-Dateien. Lange/schwer dekodierbare Quellen können langsam reagieren oder das Zeitlimit erreichen.
- Dies ist Vorschau-Scrubbing im Editor. Live-Scratching, Rückwärtslauf, Ping-Pong, Timeline-Zoom und nahtlose gekürzte Loops bleiben eigene Erweiterungen.

Timeline-Position, Vorschaubilder und Cache sind Laufzeitzustand. Geschwindigkeit und Beatlänge gehören ab Schema 21 zur Clip-Platzierung.

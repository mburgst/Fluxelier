# Gemeinsame Medienzeit und Driftkorrektur · 0.37

Der Controller kann vorbereitete Node-Cues auf einer gemeinsamen fortlaufenden Medienzeit starten. Das ist eine
optionale Media-Time-Erweiterung 1 über dem authentifizierten/gepinnten Control-Protokoll 1, Cue 1 und Timing 1.
Session-Schema 14 und Preset 2 ändern sich nicht. Es werden keine zusätzlichen Pakete oder nativen Tools benötigt.

## Bedienung

1. Desktop und beteiligte Nodes auf 0.37+ aktualisieren, koppeln und je Node einen Cue wählen.
2. Medien müssen lokal bereitliegen; das vorhandene Paket-Deployment kann sie vorher verteilen. Für identischen
   Inhalt gleiche Dateien, Ausschnitte und Loop-Einstellungen verwenden. Unterschiedliche Inhalte sind ebenfalls erlaubt.
3. **Prepare selected cues**, **Shared media time** einschalten und **Timed Go** mit 2/3/5 Sekunden Vorlauf.
   Alle Teilnehmer müssen Timing und Media Time unterstützen. Es gibt keinen stillen Ersatzstart ohne gemeinsame Zeit.
4. Das Nodes-Fenster offen lassen. Es misst weiter und zeigt je Node Tracking, Holdover oder Local, Mediensekunden,
   Korrekturrate, zuletzt gemessenen Phasenfehler, Decoder-Bildabstand, Messalter und Anzahl der Korrekturen.
5. **Release shared time** löst laufende Zeitbindungen. Bilddecoder, aktuelle Position und Wiedergabe bleiben erhalten.
   **Cancel preparation** betrifft weiterhin ausstehende Starts. Ein neuer gemeinsamer Start benötigt ein neues Prepare/Go.

## Was gemeinsam läuft

- Jeder Cue hat einen festen Ursprung in der monotonen Controller-Uhr. Jeder Node übersetzt ihn mit seinem frisch
  geschätzten Offset in die eigene monotone Uhr. Die Medienzeit beginnt bei der verstrichenen Zeit seit diesem Termin,
  einschließlich einer zulässigen kleinen Verspätung des Owner-Takts.
- Alle Ziel-Ebenen auf einem Node teilen dieselbe `MediaTimeline`. Generatoren, Shader/iTime und zeitbasierte
  eingehende Clip-/Layer-Effekte lesen diese Zeit. Bei Video/GIF bezeichnet sie die seit Cue-Start abgespielte Zeit;
  In/Out und Loop/OnceHold/OnceClear bleiben pro Platzierung erhalten.
- Der bestehende FFmpeg-Pfad erzeugt 30-fps-Frames. Zu frühe Frames warten, verspätete Frames werden übersprungen.
  Ein abgeschlossener One-Shot veröffentlicht auch beim Aufholen sein letztes Bild. Trim-Loops behalten eine
  fortlaufende Bildzählung über ihre Prozessdurchläufe. Es gibt keinen zusätzlichen Decoder, keinen Seek pro Messung
  und keine wachsende Frame-Warteschlange. Die vorhandene Vorbereitungs-/Auslaufbudgetierung bleibt bestehen.
- Bilder selbst sind statisch; ihre zeitbasierten Clip-/Layer-Effekte können die gemeinsame Zeit nutzen.

## Regelung, Grenzen und Besitz

Der Controller wartet zwischen Messrunden mindestens zwei Sekunden; der einsekündige UI-Poll kann das verlängern.
Eine Runde nimmt fünf Vier-Zeitstempel-Proben je beteiligtem Node. Weiterhin gelten mindestens drei gültige Proben,
RTT höchstens 100 ms, geschätzte Unsicherheit höchstens 25 ms und Alter höchstens 15 s. Schlechte Messungen ändern
die Zeit nicht. Bereits bestätigte Starts werden nie erneut gesendet.

Die Korrektur lautet sinngemäß `rate = 1 + clamp(phaseError / 4s, -0.02, +0.02)`; unter 2 ms wird nominale Rate
verwendet. Ein immutable Anchor hält die aktuelle Zeit ohne Sprung fest. Laufgeschwindigkeit bleibt zwischen 0,98×
und 1,02×. Fehler über 500 ms lösen die Zeitbindung statt eines sichtbaren Sprungs. Das ist eine begrenzte Regelung,
keine Zusage, jede Netz-/Decoderstörung ausgleichen zu können.

Updates binden sich an ursprüngliche Verbindung, Layout, Cue-ID und Ticket. Die Node-Probe muss bekannt, frisch und
unverbraucht sein; angenommene Updates verbrauchen ihre Probe. Alte Tickets können weder neue Cues verändern noch
eine gelöste Zeitbindung wiederherstellen. Die UI hält ältere laufende Gruppen auch während einer neuen Vorbereitung
weiter aktuell; sobald ein Node einen neuen Cue übernimmt, endet die alte Ticketbindung.

Ohne verwertbares Update zeigt der Node nach fünf Sekunden **Holdover** und läuft zunächst mit der letzten Rate.
Nach 15 Sekunden, bei rückläufiger Uhr, Verbindungsende oder explizitem Release setzt er lokal mit nominaler Rate fort.
Manuelle Wiedergabeaktionen, Pause, Struktur-/Projektwechsel, geänderte Cue-/Quell-/Range-/Qualitätsidentität oder
Decoderfehler lösen die Gruppe auf diesem Node. Dateiversionen werden höchstens alle 500 ms sowie bei Updates geprüft.
Fader/Blackout ändern die Bindung nicht. Undo/Redo und neue Netzwerkverbindungen reaktivieren sie niemals.
Sind alle OnceClear-Ziele fertig, wird die Bindung ebenfalls freigegeben; OnceHold hält seinen Endframe.

Engine-Arbeit und Regelung erfolgen ausschließlich auf dem Control-Owner. Decoder lesen nur immutable Zeit-Anker;
GL bleibt in den Kontextcallbacks. Weder Session-History noch PlaybackRevision werden durch Messungen verändert.

## Bewusst abgegrenzter erster Umfang

**Kein Genlock und keine garantiert gleichen Scanout-Frames.** Verschiedene GPUs, Monitore, Decoderlatenzen und
Bildraten bleiben relevant. Der Decoder-Abstand misst veröffentlichte CPU-Frames, keine GPU-/Display-Latenz.
Gleiche Zeit macht beliebige Shader mit Zufalls-/externen Eingängen nicht automatisch deterministisch.

Shared media time akzeptiert Cues mit ausgeschaltetem Follow sowie Video-/GIF-Ziele mit manueller Geschwindigkeit und ausgeschaltetem Loop-Fade. Die manuelle Geschwindigkeit skaliert auf allen Nodes die Quellposition auf der gemeinsamen Uhr.
Normales Timed Go und lokaler Betrieb unterstützen auch Follow, Loop-Fade und **Set tempo**. Gemeinsame Follow-Ketten und
Überblendungsphase benötigen eine eigene Erweiterung des Besitz-/Decodervertrags. Globale Beat-/LFO-/Gesture-Zeit,
Master-Effekte, auslaufende Clips und Übergangsfortschritt bleiben lokal. Laufende synchronisierte Pause/Seek/Reverse,
externe SMPTE-/LTC-Zeit, kontinuierlicher automatischer Rejoin und Geräte-Genlock sind nicht implementiert.

## Prüfung

Deterministische monotone Uhren prüfen unterschiedliche Offsets und ±1000-ppm-Taktdrift über simulierte zwei Minuten,
stetige Zeit, begrenzte Rate, Konvergenz und Freigabe. TLS-Loopback prüft Fähigkeitsbarrieren, Tickets/Proben,
fehlende Aktualisierung, Abbruch, lokale Eingriffe, Edit/Undo und fehlende automatische Wiederaufnahme.
Generierte Video-/GIF-Fixtures prüfen Halten/Verwerfen, Trim-Loops, One-Shot-Endbilder, Decoderidentität und Cleanup.
Die GPU-/UI-Suite startet über echte Node-Controls, prüft laufende Aktualisierungen sowie Shader-/Video-Pixel in
Preview und Output, kompakte Bedienung, explizites Release und Disconnect. Reale LAN-/Langzeit-/Mehrmonitor- und
4K-Lasttests bleiben vor Ort nötig. Siehe [Prüfstand](VALIDATION.md).

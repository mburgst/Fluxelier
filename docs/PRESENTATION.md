# Presentation-Modus · ab Fluxelier 0.53

Ein Set verwendet entweder **VJ** oder **Presentation**. In Presentation spielt jede Matrixzeile eine eigene Playlist. So können etwa Getränkekarte, Zeitplan und Werbung unabhängig auf unterschiedlichen Nodes laufen.

## Set vorbereiten und lokal abspielen

1. Im rechten Inspektor unter **Set → Mode** den Modus **Presentation** wählen. Der Moduswechsel stoppt die Wiedergabe. Der gewählte Modus wird mit dem Set gespeichert.
2. Bilder, Videos oder GIFs in eine Zeile importieren und in Anzeigereihenfolge von links nach rechts anordnen. Leere Slots werden übersprungen. Nach der letzten Folie beginnt die Zeile wieder bei der ersten. Die anfänglichen acht Zeilen können acht Feeds bilden.
3. Oben **Playlists** öffnen und einen Feed wählen. Unter **Feed defaults** gelten anfänglich acht Sekunden für Standbilder und 0,75 Sekunden für die Überblendung. Zur Auswahl stehen **Cut**, **Dissolve**, **Soft wipe** und **Push**. Die Übergangsdauer ist von 0 bis 10 Sekunden einstellbar.
4. Unter **Selected slide** lassen sich Wechselbedingung, Dauer und der Übergang *in* diese Folie festlegen. **After duration** beginnt mit dem tatsächlichen Start der Folie. **Clip end** wartet bei Video/GIF auf das Ende des gewählten In-/Out-Bereichs oder der Datei. Ein kürzeres Video hält bei fester Dauer sein letztes Bild bis zum Wechsel. Jeder Wechsel beginnt frühestens nach dem vorherigen Übergang.
5. **Play from start** startet die gewählte Zeile bei der ersten Folie. **Play from slide** oder ein Klick auf eine Matrixkachel beginnt an dieser Position. **Pause**, **Stop feed** und die Statusanzeige gelten jeweils für den gewählten Feed. **Open feed output** legt diesen Feed auf das lokale primäre Ausgabefenster. F11 schaltet dort Vollbild. Die Program-Vorschau folgt der ausgewählten Zeile.

## Je Node einen Feed ausspielen

1. Auf dem Ziel-Node Fluxelier 0.53 oder neuer mit FFmpeg betreiben. Im Nodes-Fenster den Empfang von Sets ausdrücklich freigeben und den Node wie gewohnt koppeln.
2. Auf dem Controller das Presentation-Set vorbereiten, die gewünschten Nodes auswählen und **Stage current set on selected nodes** wählen. Auf jeden ausgewählten Node gelangt dasselbe geprüfte Paket mit dem Set und seiner Medienbibliothek.
3. Auf jeder Node-Karte **Choose a feed for this node** verwenden und **Activate staged set** drücken. Die Auswahl bindet den Node an die stabile Zeilen-ID. Bei Bedarf ein Ausgabeprofil für Geometrie und Farbabgleich wählen. Monitor und Vollbild werden auf dem Node eingestellt.
4. Die Aktivierung öffnet das Set gestoppt. Auf der Node-Karte eine Folie auswählen und **Play from slide** drücken. Danach läuft der Feed auf dem Node selbstständig weiter, auch wenn sich der Controller trennt. Auf der Karte sind der aktuelle und der nächste Eintrag sichtbar. Die Zuordnung gilt für das aktivierte Set in dieser Instanz.

[Koppeln und Node-Ausgabe](NETWORK_NODES.md) · [Paketbereitstellung und Backup](NODE_DEPLOYMENT.md)

## Wiedergabe und Kompatibilität

Der Control-Owner bereitet höchstens die nächste Folie je laufendem Feed vor. Beim Wechsel übernimmt er deren erstes Bild und Decoder. Während des Übergangs belegt die alte Folie diesen zusätzlichen Platz. Statische Einzelbilder bleiben stehen, einzelne Videos werden nach dem Ende erneut gestartet. Falls die nächste Folie am Wechselpunkt noch lädt, hält der Feed das letzte Bild. Dekodierfehler oder 15 Sekunden Wartezeit führen zu **Blocked**. Eine ausdrücklich gewählte Folie startet den nächsten Versuch.

Die Ausgabe rendert genau den gewählten Feed. Clip-, Ebenen- und Mastereffekte stehen zur Verfügung, und Master/Blackout wirken zuletzt. Ausgabeprofile liefern Geometrie und Farbabgleich. Live-Kameras, Generatoren und Shader bleiben als Inhalte im Set verfügbar und werden beim Playlist-Ablauf übersprungen.

Schema 19 speichert den Set-Modus, die Feed-Standardwerte und die Einstellungen pro platzierter Folie. Sessions 1–18 öffnen als VJ-Sets und behalten ihre vorhandenen Inhalte. Presentation-Sets und portable Pakete öffnen gestoppt. Die protokollierte Prüfung verwendet erzeugte Medien, unabhängige lokale Renderflächen und gepaarte Loopback-Nodes. [Validierung](VALIDATION.md)

Der Presentation-Benchmark misst Render- und Quellbildabstände beim Vorladen und bei gleichzeitigen Überblendungen mit 1, 4 und 8 Feeds. [Messverfahren und Ergebnisse](PERFORMANCE_BENCHMARK.md#presentation)

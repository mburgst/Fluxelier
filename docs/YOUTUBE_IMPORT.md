# YouTube-Import

## Einrichtung und Bedienung

`scripts/Install-YoutubeTools.ps1` richtet die optionalen Werkzeuge unter `tools/youtube/` ein. Erforderlich sind ein vorhandenes Python ab 3.11 und Node.js ab 22. Der Installer installiert ausschließlich die zwei mit SHA256 gesperrten Wheels aus `scripts/youtube-requirements.txt`: yt-dlp 2026.10.26 und yt-dlp-ejs 0.8.0. Keine globalen Paketänderungen, keine PyInstaller-Binärdatei, keine `default`-Extras und kein automatisches Werkzeug-Update. FFmpeg/ffprobe kommen weiterhin aus dem vorhandenen LGPL-Paket. Lizenztexte und EJS-Bundlehinweise liegen unter `licenses/`; siehe [THIRD_PARTY_NOTICES](../THIRD_PARTY_NOTICES.md).

Die App sucht `tools/youtube/Scripts/python.exe` von App-/Arbeitsverzeichnis aufwärts; alternativ `VIDEOMIXER_YOUTUBE_PYTHON`. Node wird über `VIDEOMIXER_NODE` oder PATH gesucht. Eigene Python-Umgebungen müssen dieselben erforderlichen Pakete enthalten. Fehlende Werkzeuge erzeugen einen Hinweis mit Einrichtungsbefehl. Am geprüften Rechner: Python 3.14.8, Node.js 24.21.0. Diese extern bereitgestellten Laufzeiten werden nicht von der App heruntergeladen oder mit ihr veröffentlicht.

**Import link… → YouTube…** im Hauptfenster importiert ein abgeschlossenes Video mit bis zu 61 Minuten in die ausgewählte Matrixposition. Die zusätzliche Minute deckt kurze Vor- und Abspänne bei einstündigen Videos ab. In der Bibliothek wird nur die Quelle registriert. Ein Text-Link-Drop übernimmt sein Ziel in denselben Dialog. 720p ist Standard, 1080p optional. Native Browser stellen Links unterschiedlich bereit. Wenn ein Drag keinen Text-Link liefert, die URL in den Dialog kopieren.

**Clip → Excerpts… → Detect scenes** prüft das fertig importierte lokale Video auf Schnitte und Überblendungen. Die Analyse benötigt keine Kapitelmarken. Vorschläge verwenden dieselbe Medienressource und lassen sich vor der Platzierung ansehen und bearbeiten. [Szenen und Ausschnitte](CLIP_EXCERPTS.md)

**Use YouTube chapters** übernimmt auf Wunsch vorhandene Kapitelmarken und Titel als Vorschläge. Bei neuen Importen werden gültige Kapitel im lokalen Medienmanifest vermerkt. Bei älteren Importen lädt die ausdrücklich gewählte Aktion bei Bedarf nur die Metadaten erneut. Die Zuordnung wird gegen die unveränderte lokale Kopie und ihre gemessene Dauer geprüft.

Die Oberfläche und Importsteuerung sind C#. Python/Node laufen ausschließlich als externe Werkzeuge während eines ausdrücklich gestarteten Imports. Keine Game-Engine und keine Audio-Ausgabe.

## Pipeline

1. `YoutubeLink.Parse` akzeptiert HTTP(S)-Links mit einer gültigen elfstelligen Video-ID von youtube.com/www/m/music und youtu.be. Watch, Shorts, Embed und Live-Pfade werden auf einen kanonischen Watch-Link reduziert. Keine fremden Hosts, Zugangsdaten, Sonderports, Kanal-/Playlistimporte oder CLI-Optionen. Zeit-, Tracking- und Playlistparameter werden entfernt.
2. Die Matrix prüft ihre Einfügekapazität vor dem Download über das rein lesende `InsertClips(..., preview: true)`. Einfügen wird vor der tatsächlichen Änderung erneut gegen den aktuellen Zustand geprüft. Projektidentität ist über den gesamten Vorgang gebunden.
3. Eine passende unveränderte lokale Kopie wird über ihren kleinen Manifestdatensatz, Dateigröße/Änderungszeit und ffprobe-Profil geprüft. Wiederverwendung benötigt keinen Anbieteraufruf. Beschädigte Kopien bleiben bestehen, werden aber nicht verwendet.
4. `YtdlpSource` liest Titel, Dauer, Uploader und gemeldete Lizenz. Unbekannte/zu lange Dauer, laufende/angekündigte Streams, andere IDs, Playlists und gemeldetes DRM werden abgewiesen. Es folgen ein Videoformat bis zur gewählten Höhe und ein eigener temporärer Arbeitsordner. Video-only wird bevorzugt; ein kombiniertes Format ist Fallback.
5. FFmpeg konvertiert zu stummem MP4 mit dem vorhandenen MPEG-4-Part-2-Encoder, yuv420p, 30 FPS und höchstens 1280×720 bzw. 1920×1080. Die Ausgabe enthält nur den ersten Videostream in seiner ursprünglichen Größe oder kleiner. Bei Videos über 30 Minuten begrenzt die Konvertierung die Video-Bitrate auf 4 Mbit/s für das 720p-Profil oder 7 Mbit/s für das 1080p-Profil. Zwei Codec-Threads und ein Filterthread begrenzen CPU-Konkurrenz. Die Konvertierung beansprucht trotzdem Rechenzeit neben der Live-Ausgabe. Der vorhandene Encoder kann größere Dateien erzeugen als die YouTube-Quelle.
6. ffprobe prüft Codec, Abmessungen, FPS, Größe und Dauer des Ergebnisses. Bei Langimporten muss die Ausgabedauer bis auf zwei Sekunden mit der vom Anbieter gemeldeten Dauer übereinstimmen. Erst nach erfolgreicher Prüfung wird der Arbeitsordner atomar in einen neuen unveränderlichen Medienordner umbenannt. Download-Zwischendateien werden zuvor gelöscht. Bestehende fertige Kopien bleiben für gespeicherte Sessions erhalten.
7. Auf dem UI-Besitzer wird die fertige Quelle entweder registriert oder zusammen mit ihrem Clip atomar eingefügt. Vorschau, Typ-Badge, Effekte, MIDI und Sessionpersistenz verwenden dieselben Wege wie lokale Videoquellen. Die seit Schema 4 bestehenden Quellen- und Herkunftsfelder reichen dafür aus. Der neue Clip ist nach dem Import gestoppt.

`ExternalProcess` verwendet Argumentlisten ohne Shell, begrenzt stdout/stderr, liest beide gleichzeitig und beendet bei Abbruch/Timeout nur den eigenen Prozessbaum. Zusätzlich werden blockierte Pipe-Lesevorgänge durch das Beenden des Prozesses freigegeben; dieselbe Absicherung ist für ffprobe ergänzt. yt-dlp läuft mit `--ignore-config`, ohne Plugins, Browser-Cookies, Remote-Komponenten-Downloads oder Cachekonfigurationen des Benutzers. EJS stammt aus dem installierten Wheel und verwendet das explizit angegebene Node. Die FFmpeg-Konvertierung akzeptiert nur lokale file/pipe-Eingaben.

## Speicherung und Abbruch

Standardordner: `%LOCALAPPDATA%/VideoMixer/Media/YouTube`. Ein Profil-/Video-ID-Präfix und eine GUID benennen jede fertige Kopie; enthalten sind `clip.mp4` und `source.json`. Es gibt keine automatische Cachebereinigung, da Sessions diese Dateien dauerhaft referenzieren. Remove unused und Undo löschen keine Mediendateien. Für Übertragung auf andere Rechner die Medien mitnehmen oder neu verknüpfen.

Eigene `.partial-<GUID>`-Arbeitsordner werden nach Fehler/Abbruch entfernt. Vor rekursiver Bereinigung wird geprüft, dass es sich um den unmittelbaren, eigenen Unterordner des vorgesehenen Medienverzeichnisses handelt. Ein Prozessabsturz oder fehlende Dateisystemberechtigung kann eine temporäre Datei zurücklassen; eine automatische globale Bereinigung findet nicht statt.

Ein Abbruch oder Sessionwechsel verhindert den Projekt-Commit. Falls die Datei zu diesem Zeitpunkt bereits vollständig veröffentlicht war, bleibt sie als lokale Kopie für spätere Importe bestehen. Ein während des Imports volles Ziel wird beim Commit atomar abgewiesen; die fertige Kopie bleibt für den erneuten Versuch erhalten. Unbeteiligte Wiedergabe/Decoder werden durch Import oder Undo nicht neu gestartet.

Seit 0.11 werden kurzzeitige Windows-Dateisperren beim atomaren Umbenennen und beim Bereinigen des eigenen Arbeitsordners begrenzt erneut versucht: maximal fünf Wiederholungen mit insgesamt 1,5 Sekunden Wartezeit je Operation. Download und Konvertierung werden nicht wiederholt. Abbruch verhindert weiterhin die Veröffentlichung; die Bereinigung wartet bei Bedarf kurz auf die Freigabe. Dauerhafte Berechtigungsprobleme bleiben sichtbare Fehler.

## Grenzen

- Ein abgeschlossenes Video je Vorgang mit maximal 61 Minuten Laufzeit. Download höchstens 2 GiB, konvertierte Datei unter 4 GiB mit Reserve für Containerabschluss. Metadatenabfrage maximal 90 Sekunden, Download und Konvertierung jeweils maximal 60 Minuten. Die separate Grenze von 2 GiB je Node-Deployment-Paket gilt weiterhin. Netzwerkzugriffe besitzen kürzere Timeout- und Wiederholungsgrenzen.
- Kein Live-Streaming, Login, Cookie-Import, DRM-Umgehung, Playlist-Download, Link-Batch oder Wiederaufnahme abgebrochener Downloads. Anbieterbeschränkungen bleiben bestehen und werden als Fehler angezeigt. Shadertoy besitzt seit 0.13 einen separaten begrenzten Importpfad; siehe [SHADERTOY_IMPORT.md](SHADERTOY_IMPORT.md).
- Titel/Kanal/Lizenz sind Angaben des Anbieters; die App behauptet keine Inhaltsidentität oder automatische Lizenzfreigabe. Nur autorisierte Medien herunterladen. Importierte Inhalte erhalten keine MIT-Lizenz durch dieses Projekt.
- Der Cache prüft Pfad/Manifest/Dateifingerabdruck und Streamprofil, keinen vollständigen kryptographischen Inhaltsvergleich. Bereits referenzierte beschädigte Dateien werden nicht still repariert; Relinking ist dafür vorhanden.
- Änderungen bei YouTube können aktualisierte yt-dlp/EJS-Versionen erforderlich machen. Updates erfolgen bewusst über eine geprüfte Änderung der Versions-/Hashdatei, niemals beim App-Start.

## Validierung

Der normale Prüflauf `scripts/Verify.ps1 -Gpu` verwendet eigene lokale Fixtures. Tests decken unter anderem Konvertierung zu stummem MP4, Cachewiederverwendung, Herkunft, Undo, Prozessabbruch und Bereinigung ab. Ein synthetisches 60-Minuten-Video mit 64×36 Pixeln und 1 fps läuft durch die reale MP4-Konvertierung auf 30 fps. Die Szenenanalyse findet danach beide Schnitte, einschließlich des Schnitts bei Minute 40, und der Wiederimport verwendet dieselbe Datei. Ein zweiter Test prüft, dass die Pipeline bei einem um zehn Sekunden zu kurzen Eingang keine Datei veröffentlicht. Die GPU-/UI-Prüfung öffnet den Dialog, prüft fehlerhafte Eingaben, Abbruch und Link-Drop. Sie übernimmt mit einem lokalen Testprovider ein Video in Bibliothek und Matrix, das beide GPU-Ausgaben abspielen.

Ein echter Online-Test wird ausschließlich explizit gestartet:

```powershell
./scripts/Verify-Youtube.ps1 -Url 'https://www.youtube.com/watch?v=VIDEO_ID'
```

Er nutzt dieselbe C#-Importpipeline, prüft die fertige Datei und anschließend Wiederverwendung. Dateien/Bericht landen unter `artifacts/youtube-online-cache/` und `artifacts/youtube-online.json`, nicht in Demo-Assets oder Git. Netzwerkzugriff und Speichern des angefragten Videos gehören ausdrücklich zu diesem Test. Am 5. November 2026 erfolgreich mit dem offiziellen Blender-Upload „Big Buck Bunny“ (`aqz-KE-bpKQ`, Anbieterangabe Creative Commons Attribution): 1280×720, 30 FPS, MPEG-4, 634,57 Sekunden, 491.903.599 Bytes; anschließender Cacheimport ohne erneuten Download. Das ist ein Funktionsnachweis für diesen öffentlichen Upload, kein Nachweis für sämtliche Videos, Netze oder gleichzeitige Live-Last.

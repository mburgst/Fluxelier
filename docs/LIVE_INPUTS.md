# Live-Videoeingänge · ab Fluxelier 0.42

**Live inputs…** oben im Hauptfenster öffnet die Windows-Geräteliste. Unterstützt werden Videoquellen, die das lokal eingerichtete FFmpeg über DirectShow auflistet. Das umfasst geeignete USB-Webcams und HDMI-Capture-Geräte. Für OBS zuerst **Start Virtual Camera** in OBS wählen und anschließend die Geräteliste in Fluxelier aktualisieren. [FFmpeg DirectShow](https://ffmpeg.org/ffmpeg-devices.html#dshow) · [OBS Virtual Camera](https://obsproject.com/kb/virtual-camera-guide)

1. Die Zielebene und Kachel wählen und **Live inputs…** öffnen.
2. Ein Gerät auswählen. Bei mehreren Geräten mit demselben Namen unterscheidet die Liste sie durch Nummern. **Start preview** öffnet das Gerät und zeigt das Quellbild im Dialog.
3. **Place clip** fügt eine Kachel an der ausgewählten Position ein. Belegte Slots rücken wie bei anderen Quellen in derselben Ebene nach rechts. Platzierung und Rückgängig verwenden den gemeinsamen Bearbeitungsverlauf.
4. Die Kachel starten, um das Livebild zu mischen. Clip-Effekte, Blend-Modus, Layer-Deckkraft, Effektketten, Master und Blackout nutzen die vorhandene GPU-Signalkette. **Clip → Preview…** und die Vorschau in der Medienbibliothek können ein bereits laufendes Gerät mitbenutzen.

Ein Ordner- oder Datei-Relink gilt nur für dateibasierte Quellen. Bei einem anderen Gerät einen neuen Live-Clip mit der passenden Quelle anlegen. Die Quellvorschau dient zur Prüfung von Bild und Signal. Bei einem Gerätefehler Vorschau stoppen und neu starten oder den Clip erneut auslösen.

## Kameraabgleich pro Eingang

Ab 0.60.0 öffnest du den Abgleich über **Live inputs…** oder über **Clip → Preview…** an einem Live-Clip. Wähle den Eingang und starte **Start preview**, um die Korrektur im Quellbild zu beurteilen. Unter **Camera matching** stehen diese Regler bereit.

| Regler | Wirkung |
| --- | --- |
| **Temperature** | Wärmer oder kühler, −100 bis +100 %. |
| **Tint** | Grün bis Magenta, −100 bis +100 %. |
| **Exposure** | Digitale Aufhellung oder Abdunklung von −3 bis +3 EV. |
| **Black point** | Negative Werte heben Schwarz an, positive Werte vertiefen es. Der Bereich reicht von −20 bis +20 %. |

Die Regler bearbeiten zunächst die Quellvorschau. **Apply** übernimmt alle vier Werte für das ausgewählte Gerät ins Set und in den laufenden Mix. **Reset** stellt den Entwurf auf null. Ein Gerätewechsel oder Schließen verwirft den aktuellen Entwurf. Pro **Apply** gibt es einen Undo-Schritt. Alle Platzierungen derselben exakten Gerätekennung teilen die Einstellung. Gleichnamige Geräte besitzen eigene Werte.

Der Abgleich bearbeitet das dekodierte SDR-Signal. Temperatur und Tint skalieren die Farbkanäle im linearen Licht, ebenso die Belichtung. Der Schwarzpunkt greift anschließend auf die SDR-Tonwerte zu. Program und Ausgabe übernehmen den Abgleich auch bei pausiertem Livebild. Der Renderer verwendet bei aktiver Korrektur einen Pass auf vorhandenen Zwischenzielen und erhält Alpha. Hand cutout und die kombinierte Freistellung verwenden die ursprünglichen Kamerabilder zur Erkennung. Die Farbkorrektur greift vor den weiteren Clip- und Ebeneneffekten. Änderungen des Abgleichs erneuern betroffene Effekt-Historien im Renderkontext.

Set-Schema 20 speichert den Abgleich unter der exakten DirectShow-Gerätekennung. Sessions 1–19 laden mit neutralen Werten. Portable Pakete der Schemas 6–20 sind lesbar. Sets und Pakete, die mit Schema 20 gespeichert wurden, benötigen Fluxelier 0.60.0 oder neuer. [Release-Startvoraussetzungen](RELEASES.md)

## Automatischer Kameraabgleich

Ab 0.61.0 öffnest du **Auto match…** in **Live inputs…** oder in der Quellvorschau eines Live-Clips. Richte die Kameras auf dieselbe Szene im gleichen Licht. Neutrale Flächen mit sichtbaren Schatten und Mitteltönen eignen sich gut für den Vergleich.

1. Wähle die **Reference camera**. Die übrigen Geräte sind vorausgewählt und lassen sich einzeln abwählen.
2. Klicke **Measure**. Die Messung liest pro Gerät drei aktuelle Bilder. Sie teilt bereits laufende Captures und öffnet gestoppte Geräte nacheinander für die Bildprobe. **Cancel measurement** bricht ab und gibt den für die Messung geöffneten Eingang wieder frei.
3. Wähle unter **Review target** eine Kamera. **Reference** zeigt das Bild der Referenz mit ihren gespeicherten Werten. **Current** zeigt die Zielkamera mit ihrer bisherigen Korrektur, **Matched** mit dem Vorschlag. Die vier vorgeschlagenen Reglerwerte stehen unter den Bildern.
4. **Apply** speichert alle Zielkorrekturen gemeinsam als einen Undo-Schritt. Die manuelle Korrektur der Referenz dient als Vorlage. Pro Zielkamera kannst du das Ergebnis anschließend unter **Camera matching** weiter anpassen.

Der Abgleich vergleicht Helligkeits- und Farbverteilungen im dekodierten SDR-Bild. Für stark unterschiedliche Ansichten, flächig ausgefressene Bilder oder fehlende Durchzeichnung sind die Vorschläge nur begrenzt brauchbar. Bei unzureichenden Bilddaten meldet der Dialog das betroffene Gerät und wartet auf eine neue Messung. **Measure** ist eine einmalige Schätzung pro Aufruf. Es werden nur die übernommenen Reglerwerte im bestehenden Set-Schema 20 gespeichert. Die Live-Ausgabe übernimmt die Werte auch am pausierten Bild.

## Wiederverwendbare Kameraprofile

Ab 0.62.0 steht **Profiles…** in **Live inputs…** und in der Quellvorschau eines Live-Clips bereit. Wähle den Eingang und stelle Temperatur, Tint, Belichtung und Schwarzpunkt ein. Öffne **Profiles…**, gib einen Namen ein und klicke **Save profile**. Der Dialog verwendet die vier Werte, die beim Öffnen in den Reglern stehen, einschließlich eines Vorschauentwurfs.

Beim automatischen Abgleich wählst du nach **Measure** unter **Review target** die gewünschte Zielkamera. **Save profile…** öffnet die Bibliothek mit ihrem aktuellen Vorschlag. So kannst du den Vorschlag direkt speichern und die Messung anschließend weiter prüfen.

In einem anderen Set wählst du den Zieleingang und öffnest **Profiles…**. Die Liste zeigt zunächst Profile für dieselbe exakte Gerätekennung. **All cameras** zeigt auch Profile anderer Eingänge, etwa wenn du die Werte an einem Ersatzgerät ausprobieren willst. **Load into preview** lädt das gewählte Profil in die vier Regler. Starte die Vorschau, um es zu beurteilen, und klicke **Apply**, um die Werte als einen Undo-Schritt zu übernehmen. Für das Öffnen und Durchsehen der Bibliothek genügt die Geräteauswahl.

Die lokale Bibliothek liegt unter `%LOCALAPPDATA%\VideoMixer\camera-profiles\library.json` und fasst bis zu 256 Profile. Pro Gerätekennung ist jeder Name einmal verfügbar. **Reload** liest den aktuellen Stand, auch nach einem Schreibkonflikt zwischen zwei Instanzen. Sets und Mixpacks speichern die übernommenen Reglerwerte in Schema 20. Dadurch bleiben sie auch auf Rechnern mit eigener Profilbibliothek verfügbar.

### Kameraprofile als Datei übertragen

Ab 0.63.0 kannst du in **Profiles…** ein gespeichertes Profil auswählen und mit **Export…** als `.camera.json` sichern. Die Datei enthält die Formatversion, den Namen und die vier Korrekturwerte für Temperatur, Tint, Belichtung und Schwarzpunkt.

1. Übertrage die Datei auf den anderen Rechner und wähle dort den gewünschten Live-Eingang.
2. Öffne **Profiles…**, klicke **Import…** und wähle die Datei. Fluxelier speichert eine eigene Profilkopie für den gerade gewählten Eingang und markiert sie in der Bibliothek. Ist der Name für diesen Eingang schon vergeben, erhält die Kopie einen Zusatz wie `(2)`.
3. **Load into preview** lädt das importierte Profil in die Vorschau. **Apply** übernimmt die Werte in das Set.

Beim Import prüft Fluxelier Dateigröße, Formatversion und Reglergrenzen. Die Bibliothek verwendet für den Import dieselbe atomare Ablage und Konfliktprüfung wie beim Speichern eines Profils. Eine Profildatei ist bis zu 16 KiB groß.

### Mehrere Kameraprofile als Paket übertragen

Ab 0.64.0 öffnest du **Profiles… → Packages → Export package…** und markierst die gewünschten Profile. **Select all** wählt die gesamte lokale Bibliothek. Der Export speichert eine `.camerapack.json`-Datei mit den ausgewählten Profilen in Gruppen je Quellkamera. Die Datei enthält die Anzeigenamen der Quellkameras und die Korrekturwerte.

1. Öffne auf dem Zielrechner **Profiles… → Packages → Import package…** und wähle die Datei.
2. Ordne jeder Quellgruppe unter **Local input** einen Eingang zu oder wähle **Skip this group**. Bei mehreren Profilen kannst du die Liste der Profilnamen aufklappen. Mehrere Quellgruppen können demselben lokalen Eingang zugeordnet werden.
3. **Import profiles** übernimmt alle zugeordneten Profile in die lokale Bibliothek. Ist ein Profilname für den Zieleingang bereits vergeben, erhält die neue Kopie einen Zusatz wie `(2)`. Zum Prüfen und Anwenden wählst du ein Profil und nutzt **Load into preview** und **Apply**.

Die Eingangszuordnung verwendet die Geräteauswahl des Zielrechners. Gleichnamige Quellen bleiben als eigene Gruppen sichtbar. Ein Paket umfasst bis zu 256 Profile und 1 MiB. Der Dialog prüft die verfügbaren Plätze in der Bibliothek. Fluxelier speichert die importierte Auswahl in einem Schritt und meldet Schreibkonflikte mit anderen Instanzen.

### Zuordnungen für den Paketimport merken

Ab 0.65.0 aktivierst du im Importdialog **Remember assignments** und bestätigst mit **Import profiles**. Fluxelier speichert die Zuordnungen zusammen mit den importierten Profilen in der lokalen Bibliothek. Mit **Skip this group** kannst du beim Merken eine frühere Zuordnung für diese Gruppe entfernen.

Beim nächsten Import sind verfügbare gespeicherte Ziele vorausgewählt. Prüfe sie im Dialog und ändere bei Bedarf den Eingang. Fehlt ein gespeicherter Eingang, bleibt die Auswahl für diese Gruppe offen. Aktiviere **Remember assignments** erneut, wenn die neue Wahl auch für spätere Importe gelten soll.

Neue Pakete verwenden Format 2. Eine Quellkennung pro Kamera erlaubt die Wiederverwendung auch bei einer anderen Profilauswahl oder Reihenfolge aus derselben Quellbibliothek. Bei Paketen im Format 1 gilt die gemerkte Zuordnung für denselben Paketinhalt. Fluxelier 0.65.0 liest die Profilbibliothek im Format 1 und speichert Bearbeitungen im Format 2. Für Paket- und Bibliotheksformat 2 ist Fluxelier 0.65.0 oder neuer erforderlich.

### Kamera-Zuordnungen verwalten

Ab 0.66.0 öffnest du **Live inputs… → Assignments…**, um Zuordnungen unabhängig von einem Paket anzusehen. Die Liste zeigt Quelle und gespeicherten lokalen Eingang. Für ältere Einträge ohne Quellname zeigt sie einen Kurzausschnitt der Quellkennung. **Source name** vergibt dafür einen eigenen Anzeigenamen. **Local input** wählt das Ziel für zukünftige Importe, **Save** speichert die Änderung.

**Delete…** öffnet die Bestätigung für die ausgewählte Zuordnung. Danach braucht diese Quellgruppe beim nächsten Import wieder eine Zielwahl. Ein gespeicherter Eingang ohne aktuelles Gerät ist als **unavailable** gekennzeichnet. Die Zuordnung lässt sich trotzdem benennen oder löschen. **Reload** liest die Bibliothek und die lokale Geräteliste erneut ein.

Die Verwaltung verwendet die stabile Quellkennung und genau die gewählte Gerätekennung. Anzeigenamen sind lokale Beschriftungen. Beim Merken im Paketimport ergänzt Fluxelier Namen für neue Zuordnungen und übernimmt vorhandene Quellbeschriftungen. Die Profilbibliothek speichert die Änderungen atomar im Format 2 mit optionalen Anzeigenamen.

## Betrieb und Fehler

Geräteliste und Platzierung alleine starten keinen Capture-Vorgang. Die explizite Vorschau und lokale Clipstarts öffnen das Gerät. Mehrere Platzierungen und die Vorschau teilen je Geräte-ID einen laufenden Capture-Vorgang. Die Anzahl gleichzeitig aktiver oder auslaufender Geräte ist pro Medienpool auf acht begrenzt. Bei Pause hält die Platzierung ein Bild, solange das Gerät ein Signal liefert. Nach dem Ende des letzten Verbrauchers wird der Capture-Prozess beendet. Für den Capture-Pfad gilt Bild-only.

DirectShow handelt den Eingangsmodus mit dem Gerät aus. Fluxelier übernimmt ein festes Raster von 640 × 360 RGBA mit bis zu 30 Bildern pro Sekunde unter Beibehaltung des Bildseitenverhältnisses. Der Frame-Puffer hält die aktuellen Bilder und wächst bei langsameren Konsumenten nicht. Nach acht Sekunden ohne erstes Bild oder nach zwei Sekunden Bildstillstand wird der Vorgang beendet. Bei Ausfall blendet der Mixer das betroffene Bild aus und zeigt den Gerätestatus. Ein neuer Start versucht es erneut. Gerätetreiber, Signal und Hardware bestimmen die tatsächliche Kompatibilität und Latenz.

## Sessions, Pakete und Nodes

Schema 16 speichert die genaue DirectShow-Gerätekennung und den Clip. Beim Öffnen bleibt die Live-Quelle gestoppt. Das Paket übernimmt die Definition ohne aufgezeichnete Frames. Sie kann auf einem anderen Rechner als nicht verfügbar erscheinen. Für andere Hardware einen passenden lokalen Clip anlegen. Lokale Matrix-, Spalten- und MIDI-Starts funktionieren. Remote-Starts über Node-Control lehnen Clips und Spalten mit Live-Eingängen ab. Ein bereits lokal geöffnetes Livebild bleibt Teil der normalen Ausgabe und einer ausdrücklich freigegebenen Ausgabeüberwachung.

Wechsel zu oder von Live-Eingängen sind direkte Schnitte. Die Live-Quelle hat eine eigene Geräteuhr. Datei-In/Out, Loop, Cue Prepare und gemeinsame Node-Medienzeit gelten für die jeweils unterstützten anderen Quellen.

Die Offline-Tests verwenden synthetische Frames und eine Testgeräteliste. Im lokalen Release-Build 0.42.0 lieferte die **Integrated Camera** ein Kamerabild in der Geräte-Vorschau, nach Matrixstart im Program-Monitor und im separaten Ausgabefenster. F12 schaltete die Vollbildausgabe schwarz. Nach Stop endete der Capture-Prozess. DirectShow listete auf dem Testrechner nur die integrierte Farbkamera auf. Ein HDMI-Grabber und OBS Virtual Camera standen für die Bildabnahme nicht zur Verfügung. [Prüfprotokoll](VALIDATION.md)

Mit 0.50.1 wurden Frame difference und Motion cutout erneut mit der physischen **Integrated Camera** in Program und Ausgabe geprüft. Bei Clip- und Ebeneneffekten bleibt die Bewegungsmaske über wiederholte Renderdurchläufe desselben Kamerabilds hinweg stabil. [Prüfprotokoll](VALIDATION.md)

Ab 0.50.2 speichert Motion cutout beim Einschalten eine kurze Referenz der Kameraansicht. Für einen Hintergrundwechsel in der Kamera rund fünf Sekunden Ruhe halten oder den Effekt kurz aus- und einschalten. Beim neuen Einlernen die Hand zunächst aus dem Kamerabild lassen. [Kamera-Cutout](EFFECTS.md#gradient-map-und-frame-difference)

Für eine Webcam über einem Hintergrundclip bietet 0.51 das Preset **Hand cutout**. In der Clip- oder Ebenenkette angewendet zeigt es die erkannte Hand mit gefüllter Handfläche. Die Erkennung läuft lokal und die Kamera wird beim Stop wie gewohnt freigegeben. [Hand-Freistellung](EFFECTS.md#hand-cutout)

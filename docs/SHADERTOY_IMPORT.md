# Shadertoy-Import · 0.51.5

Ein Shadertoy-Link kann jetzt als lokale Shader-Quelle importiert werden. Unterstützt wird ein einzelner **Image-Pass**, optional zusammen mit einem **Common-Pass**. Seit 0.14 sind im manuellen GLSL-Modus bis zu vier explizit gewählte lokale Bildtexturen möglich; [Bedienung und Paketformat](SHADER_TEXTURES.md). Der Import prüft das Dokument und kompiliert es im Vorschau-GPU-Kontext, bevor er die Bibliothek oder Matrix verändert. Die übrigen importierten Clips und die laufende Ausgabe bleiben erhalten.

## Bedienung

**Import link… → Shadertoy…** importiert an der ausgewählten Matrixposition. **Media library → Shadertoy…** registriert nur eine Quelle. Ein Text-Link-Drop auf Kachel, Ebenenkopf oder Bibliothek öffnet denselben Dialog mit vorausgefülltem Ziel. Belegte Slots rücken nach rechts; bei 64 Clips erfolgt eine vollständige Ablehnung ohne Verteilung auf andere Ebenen. Ein Import startet den Clip nicht automatisch.

**Manual source · no API key** ist standardmäßig ausgewählt. Der Ablauf hängt davon ab, ob Fluxelier den Shader schon importiert hat.

- **Vorhandene lokale Kopie**. Den Herkunftslink eingeben und die Codefelder leer lassen. Bei **Local copy found** genügt **Import shader**, um die aktuelle gültige Kopie offline zu verwenden. `view`- und `embed`-Links für dieselbe ID führen zum selben Cache-Eintrag. Wenn Code eingefügt wird, hat dieser Vorrang.
- **Geführt aus Chrome kopieren**. Den Link eingeben und **Copy from Chrome…** wählen. Fluxelier öffnet den Shader im installierten Google Chrome. Im Image-Codeeditor **Strg+A** und **Strg+C** drücken. Fluxelier füllt das Feld **Image** und wartet dann automatisch auf Common. Falls Common vorhanden ist, im selben Chrome-Tab zum Common-Codeeditor wechseln und den Code genauso kopieren. Danach in Fluxelier die Felder prüfen und **Import shader** auswählen. Bei Shadern ohne Common genügt die Image-Kopie. **Copy Common** startet den Common-Schritt bei Bedarf erneut, etwa nach Ablauf des Zeitlimits.
- **Erstimport ohne Schlüssel**. Den Herkunftslink über **Open in browser** öffnen. Im Codeeditor die Texte für Image und gegebenenfalls Common einzeln kopieren und in die gleichnamigen Felder einfügen. Für kombiniertes GLSL und vollständige JSON-Exporte genügt das Feld **Image**. **Load GLSL / JSON…** lädt `.frag`, `.glsl` oder `.json` für Image, **Load Common GLSL…** lädt eine GLSL-Datei für Common. Bei GLSL lassen sich Name, Autor und Lizenz ergänzen. JSON übernimmt die Metadaten aus dem Dokument. Unabhängige lokale Shader ohne Herkunftslink weiterhin über **Import media** öffnen.
- **Local copy / API (optional)**. Ein API-sichtbarer Shader lässt sich mit eigenem App-Schlüssel abrufen. Optional kann die vor dem App-Start gesetzte Umgebungsvariable `VIDEOMIXER_SHADERTOY_KEY` das Feld vorbelegen. Fluxelier speichert den Schlüssel weder in Sessions noch im Cache oder Log. **Fetch latest version** fordert ausdrücklich eine neue API-Abfrage an. Shadertoy nennt Silver- oder Gold-Status als Voraussetzung für einen eigenen Schlüssel. [Shadertoy-Anleitung](https://www.shadertoy.com/howto#q2)

Die Browserknöpfe öffnen ausschließlich den normalisierten HTTPS-Herkunftslink. Die Kopierführung verwendet die normale Chrome-Oberfläche und beobachtet Änderungen der lokalen Windows-Zwischenablage bis zu 90 Sekunden je aktivem Schritt. Die Übernahme endet nach Common, bei **Import shader**, bei **Stop watching**, bei einer Änderung am Link oder beim Schließen des Dialogs. Fluxelier prüft den übernommenen Text offline. Bei fehlendem Chrome kann **Open in browser** den Standardbrowser für manuelles Einfügen öffnen.

**Light Cycle** von noztol besitzt nur den Image-Pass. Im Praxistest vom 19. November 2026 übernahm Fluxelier 0.51.5 den Code aus normalem Chrome. **Import shader** war direkt bei aktivem optionalem Common-Schritt nutzbar. Die Animation lief in Program und im separaten Ausgabefenster. Der Drittanbieter-Shader diente als separates Prüfmedium. [Shader auf Shadertoy](https://www.shadertoy.com/view/7XVSWG)

Am 19. November 2026 wurde **Piecewise Linear Simplex Terrain** von Harry Chen mit der Kopierführung geprüft. Beide Pässe wurden im selben Chrome-Tab nacheinander kopiert. Fluxelier übernahm die Texte automatisch getrennt und erkannte anschließend die lokale Kopie anhand eines `embed`-Links. Beide Platzierungen liefen animiert in Program und im separaten Ausgabefenster. Der kontrollierte HTTP-Handler verzeichnete keinen API-Aufruf. Die Prüfbilder bleiben lokal unter `artifacts/shadertoy-url-qa/`. [Shader auf Shadertoy](https://www.shadertoy.com/view/fsGGzh) · [Autorenverzeichnis und Lizenz](https://harry7557558.github.io/shadertoy/)

Importierte Quellen erhalten Vorschaubild und **SHADERTOY**-Badge. Clip-/Ebenen-/Mastereffekte funktionieren wie bei lokalen Shadern. Rückgängig macht die Platzierung beziehungsweise Registrierung rückgängig und erhält die Quelldatei für Wiederholen und andere Sessions.

## Unterstützter Vertrag

| Element | Verhalten |
| --- | --- |
| Links | `shadertoy.com/view/ID` oder `/embed/ID`, optional `www`, sechs alphanumerische ID-Zeichen; Normalisierung auf HTTPS ohne Trackingparameter |
| Pässe | Genau ein Image, höchstens ein Common; Common wird vor Image kompiliert |
| Einstieg | `void mainImage(out vec4, in vec2)` ohne eigenen `main()`- oder `#version`-Block |
| `iResolution` | Größe der jeweiligen Renderfläche; Vorschaubilder haben eigene Abmessungen |
| `iTime` | Laufzeit des Clips; Pause hält sie an, Retrigger setzt sie zurück |
| `iFrame` | Virtueller Zähler `floor(iTime * 60)`, kein Zähler physisch gerenderter Bilder |
| `iTimeDelta`, `iFrameRate` | Konstante virtuelle Zeitbasis `1/60` und `60`; keine Messung der tatsächlichen Bildrate |
| `iMouse` | `(0,0,0,0)`; noch keine interaktive Mausweitergabe |
| Alpha | Vom Shader ausgegebener Alpha-Kanal bleibt erhalten |
| Umfang | Höchstens 512 KiB API-/JSON-Daten und 128 KiB UTF-8-GLSL nach Zusammenfügen |

Buffer A–D, mehrere Image-Pässe, Feedback, Cubemaps, Sound, VR, animierte Kanäle, Tastatur-/Audioeingaben, `iDate`, `iSampleRate`, eigene Uniform-/Sampler-Deklarationen und `#include` sind nicht implementiert. Statische lokale Bildkanäle iChannel0–3 sind seit 0.14 im manuellen GLSL-Modus verfügbar; API-/JSON-Dokumente mit Eingängen bleiben vorerst ausgeschlossen. Solche Dokumente werden vollständig abgelehnt; es wird kein vermeintlich passender Einzelpass aus einem größeren Shader herausgegriffen. Es werden keine Kanalressourcen nachgeladen. Auch ein Shader innerhalb dieses Umfangs muss noch mit dem lokalen OpenGL-/ES-Treiber kompilieren.

Der virtuelle Zähler vermeidet unterschiedliche Bildzähler zwischen Vorschau, Ausgabe und Vorschaubildern. Er bedeutet keine exakte Nachbildung der zeitlichen Shadertoy-Laufzeit. Shader mit Bildhistorie benötigen einen späteren Buffer-/Feedback-Pfad.

## API und lokale Veröffentlichung

`VideoMixer.Media` verwendet ausschließlich .NET `HttpClient`/JSON für `https://www.shadertoy.com/api/v1/shaders/{id}?key={appKey}`. Keine Webseite wird gescrapt; keine Cookies, Plugins oder zusätzlichen Werkzeuge werden geladen. Redirects werden nicht verfolgt. Zeitlimit 30 Sekunden einschließlich Antwortkörper, begrenzte Antwortgröße auch ohne Content-Length, Prüfung von ID/Passstruktur und Ablehnung doppelter JSON-Schlüssel. HTTP-Fehler werden ohne Schlüssel oder rohe Serverantwort angezeigt.

Die offizielle Shadertoy-Anleitung wurde am 19. November 2026 im Browser geprüft. Jeder dokumentierte API-Aufruf verlangt einen Schlüssel. Shadertoy unterscheidet öffentlich sichtbare Shader von Shadern mit **Public + API**. Das Teilen-Menü der geprüften öffentlichen Shader-Seite bietet eine Ansichts-URL und einen eingebetteten Player an. Ein anonymer Aufruf des dokumentierten API-Endpunkts erreichte auf diesem Rechner eine Cloudflare-Sicherheitsprüfung. Die regulären Tests verwenden kontrollierte HTTP-Antworten und eigene Shader. [Shadertoy-Anleitung](https://www.shadertoy.com/howto#q2) · [Geprüfte Shader-Seite](https://www.shadertoy.com/view/7XVSWG)

Standardcache: `%LOCALAPPDATA%/VideoMixer/Media/Shadertoy`. Jede veröffentlichte Version erhält einen eigenen Ordner mit `shader.frag` beziehungsweise dem texturierten `shader.vmshader`-Paket, `source.json` und `README.txt`. Der lokale Manifest-Hash umfasst Code und Herkunftsmetadaten sowie bei Texturpaketen Pixel und Samplereinstellungen. Der alte Manifesttyp 1 bleibt lesbar, Typ 2 kennzeichnet Texturpakete. Wiederverwendung prüft Manifest, Dokumentvertrag und Quelldatei erneut; eine beschädigte Kopie wird ignoriert und bleibt für bestehende Sessions unangetastet. Eine Aktualisierung überschreibt nie einen älteren Quellpfad. Bei mehreren gültigen Versionen wird die zuletzt veröffentlichte verwendet.

Erst nach GPU-Kompilierung entstehen Dateien in einem auftragseigenen `.partial-*`-Ordner. Veröffentlichung erfolgt durch Umbenennen, anschließend ein atomarer Core-Commit. Abbruch und Fehler vor Veröffentlichung bereinigen ausschließlich dieses Staging-Verzeichnis. Windows-Dateisperren erhalten dieselben begrenzten Wiederholungen wie YouTube-Importe. Eine bereits veröffentlichte Datei bleibt auch erhalten, wenn der anschließende Projekt-Commit scheitert oder abgebrochen wird. Keine automatische Cachebereinigung, da andere Sessions fertige Quellen referenzieren können.

Herkunftslink, Autor, Beschreibung, Originalkommentare und ein eventuell gemeldeter Lizenztext bleiben erhalten. Fehlende Lizenzangaben sind ausdrücklich unbekannt. Ein Import erklärt fremden Code nicht zu MIT und verleiht keine Nutzungsrechte. Die mitgelieferten Demo- und Testshader sind weiterhin ausschließlich eigene MIT-Inhalte.

## Nächste Ausbaustufen

Offen sind die Prüfung eines API-Abrufs mit eigenem Schlüssel sowie API-/JSON-Kanalzuordnung, größere und animierte Texturen, Buffer A–D mit Pingpong und geordneter Ausführung, Mausparameter, Mehrfach-Linkwarteschlange und Medienpakete für Nodes.

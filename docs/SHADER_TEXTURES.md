# Lokale Shader-Texturen · 0.14

Der manuelle Shadertoy-Import unterstützt zusätzlich zum Image-/Common-Code bis zu vier statische lokale Bilder auf `iChannel0` bis `iChannel3`. Die Ausgabe läuft weiterhin vollständig über den vorhandenen C#-/OpenGL-Renderer. Keine neuen Pakete, WebViews oder externen Dienste.

## Bedienung

1. **Import link… → Shadertoy…** öffnen und den Herkunftslink im Modus **Manual source · no API key** eingeben. Über **Copy from Chrome…** die Pässe übernehmen oder den GLSL-Code in die Felder **Image** und optional **Common** einfügen.
2. **Textures · iChannel0–3** aufklappen und für die im Code verwendeten Kanäle jeweils eine lokale PNG-, JPEG-, BMP- oder WebP-Datei wählen. Die Kanalnummer bleibt auch bei ausgefülltem Pfad sichtbar. **Clear** entfernt die jeweilige Auswahl.
3. Die Einstellungen an den Originalshader anpassen: **Nearest** eingeschaltet wählt den nächstgelegenen Texel, ausgeschaltet lineare Interpolation. **Repeat** wiederholt das Bild; ausgeschaltet wird der Rand fortgesetzt (Clamp to edge). **Flip Y** spiegelt die vertikale Orientierung. Standard: Linear, Repeat, Flip Y. Namen/Autoren-/Lizenzhinweise können pro Bild ergänzt werden.
4. **Import shader** bereitet die Bilder vor, validiert die Zuordnung und kompiliert den GLSL-Code auf der GPU. Erst danach wird das Paket veröffentlicht und in Bibliothek beziehungsweise Matrix eingefügt. Kein automatischer Start; vorhandene Clips rücken ausschließlich in der gewählten Ebene nach rechts.

Ein im Code benannter Kanal ohne ausgewähltes Bild wird abgewiesen. Die App lädt keine Texturen aus Shadertoy oder anderen URLs nach. Für diese erste Version müssen Texturshader als GLSL vorliegen: API-/JSON-Dokumente mit Kanaleingängen werden weiterhin vollständig abgelehnt. Sie werden nicht teilweise übernommen.

## Bild- und Shadervertrag

- Bis zu vier zweidimensionale statische RGBA8-Texturen. Vorhandenes lokales FFmpeg/ffprobe bereitet die Bilder mit Abbruch und Zeitlimit vor. Die längste Kante wird auf höchstens **512 Pixel** verkleinert; Seitenverhältnis bleibt bis auf Rundung erhalten, kleine Bilder werden nicht vergrößert. Das Originalbild wird nicht verändert.
- `iChannel0` … `iChannel3` sind `sampler2D`. `iChannelResolution[n]` liefert die tatsächlich gespeicherte Breite/Höhe und `1` für die Tiefe; unbelegte Kanäle melden null. `iChannelTime[n]` bleibt `0`, da Bilder keine Wiedergabezeit besitzen.
- Alpha bleibt erhalten. Gespeicherte Pixel sind RGBA mit unvervielfachtem Alpha; der vorhandene Shader-Ausgang übernimmt die Premultiplikation für die Komposition. Die Texturen werden als RGBA8 ohne zusätzliche automatische sRGB-Transformation hochgeladen.
- Nearest/Linear gelten für Verkleinerung und Vergrößerung; es werden keine Mipmaps erzeugt. OpenGL-Grundlage: [Khronos – glTexParameter](https://wikis.khronos.org/opengl/GLAPI/glTexParameter).
- Maximal 128 KiB UTF-8-Shadercode und 7 MiB Paketgröße. Ungültige Dimensionen, Pixelmengen, doppelte Kanäle, unbekannte Formatversionen und unbekannte/doppelte JSON-Felder werden abgewiesen.
- Videos/GIFs als Kanaleingänge, Cubemaps, 3D-Texturen, Audio, Tastatur, Buffer A–D und Feedback sind noch nicht implementiert. Eigene Uniform-/Sampler-Deklarationen sind weiterhin nicht zulässig.

## Portable Datei und bestehende Sessions

Ein texturierter Import erzeugt **`shader.vmshader`**: ein versioniertes JSON-Paket mit GLSL-Code, eingebetteten RGBA-Pixeln, Filter-/Wrap-/Flip-Einstellungen, Shadername, Herkunft, Shader-Attribution und individuellen Bildhinweisen. Zum Abspielen werden die ursprünglichen Bildpfade nicht mehr benötigt. Der Dateiname des Ausgangsbildes bleibt als Hinweis erhalten; das Paket enthält keine nachzuladenden externen Pfade. Die Original-Bilddateien sind nicht im ursprünglichen Kompressionsformat enthalten, sondern als vorbereitete Pixel.

Eine `.vmshader`-Datei kann über **Import media**, Datei-Drop oder die Medienbibliothek auch in andere Sessions importiert werden; Name, Herkunft und Shader-Attribution werden übernommen. **Inspect** erkennt das Paket und zeigt die Kanalanzahl. Für Shader ohne Bilder bleibt das bisherige `.frag`-Cacheformat erhalten. Bestehende Cacheversionen werden weiter gelesen. Session-Schema 6 und Ressourcen-IDs ändern sich nicht; zum Rendern des neuen Dateiformats ist VideoMixer 0.14 erforderlich.

Eine geänderte Bilddatei oder Samplereinstellung erzeugt beim erneuten manuellen Import eine neue Cacheversion. Alte Pakete werden nie überschrieben oder durch Undo gelöscht. **Local copy / API (optional)** verwendet ohne erneute Bildauswahl das zuletzt gültige lokale Paket. Der Cache prüft Hash, Struktur und Code erneut; beschädigte Versionen bleiben unangetastet. Fehlende Originalbilder verhindern die Nutzung einer fertigen Kopie nicht.

Beim Shaderwechsel, Stop, Mute, Entfernen oder Austausch eines Pakets werden nicht mehr aktive Kanaltexturen freigegeben. Thumbnail-Texturen inaktiver Quellen sind nur während ihrer Aufnahme resident. Vorschau und Ausgabe besitzen getrennte GL-Ressourcen; bei acht aktiven Shadern mit je vier maximalen Bildern sind bis zu 32 MiB reine Kanalpixel pro Kontext möglich, zusätzlich zu Treiber-, Renderziel- und CPU-Daten. Paketlesen, erste GPU-Uploads und Kompilierung können Startlatenz verursachen; keine Aussage über hochauflösende Texturleistung oder lange Live-Sessions.

Die regulären Prüfungen nutzen eigene Pixel-/Bildfixtures. Pixeltests bestätigen alle vier Kanäle, Alpha, Filterung, Wrap, Flip, Kanalauflösung/-zeit und nachgeschaltete Clip-Effekte auf beiden GPU-Ausgaben. Der UI-Import, Vorschaubilder, Undo/Redo und das Freigeben inaktiver Texturen sind abgedeckt. Kein Fremdshader wird dafür in die MIT-Demos aufgenommen.

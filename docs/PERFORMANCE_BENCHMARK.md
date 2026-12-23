# Performance-Tests von Fluxelier

## Adaptive Programmvorschau

Die Entlastung greift bei VJ-Kompositionen mit mindestens zwei sichtbaren, aktiven Ebenen. Eine stummgeschaltete oder vollständig heruntergeregelte Ebene zählt dabei nicht mit. Sobald nur noch eine Ebene sichtbar ist, läuft die Vorschau wieder im regulären Takt.

Drei Bildabstände über 25 ms innerhalb einer halben Sekunde an einem sichtbaren lokalen Ausgang lösen die Entlastung aus. Ein Direktfenster misst dazu den Zeichenzeitpunkt jeder neuen Ausgabetextur. Bei den übrigen Ausgabepfaden dient der Fortschritt des Rendercallbacks bzw. der Bildübergabe als Näherung. Die Programmvorschau fordert reguläre Bilder dann mit einem Ziel von 30 FPS an. Drei Sekunden nach der letzten Häufung endet die Drosselung. Nach Schließen oder Minimieren des letzten belasteten Ausgangs wird die nächste reguläre Vorschauanforderung wieder freigegeben. Der Ausgang behält seinen eigenen Takt. Explizite Bildabfragen können sofort einen Rendercallback anfordern. Bei aktiver Spout-Programmausgabe oder virtueller Kamera arbeitet die Vorschau mit ihrem regulären Takt.

Unter Windows mit ANGLE verwendet die mehrlagige Programmvorschau für geeignete Dateivideos bis Full HD den vorhandenen kontextlokalen D3D11-Upload. Ein bereits angelegter Videopuffer bleibt beim Ausblenden der zweiten Ebene nutzbar. Bei fehlender Unterstützung übernimmt OpenGL. Für zwei bis acht geeignete VJ-Videolayer kann derselbe Shader wie am Direktausgang Normalmischung und einfache Farbkorrektur in einem Durchgang berechnen. Die Vorschau nutzt weiterhin ihren eigenen GL-Kontext und die vorhandenen Decoder.

Der Vergleich ergänzt den Prüfstand um eine sichtbare Programmvorschau mit dem Pixelbudget des Hauptfensters. `full` verwendet den bisherigen GL-Upload, die einzelnen Mischdurchgänge und den regulären Vorschautakt. `adaptive` verwendet die Optimierungen des Entwicklungsbuilds. Beide Varianten verwenden dieselben Ausgabeeinstellungen. Gemessen werden die erste Zeichnung jeder neuen Textur je Fenster und die Rendercallbacks der Vorschau.

```powershell
./scripts/Measure-Performance.ps1 -SampleSeconds 15 -TraceHandoffs -CompositionBackend dxgi -IndependentCanvases -IndependentSnapshots -LegacyDxgiTexturePacing -ProgramPreview full
./scripts/Measure-Performance.ps1 -SampleSeconds 15 -TraceHandoffs -CompositionBackend dxgi -IndependentCanvases -IndependentSnapshots -LegacyDxgiTexturePacing -ProgramPreview adaptive
```

Auf Intel Arc 140T liefen vor der Begrenzung auf mehrlagige Kompositionen zwei Paare in umgekehrter Reihenfolge. Jede Zelle enthält die mittlere Zahl neuer Bilder pro Sekunde je Ausgang und die Gesamtzahl der Bildabstände über 25 ms in beiden Fenstern während der 15 Sekunden. Die synthetischen Datei-Videos lieferten 1080p30, jede der beiden unabhängigen Kompositionen hatte 1920 × 1080 Pixel. Gemessen wurde im Prozess beim Zeichnen der neuen Textur.

| Lauf | 1 Layer · Bilder/s / Lücken | 4 Layer · Bilder/s / Lücken | 8 Layer · Bilder/s / Lücken | Bericht |
| --- | ---: | ---: | ---: | --- |
| 1 · bisherige Vorschau | 60,0 / 0 | 58,4 / 34 | 37,2 / 520 | [Messwerte](../artifacts/performance/benchmark-8d7116b54cc945e2ba94ff5f0bd0ee1c/benchmark.json) |
| 2 · optimierte Vorschau | 59,9 / 1 | 59,3 / 22 | 55,9 / 133 | [Messwerte](../artifacts/performance/benchmark-0b5daa34e11a430aa2b5175903a59ae4/benchmark.json) |
| 3 · optimierte Vorschau | 57,2 / 72 | 50,9 / 182 | 11,3 / 189 | [Messwerte](../artifacts/performance/benchmark-4e3d1d537499464f8e5d2c8946847eb8/benchmark.json) |
| 4 · bisherige Vorschau | 59,7 / 9 | 32,8 / 520 | 11,2 / 290 | [Messwerte](../artifacts/performance/benchmark-e6d1e79d5f074dfe8b66c528cccd4eb0/benchmark.json) |

Mit vier und acht Layern sanken die langen Bildabstände in beiden Paaren. Bei einem Layer hatte der bisherige Pfad in beiden Paaren weniger Ausreißer. Während der Gegenprobe liefen weitere Fluxelier-Instanzen auf dem Prüfstand. Der Anteil der parallelen Last an den Unterschieden ist offen. Die Messung erfasst weder den physischen Scanout noch ein Anwenderset.

Der finale Build verwendet für eine einzelne sichtbare Ebene den regulären Vorschautakt. In der Nachmessung blieb die Vorschau mit einem Layer bei 59,8 Rendercallbacks/s. Bei acht Layern führte sie 436 Mischdurchgänge für mehrere Ebenen und 3.156 native Video-Uploads in 15 Sekunden aus. Die Zahl neuer Bilder an den Ausgängen stieg bei acht Layern um rund 36 %. Bei vier Layern lagen die Ausgaberaten dicht beieinander, die optimierte Variante hatte elf zusätzliche lange Bildabstände.

| Abschlussvergleich | 1 Layer · Bilder/s / Lücken | 4 Layer · Bilder/s / Lücken | 8 Layer · Bilder/s / Lücken | Bericht |
| --- | ---: | ---: | ---: | --- |
| Optimierte Vorschau | 59,9 / 2 | 58,4 / 55 | 38,9 / 480 | [Messwerte](../artifacts/performance/benchmark-d6e7febcf4614f3eb32bf2ee6bc21f96/benchmark.json) |
| Bisherige Vorschau | 59,9 / 2 | 58,6 / 44 | 28,6 / 599 | [Messwerte](../artifacts/performance/benchmark-00cf17b8b169436ebbc81da74c274b86/benchmark.json) |

## Presentation

Unter PowerShell 7 auf einem interaktiven Windows-Desktop ausführen:

```powershell
./scripts/Measure-Presentation.ps1 -Executable './artifacts/releases/Fluxelier-0.53.6-win-x64/Fluxelier.exe'
```

Mit `-BaselineExecutable <Exe> -PairCount 3` vergleicht das Skript zwei instrumentierte Builds in drei Laufpaaren. Jedes zweite Paar kehrt die Reihenfolge um. Die Referenzbuilds verwenden dieselbe Messfunktion mit dem Wiedergabepfad der jeweiligen Version. `-Fixture <MP4>` verwendet eine vorhandene Testdatei. Ohne den Parameter generiert FFmpeg 30 Sekunden bewegtes 1080p30-Material. Die Läufe verwenden dieselbe Datei und protokollieren Prüfsummen für Quelle und FFmpeg.

Das Testfenster enthält 1, 4 oder 8 sichtbare Renderflächen. Jede rendert ihren eigenen Feed intern in 1920 × 1080. Alle Flächen teilen sich einen Windows-Prozess, den Steuerthread und die GPU. Nach dem Aufwärmen folgen eine stationäre Messung und je ein simultaner Start aller Feeds mit **Dissolve**, **Soft wipe** und **Push**. Jede Überblendung ist auf 750 ms eingestellt. Beim Start ist die nächste Folie jedes Feeds bereits vorbereitet. Nach Ende der Überblendung lädt Fluxelier automatisch das nächste Bild für jeden Feed vor.

- **Renderabstand** ist die Zeit zwischen zwei abgeschlossenen Rendercallbacks. **Quellbildabstand** ist die Zeit bis ein Callback eine andere Frame-Version oder eine andere Quelle der laufenden beziehungsweise eingehenden Folie zeichnet. Eine sich ändernde Überblendung kann dasselbe Quellbild mehrfach verwenden.
- Der Bericht enthält je Phase und Feed p99, Maximum und die Anzahl der Abstände über 50 ms. Abstände über eine Phasengrenze werden in beiden betroffenen Phasen berücksichtigt. Ein Stillstand am Übergangsende ist dadurch auch beim anschließenden Vorladen sichtbar.
- **Preload** reicht vom Ende der Überblendung bis zum beobachteten ersten Bild aller Folgeclips. Der Bericht misst die MediaPool-Synchronisierung auf dem Steuerthread am Übergangsende separat. Die CPU-Zeit der Rendercallbacks enthält mögliche Treiberwartezeit.
- `longestFadeGap` und `longestPreloadGap` ordnen die längste Renderpause zeitlich dem jeweiligen Phasenbeginn zu. Zeitstempel vor und nach jedem OpenGL-Update erfassen Avalonia-Arbeit außerhalb des Rendercallbacks. `compositionBatchWaitMilliseconds` misst vom letzten protokollierten Update einer Charge bis zur Verarbeitung ihrer Änderungen im Compositor. Die Wartezeit kann sich mit Steuerthread-Ticks überschneiden. Der Bericht erfasst außerdem Uploads, Texturanlage, Shader-Kompilierung, Laufzeitpausen durch den Garbage Collector und die CPU-Zeit der Callbacks. Die Teilzeiten der Uploads und Compileraufrufe werden an Intervallgrenzen anteilig verrechnet. [Avalonia-Komposition und Drosselung](https://github.com/AvaloniaUI/Avalonia/blob/12.1.5/src/Avalonia.Base/Media/MediaContext.Compositor.cs)
- Ab 0.53.6 markiert der Benchmark `Processed` und `Rendered` eines Batches getrennt. So lässt sich sehen, wie viel der Wartezeit auf die Bearbeitung des vorigen Batches fällt. `fadeComposition` und `preloadComposition` berichten die Spitzen je Batch, dessen letzte erfasste Übergabe innerhalb der Phase liegt, sowie die höchste Zahl gemessener Feed-Updates je Batch. [Verarbeitungsphasen in Avalonia](https://github.com/AvaloniaUI/Avalonia/blob/5825bf8c66fba0c11e67c980d8ece6444576bffa/src/Avalonia.Base/Rendering/Composition/Server/ServerCompositor.cs)
- `preloadDecoders` enthält je Feed die Zeiten ab dem Blendende für den Beendigungsaufruf am alten Decoder, Anforderung und Workerstart des neuen Decoders, Beginn und Rückkehr von `Process.Start` und die Veröffentlichung des ersten Bildes.
- `longestSteadySourceGap`, `longestFadeSourceGap` und `longestPreloadSourceGap` prüfen den größten Quellbildabstand jeder Phase anhand der Decoder- und Frame-Identität. Der Bericht enthält die wiederholten Rendercallbacks, die im Intervall veröffentlichten Bilder sowie Wartezeit, Pipe-Lesezeit und Veröffentlichung des ersten neu verfügbaren Bildes. Bei einem Folienwechsel kann dessen erstes Bild schon vor dem Intervall vorbereitet gewesen sein. Die Messung verwendet je Decoder einen begrenzten, nur im Benchmark aktiven Zeitstempelpuffer.
- Die Prüfung verlangt pro Feed einen aktiven Decoder, höchstens einen zusätzlichen Decoder und eine aktive Full-HD-Fläche. Alle Zeitwerte beziehen sich auf den Render- und Medienpfad im lokalen Testprozess.

Detailberichte je Lauf, Zusammenfassung als CSV und Fixture-Manifest liegen in `artifacts/performance/presentation-*/`.

Ab 0.53.1 beendet Presentation auslaufende FFmpeg-Decoder im Hintergrund. Bis einschließlich 0.53.4 warten neue Prozesse auf den Abschluss aller auslaufenden Decoder. Beim Schließen werden die ausstehenden Arbeiten beendet. Wischblende und Einschieben verwenden für einfache Datei-Medien denselben direkten Pfad wie die Überblendung. Die allgemeine Presentation-Komposition speichert die ausgehende und eingehende Mischung in vorhandenen Renderzielen.

Ab 0.53.2 kompiliert der Renderkontext den benötigten Übergang und lädt das erste Bild einer auf der CPU vorbereiteten Folie gestaffelt vor. Je Medienpool wird frühestens nach etwa 17 ms der nächste Vorbereitungsschritt ausgeführt. Der Start bleibt an die Decoderbereitschaft gebunden. Eine passende vorbereitete Textur wird beim Start übernommen. Bei Normalmischung ohne Clip- oder Ebeneneffekte zeichnet ein Shader die drei Varianten direkt aus den beiden Quelltexturen. Weitere Kombinationen nutzen die vorhandenen Kompositionspfade.

Ab 0.53.3 übernimmt unter Windows je gestarteter Video- oder GIF-Decoder in Presentation ein eigener Thread den FFmpeg-Pipe-Read und die Taktung. Ein vorbereiteter Decoder hält sein erstes Bild und wartet dort auf den Start. Beim Abbruch weckt das Abbruchsignal den wartenden Thread, und das Beenden des FFmpeg-Prozesses löst einen laufenden Pipe-Read. Bildformat, Decoderplätze und Framepuffer folgen dem vorhandenen Medienpfad.

Ab 0.53.4 verwendet der direkte Presentation-Medienpfad unter Windows eine kontextlokale D3D11-Textur, wenn ANGLE die native Textur einbinden kann. Der Upload aktualisiert sie über den Immediate Context von ANGLE. Decoderauflösung, Pixelrepräsentation, Kompositionsgröße und Bildtaktung bleiben gleich. Bei nicht verfügbarem Interop übernimmt der OpenGL-Upload. Der Bericht zählt ausgeführte direkte Uploads je Laststufe. [Direct3D 11 UpdateSubresource](https://learn.microsoft.com/en-us/windows/win32/api/d3d11/nf-d3d11-id3d11devicecontext-updatesubresource)

### GPU-Speicher und Texturlebensdauer

Der vorhandene 0.53.6-Lauf mit acht separaten Node-Prozessen auf derselben Intel-Arc-GPU dauerte 8:29 min. Die Summe der prozessbezogenen Windows-Zähler für gemeinsam genutzten GPU-Speicher stieg von 1,04 GiB beim Start auf 2,52 GiB beim letzten Messpunkt nach 8:00 min. Jeder Node verzeichnete einen Anstieg von 174–202 MiB. Die Messung ordnet die Belegung Prozessen zu. Die Anteile einzelner Cliptexturen, Avalonia-Ausgabeflächen und Treiberzuweisungen bleiben offen. [GPU-Messdaten](../artifacts/performance/presentation-soak-6bb68511f12d4bc4afd9bdf10eeb88f8/gpu-memory.csv) · [Windows-GPU-Speicherzähler](https://devblogs.microsoft.com/directx/gpus-in-the-task-manager/)

0.53.6 gab die auslaufende Textur nach der Überblendung frei und legte beim Vorladen des Folgeclips eine neue Textur an. Direct3D 11 kann die Freigabe von GPU-Ressourcen aufschieben. Ab 0.53.7 behält die Renderfläche höchstens eine ausgediente lokale D3D11-Textur derselben Playlist für den nächsten vollständigen Upload mit passenden Abmessungen. Beim Stopp, Zeilen- oder Kontextwechsel räumt sie die Reserve auf. Beim Wechsel der sichtbaren Zeile gibt sie auch die Medien- und Übergangstexturen der bisherigen Zeile frei. Die Auswirkung auf die GPU-Speicherwerte des Acht-Feed-Laufs bleibt offen. [Direct3D 11 und verzögerte Freigabe](https://learn.microsoft.com/en-us/windows/win32/api/d3d11/nf-d3d11-id3d11devicecontext-flush)

### Avalonia-Ausgabetexturen

Die Avalonia-Ausgabefläche und ihre Swapchain gehören zum Control und verwenden die physischen Fensterpixel. Ein Clipwechsel im selben Fenster wechselt nur den Inhalt. Auf dem OpenGL-Pfad kopiert Skia die übergebene Textur in einen Snapshot. Die Ausgabefläche gibt ihren vorigen Snapshot beim Ersetzen frei. Die Swapchain legt einen Exportpuffer an, wenn weniger als zwei passende Bilder zur Wiederverwendung bereit sind. Bei Rückstau kann sie deshalb wachsen. Gleich große Reservepuffer verbleiben bis zum Abbau der Swapchain. [OpenGL-Control](https://github.com/AvaloniaUI/Avalonia/blob/5825bf8c66fba0c11e67c980d8ece6444576bffa/src/Avalonia.OpenGL/Controls/OpenGlControlBase.cs) · [Swapchain](https://github.com/AvaloniaUI/Avalonia/blob/5825bf8c66fba0c11e67c980d8ece6444576bffa/src/Avalonia.Base/Rendering/SwapchainBase.cs) · [Snapshot-Lebensdauer](https://github.com/AvaloniaUI/Avalonia/blob/5825bf8c66fba0c11e67c980d8ece6444576bffa/src/Avalonia.Base/Rendering/Composition/Server/ServerCompositionDrawingSurface.cs)

Avalonias normale Drosselung gibt den nächsten Stapel bei `Processed` frei, bevor die Serveraufträge zur Texturübernahme laufen. Ab 0.53.8 gibt Fluxelier die nächste reguläre Übergabe derselben Windows-ANGLE-Fläche erst nach `Rendered` frei. Bereite Flächen können weiter rendern. Gezielte Bildabfragen können ihren GL-Callback direkt anfordern. Das Signal markiert das Ende des Avalonia-Renderdurchlaufs auf dem Renderthread. GPU-Speicher, Bildabstände und Scanout lassen sich daraus nicht ableiten. [Batch-Signale und Serveraufträge](https://github.com/AvaloniaUI/Avalonia/blob/5825bf8c66fba0c11e67c980d8ece6444576bffa/src/Avalonia.Base/Rendering/Composition/Server/ServerCompositor.cs)

### Vergleich 0.53.5 mit 0.53.6

Die zuvor gemessenen 64,6 ms lagen zwischen der letzten GL-Flächenübergabe und Avalonia `Processed`. Mit getrennter Erfassung von `Rendered` zeigte eine 134,5-ms-Renderlücke am Blendende 110,3 ms Batch-Wartezeit. 94,5 ms davon überlappten die Bearbeitung des vorigen Batches. Ein zusätzlicher Messpunkt nach den Flächenübergaben erfasste während einer 60,0-ms-Renderlücke beim Vorladen 36,9 ms Compositor-Arbeit, darunter 32,0 ms vor dem Zeichnen des Fensters. In dieser Phase übernimmt Avalonia die GL-Flächen und kopiert die Bilder in eigene Texturen. [Batch-Wartezeit](../artifacts/performance/presentation-23f8a1a796614bf293b33092c1638d6b/candidate.json) · [Detailmessung der Flächenübergabe](../artifacts/performance/presentation-a4681cbc4ff24640a1debf693303d6d9/candidate.json) · [Texturkopie in Avalonia](https://github.com/AvaloniaUI/Avalonia/blob/5825bf8c66fba0c11e67c980d8ece6444576bffa/src/Skia/Avalonia.Skia/Gpu/OpenGl/GlSkiaExternalObjectsFeature.cs)

0.53.6 verteilt reguläre Presentation-Updates unter Windows-ANGLE auf bis zu vier Flächen je Animationstakt. Eine Fläche kann höchstens einen normalen Auftrag vormerken. Fenster- und Kontextabbau entfernen den Auftrag. Abfragen eines bestimmten Ausgabebilds können direkt einen GL-Callback anfordern. Fluxelier bevorzugt den DXGI-Swapchain-Modus von Avalonia, dessen Takt über DXGI auf die Bildwiederholung wartet. Avalonia kann bei der Initialisierung auf WinUI, DirectComposition oder die Windows-Redirection-Surface zurückfallen. [DXGI-Takt in Avalonia](https://github.com/AvaloniaUI/Avalonia/blob/5825bf8c66fba0c11e67c980d8ece6444576bffa/src/Windows/Avalonia.Win32/DirectX/DxgiConnection.cs) · [WinUI-Takt in Avalonia](https://github.com/AvaloniaUI/Avalonia/blob/5825bf8c66fba0c11e67c980d8ece6444576bffa/src/Windows/Avalonia.Win32/WinRT/Composition/WinUiCompositorConnection.cs)

Drei Laufpaare auf Intel Arc über ANGLE/D3D11 verwenden dieselbe erzeugte 1080p30-Datei. Die Tabelle zeigt je Zelle die Spanne der drei Laufmaxima in Millisekunden. Jeder Pfeil vergleicht die instrumentierte 0.53.5 mit 0.53.6. Die Berichte erfassten in der Referenz `DwmRenderTimerLoop` und im neuen Build `DxgiRenderTimerLoop`.

| Feeds | Vorladen Render | Vorladen Quellbild | Überblenden Render | Überblenden Quellbild |
| ---: | ---: | ---: | ---: | ---: |
| 1 | 20,6–20,8 → 20,4–21,0 | 49,6–50,0 → 49,9–50,1 | 18,3–18,8 → 17,8–19,1 | 49,9–50,4 → 50,0–50,7 |
| 4 | 24,1–32,1 → 25,2–27,5 | 55,5–67,9 → 52,1–64,7 | 21,8–26,8 → 22,1–23,5 | 53,5–67,9 → 53,0–66,7 |
| 8 | 51,2–79,8 → 53,3–81,0 | 70,2–90,9 → 84,0–109,4 | 74,4–251,9 → 73,9–102,8 | 126,6–251,9 → 97,9–136,2 |

Beim Vorladen mit acht Feeds fiel die maximale Zahl der Flächenübergaben pro Batch von acht auf vier. Die längste Wartezeit eines einzelnen Batches mit letzter Übergabe innerhalb der Vorladephase sank von 45,0 auf 29,6 ms. Seine längste Bearbeitungsphase nach der Annahme sank von 60,3 auf 36,6 ms. Die 81,0-ms-Renderlücke des dritten optimierten Laufs überlappt 51,6 ms Batch-Wartezeit, davon 29,4 ms während der Bearbeitung des vorherigen Batches. Die Vorlade-Rendermaxima je Paar waren 75,0 → 68,0 ms, 79,8 → 53,3 ms und 51,2 → 81,0 ms. [Messübersicht der Release-Fassung](../artifacts/performance/presentation-8cd450e995a94c14b4641e3b84ec5bc8/summary.csv) · [Detailbericht der 81-ms-Lücke](../artifacts/performance/presentation-8cd450e995a94c14b4641e3b84ec5bc8/candidate-3.json)

In der stationären Phase liefen acht Feeds mit rund 30 Rendercallbacks je Sekunde und Fläche gegenüber 53–60 in der Referenz. Bei 1 und 4 Feeds lagen die Raten um 60. Bei acht Feeds waren alle Folgeclips in 0,61–0,72 s bereit gegenüber 0,65–0,82 s in der Referenz. Sechs reguläre Updates pro Takt ergaben im Probelauf rund 45 Rendercallbacks je Sekunde und Fläche. Im separaten Vergleich dieser Variante lag ihre höchste Vorlade-Renderpause bei 130,8 ms mit 104,5 ms Batch-Wartezeit. Für 0.53.6 ist die kürzere gemessene Vorladespitze ausschlaggebend. [Sechsergruppe im Probelauf](../artifacts/performance/presentation-b7ead6ce703a46a99d44c3ab07ab30a2/candidate.json) · [Vergleich mit Sechsergruppen](../artifacts/performance/presentation-c0fc49f4b174488ab26564b8837af444/summary.csv)

### Vergleich 0.53.4 mit 0.53.5

In der instrumentierten Referenz begannen bei acht Feeds alle acht FFmpeg-Startaufrufe innerhalb von rund einer Millisekunde nach der Freigabe des letzten alten Decoders. Die folgenden ersten Bilder und laufenden Uploads trafen in derselben Phase aufeinander. In einer 85,4-ms-Renderpause entfielen 64,9 ms auf Uploads mit Vorbereitung, darunter 7,3 ms für die Texturanlage. Der Steuerthread belegte 0,02 ms. Ein separater Abstand von 230,9 ms über das Blendende enthielt 195,2 ms Batch-Wartezeit und endete vor dem ersten neuen FFmpeg-Start. [Vorladespitze](../artifacts/performance/presentation-5b24235e028b46eca3d926a1cd652a32/candidate.json) · [Pause am Blendende](../artifacts/performance/presentation-202749eb3f40401bb0da2e3e154ddb0e/candidate.json)

0.53.5 gibt Vorbereitungen frühestens im Abstand von 40 ms frei, sobald der alte Decoder des jeweiligen Feeds beendet ist. Auslaufende Decoder pausieren bei der Freigabe ihres Slots. Unter Windows liest ein dedizierter Worker die blockierende FFmpeg-Fehlerpipe der Presentation-Video- und GIF-Decoder, damit der Threadpool die Beendigungsaufträge abarbeiten kann. Die Vorbereitung nach einem Set-Wechsel wartet weiterhin auf die Decoder des vorherigen Sets. [Windows-Pipes in .NET](https://github.com/dotnet/runtime/blob/v10.0.0/src/libraries/System.Diagnostics.Process/src/System/Diagnostics/Process.Windows.cs#L743-L750)

Drei Laufpaare auf Intel Arc über ANGLE/D3D11 verwenden dieselbe erzeugte Full-HD-Datei mit 30 fps. Die Tabelle zeigt jeweils die Spanne der drei Laufmaxima über alle Feeds und Übergangsarten in Millisekunden. Jeder Pfeil vergleicht die instrumentierte 0.53.4 mit 0.53.5.

| Feeds | Vorladen Render | Vorladen Quellbild | Überblenden Render | Überblenden Quellbild |
| ---: | ---: | ---: | ---: | ---: |
| 1 | 20,9–23,4 → 20,6–21,8 | 48,6–50,2 → 49,7–50,5 | 18,7–23,4 → 18,2–20,1 | 50,5–51,8 → 50,3–51,4 |
| 4 | 26,9–44,4 → 25,2–35,6 | 56,2–62,8 → 54,8–66,8 | 23,1–39,7 → 34,1–40,4 | 51,7–71,7 → 53,1–55,8 |
| 8 | 50,6–139,5 → 49,2–106,6 | 85,7–141,1 → 86,6–144,1 | 76,4–199,5 → 69,4–131,8 | 121,7–238,7 → 99,0–131,8 |

Die längsten Vorlade-Renderabstände der drei Acht-Feed-Paare lagen bei 139,5 → 49,2 ms, 50,6 → 106,6 ms und 80,6 → 69,4 ms. Die 139,5-ms-Lücke überlappt das Blendende. Nach einer Wischblende traten in der Referenz 110,5 ms mit 85,3 ms Batch-Wartezeit und in 0.53.5 106,6 ms mit 64,6 ms Batch-Wartezeit vollständig im Vorladefenster auf. Vier Bilder wurden während der zugehörigen 144,1-ms-Quellbildlücke in 0.53.5 veröffentlicht. Der Anteil der Vorlade-Renderabstände über 50 ms lag bei 119 von 2.024 bzw. 101 von 2.008. [Messübersicht](../artifacts/performance/presentation-5f3b4da8b3d048a6b99d0ff6c8f8b6c0/summary.csv) · [Verbliebene Vorladespitze](../artifacts/performance/presentation-5f3b4da8b3d048a6b99d0ff6c8f8b6c0/candidate-2.json)

Bei acht Feeds begann der letzte Beendigungsaufruf je Testzyklus spätestens nach 249 ms in der Referenz und 19 ms in 0.53.5. Die nativen Startaufrufe verteilten sich pro Zyklus über 358–526 ms gegenüber rund 1–2 ms zuvor. Alle acht Folgeclips waren in 0,60–0,89 s bzw. 0,62–0,86 s bereit. Bei vier Feeds verschob sich der Zeitraum von 0,24–0,44 s auf 0,34–0,39 s. Die Bereitschaft dauerte dort in zwei Laufpaaren länger. [Referenzdetails](../artifacts/performance/presentation-5f3b4da8b3d048a6b99d0ff6c8f8b6c0/baseline-2.json) · [Details zu 0.53.5](../artifacts/performance/presentation-5f3b4da8b3d048a6b99d0ff6c8f8b6c0/candidate-3.json)

### Vergleich 0.53.3 mit 0.53.4

In der früheren 213-ms-Pause mit acht Feeds entfielen 51 ms auf die acht Rendercallbacks und davon 49 ms auf Uploads. Die erweiterte Messung ordnet den Abschnitt nach den Callbacks genauer zu. In einer 136-ms-Pause wartete Avalonia rund 100 ms auf die Verarbeitung des vorherigen Kompositionsbatches. In einer zweiten 135-ms-Pause waren es 96 ms. Der Steuerthread lief während beider Pausen weiter, und der Decoder veröffentlichte in beiden Fällen vier neue Bilder für den betroffenen Feed. [Früherer Vergleich](../artifacts/performance/presentation-baba95a191b643f8abda101bfec1c1a2/candidate-2.json) · [Messung der Kompositionsbatches](../artifacts/performance/presentation-df113dbafda64b3f810a4db789c5cdb2/candidate.json)

Drei neue Laufpaare mit derselben Full-HD-Prüfdatei bei 30 fps auf Intel Arc über ANGLE/D3D11. Jede Zelle zeigt die größte beobachtete Lücke über alle Feeds und die drei 750-ms-Überblendungen im jeweiligen Lauf. Die Werte sind in Millisekunden und vergleichen 0.53.3 mit 0.53.4.

| Feeds | Render, Paar 1 / 2 / 3 | Quellbild, Paar 1 / 2 / 3 |
| ---: | --- | --- |
| 1 | 18,6 → 18,8 / 20,1 → 22,1 / 20,1 → 19,9 | 50,4 → 50,0 / 49,9 → 55,0 / 50,0 → 52,6 |
| 4 | 22,7 → 31,4 / 24,5 → 36,8 / 36,1 → 25,6 | 67,6 → 52,5 / 52,7 → 55,7 / 53,3 → 54,3 |
| 8 | 67,5 → 67,2 / 74,9 → 71,0 / 80,3 → 72,5 | 100,6 → 94,4 / 101,3 → 93,8 / 84,8 → 105,9 |

Mit acht Feeds wurden im getesteten Abschnitt pro optimiertem Lauf 2.664 bis 2.803 direkte Uploads ausgeführt. Der größte erfasste Batch-Warteanteil in den Blendspitzen lag für die drei Paare bei 24,9 → 18,2 ms, 37,6 → 39,8 ms und 41,8 → 30,6 ms. Die 213-ms-Spitze trat in den neuen Laufpaaren auch in der Referenz nicht erneut auf. Beim anschließenden Vorladen gab es im zweiten optimierten Lauf einen 109-ms-Renderabstand und einen 112-ms-Quellbildabstand. Die Ergebnisse zeigen die Zeit zwischen Software-Callbacks im lokalen Testfenster. [Messübersicht und Vorladezeiten](../artifacts/performance/presentation-e1335ddf0c7f4de1b5cb480f26a355f3/summary.csv)

### Vergleich 0.53.2 mit 0.53.3

In der 243-ms-Quellbildlücke des zweiten Referenzlaufs mit acht Feeds zeichnete ein Feed 13-mal dieselbe Frame-Version. Sein längster Renderabstand in diesem Intervall betrug 29 ms. Die Decoder-Taktung wartete 212 ms bis zum Beginn des nächsten Pipe-Reads. Der Read dauerte 9 ms und umfasste 254 Teil-Lesevorgänge. Windows verwendet für den umgeleiteten FFmpeg-Stdout in .NET eine synchrone Pipe. Die bisherige asynchrone Leseweise und die Taktfortsetzung nutzten bei gleichzeitig laufenden Decodern denselben Threadpool. [Referenzbericht](../artifacts/performance/presentation-baba95a191b643f8abda101bfec1c1a2/baseline-2.json) · [.NET-Implementierung der Prozess-Pipes](https://github.com/dotnet/runtime/blob/v10.0.0/src/libraries/System.Diagnostics.Process/src/System/Diagnostics/Process.Windows.cs#L743-L750)

Zwei Laufpaare mit derselben 1080p30-Prüfdatei auf Intel Arc über ANGLE/D3D11. Die Spalten zeigen je Lauf die größten Abstände über alle Feeds und alle drei gleichzeitigen Überblendungen in Millisekunden. Jeder Pfeil vergleicht die instrumentierte 0.53.2 mit 0.53.3.

| Feeds | Quellbild, Paar 1 | Quellbild, Paar 2 | Render, Paar 1 | Render, Paar 2 |
| ---: | ---: | ---: | ---: | ---: |
| 1 | 51,5 → 51,0 | 50,5 → 51,8 | 28,5 → 20,0 | 18,5 → 21,6 |
| 4 | 63,9 → 63,9 | 71,1 → 64,8 | 45,7 → 52,1 | 54,6 → 24,5 |
| 8 | 477,2 → 187,2 | 243,2 → 213,4 | 439,9 → 54,0 | 89,8 → 213,4 |

Mit acht Feeds sanken die längsten Quellbildabstände in stationärer Wiedergabe von 134 auf 68 ms und von 109 auf 65 ms. Die längsten Renderabstände dort sanken von 99 auf 40 ms und von 59 auf 40 ms. Beim anschließenden Vorladen sanken die Quellbildabstände von 378 auf 187 ms und von 243 auf 135 ms. Die Renderabstände lagen dort bei 156 → 155 ms und 96 → 123 ms. In der größten Quellbildlücke beider optimierten Läufe wartete der Decoder vor dem Lesen jeweils 36 bzw. 24 ms. Die verbleibenden Spitzen fielen mit Renderpausen zusammen. Während der 213-ms-Renderpause veröffentlichte der Decoder sieben neue Bilder. [Messübersicht mit allen vier Läufen](../artifacts/performance/presentation-baba95a191b643f8abda101bfec1c1a2/summary.csv) · [Detailbericht der 213-ms-Pause](../artifacts/performance/presentation-baba95a191b643f8abda101bfec1c1a2/candidate-2.json)

### Vergleich 0.53.1 mit 0.53.2

Der 224-ms-Abstand im ersten Referenzlauf mit acht Feeds begann unmittelbar vor dem Übergang. In den acht Rendercallbacks dieser Lücke entfielen rund 85 ms auf Shader-Kompilierung und weitere 85 ms auf Uploads samt Vorbereitung. Davon waren rund 30 ms in Aufrufen zur Texturanlage. Der Steuerthread beanspruchte rund 1,6 ms. Beim größten Referenzausreißer von 441 ms entfielen rund 188 ms auf aufgezeichnete Rendercallbacks. In den jeweils längsten Lücken der optimierten Läufe waren alle Shader und Texturen bereits angelegt.

| Feeds | Längste Renderpause in Messpaar 1, ms | Längste Renderpause in Messpaar 2, ms |
| ---: | ---: | ---: |
| 1 | 27,4 → 19,5 | 25,3 → 19,2 |
| 4 | 67,3 → 48,1 | 70,0 → 46,6 |
| 8 | 224,4 → 92,9 | 440,9 → 144,6 |

Die Pfeile vergleichen 0.53.1 mit 0.53.2. Beide Paare liefen auf derselben Intel-Arc-GPU mit demselben 1080p30-Fixture. Der längste Renderabstand in der anschließenden Vorladephase mit acht Feeds betrug in der Referenz 87 bzw. 190 ms und in der optimierten Version 66 bzw. 151 ms. Bei acht Feeds erreichten die Abstände zwischen neuen Quellbildern im optimierten Lauf weiterhin bis zu 284 ms.

[Messübersicht mit allen vier Läufen](../artifacts/performance/presentation-54f780670d3d4176aba5294e21ab5f18/summary.csv) · [Aufschlüsselung der 224-ms-Lücke](../artifacts/performance/presentation-54f780670d3d4176aba5294e21ab5f18/baseline-1.json)

### Vergleich 0.53.0 mit 0.53.1

Zwei Laufpaare auf Intel Arc mit ANGLE/D3D11. Die Tabelle zeigt den jeweils längsten Abstand in Millisekunden über alle Ausgaben, beide Läufe und die drei Übergangsarten.

| Feeds | Renderabstand beim Vorladen | Renderabstand beim Überblenden | Quellbildabstand beim Vorladen | Quellbildabstand beim Überblenden |
| ---: | ---: | ---: | ---: | ---: |
| 1 | 52,8 → 18,5 | 52,8 → 26,1 | 68,4 → 50,9 | 68,4 → 51,0 |
| 4 | 171,9 → 40,0 | 171,9 → 64,7 | 171,9 → 53,2 | 171,9 → 78,0 |
| 8 | 448,2 → 86,8 | 448,2 → 249,8 | 448,2 → 216,5 | 448,2 → 285,5 |

Bei acht Feeds sank der Zeitbedarf der MediaPool-Synchronisierung am Übergangsende von 327–358 ms auf 0,05–0,16 ms. Alle acht Folgeclips waren innerhalb von 0,51–0,67 s bereit, gegenüber 0,72–1,04 s zuvor. Wischblende und Einschieben belegten zuvor in dieser Laststufe jeweils drei zusätzliche Full-HD-Ziele pro Fläche. Die optimierte Fassung nutzt dafür die vorhandenen Ziele. Im Acht-Feed-Test bleiben die längsten Pausen bei gleichzeitigen Übergängen sichtbar.

[Messübersicht mit allen vier Läufen](../artifacts/performance/presentation-8e0daa0780974e8ab69919a1e308d3b8/summary.csv)

## VJ mit zwei lokalen Ausgaben

Im Projektverzeichnis unter PowerShell 7 auf einem interaktiven Windows-Desktop ausführen. Das Skript verwendet das vorhandene FFmpeg aus `VIDEOMIXER_FFMPEG`, `tools/ffmpeg/bin` oder `PATH`.

```powershell
./scripts/Measure-Performance.ps1 -Executable './artifacts/releases/Fluxelier-0.52.3-win-x64/Fluxelier.exe'
```

Ohne `-Executable` verwendet das Skript die Release-Buildausgabe der Solution. `-SampleSeconds` stellt die Dauer der stationären Messung je Fall ein (3–60 Sekunden, Standard 8). Der Skriptlauf erzeugt eine eigene 1080p30-Testquelle aus 360 bewegten Frames und speichert pro Lauf einen Bericht und ein Fixture-Manifest mit FFmpeg-Version, Optionen und Prüfsummen unter `artifacts/performance/`.

`-ForceLocalUploads` simuliert fehlende Unterstützung für Texturfreigabe. Der Vergleich verwendet dieselbe App, Testdatei und zwei Ausgänge. Der Bericht prüft in diesem Modus, dass die Ausgabe lokale Uploads ausführt und keine gemeinsam genutzte Textur liest.

## Lastszenario

Fluxelier rendert nacheinander 1, 4 und 8 aktive Videoebenen mit je einem eigenen Decoder, einer Saturation-Stufe und 85 % Ebenendeckkraft. Zwei sichtbare gemappte Ausgabefenster verwenden getrennte GL-Kontexte, denselben Medienpool und je eine Full-HD-Komposition. Die Fenster öffnen ohne Aktivierung. Der Test startet nach den ersten vollständigen Rendercallbacks mit zwei Sekunden Aufwärmzeit. Anschließend misst er die stationäre Wiedergabe, prüft ein Renderbild je Ausgang und führt auf der obersten aktiven Ebene eine 750-ms-Überblendung aus. Der Benchmark verwendet einen eigenen Prozess und ein eigenes Profil. Für vergleichbare Läufe dieselbe Anzeigeanordnung, Auflösung, Skalierung, Laufzeit und Fixture-Prüfsumme verwenden.

## Messwerte lesen

- **Rendercallbacks pro Sekunde und CPU p50/p95/p99** beschreiben abgeschlossene Anwendungs-Callbacks einschließlich Uploads und möglicher Treiberwartezeit. **Within 17 ms** zeigt, welcher Anteil der Callback-Abstände höchstens 17 ms beträgt. Das Intervall-p99 und Abstände über 50 ms zeigen auffällige Callback-Abstände.
- **Cadence** enthält die Intervall-p95-Zeit, den längsten Abstand, Abstände über 25 ms und die längste zusammenhängende Zeit ohne einen solchen Abstand. Für den längsten Abstand erfasst der Bericht außerdem die Zeit vor dem nächsten Callback sowie dessen CPU- und Upload-Zeit. Er zählt auch aufgeschobene Quelltextur-Abtastungen und das Alter der dabei weiterverwendeten Textur seit ihrem letzten Upload.
- **First all** misst vom gemeinsamen Spaltenstart bis zum ersten erfolgreichen Callback, der einen Frame jeder aktiven Ebene abgetastet hat. Der Bericht enthält separat den Zeitpunkt des ersten verfügbaren Decoderframes.
- **Version gaps** zählt übersprungene, veröffentlichte Quellframe-Versionen innerhalb derselben Decoderinstanz. **Repeat samples** zählt erneute Abtastungen derselben Version über alle aktiven Ebenen. Diese Wiederholungen können aus unterschiedlichen Render- und Decoderraten entstehen.
- **Transition** misst die Zeit vom Einzelclipstart bis zum beobachteten Ende der Überblendung. Der Bericht erfasst den ersten Decoderframe, den Blendstart auf dem Control-Owner, die Zeit bis zur Freigabe der Übergangsphase und die Verzögerung bis zur Beobachtung durch den Benchmark separat. Die Übergangsphase liegt außerhalb der stationären Callback-Stichprobe.
- **Texture sharing** zählt Ausgabekontexte, Transfers per Uploadpuffer sowie direkte und lokale Transfers. Die Abhängigkeitszähler erfassen Zugriffe auf Texturen anderer Ausgaben, eingereihte GPU-Waits und bereits abgeschlossene Abhängigkeiten. Die Zähler decken den gesamten Testfall ab. Die Upload-Bytes und Callback-Zeiten in `outputs` beziehen sich auf das stationäre Messfenster.
- **Texture visibility** prüft bei lokalen Uploads vor dem Start der Wiedergabe, ob der zweite GL-Kontext die Bytes einer kleinen, im ersten Kontext erzeugten Textur über denselben Textur-Namen lesen kann. Die einmalige Diagnose wartet auf die GPU und gibt ihr Prüfobjekt vor der Messung frei. Der Pfad mit Direct3D-Freigabe überspringt diese Diagnose.
- **Upload** zählt tatsächliche Texturtransfers und übergebene Bytes. Upload-CPU-Zeiten enthalten Wartezeit auf die Framesperre und den Treiber. `Upload CPU p99` zeigt die Spitzen pro Callback. `Native CPU p95` erfasst im Entwicklungsbuild den Anteil für Texturanlage, Treiberaufrufe und den Kopiervorgang in den Uploadpuffer. Die übrige Komposition und Ausgabe werden separat erfasst. `decoderWindow` zählt veröffentlichte Quellframes im stationären Messfenster.

Der Bericht erfasst die Ausgabe-Renderflächen ohne normalen Program-Monitor, Windows-Scanout oder physische Displaylatenz. Die Zahlen sind Vergleichswerte des getesteten Systems mit synthetischem Material. Die Erfolgsprüfung verlangt die vorgesehenen Decoder und zwei funktionsfähige Ausgaben je Laststufe.

### Vergleich mit dem Release 0.71.0

Je zwei Messungen in umgekehrter Reihenfolge auf Intel Arc 140T mit ANGLE/D3D11, derselben synthetischen 1080p30-Datei und zwei Fenstern zu 640 × 360 Pixeln. Jede Laststufe lief nach dem Aufwärmen acht Sekunden. Die Spannen umfassen beide Fenster und Wiederholungen.

| Videoebenen | Release 0.71.0, Callbacks/s | Entwicklungsbuild, Callbacks/s |
|---:|---:|---:|
| 1 | 59,9–60,1 | 59,1–60,0 |
| 4 | 55,0–57,6 | 49,0–60,0 |
| 8 | 31,9–54,4 | 46,4–58,1 |

Mit acht Ebenen sank die CPU-Kompositionszeit von Ausgabe 1 ohne Uploads im p95 von 1,56–1,73 ms auf 0,38–0,70 ms. Unter höherer Last schwankt die Callback-Rate zwischen den Durchläufen. Der Entwicklungsbuild erreichte bei vier Ebenen einmal durchschnittlich 60 Callbacks/s. Bei acht Ebenen blieben beide Läufe unter 60. [Release, Lauf 1](../artifacts/performance/benchmark-c3d1ea7d464145fc866102f5e59fa971/benchmark.json) · [Entwicklungsbuild, Lauf 1](../artifacts/performance/benchmark-8a63a0fd159a42f3976981b48fa3af2f/benchmark.json) · [Entwicklungsbuild, Lauf 2](../artifacts/performance/benchmark-1fd32c5fdcff4806baa0a79cfd091536/benchmark.json) · [Release, Lauf 2](../artifacts/performance/benchmark-018b7f30314440b38d9873f3bec47545/benchmark.json)

### Uploadvergleich mit acht Videoebenen und zwei Ausgaben

Zwei Laufpaare mit wechselnder Reihenfolge vergleichen denselben Entwicklungsstand vor und nach der Upload-Optimierung. Die Messfenster waren jeweils acht Sekunden lang. Beide Ausgaben komponierten in Full HD. Die 640 × 360 Pixel großen Fenster liefen auf Intel Arc 140T mit ANGLE/D3D11 und derselben synthetischen 1080p30-Datei.

| Messwert | Vorher | Mit Uploadpuffern |
|---|---:|---:|
| Rendercallbacks/s je Ausgabe | 52,0–53,0 | 57,4–59,4 |
| Callback-Abstand p99 über beide Ausgaben | 47,2–56,2 ms | 36,1–43,4 ms |
| Upload-CPU je Callback p95, Ausgabe 1 | 11,50–12,00 ms | 6,13–7,31 ms |
| Upload-CPU je Callback p95, Ausgabe 2 | 4,28–7,68 ms | 3,32–3,53 ms |

Über 99 % der gemeinsamen Uploads nutzten die Uploadpuffer. Die eingereihten GPU-Waits sanken über den gesamten Acht-Ebenen-Fall je Lauf von 1.131 bzw. 1.151 auf 670 bzw. 807. Im schnelleren Lauf lagen beide Ausgaben im Mittel bei 59,4 Callbacks/s und hatten keinen Callback-Abstand über 50 ms. Das Ziel von durchgehend 60 blieb offen. [Referenz, Lauf 1](../artifacts/performance/benchmark-1c86c60a845447f587bd0efe00016f13/benchmark.json) · [Uploadpuffer, Lauf 1](../artifacts/performance/benchmark-1a3db320d6a14f909786a95fb6754d51/benchmark.json) · [Referenz, Lauf 2](../artifacts/performance/benchmark-339e76304f7c4aa493eb0d4bd1bde06b/benchmark.json) · [Uploadpuffer, Lauf 2](../artifacts/performance/benchmark-1d4682fbaf924ae5959e21d84357eea7/benchmark.json)

### Frame-Pacing für lokale VJ-Ausgaben

Im Entwicklungsbuild teilen sich Ausgaben mit gemeinsamen Direct3D-Texturen und demselben Avalonia-Compositor ein Budget pro Renderbatch. Beim Überschreiten von 24 MiB oder nach 4 ms Upload-CPU-Arbeit kann der Renderer für bis zu vier laufende Vollschleifen die vorhandene Textur im selben Batch weiter abtasten. Diese liegt dabei genau eine Quellversion zurück und ist seit dem letzten Upload weniger als 50 ms alt. Nur Quellbilder, die vor höchstens 12 ms veröffentlicht wurden, kommen für einen neuen Aufschub infrage. Der nächste Batch nimmt die jeweils neueste Fassung bevorzugt. Übergänge, Einmal-Clips, Bereichs-Loops, pausierte oder extern getaktete Quellen, neue Texturen und Bildabfragen nehmen den direkten Pfad. [Avalonia-Kompositionsbatch](https://github.com/AvaloniaUI/Avalonia/blob/12.1.5/src/Avalonia.Base/Rendering/Composition/Compositor.cs)

Unter Windows laufen Full-HD-Videodecoder im VJ-Modus auf dedizierten Pipe-Workern. Vollschleifen lesen einen Rohframe im vorhandenen Reservepuffer vor und prüfen vor der Veröffentlichung weiterhin Pause und Medienzeit. Bei lokaler Wiedergabe begrenzt ein halbes Quellbildintervall die Aufholrate nach verspäteter Veröffentlichung. Avalonia fordert die Ausgabe-Callbacks weiterhin mit seinem Anzeigetakt an.

Mit acht Ebenen und zwei Ausgaben verglichen direkte Messungen den bisherigen Entwicklungsbuild mit dem neuen Frame-Pacing auf Intel Arc 140T mit ANGLE/D3D11. Beide Builds verwendeten dieselbe synthetische 1080p30-Datei und dieselbe Full-HD-Komposition. Die 16-Sekunden-Messfenster schlossen einen Umlauf der 12 Sekunden langen Testdatei ein. Die Spannen umfassen beide Ausgaben und die Wiederholung des längeren Laufs mit Frame-Pacing.

| Messfenster | Rendercallbacks/s vorher → jetzt | Callback-Abstand p99 vorher → jetzt | Nicht abgetastete Quellversionen vorher → jetzt |
|---|---:|---:|---:|
| 8 Sekunden | 59,5–59,6 → 59,9 | 24,5–25,4 → 23,8–23,9 ms | 3–6 → 2 |
| 16 Sekunden | 57,7 → 58,9–59,7 | 37,7–38,5 → 21,3–34,8 ms | 56–70 → 5–39 |

Der Acht-Sekunden-Lauf mit Frame-Pacing hatte je Ausgabe zwei Abstände über 25 ms. In den 16-Sekunden-Läufen gab es 5 bis 19 solche Abstände und einen einzelnen Abstand von 112,9 ms. In der Wiederholung lag der längste Abstand je Ausgabe bei rund 37,7 ms. Davon entfielen 31,1 bzw. 37,2 ms auf die Zeit vor Beginn des nächsten Rendercallbacks. Die acht Decoder lieferten in diesem Lauf rund 30 Quellbilder pro Sekunde. [Referenz 8 s](../artifacts/performance/benchmark-dc076730354b4ec5854e213fc106ccb6/benchmark.json) · [Frame-Pacing 8 s](../artifacts/performance/benchmark-877ae68f19264102ae26f402a49ad2a9/benchmark.json) · [Referenz 16 s](../artifacts/performance/benchmark-3e29df6c1a7e47468b7e701c1d047f72/benchmark.json) · [Frame-Pacing 16 s](../artifacts/performance/benchmark-aa686dbeae634870a8b3eb8acab57ce6/benchmark.json) · [Wiederholung 16 s mit Zeitaufteilung](../artifacts/performance/benchmark-354d09e275c2494ab5d331a31a9ed69e/benchmark.json)

### Untersuchung langer Renderabstände

Die ursprüngliche 112,9-ms-Lücke wurde als Gesamtdauer aufgezeichnet. Im länger laufenden instrumentierten Referenzpfad trat eine vergleichbare Lücke von 181,2 ms auf. 136,2 ms lagen in Uploadarbeit beider Ausgaben. In einem weiteren Lauf entfielen bei einem 88,6-ms-Abstand 52,8 ms auf Batch-Wartezeit, davon 36,1 ms während der Arbeit am vorherigen Batch. Eine andere Lücke von 91,1 ms enthielt 29,9 ms für die native Direct3D-Übergabe und 18,3 ms für Staging. Die Zeitanteile von Steuerthread und Compositor können sich überlappen. [Reproduktion](../artifacts/performance/benchmark-f7f040b83e4e4a12b46b28d319b8f567/benchmark.json) · [Aufschlüsselung](../artifacts/performance/benchmark-f2e87d1911ce4a7f8992a51ab939e46e/benchmark.json)

Für die Diagnose führt `-EightLayersOnly` den GPU-Lasttest mit acht Videoebenen und zwei Ausgaben aus. `-TraceHandoffs` markiert die Zeit vor, in und nach den GL-Callbacks. Der Bericht erfasst die fünf längsten Abstände je Ausgabe, die Annahme und Fertigstellung der Avalonia-Batches, die Phasen der nativen Uploads sowie Pausen durch Garbage Collection. `-ImmediateHandoff` aktiviert die frühere Anforderung ohne Gegensteuerung bei Rückstau. Für einen Alt-Neu-Vergleich der Staging-Änderung verwendet `-Executable` zusätzlich den vorherigen instrumentierten Build. [Avalonia-Batchsignale](https://github.com/AvaloniaUI/Avalonia/blob/12.1.5/src/Avalonia.Base/Rendering/Composition/Server/ServerCompositor.cs)

Der Standard-OpenGL-Pfad lässt reguläre VJ-Updates und die Verarbeitung der vorherigen Ausgabe überlappen. Wenn eine ältere Übergabe nach 25 ms noch offen ist, legt das Fenster genau eine neue Renderanforderung nach Avalonia `Rendered` vor. Die direkte Folgemeldung auf dem Steuerthread spart einen zusätzlichen Animationstakt. Ausgaben desselben Batches teilen den Abschluss, und eine Bildabfrage kann sich an den bereits vorgemerkten Frame hängen. [Avalonia-Kompositionsbatch](https://github.com/AvaloniaUI/Avalonia/blob/12.1.5/src/Avalonia.Base/Rendering/Composition/Transport/Batch.cs)

Die Direct3D-Staging-Slots erhalten eine Fence-Sequenz für ihre letzte GPU-Kopie. Ein Slot, dessen Kopie noch läuft, wird beim CPU-Mapping übersprungen. Läuft der passende Pool vorübergehend voll, kann der vorhandene Frame unter den normalen Alters- und Versionsgrenzen bis zum nächsten Batch weiter angezeigt werden. Neue Quellen, Überblendungen, pausierte Bilder und Bildabfragen behalten Vorrang. [Direct3D Map](https://learn.microsoft.com/en-us/windows/win32/api/d3d11/nf-d3d11-id3d11devicecontext-map) · [Direct3D Fence](https://learn.microsoft.com/en-us/windows/win32/api/d3d11_3/nf-d3d11_3-id3d11fence-getcompletedvalue)

Ein erster 40-Sekunden-Vergleich wartete bei jeder Übergabe auf `Rendered`. Dabei sank die Rate von 60,0 auf 58,2 Rendercallbacks/s und der längste Abstand stieg von 23,9 auf 82,1 ms. Die bedarfsabhängige Variante wurde anschließend jeweils 60 Sekunden gemessen. Die Läufe verwendeten dieselbe synthetische 1080p30-Datei, Intel Arc 140T mit ANGLE/D3D11, die Full-HD-Komposition und zwei Fenster zu 640 × 360 Pixeln. [Frühe Übergabe, 40 s](../artifacts/performance/benchmark-8f77ce21324c46beb5792f5681656ff8/benchmark.json) · [Ständige Sperre, 40 s](../artifacts/performance/benchmark-1ab1c9e87c0c4a82a8170812b1656e87/benchmark.json)

| 60-Sekunden-Vergleich | Rendercallbacks/s je Ausgabe | Größter Callback-Abstand | Abstände über 25 ms je Ausgabe |
|---|---:|---:|---:|
| Frühere Übergabe → bedarfsabhängige Übergabe | 57,3 → 59,7 | 91,1 → 57,0 ms | 177–202 → 20–32 |
| Frühere Übergabe → bedarfsabhängige Übergabe und Staging-Fence | 59,8 → 59,9 | 70,5 → 38,6 ms | 25–37 → 12–16 |

Der zweite Vergleich lief in umgekehrter Reihenfolge. Im neuen Stand verkürzte sich das Intervall-p99 von 23,9–25,0 auf 23,4–23,5 ms. Die nicht abgetasteten Quellversionen je Ausgabe sanken von 27–51 auf 20–21. In diesem Lauf griff die Staging-Abfederung viermal ein. [Frühere Übergabe, Paar 1](../artifacts/performance/benchmark-f2e87d1911ce4a7f8992a51ab939e46e/benchmark.json) · [Bedarfsabhängig, Paar 1](../artifacts/performance/benchmark-bd941bd660e046b98208bb4242b09ce8/benchmark.json) · [Frühere Übergabe, Paar 2](../artifacts/performance/benchmark-ac02421e39204544a0a8c4e49da2bce3/benchmark.json) · [Bedarfsabhängig und Staging-Fence, Paar 2](../artifacts/performance/benchmark-da0940a73bac46d087047c97c8b2390f/benchmark.json)

Im zusätzlichen 16-Sekunden-Kontrolllauf erreichten eine und vier Ebenen jeweils 59,9 Rendercallbacks/s. Bei acht Ebenen waren es 56,7 und 56,8. Der größte Abstand lag bei 67,2 ms und überlappte rund 61,5 ms Kompositorarbeit. Rund 13 ms lagen in Uploadarbeit. Die Backpressure-Zähler meldeten 43 und 41 Wartefälle über den gesamten Acht-Ebenen-Fall. [Kontrolllauf mit 1, 4 und 8 Ebenen](../artifacts/performance/benchmark-86f7006ba1d746c6a9d6dae8277df842/benchmark.json)

### Avalonia-Übergabe für zwei gemappte VJ-Ausgaben

Der erweiterte Lasttest markiert den Zeichenvorgang in jedem Avalonia-Ausgabeziel. In einem wiederholten DXGI-Lauf fielen 164,7 ms des längsten Abstands vor den ersten Zeichenvorgang eines Fensters. In dieser Phase übernimmt Skia unter Windows-ANGLE die OpenGL-Ausgabetexturen. Der Standardpfad erwirbt dazu den DXGI-Keyed-Mutex und kopiert die Textur in einen Snapshot. Auf demselben Prüfstand erreichten WinUI Composition und DirectComposition bei acht Ebenen im Mittel jeweils weniger Zeichenvorgänge als DXGI. [DXGI](../artifacts/performance/benchmark-55e313eec341445b83ac045df8d63ab2/benchmark.json) · [WinUI](../artifacts/performance/benchmark-ab94892d4b3a4395beff96d57b938cc4/benchmark.json) · [DirectComposition](../artifacts/performance/benchmark-f3bff78155874429a3bbec0b9ace1b19/benchmark.json) · [Avalonia-Texturübernahme](https://github.com/AvaloniaUI/Avalonia/blob/12.1.5/src/Skia/Avalonia.Skia/Gpu/OpenGl/GlSkiaExternalObjectsFeature.cs)

Gemappte VJ-Ausgaben auf kompatiblen Windows-ANGLE-Kontexten prüfen den GPU-Fence vor der Übergabe an Avalonia. Die Übergabe erfolgt frühestens beim nächsten regulären Avalonia-Update. Pro Fenster gibt es bis zu drei Exporttexturen. Ein Fenster hält bei Rückstau sein letztes Bild und reicht aus den abgeschlossenen, zur aktuellen Ausgabe passenden Bildern nur das neueste weiter. Blackout blendet das gehaltene Bild sofort aus. Größen-, Projekt- und Profilwechsel entwerten ausstehende Bilder. Die Anwendung reicht die Video- und Ausgabefences gemeinsam ein. Bei fehlender Unterstützung übernimmt der Standard-OpenGL-Pfad. [Avalonia-Zeichenfläche](https://github.com/AvaloniaUI/Avalonia/blob/12.1.5/src/Avalonia.Base/Rendering/Composition/CompositionDrawingSurface.cs) · [Direct3D-Fence](https://learn.microsoft.com/en-us/windows/win32/api/d3d11_3/nf-d3d11_3-id3d11fence-getcompletedvalue)

Kompatible Ausgaben mit vollständiger Ebenenauswahl können die fertige Mischung aus mindestens zwei normalen Datei-Medien bis Full HD im selben Batch teilen. Unterstützte punktweise Effekte bleiben dabei erhalten. Die gemeinsame Textur liegt vor Mapping und Farbkorrektur. Jede Ausgabe wendet ihr Profil, Master, Testmuster und Blackout selbst an. Bei ausgewählten Ebenen, Übergängen, A/B, Master-Effekten, aktiven Modulationen und Bildabfragen mischt jedes Fenster selbst. Der Pool umfasst bis zu zwei gemeinsame Texturen und verwendet sie nach Abschluss aller GPU-Schreib- und Lesevorgänge erneut.

Zwei neutrale Vollbildausgaben mit demselben Bild, Seitenverhältnis und derselben physischen Größe beziehen außerdem dieselbe Avalonia-Zeichenfläche. Skia erstellt dann einen Snapshot, und beide Fenster zeichnen ihn. Fenster mit anderer Farbkorrektur, anderem Mapping oder anderer Größe erhalten eigene Snapshots. Schließt das Fenster, das den Snapshot bereitstellt, kann der verbleibende Ausgang seinen letzten Snapshot bis zur nächsten eigenen Darstellung behalten.

`-StandardHandoff -IndependentCanvases` aktiviert zum Vergleich den vorherigen Übergabe- und Kompositionspfad. `-IndependentSnapshots` aktiviert individuelle Avalonia-Snapshots bei sonst identischem Renderpfad. `-TraceHandoffs` berichtet die Render-Callbacks und Avalonia-Zeichenvorgänge je Fenster mit ihren eigenen Abständen. Das sind Zeitpunkte in der App und im Compositor. Die Messung endet vor dem physischen Scanout.

Die folgenden 60-Sekunden-Läufe verwendeten acht unabhängige Decoder für dieselbe synthetische 1080p30-Datei, eine Full-HD-Komposition und zwei neutrale Fenster zu 640 × 360 Pixeln. Die Ausgaben liefen über Intel Arc 140T und DXGI. Die Spannweiten gelten für die beiden Fenster eines Laufs.

| Renderpfad im Vergleich | Avalonia-Zeichenvorgänge/s | Längster Zeichenabstand | Zeichenabstände über 25 ms |
|---|---:|---:|---:|
| Standardübergabe und eigene Mischungen | 56,92 | 99,8 ms | 198–209 |
| GPU-Freigabe, gemeinsame Mischung und getrennte Snapshots | 59,52–59,58 | 36,3 ms | 28–33 |
| GPU-Freigabe, gemeinsame Mischung und gemeinsamer Snapshot | 59,43–59,45 | 51,3 ms | 36–37 |
| Gemeinsamer Snapshot, Wiederholung nach dem Kontrolllauf | 54,37–54,88 | 116,5 ms | 270–286 |

Der erste Lauf mit gemeinsamem Snapshot sparte 3.566 Kopien ein und erzeugte 3.568 Snapshots. Die Wiederholung sparte 3.258 Kopien ein und erzeugte 3.299 Snapshots. Im Kontrolllauf mit getrennten Snapshots erfassten die Zähler pro Fenster rund 3.570 Übergaben. [Gemeinsamer Snapshot](../artifacts/performance/benchmark-fce780cb1a19426b973171e4f1153985/benchmark.json) · [Getrennte Snapshots](../artifacts/performance/benchmark-c24bb4f23a1f441ebadfc49aec6439e5/benchmark.json) · [Wiederholung](../artifacts/performance/benchmark-860cc996d4ae4ebb86c75a7ca3c5315d/benchmark.json)

Der längste Callback-Abstand der Wiederholung betrug 125,7 ms. Rund 62,9 ms lagen in der Staging-Phase des Video-Uploads. Bei einem zweiten Abstand von rund 125 ms lagen etwa 40 ms vor dem Zeichnen der Ausgabeziele und 60 ms nach dem letzten Fenster innerhalb des Avalonia-Renderdurchlaufs. In einem früheren Lauf mit getrennten Snapshots trat ein Zeichenabstand von 112,9 ms auf. Durchgehend 60 Zeichenvorgänge pro Sekunde blieben in diesen Läufen offen. [Standardübergabe](../artifacts/performance/benchmark-35666b4bb6f946899b0e93f514c2e818/benchmark.json) · [Zeitspur der Wiederholung](../artifacts/performance/benchmark-860cc996d4ae4ebb86c75a7ca3c5315d/benchmark.json) · [Früherer Lauf mit getrennten Snapshots](../artifacts/performance/benchmark-2380e7242ef945e3ad5220a804bc8cfc/benchmark.json)

### Upload-Staging und Abschluss der Ausgabe

Der Trace trennt CPU-Mapping, Kopieren der Zeilen und Unmapping. Er ordnet die fünf größten **Zeichenabstände** je Fenster den überlappenden Upload- und Avalonia-Phasen zu und misst die Dauer ab der letzten Zeichenmarke bis `Rendered`. Diese Dauer umfasst die weitere Arbeit des Compositors und kann Treiberwartezeit enthalten. Sie ist eine Zeitspanne auf dem Renderthread. [Direct3D Map](https://learn.microsoft.com/en-us/windows/win32/api/d3d11/nf-d3d11-id3d11devicecontext-map) · [Avalonia-Renderdurchlauf](https://github.com/AvaloniaUI/Avalonia/blob/12.1.5/src/Avalonia.Base/Rendering/Composition/Server/ServerCompositor.cs)

Ein Prototyp zeichnete Staging-Kommandos auf einem Deferred Context auf. Das Abspielen der Listen im Renderthread erhöhte die gemessene Upload-CPU je Callback im p95 von 6,65 auf 11,74 ms. Der folgende Ansatz benutzt ein eigenes Direct3D-Gerät auf demselben Adapter. Der rendernde Kontext importiert eine Hintergrundtextur erst, nachdem ihr Upload-Fence abgeschlossen ist. Die rendernden Kontexte geben den Puffer für die Wiederverwendung frei, sobald ihre GPU-Lesezugriffe abgeschlossen sind. [Deferred Context](https://learn.microsoft.com/en-us/windows/win32/api/d3d11/nf-d3d11-id3d11device-createdeferredcontext) · [Referenz des Prototyps](../artifacts/performance/benchmark-ed83ed8506cf4460a1784f4479b2518e/benchmark.json) · [Deferred-Context-Prototyp](../artifacts/performance/benchmark-1fdb03a9c96748a584ecd444968caeea/benchmark.json)

Der Worker verarbeitet die jeweils neueste veröffentlichte Version. Er hält höchstens zwölf Quellen mit bis zu drei Hintergrundtexturen je Quelle und verwendet einen Pool von höchstens acht CPU-beschreibbaren Staging-Texturen. Der dritte Platz wird erst gebraucht, wenn die beiden anderen noch belegt sind. Der Worker mappt den Staging-Puffer, kopiert die dekodierten Bytes unter einer kurzen Sperre direkt hinein und gibt die Sperre vor Unmapping und GPU-Übergabe frei. Nach einem Rückstau darf er eine noch ungelesene Fassung ersetzen, sobald die Quelle mindestens zwei Fassungen weiter ist. Bei mehr als zwei Quellversionen Rückstand oder ab 90 ms seit der letzten fertigen Textur beginnt der Renderer mit der direkten Aktualisierung. Zunächst erhält pro Batch eine Quelle diesen Pfad. Ab 120 ms entfällt die Drosselung. Neue, externe und pausierte Quellen, Übergänge und Bildabfragen verwenden die direkte Aktualisierung.

Ein Fenster mit einem passenden gemeinsamen Snapshot lässt seine eigene GL-Komposition und GPU-Übergabe aus. Der führende Ausgang spart die zusätzliche Kopie der Full-HD-Mischung, solange alle anderen Ausgänge sein fertiges Bild verwenden. Eine lokale Bildabfrage rendert weiterhin im betreffenden Fenster. Der Ausgabestatus des gespiegelten Fensters berücksichtigt neue Bilder des führenden Fensters. Pro Ausgang und Bildzustand bleibt höchstens ein regulärer GPU-Frame in Vorbereitung. Andere Ausgänge und gezielte Bildabfragen können währenddessen weiterhin rendern. Ein früher Versuch koppelte neue Arbeit an überfällige Avalonia-`Rendered`-Signale. In zwei 60-Sekunden-Läufen mit DirectComposition blieb der Durchsatz mit dieser Kopplung bei 54,4 Zeichenoperationen pro Sekunde, mit Maximalabständen von 64,6 und 159,2 ms. [Erster Lauf](../artifacts/performance/benchmark-b446ec2b26e948c981a58c1d50471ed9/benchmark.json) · [Wiederholung](../artifacts/performance/benchmark-d944026c0e4249d3bf132ce9917696e1/benchmark.json)

Der Windows-Entwicklungsbuild bevorzugt DirectComposition. Avalonias DXGI-Swapchain-Modus wartet auf VBlank und schließt die Fensterzeichnung über `Present` ab. Beim DirectComposition-Modus ist der Takt an die Verarbeitung der Commit-Aufrufe durch den Desktop-Compositor gebunden. WinUI, DXGI und der Windows-Redirection-Pfad stehen bei der Initialisierung weiter zur Verfügung. [Avalonia DirectComposition](https://github.com/AvaloniaUI/Avalonia/blob/12.1.5/src/Windows/Avalonia.Win32/DComposition/DirectCompositionConnection.cs) · [Avalonia DXGI-Swapchain](https://github.com/AvaloniaUI/Avalonia/blob/12.1.5/src/Windows/Avalonia.Win32/DirectX/DxgiRenderTarget.cs) · [DirectComposition-Commit](https://learn.microsoft.com/en-us/windows/win32/api/dcomp/nf-dcomp-idcompositiondevice-waitforcommitcompletion)

`-InlineStaging -EagerPresentation -CompositionBackend dxgi` vergleicht mit der Kombination des bisherigen Builds. Mit demselben `-CompositionBackend` in beiden Läufen lässt sich die Wirkung der Änderungen an Upload und Snapshot unabhängig von der Wahl des Windows-Pfads vergleichen. `-QueuedProduction` lässt die gemeinsame Darstellung aktiv und erlaubt mehrere noch unfertige GPU-Frames pro Fenster.

#### Vergleich mit acht Videolayern und zwei Ausgängen

Die Läufe auf Intel Arc 140T verwenden acht unabhängige Decoder für dieselbe synthetische 1080p30-Datei, eine Full-HD-Komposition und zwei Fenster zu 640 × 360 Pixeln. Die FPS-Spalte zählt Avalonias Fenster-Zeichenvorgänge. Die Tabelle verwendet je Lauf den größeren der beiden Zeichenabstände. Die letzte Spalte reicht von der letzten Zeichenmarke bis Avalonia `Rendered`.

| Ausgabe und Uploadpfad | Dauer | Zeichenvorgänge pro Fenster und Sekunde | Größter Zeichenabstand | Upload-CPU p95 am führenden Ausgang | Nach letzter Zeichenmarke p95 / max. |
| --- | ---: | ---: | ---: | ---: | ---: |
| [DXGI, bisheriger Pfad](../artifacts/performance/benchmark-bca6baa220fb4552b07e17286e100d54/benchmark.json) | 60 s | 47,2–47,5 | 152,0 ms | 9,02 ms | 1,52 / 17,43 ms |
| [DirectComposition, bisheriger Upload- und Snapshot-Pfad](../artifacts/performance/benchmark-c7ab6ec640f64baf9fea1f62c0a9a3be/benchmark.json) | 24 s | 51,4–51,8 | 106,5 ms | 8,90 ms | 2,83 / 42,81 ms |
| [DirectComposition, mehrere offene GPU-Frames](../artifacts/performance/benchmark-b9af7fa399b5407f841f058ed50c15e0/benchmark.json) | 60 s | 57,2 | 67,1 ms | 0,01 ms | 2,04 / 24,98 ms |
| [DirectComposition, Entwicklungsbuild](../artifacts/performance/benchmark-16fd71dbede14ca393fa47e11a4f7898/benchmark.json) | 60 s | 58,4 | 47,3 ms | 0,0060 ms | 1,50 / 12,35 ms |
| [DirectComposition, Wiederholung des Entwicklungsbuilds](../artifacts/performance/benchmark-78165add94b4471fb18a5c9bff4ab0d5/benchmark.json) | 60 s | 59,1 | 56,5 ms | 0,0048 ms | 1,14 / 10,87 ms |

Die vorher gemessene Spitze von 116,5 ms lag zwischen zwei Zeichenvorgängen. Ein GL-Callback-Abstand von 125,7 ms umfasste 62,9 ms Staging. In einem separaten Intervall lagen ungefähr 60 ms nach der letzten Zeichenmarke. Im ersten Standardlauf übernahm der Worker 14.971 von 15.059 Uploads einschließlich Aufwärmen und Übergang. Das gespiegelte Fenster übersprang in den Standardläufen 3.626 und 3.806 eigene GL-Produktionen. In beiden Läufen entfiel der größte verbleibende Abstand vorwiegend auf die Wartezeit von Avalonia-Batches. Je Fenster gab es weiterhin 57 bis 133 Zeichenabstände über 25 ms. [Ursprüngliche Zeitspur](../artifacts/performance/benchmark-860cc996d4ae4ebb86c75a7ca3c5315d/benchmark.json)

### Batch-Wartezeit bei zwei Windows-Ausgängen

Im vorigen DirectComposition-Lauf überlappten 55,1 ms der größten Zeichenlücke von 56,5 ms mit Batch-Wartezeit. In derselben Lücke lagen 19,1 ms vor der ersten Zeichenmarke sowie 10,9 ms nach der letzten. Diese Intervalle können zur Verarbeitung des vorherigen Batches gehören und sich mit der Wartezeit des folgenden Batches überschneiden. Das Staging im Renderthread trug in dieser Lücke 0 ms bei. [Zeitspur](../artifacts/performance/benchmark-78165add94b4471fb18a5c9bff4ab0d5/benchmark.json)

Gemappte VJ-Ausgänge fassen ihre Renderanforderungen in einem Callback pro Avalonia-Compositor zusammen. Liegt beim nächsten Update noch ein unfertiges GPU-Bild vor, wartet nur der betroffene Ausgang auf das Fence-Signal. Der folgende verfügbare Batch kann dann die fertige Textur übernehmen. Während der Wartezeit behält das Fenster sein sichtbares Bild. Gespiegelte Ausgänge zeichnen den neuen Snapshot des führenden Fensters und lassen ihre eigene regelmäßige Callback-Anforderung aus. Ein geändertes Profil, eine andere Fenstergröße oder Skalierung, ein Kalibrierungsmuster oder eine Bildabfrage kann einen gezielten Auftrag auslösen. Kontext- oder Fensterabbau lösen ausstehende Benachrichtigungen von der Ausgabe. [D3D11-Fence-Benachrichtigung](https://learn.microsoft.com/en-us/windows/win32/api/d3d11_3/nf-d3d11_3-id3d11fence-seteventoncompletion)

Der Lasttest markiert den Aufruf zur Veröffentlichung, das Ende des UI-Updates vor der Übergabe sowie `Processed` und `Rendered` getrennt. Die Zeichengrenzen stammen aus beiden Avalonia-Zielen. In den größten Lücken weist der Bericht die Überlappung mit einem noch laufenden vorherigen Renderdurchlauf aus. `-PollGpuFences` verwendet die bisherige Abfrage im nächsten regulären Batch mit denselben Uploads, Profilen und Zeitmarken. [Avalonia-Batchübergabe und Drosselung](https://github.com/AvaloniaUI/Avalonia/blob/12.1.5/src/Avalonia.Base/Rendering/Composition/Compositor.cs) · [Renderphasen](https://github.com/AvaloniaUI/Avalonia/blob/12.1.5/src/Avalonia.Base/Rendering/Composition/Server/ServerCompositor.cs)

In zwei Versuchen lief die GL-Produktion außerhalb des UI-Commits. Die Taktung nach `Processed` hatte im 24-Sekunden-Lauf eine Zeichenlücke von 180,4 ms. Die Taktung nach `Rendered` kam im 24-Sekunden-Lauf auf 33,1 ms und im ersten 60-Sekunden-Lauf auf 251,1 ms. Im längsten Callback-Abstand dieses Laufs lagen rund 191,8 ms in einem Avalonia-Renderdurchlauf. Der Entwicklungsbuild verwendet die gemeinsame Callback-Planung mit gezielter Fence-Benachrichtigung. [Processed-Versuch](../artifacts/performance/benchmark-6722f91e32dd4ca1833f8b88c68a6c98/benchmark.json) · [Rendered-Versuch, 24 s](../artifacts/performance/benchmark-11a6c0d749484ed8be43ed6f976bcb14/benchmark.json) · [Rendered-Versuch, 60 s](../artifacts/performance/benchmark-6f05134fb93347f1b351ee1ac0e2c130/benchmark.json)

#### Vergleich unter Last

Die folgenden 60-Sekunden-Läufe verwenden Intel Arc 140T und DirectComposition. Acht unabhängige Decoder spielen dieselbe 1080p30-Prüfdatei ab. Zwei Fenster zu 640 × 360 Pixeln zeigen dieselbe Full-HD-Komposition. Die FPS-Spalte zählt Avalonias Fenster-Zeichenvorgänge. Die Abstände über 25 ms sind je Fenster angegeben.

| Ablauf | Zeichenvorgänge pro Fenster und Sekunde | Größter Zeichenabstand | Zeichenabstände über 25 ms | UI-Commit bis `Processed`, Maximum |
| --- | ---: | ---: | ---: | ---: |
| [Ursprünglicher Lauf](../artifacts/performance/benchmark-78165add94b4471fb18a5c9bff4ab0d5/benchmark.json) | 59,12 | 56,54 ms | 65 / 57 | 46,42 ms ab Ende des gemessenen GL-Updates |
| [Aktueller Build mit bisheriger Fence-Abfrage](../artifacts/performance/benchmark-afca5368777c43f3a4ddae57fcf4be09/benchmark.json) | 54,27 | 169,25 ms | 282 / 261 | 165,47 ms |
| [Gemeinsamer Callback mit Fence-Signal](../artifacts/performance/benchmark-368868ae6aca433684263d422be87e8c/benchmark.json) | 59,58 | 36,26 ms | 35 / 28 | 33,87 ms |
| [Wiederholung mit Fence-Signal](../artifacts/performance/benchmark-0a08c4ccdddb498fb0270869f806377a/benchmark.json) | 51,45 | 111,65 ms | 611 / 573 | 89,19 ms |

Im ersten Lauf des Entwicklungsbuilds weckten 934 Fence-Benachrichtigungen den führenden Ausgang. Das zweite Fenster zeigte 3.577 Veröffentlichungen des gemeinsamen Snapshots. Die größte verbliebene Zeichenlücke hatte rund 3,2 ms Überlappung mit Batch-Wartezeit. Von der letzten erfassten Zeichenmarke bis `Rendered` vergingen höchstens 6,77 ms in den zugeordneten Renderdurchläufen. Im Paarvergleich lag die Zeit vom UI-Commit bis `Processed` im p95 bei 16,74 ms mit Fence-Benachrichtigung und bei 30,77 ms mit der bisherigen Abfrage. [Zeitspur](../artifacts/performance/benchmark-368868ae6aca433684263d422be87e8c/benchmark.json)

In der Wiederholung lag derselbe p95 bei 32,79 ms. Von der größten Zeichenlücke überlappten 85,8 ms mit dem vorherigen Avalonia-Renderdurchlauf. Anteilig entfielen rund 0,6 ms auf Staging im UI-Renderpfad. Der vor dem Zeichnen wartende Batch erklärt den größten Teil der Lücke. Die Messung ordnet den langen Renderdurchlauf keiner einzelnen Windows- oder Treiberoperation zu. Durchgehend 60 Zeichenvorgänge pro Sekunde blieben auf dem Prüfstand offen. [Zeitspur der Wiederholung](../artifacts/performance/benchmark-0a08c4ccdddb498fb0270869f806377a/benchmark.json)

### Direkte GPU-Textur im Avalonia-Renderdurchlauf

Im Lauf mit der 111,65-ms-Zeichenlücke überlappten 85,8 ms mit dem vorherigen Avalonia-Renderdurchlauf. 78,4 ms lagen darin vor der ersten Zeichenmarke. Innerhalb der Lücke betrug der Anteil des Upload-Stagings im UI-Renderpfad etwa 0,6 ms. Der Trace grenzt die Lücke auf Kompositionsarbeit und Batch-Wartezeit ein. Eine genaue Zuordnung zu einzelnen nativen Aufrufen bleibt offen. [Zeitspur](../artifacts/performance/benchmark-0a08c4ccdddb498fb0270869f806377a/benchmark.json)

Beim Snapshot-Pfad kopiert Avalonias Skia-/OpenGL-Backend das importierte Bild in eine neue Textur und übergibt den Snapshot an die Fensterzeichnung. Die direkte Variante importiert pro Ausgabepuffer einmal eine gemeinsame D3D11-Textur in den aktuellen ANGLE-Kontext des Avalonia-Compositors. Skia zeichnet diese Textur im Fenster. In den folgenden historischen Läufen gab der Produzent den Puffer nach seinem GPU-Fence über den DXGI-Keyed-Mutex frei. Der Compositor versuchte die Übernahme mit einem Timeout von null und hielt den sichtbaren Puffer bis zur Ablösung. Bei einem vorübergehend belegten Puffer konnte der bisherige Frame sichtbar bleiben. [Avalonia-Snapshot](https://github.com/AvaloniaUI/Avalonia/blob/12.1.5/src/Skia/Avalonia.Skia/Gpu/OpenGl/GlSkiaExternalObjectsFeature.cs) · [Skia-Lease in Avalonia](https://github.com/AvaloniaUI/Avalonia/blob/12.1.5/src/Skia/Avalonia.Skia/ISkiaSharpApiLeaseFeature.cs) · [DXGI-Keyed-Mutex](https://learn.microsoft.com/en-us/windows/win32/api/dxgi/nf-dxgi-idxgikeyedmutex-acquiresync)

Der Entwicklungsbuild bevorzugt die direkte Zeichnung für gemappte VJ-Ausgaben auf Avalonias DirectComposition-Fensterfläche. Identische Ausgänge können dasselbe fertig gerenderte GPU-Bild zeichnen. Bis zu vier Ausgabepuffer je Fenster umfassen den sichtbaren Puffer, der den separat gespeicherten Snapshot ersetzt. Änderungen an Projekt, Profil oder Blackout verwerfen unpassende Bildinhalte. Bei anderen Kompositionsmodi oder bei einem fehlgeschlagenen Direktimport verwendet die Ausgabe den GPU-Snapshot. Fertige Frames werden vor dem Avalonia-Commit zur Anzeige angemeldet. So können ihre Übergabe und die folgende GL-Produktion im selben Batch erfolgen. Ist der ganze Pufferpool belegt, wartet die Produktion auf eine Rückgabe und spart den zugehörigen GL-Update-Auftrag.

`-SnapshotOutput` führt den Lasttest mit der Snapshot-Übergabe aus. Der Bericht zählt direkte Zeichenvorgänge und Snapshot-Aufträge. Die Dauer von `Processed` bis zum beobachteten Abschluss eines Snapshot-Auftrags enthält auch den Arbeitsweg davor im Compositor und die Benachrichtigung über den Abschluss. Für direkt gezeichnete Frames misst der Bericht die Zeit von der Anmeldung bis zur ersten Zeichenoperation. Beide Zeitangaben beziehen sich auf den Prozess.

#### Vergleich des Renderdurchlaufs

Die Läufe verwenden dieselbe synthetische 1080p30-Datei mit acht unabhängigen Decodern, eine Full-HD-Komposition und zwei Fenster zu 640 × 360 Pixeln. Die Werte stammen vom Windows-Prüfstand mit Intel Arc 140T und DirectComposition. Alle Tabellenläufe messen jeweils 60 Sekunden. Der maximale Renderdurchlauf ist die Spanne von Avalonia `Processed` bis `Rendered`.

| Ausgabe | Zeichenvorgänge pro Fenster und Sekunde | Größter Zeichenabstand | Maximaler Renderdurchlauf | Beobachtete Snapshot-Aufträge |
| --- | ---: | ---: | ---: | ---: |
| [Ursprünglicher Snapshot-Lauf](../artifacts/performance/benchmark-0a08c4ccdddb498fb0270869f806377a/benchmark.json) | 51,45 | 111,65 ms | 86,21 ms | — |
| [Snapshot-Vergleich des Entwicklungsbuilds](../artifacts/performance/benchmark-187c162fa1c24efdb992f600f59b2e0b/benchmark.json) | 58,12 | 133,92 ms | 118,90 ms | 3.487 |
| [Direkte Ausgabe, Lauf 1](../artifacts/performance/benchmark-71941060cafb4c268226aa10d4c0d2ab/benchmark.json) | 55,40 | 98,71 ms | 40,51 ms | 0 |
| [Direkte Ausgabe, Lauf 2](../artifacts/performance/benchmark-8d997966952048f090a0ec4a50128dc7/benchmark.json) | 57,87 | 124,16 ms | 68,55 ms | 0 |

Mit drei direkten Puffern fiel der größte Zeichenabstand nach vorgezogener Pufferprüfung im betreffenden Lauf auf 53,31 ms bei 57,73 Zeichenvorgängen pro Fenster und Sekunde. Der Produzent wartete 1.166 Mal auf einen freien Puffer. In den beiden Läufen mit vier Puffern waren es 47 und 24 Wartefälle. Mit dem DXGI-Swapchain-Modus erreichte der direkte Prototyp in einem 28-Sekunden-Lauf 39,54 Zeichenvorgänge pro Sekunde. Der Entwicklungsbuild setzt die direkte Ausgabe daher für die DirectComposition-Fensterfläche ein. [Drei Puffer](../artifacts/performance/benchmark-dc08d74e152a4329a39d6cdd31174669/benchmark.json) · [DXGI-Prototyp](../artifacts/performance/benchmark-e9fa5bb9a76641e8a6144f1534242cb9/benchmark.json)

Beide direkten Läufe zeichnen auf beiden Fenstern über die gemeinsame GPU-Textur. Der längste Renderdurchlauf fällt in beiden Läufen kürzer aus als im Snapshot-Vergleich. Durchgehend 60 Zeichenvorgänge pro Fenster und Sekunde bleiben offen. Die 124,16-ms-Zeichenlücke im zweiten Lauf liegt fast vollständig außerhalb der erfassten Batch- und Renderphasen. Ein weiterer Abstand von rund 81 ms überlappt mit einem Durchlauf, der nach der letzten Zeichenmarke noch 64,64 ms beansprucht. Die Messwerte beschreiben die Zeichenarbeit im Prozess auf diesem Prüfstand. Eine Messung an den physischen Ausgängen steht aus.

### Frame-Übergabe zwischen Avalonia-Batches

Die archivierte 124,16-ms-Zeichenlücke begann bei 19,580 s. Im umschließenden Produzentenintervall von 137,93 ms lagen 0,47 ms im GL-Callback, 0,23 ms in der Arbeit danach und 14,25 ms in erfassten Batch-Wartephasen. Die .NET-Messung meldete dort keine GC-Pause. Der erste Decoder hatte drei weitere Quellversionen bereit. Die Zeitspur lokalisiert die Lücke vor dem nächsten Produktionsauftrag. Das D3D11-Fence, seine Benachrichtigung, die UI-Warteschlange und die Vorbereitung des Batches hatten zu diesem Zeitpunkt noch keine eigenen Messmarken. [Archivierte Zeitspur](../artifacts/performance/benchmark-8d997966952048f090a0ec4a50128dc7/benchmark.json)

Der Produzent registriert das D3D11-Fence jetzt direkt beim GPU-Auftrag. Ein blockierend wartender Hintergrundthread pro aktivem Ausgabefenster empfängt das Signal und meldet es an den gemeinsamen Dispatcher. Die direkte Ausgabe bereitet die Bildübergabe im selben Dispatcher-Auftrag vor. Ein einmaliger Check nach etwa 16 ms kann ein bereits fertiges Bild bei verspäteter Zustellung weitergeben. Bei unfertiger GPU-Arbeit bleibt das native Signal zuständig. Fensterwechsel und Stilllegung entwerten ausstehende Benachrichtigungen. Ein auswertbarer Zustand am Fence bleibt Voraussetzung für jeden neuen veröffentlichten Frame. [D3D11-Fence](https://learn.microsoft.com/en-us/windows/win32/api/d3d11_3/nf-d3d11_3-id3d11fence-seteventoncompletion) · [.NET-Wait-Thread](https://github.com/dotnet/runtime/blob/v10.0.0/src/libraries/System.Private.CoreLib/src/System/Threading/PortableThreadPool.WaitThread.cs)

Die Rückgabe eines direkt gezeichneten Puffers weckt einen wartenden Produzenten über den gemeinsamen Dispatcher. Der Rückgabe-Task hält weiterhin die GPU-Ressource bis zur Freigabe am Leben.

`-TraceHandoffs` enthält jetzt auch die Zeitspur vom Absenden des GPU-Auftrags bis zum nächsten UI-Commit-Callback. Fence-Anmeldung bis zur Benachrichtigung umfasst GPU-Arbeit und Ereigniszustellung. Der erste vom Prozess beobachtete Abschluss ist ein separater Messpunkt. Die fünf größten Lücken enthalten die benachbarten Ereignisse und die UI-Steuertakte. In der direkten Ausgabe markieren zusätzliche Zeitstempel die Bildübernahme in Skia, den Zeichenaufruf und die Pufferrückgabe. Überlappende Spannen enthalten zum Teil dieselbe Zeit. `-RegisteredFenceWait` aktiviert zum Vergleich den vorherigen Ablauf mit registrierter ThreadPool-Benachrichtigung, späterer Fence-Anmeldung und separater Vorbereitung vor dem Commit. Beide Varianten verwenden dieselben Medien und Ausgabefenster sowie die direkte Zeichnung.

#### Vergleich der Frame-Übergabe

Die Läufe auf dem Intel-Arc-140T-Prüfstand dauern jeweils 60 Sekunden. Sie verwenden dieselbe synthetische 1080p30-Datei mit acht unabhängigen Decodern, eine Full-HD-Komposition und zwei Fenster zu 640 × 360 Pixeln. Die Werte erfassen Zeichenvorgänge im Prozess.

| Lauf | Zeichenvorgänge/s je Fenster | Größte Zeichenlücke | Längster Abstand zwischen GL-Callbacks |
| --- | ---: | ---: | ---: |
| [Historische 124-ms-Zeitspur](../artifacts/performance/benchmark-8d997966952048f090a0ec4a50128dc7/benchmark.json) | 57,87 | 124,16 ms | 137,93 ms |
| [Wiederholung des unveränderten Referenzbuilds](../artifacts/performance/benchmark-cc93bc38be9c45e6a0b0c83bd019cb81/benchmark.json) | 58,23 | 47,68 ms | 53,04 ms |
| [Registrierter ThreadPool-Wait mit neuer Diagnose](../artifacts/performance/benchmark-92a48920fccc48d194c7f13629d67215/benchmark.json) | 59,83 | 35,70 ms | 49,06 ms |
| [Frühe Fence-Anmeldung und dedizierter Waiter, vor direkter Pufferrückmeldung](../artifacts/performance/benchmark-3213c90676654adb8c3c41ec779453f8/benchmark.json) | 57,08 | 164,63 ms | 183,54 ms |
| [Dedizierter Waiter und direkte Pufferrückmeldung](../artifacts/performance/benchmark-5138e6e9fd6d4981bab08b494ed62c59/benchmark.json) | 59,78 | 51,03 ms | 34,90 ms |
| [Finaler Entwicklungsbuild](../artifacts/performance/benchmark-8b8478e2339b4f68b7decbf2de2f0f17/benchmark.json) | 58,92 | 73,97 ms | 67,23 ms |
| [Finaler Entwicklungsbuild mit registriertem ThreadPool-Wait](../artifacts/performance/benchmark-aed112d6d01349f49723df202e3f54aa/benchmark.json) | 59,43 | 121,41 ms | 132,72 ms |

Im Lauf mit 164,63 ms war das Fence nach 9,14 ms gemeldet und der UI-Dispatcher nach weiteren 0,08 ms erreicht. Vom Anmelden des fertigen Bilds bis zum nächsten Produktionscallback im Commit vergingen 173,34 ms. Rund 146,6 ms der Zeichenlücke überlappten mit dem vorherigen Avalonia-Renderdurchlauf. Die sieben UI-Steuertakte im umschließenden Produzentenintervall zeigen, dass der Steuerthread während der Lücke weiterlief. Dieser Aussetzer hat damit ein anderes beobachtetes Muster als die archivierte 124-ms-Lücke. Der im Zwischenschritt gemessene einmalige Wiederanlauf nach 19,18 ms belegt einen separaten Fall verspäteter Fence-Zustellung.

Mit direkter Pufferrückmeldung lagen zwischen Rückgabe eines Puffers und der Wiederaufnahme durch die UI höchstens 0,56 ms im ersten und 1,30 ms im finalen Lauf. In der 73,97-ms-Zeichenlücke des finalen Laufs erreichte die Anmeldung eines fertigen Bilds den UI-Thread bereits 6,14 ms nach der Fence-Anmeldung. Die größte Spanne zwischen Bildanmeldung und Commit-Callback für die nächste Produktion betrug in diesem Lauf 59,83 ms. Durchgehend gleichmäßige Zeichenvorgänge im 16,7-ms-Takt bleiben offen.

Im finalen Vergleich mit dem registrierten ThreadPool-Wait lag die größte Zeichenlücke bei 121,41 ms. Sie überlappte 94,36 ms mit einem vorherigen Avalonia-Durchlauf. Der gemessene Rückgabeabschnitt für die GPU-Textur dauerte darin 33,48 ms. Zwischen dem Ende dieses Abschnitts und dem UI-Auftrag lagen weitere 9,77 ms. Ein einzelner nativer Auslöser für die historische 124,16-ms-Lücke bleibt offen.

### Direkte Ausgabe zwischen Avalonia-Commits

In der archivierten 73,97-ms-Zeichenlücke dauerte die erfasste Pufferrückgabe 0,094 ms. Die Produktion hatte ein neues Bild fertig und meldete es bei 52,084 s an. Bis zum folgenden Produktionscallback innerhalb des Avalonia-Commits vergingen dann 59,83 ms. Der erste Zeichenaufruf nach der Lücke lag bereits rund 15 ms vor diesem Produktionscallback. Die Zeitspur zeigt getrennte Verzögerungen beim nächsten Zeichenvorgang und beim nächsten Produktionsauftrag. [Zeitspur](../artifacts/performance/benchmark-8b8478e2339b4f68b7decbf2de2f0f17/benchmark.json)

Direkte DirectComposition-Fenster übergeben das fertige GPU-Bild über einen einzelnen gemeinsamen Übergabeplatz pro Bildquelle an Avalonias Renderthread. Avalonias Animationstakt übernimmt höchstens ein neues Bild pro Bildquelle und Tick. Der Dispatcher produziert erst nach dieser Übernahme oder bei einer gezielten Bildabfrage weiter. Die Renderarbeit läuft im bisherigen UI-eigenen GL-Kontext. Pro Ausgang stehen weiterhin bis zu vier native Ausgabepuffer zur Verfügung. Beim Wechsel von Projekt, Profil oder Größe sowie bei Blackout werden unpassende Bilder verworfen. Kompatible Spiegel können dasselbe Bild zeichnen. Geometrie, Sichtbarkeit, Anschluss der Fenster und Freigabe am Ende der Nutzung verwenden weiterhin Avalonia-Nachrichten. [Avalonia-Commit](https://github.com/AvaloniaUI/Avalonia/blob/12.1.5/src/Avalonia.Base/Rendering/Composition/Compositor.cs) · [Animationstakt für Custom Visuals](https://api-docs.avaloniaui.net/docs/M_Avalonia_Rendering_Composition_CompositionCustomVisualHandler_RegisterForNextAnimationFrameUpdate)

Bei einem Bildwechsel gibt der Renderthread die vorherige Textur nach dem Zeichenaufruf für das Ersatzbild zurück. Eine COM-Referenz je Puffer hält den D3D11-Handle bis zum ersten Import offen. Upload-Budget und gemeinsam gerenderte Leinwand verwenden dieselbe Kennung pro gemeinsamem Produktionsdurchlauf. Die Texturierungs- und Ausgabearbeit erfordert dadurch im Direktpfad keinen eigenen Kompositionscommit je Frame. Der Benchmark misst den Aufnahmezeitpunkt im Renderthread und die nativen Aufrufe für Mutex-Übernahme und -Rückgabe getrennt. `-CommitOutput` wählt zum Vergleich die Übergabe per Avalonia-Commit mit demselben Fence-Waiter und derselben Texturrückgabe. [DXGI-Texturrückgabe](https://learn.microsoft.com/en-us/windows/win32/api/dxgi/nf-dxgi-idxgikeyedmutex-releasesync)

#### Lastvergleich der direkten Ausgabe

Die Läufe auf Intel Arc 140T und DirectComposition verwenden dieselbe 1080p30-Prüfdatei, acht unabhängige Decoder, die Full-HD-Komposition und zwei Fenster zu 640 × 360 Pixeln. Die Frequenz bezieht sich auf beobachtete Zeichenvorgänge im Prozess. Die Bild-Commits zählen jene Batches, die ausdrücklich der Bildübergabe dienen.

| Lauf | Dauer | Zeichenvorgänge/s je Fenster | Größte Zeichenlücke | Bild-Commits | Wartefälle auf freie Puffer |
| --- | ---: | ---: | ---: | ---: | ---: |
| [Wiederholung des unveränderten Referenzbuilds](../artifacts/performance/benchmark-4bad63feb1184b5ea096eaa899bf54ef/benchmark.json) | 60 s | 58,00–58,02 | 69,51 ms | 3.481 | 63 |
| [Übergabe per Commit im neuen Renderer](../artifacts/performance/benchmark-55328b93df27483baeffb4c585050f01/benchmark.json) | 60 s | 58,07 | 84,56 ms | 3.486 | 14 |
| [Bildübernahme im Renderthread, kurzer Lauf](../artifacts/performance/benchmark-871a0fe257c0430bb131fc9a5e746ab9/benchmark.json) | 20 s | 59,65 | 40,54 ms | 0 | 0 |
| [Bildübernahme im Renderthread, Lauf 1](../artifacts/performance/benchmark-c50908f61d614ef3ab109308290f4700/benchmark.json) | 60 s | 57,53 | 93,07 ms | 0 | 0 |
| [Bildübernahme im Renderthread, Lauf 2](../artifacts/performance/benchmark-876bf598eafc4753b0481d55a106ab51/benchmark.json) | 60 s | 58,45 | 39,12 ms | 0 | 0 |
| [Finaler Entwicklungsbuild](../artifacts/performance/benchmark-7c1528fb322e44659082a2b084153af9/benchmark.json) | 60 s | 59,03 | 36,80 ms | 0 | 0 |

Die Läufe mit Bildübernahme im Renderthread nutzten maximal drei Puffer am führenden und zwei am gespiegelten Ausgang. Im Lauf mit 93,07 ms maximalem Zeichenabstand zeigt eine weitere Lücke von 81,51 ms, dass das Bild bereits 72,17 ms zur Übernahme bereitlag. Die Mutex-Rückgabe im betreffenden Zeichenintervall benötigte 0,25 ms. Im finalen Lauf betrugen die Maxima 24,73 ms von der Bildanmeldung bis zur Übernahme und 4,05 ms für den nativen Rückgabeaufruf. Die direkte Übergabe spart den regulären Bild-Commit und hält den Pufferbedarf niedriger. Durchgehend gleichmäßige Zeichenvorgänge im 16,7-ms-Takt bleiben offen.

### Bildübernahme im Avalonia-Rendertakt

In der archivierten Zeichenlücke von 36,80 ms lag das fertige Bild nach 8,22 ms im Übergabeplatz. Dort wartete es 24,09 ms auf die Übernahme. Die anschließende GPU-Übernahme dauerte 1,82 ms und die Rückgabe des alten Puffers 0,59 ms. Die fünf größten Lücken am zweiten Fenster zeigten 22,69 bis 24,09 ms zwischen Ablage und Übernahme. Die Aufzeichnung enthielt noch keine Zeitmarken für Avalonias Animationsaufruf. [Archivierte Zeitspur](../artifacts/performance/benchmark-7c1528fb322e44659082a2b084153af9/benchmark.json)

Je Bildquelle erfolgt eine Abfrage des Übergabeplatzes im Animationstakt. Ist das nächste Bild noch unterwegs, kann dieser Aufruf einmalig eine vollständige Neuzeichnung vormerken. Damit lässt sich das Bild noch im ersten vollständigen Zeichenaufruf desselben Takts übernehmen. Die erste Auswahl gilt für sämtliche Spiegel und Teilzeichnungen dieses Takts. Bei einer Teilinvalidierung bleibt ein seit der Animationsabfrage eingetroffenes Bild bis zum nächsten geeigneten Takt im Übergabeplatz. Spiegel, die im laufenden Takt ausgelassen wurden, erhalten bei Bedarf eine Invalidierung im nächsten Takt. Der GPU-Produzent startet den Folgeauftrag nach dem nichtblockierenden Übernahmeversuch für die neue Textur. Kompatible Fenster verwenden für Folgeaufträge desselben Avalonia-Takts eine gemeinsame GPU-Leinwand und ein gemeinsames Upload-Budget, auch bei getrennten UI-Aufträgen. [Avalonia-Renderdurchlauf](https://raw.githubusercontent.com/AvaloniaUI/Avalonia/12.1.5/src/Avalonia.Base/Rendering/Composition/Server/ServerCompositor.cs)

`-TraceHandoffs` erfasst Animationsaufrufe, leere Übergabeplätze, spätes Abholen, Texturübernahme und erste Zeichnung je Bild. Der Bericht weist auch neue Ausgabeframes pro Fenster aus. Eine erneute Zeichnung desselben Puffers erhöht diese Zahl nicht. `-AnimationOnlyOutput` beschränkt die Abholung auf den Animationsaufruf und startet den Folgeauftrag bereits bei dieser Abholung. Die Läufe messen In-Prozess-Takte. Avalonias DirectComposition-Backend wartet vor dem nächsten Renderloop auf die Verarbeitung des vorausgehenden nativen Commits. Eine Messung dieses Windows-Aufrufs und der physischen Bildausgabe ist separat nötig. [Avalonia-Renderuhr](https://github.com/AvaloniaUI/Avalonia/blob/12.1.5/src/Windows/Avalonia.Win32/DComposition/DirectCompositionConnection.cs) · [DirectComposition-Warteaufruf](https://learn.microsoft.com/en-us/windows/win32/api/dcomp/nf-dcomp-idcompositiondevice-waitforcommitcompletion)

#### Vergleich der Bildübernahme im Rendertakt

Die Läufe auf Intel Arc 140T und DirectComposition verwenden dieselbe synthetische 1080p30-Datei, acht unabhängige Decoder, die Full-HD-Komposition und zwei Fenster zu 640 × 360 Pixeln. Neue Ausgabeframes zählen pro Fenster erstmals gezeichnete GPU-Rendergenerationen. Der ursprüngliche Referenzbuild erfasste nur Zeichenvorgänge. Dessen Wiederholung über 60 Sekunden erreichte 59,45 Zeichenvorgänge pro Sekunde je Fenster und 54,38 ms maximalen Zeichenabstand. [Referenzbuild](../artifacts/performance/benchmark-94183c73275b470eb2ceec1ff75b95c8/benchmark.json)

| Lauf | Dauer | Neue Ausgabeframes/s je Fenster | Größter Abstand zwischen neuen Ausgabeframes | Maximaler GPU-Übernahmeaufruf | Späte Übernahmen |
| --- | ---: | ---: | ---: | ---: | ---: |
| [Nur Animationsabfrage und früher Folgeauftrag](../artifacts/performance/benchmark-8b74b9cbfa4349499dadf36508237ca2/benchmark.json) | 60 s | 59,32–59,33 | 64,90 ms | 30,38 ms | 0 |
| [Neue Bildübernahme](../artifacts/performance/benchmark-1ad64b41fc3742b990a7d8bd4717db64/benchmark.json) | 60 s | 59,37 | 45,81 ms | 10,78 ms | 0 |
| [Kurzer Lauf mit später Übernahme](../artifacts/performance/benchmark-c8463d37b5024ae1ad9e855c8dc53c13/benchmark.json) | 25 s | 59,76–59,80 | 32,97 ms | 9,24 ms | 1 |
| [Wiederholung des finalen Entwicklungsbuilds](../artifacts/performance/benchmark-846f909449094f66afd54d0323b52252/benchmark.json) | 60 s | 59,50 | 61,85 ms | 16,73 ms | 1 |

Der kurze Lauf erfasste ein Bild, das 1,76 ms nach seiner Ablage im Zeichenaufruf übernommen und 0,60 ms später gezeichnet wurde. Im 60-Sekunden-Vergleich befand sich bei jedem erfassten Animationsaufruf ein Bild im Übergabeplatz. Im größten Aussetzer mit der neuen Übergabe lag das fertige Bild 23,27 ms bis zur nächsten Animationsabfrage im Übergabeplatz. Die GPU-Übernahme dieses Bilds dauerte 1,17 ms. Die größte Spanne zwischen zwei Animationsaufrufen betrug in diesem Lauf 48,90 ms. Die finale Wiederholung erfasste eine zweite Übernahme beim Zeichnen. In ihrer größten Zeichenlücke wartete ein anderes fertiges Bild 33,87 ms auf den nächsten Animationsaufruf. Die Zeitspur dieser Wiederholung erfasste alle Ereignisse des Messfensters innerhalb des Speicherlimits. Durchgehend gleichmäßige Ausgabeframes im 16,7-ms-Takt bleiben offen.

### Avalonia-Animationstakt unter Windows

In der archivierten Ausgabeprüfung vergingen zwischen zwei neuen Bildern am zweiten Fenster 61,85 ms. Die GPU meldete Bild 580 fertig, 8,20 ms später lag es im Übergabeplatz. Dort wartete es weitere 33,87 ms auf den folgenden Animationsaufruf. Die GPU-Übernahme dauerte danach 1,28 ms. Die damalige Zeitspur erfasst den Animationsaufruf, aber keine unabhängige Windows-Uhr und keine Dauer für den einzelnen nativen Commit. [Zeitspur](../artifacts/performance/benchmark-846f909449094f66afd54d0323b52252/benchmark.json)

Die Animation des direkten Ausgabevisuals parkt nach 120 ms ohne neue Bildarbeit. Kommt ein fertiges Bild oder ein neuer Gültigkeitsstand an, reaktiviert eine einzelne Avalonia-Nachricht die abonnierenden Visuals. Die laufende Bildübergabe arbeitet weiter mit einem vorbereiteten Bild pro Ausgabestrom. Das Parken prüft den Übergabeplatz nach dem Umschalten erneut, um eine gleichzeitig veröffentlichte Textur zu berücksichtigen. Ausgeblendete Fenster können die zuletzt übernommene Textur nach dem Wiedereinblenden durch ihren nächsten Zeichenaufruf weiterverwenden. Der Entwicklungsbuild verwendet die von Avalonia gewählte Renderthread-Priorität.

`-NativeAnimationClock` verwendet zum Vergleich die durchgehend angemeldete Animation. `-CompositionBackend winui` vergleicht denselben direkten Texturpfad mit Avalonias WinUI-Takt. Die Backend-Ausgabe im Bericht stammt von der tatsächlich verwendeten Fensterfläche. DirectComposition und WinUI behalten die vorhandene GPU-Prüfung und den Snapshot-Rückfall. Avalonias DirectComposition-Verbindung wartet vor ihrem Tick auf den vorherigen Commit. In dieser Version löst jedes Ausgabefenster am Ende seiner Transaktion einen nativen Commit aus. WinUI verarbeitet die Ausgabefenster im Tick und verwendet anschließend einen gemeinsamen asynchronen Commit. [DirectComposition-Renderuhr](https://github.com/AvaloniaUI/Avalonia/blob/12.1.5/src/Windows/Avalonia.Win32/DComposition/DirectCompositionConnection.cs) · [WinUI-Renderuhr](https://github.com/AvaloniaUI/Avalonia/blob/12.1.5/src/Windows/Avalonia.Win32/WinRT/Composition/WinUiCompositorConnection.cs)

`-TraceHandoffs` erfasst zusätzlich Avalonias Messwerte für Ziel-Update und Zeichenarbeit, Animationscallbacks und die native Texturfreigabe des Produzenten. Die Windows-11-Uhr wird passiv und nur während des Messfensters beobachtet. Ihre Signale sind von den tatsächlichen Avalonia-Aufrufen getrennt. Die Meter für die Zeichenarbeit umfassen die Arbeit innerhalb der Ausgabefläche. Native Aufrufe zur Einrichtung und zum Abschluss der Fläche liegen außerhalb dieser Messung. [Windows-Compositor-Uhr](https://learn.microsoft.com/en-us/windows/win32/directcomp/compositor-clock/compositor-clock)

#### Vergleich der Windows-Animationstakte

Die Läufe auf Intel Arc 140T verwenden dieselbe synthetische 1080p30-Datei, acht unabhängige Decoder, die Full-HD-Komposition und zwei Fenster zu 640 × 360 Pixeln. Neue Ausgabeframes zählen erstmals gezeichnete GPU-Rendergenerationen pro Fenster. Der passive Windows-Takt wird unabhängig vom Zeichenpfad des Prozesses gemessen.

| Lauf | Dauer | Neue Ausgabeframes/s je Fenster | Größter Bildabstand | Größter Abstand der Animationsaufrufe | Größter Abstand der Windows-Takte |
| --- | ---: | ---: | ---: | ---: | ---: |
| [DirectComposition, durchgehende Animation](../artifacts/performance/benchmark-5e0ed3bbbd3241d6b74012a9e8cbfcaa/benchmark.json) | 60 s | 59,73 | 36,39 ms | 33,87 ms | 33,47 ms |
| [DirectComposition, Parken und versuchsweise höhere Priorität](../artifacts/performance/benchmark-8bf778960c60447a815c21c499074d1b/benchmark.json) | 60 s | 59,73 | 36,73 ms | 34,92 ms | 23,22 ms |
| [WinUI, Parken und versuchsweise höhere Priorität](../artifacts/performance/benchmark-ea3a026259994f0397ac473c42e0ea2b/benchmark.json) | 60 s | 59,70–59,72 | 48,94 ms | 48,17 ms | 26,66 ms |
| [WinUI-Probelauf](../artifacts/performance/benchmark-a131a4ace33248e28a127eee14da36c8/benchmark.json) | 24 s | 58,63 | 94,26 ms | 97,24 ms | — |
| [Finaler Entwicklungsbuild, DirectComposition](../artifacts/performance/benchmark-205d1b1ab6fa4ed1a4c512faa205e91d/benchmark.json) | 60 s | 58,75–58,77 | 39,69 ms | 35,94 ms | 35,89 ms |
| [Wiederholung des finalen Entwicklungsbuilds](../artifacts/performance/benchmark-2e0a11d9a7724c6fb686732cc6313f1e/benchmark.json) | 60 s | 59,07 | 79,92 ms | 82,63 ms | 57,95 ms |

Die beiden DirectComposition-Läufe mit normaler und angehobener Priorität zeichneten jeweils 3.584 neue Bilder je Fenster. Die höhere Priorität brachte in diesem Vergleich keinen Vorteil. Im Versuch mit angehobener Priorität lag ein Bild bei 24,903 s bereits bereit. Die passive Windows-Uhr meldete bei 24,909 s einen Takt. Der folgende Avalonia-Animationsaufruf wurde erst bei 24,927 s erfasst. Im finalen Lauf war ein Bild bei 7,543 s bereit. Der nächste beobachtete Windows-Takt lag bei 7,559 s und der Avalonia-Animationsaufruf bei 7,564 s. Der Windows-Takt und der Aufruf im Prozess können damit auch bei fertig produziertem Bild auseinanderfallen. Im kurzen WinUI-Lauf lag ein fertiges Bild 83,89 ms bis zur Übernahme bereit. DirectComposition bleibt der Standard. Gleichmäßige Ausgabeframes im 16,7-ms-Takt bleiben offen.

### DXGI-Texturübergabe mit D3D11-Fences

In der archivierten 79,92-ms-Lücke bei acht Videolayern und zwei Ausgängen lag das fertig produzierte Bild 8,14 ms im Übergabeplatz. Nach der Übernahme im Animationsaufruf vergingen 64,14 ms zwischen Eintritt und Rückkehr von `IDXGIKeyedMutex::AcquireSync`. Gemessen wurde die verstrichene Aufrufzeit einschließlich möglicher Thread-Unterbrechungen. Der Aufruf verwendete einen Timeout von null. Avalonias betroffener Renderdurchlauf dauerte 65,07 ms, und die passive Windows-Uhr zeigte zeitgleich einen Abstand von 57,23 ms zwischen zwei Signalen. [Archivierter Lastlauf](../artifacts/performance/benchmark-2e0a11d9a7724c6fb686732cc6313f1e/benchmark.json) · [DXGI-Texturübernahme](https://learn.microsoft.com/en-us/windows/win32/api/dxgi/nf-dxgi-idxgikeyedmutex-acquiresync)

DirectComposition und WinUI verwenden im Direktpfad jetzt gewöhnliche gemeinsam nutzbare D3D11-Texturen. Der Produzent meldet ein Bild erst nach seinem Schreib-Fence zur Anzeige an. Skia zeichnet die importierte Textur direkt. Beim Ablösen signalisiert der Renderthread für den alten Puffer ein Lese-Fence auf Skias D3D11-Gerät. Alle Spiegel desselben Compositors wählen dasselbe Bild pro Takt. Ihre vorherigen Zeichenbefehle liegen beim Ablösen bereits in der GPU-Warteschlange. Der reguläre ANGLE-Flush am Ende der Fensterzeichnung reicht das Signal ein. Beim Verwerfen einer sichtbaren Ausgabe außerhalb der Zeichnung reicht der Renderthread das Signal unmittelbar ein. [Avalonia-Renderreihenfolge](https://github.com/AvaloniaUI/Avalonia/blob/12.1.5/src/Avalonia.Base/Rendering/Composition/Server/ServerCompositor.cs) · [ANGLE-Ausgabesitzung](https://github.com/AvaloniaUI/Avalonia/blob/12.1.5/src/Avalonia.OpenGL/Egl/EglGlPlatformSurfaceBase.cs) · [D3D11-Fence-Signal](https://learn.microsoft.com/en-us/windows/win32/api/d3d11_3/nf-d3d11_3-id3d11devicecontext4-signal)

Ein Puffer wird erst nach seiner Rückgabe durch den Renderthread und dem Abschluss seines GPU-Lese-Fence wieder beschrieben. Vor dem Lesen verworfene Bilder benötigen kein Lese-Fence. Sind alle vier Puffer belegt, bleibt das zuletzt gezeichnete Bild sichtbar und die Produktion prüft die verfügbaren Puffer erneut. Bei einem Fehler im direkten Texturimport wird zunächst der Direktpfad mit DXGI-Keyed-Mutex versucht, danach der Snapshot-Pfad. [D3D11-Fortschrittsabfrage](https://learn.microsoft.com/en-us/windows/win32/api/d3d11_3/nf-d3d11_3-id3d11fence-getcompletedvalue)

`-KeyedTextureOutput` schaltet beim selben Build und Windows-Backend auf den bisherigen direkten Mutex-Transport. Der Benchmark bestätigt dafür den aktiven Pfad `keyed` pro Fenster. Der neue Pfad wird als `fence` ausgewiesen. `-TraceHandoffs` misst weiterhin die Dauer nativer Mutex-Aufrufe im Vergleichslauf und erfasst im neuen Pfad `ReaderSignalStart` bis `ReaderSignalEnd` sowie die Zeit bis zur beim Produzenten beobachteten Wiederverwendbarkeit `ReaderFenceReturned`. Verglichen werden neue Ausgabebilder je Fenster, ihre längsten Abstände und die Anzahl der Abstände über 25 ms. Die Messung endet im Renderprozess.

```powershell
./scripts/Measure-Performance.ps1 -EightLayersOnly -TraceHandoffs -SampleSeconds 60 -CompositionBackend dcomp
./scripts/Measure-Performance.ps1 -EightLayersOnly -TraceHandoffs -SampleSeconds 60 -CompositionBackend dcomp -KeyedTextureOutput
```

Vier 60-Sekunden-Läufe unter DirectComposition nutzten denselben Build, acht synthetische Full-HD-Videolayer und zwei 640 × 360 große Fenster. Die Reihenfolge wurde im zweiten Durchgang umgekehrt. Die Fenster teilten das fertig gerenderte Bild. Beide meldeten den jeweils erwarteten Transport und null Wartevorgänge auf belegte Exportpuffer.

| Transport und Lauf | Neue Bilder/s je Fenster | Maximale Abstände je Fenster | Abstände über 25 ms je Fenster |
| --- | ---: | ---: | ---: |
| [Fence, erster Lauf](../artifacts/performance/benchmark-e7f4a8473456454482229275d4450ed0/benchmark.json) | 59,88 / 59,88 | 36,47 / 34,63 ms | 41 / 11 |
| [Keyed Mutex, erster Lauf](../artifacts/performance/benchmark-63a737b1c74b4b3a89ca6702858a1e04/benchmark.json) | 59,73 / 59,73 | 34,88 / 35,33 ms | 18 / 17 |
| [Keyed Mutex, zweiter Lauf](../artifacts/performance/benchmark-c1d13c77f1d54017971244b8142d2706/benchmark.json) | 59,92 / 59,92 | 28,05 / 26,19 ms | 8 / 4 |
| [Fence, zweiter Lauf](../artifacts/performance/benchmark-c6c0608ca54c4861a128fe2baea06889/benchmark.json) | 59,55 / 59,55 | 69,07 / 68,48 ms | 31 / 27 |

Die Fence-Läufe protokollierten keine Mutex-Aufrufe im Direktpfad. Die Messreihen zeigen weiterhin Schwankungen beim Abstand neuer Bilder. In der größten verbliebenen Lücke des zweiten Fence-Laufs vergingen 33,54 ms zwischen der Meldung des Schreib-Fence und der Bearbeitung auf dem UI-Dispatcher, danach 23,36 ms zwischen Bereitstellung im Übergabeplatz und Übernahme durch Avalonias Animationstakt. Das Signal des Lese-Fence in diesem Abschnitt dauerte 0,31 ms. Der Vergleich zeigt keinen durchgehend eingehaltenen 16,7-ms-Takt. [Trace des zweiten Fence-Laufs](../artifacts/performance/benchmark-c6c0608ca54c4861a128fe2baea06889/benchmark.json)

Die zusätzlichen Läufe mit `-IndependentSnapshots` prüften separat bereitgestellte Texturen. Die Ausgabewege liefen in beiden Modi durch. Windows meldete dabei `STATUS_GRAPHICS_PRESENT_OCCLUDED` und lieferte dem passiven Messpunkt keine nativen Takte. Beide Varianten erreichten in dieser Situation 3,83 neue Bilder pro Sekunde je Fenster. Auch nach einer temporären Windows-Anforderung für einen aktiven Bildschirm blieb dieser Status bestehen. Das Benchmarkskript meldet den Status als Warnung für den Kadenzvergleich. [Fence](../artifacts/performance/benchmark-6aa4652f41c84205b7dfa5f91381bfd5/benchmark.json) · [Keyed Mutex](../artifacts/performance/benchmark-c691d8afe4bf43179ae18497b2e1cdd8/benchmark.json) · [Windows-Compositor-Takt](https://learn.microsoft.com/en-us/windows/win32/api/dcomp/nf-dcomp-dcompositionwaitforcompositorclock)

### UI-Dispatcher und Bildübernahme im Avalonia-Takt

In der langen 69,07-ms-Lücke des vorigen Fence-Laufs ging die Schreib-Fence-Meldung für Bild 3615 bei 58.456,77 ms ein. Der UI-Dispatcher bearbeitete sie bei 58.490,32 ms. Das Bild lag bis zum Animationsaufruf bei 58.513,70 ms im Übergabeplatz. Der vorherige Frame war bei zwei Zeichenaufrufen in dieser Lücke weiter sichtbar. Der neue Frame erschien je Fenster erst 68,48 bzw. 69,07 ms nach dem vorigen neuen Frame. [Archivierter Trace](../artifacts/performance/benchmark-c6c0608ca54c4861a128fe2baea06889/benchmark.json)

Bei einer bereits sichtbaren, kompatiblen Direktausgabe bereitet der UI-eigene GL-Kontext den Übergabe-Eintrag beim Absenden der Textur vor. Der dedizierte Fence-Wartethread prüft den Abschluss und kann das unveränderliche Bild direkt im Übergabeplatz anbieten. GL, Projektzustand, Zuordnung der Spiegel und Freigabe nativer Texturen bleiben bei ihren jeweiligen Eigentümern. Die atomare Auswahl verwirft veraltete Angebote bei geänderter Ausgabegeometrie, Projekt, Profil, Testmuster, Blackout oder Schließen. Der Puffer bleibt bis zum Abschluss der Lesezugriffe geschützt. [D3D11-Fortschritt](https://learn.microsoft.com/en-us/windows/win32/api/d3d11_3/nf-d3d11_3-id3d11fence-getcompletedvalue)

UI-Bearbeitung der Fertigmeldungen und GL-Produktion laufen in getrennten Dispatcher-Aufrufen. Die Fertigmeldungen werden je Compositor zusammengefasst und mit `Normal` priorisiert. Der nächste `Render`-Aufruf prüft die verfügbaren Bilder aller betroffenen Ausgänge vor dem ersten GL-Auftrag. Avalonias Renderthread kann ein spät eintreffendes Bild noch beim ersten passenden Vollbild-Zeichnen desselben Takts übernehmen. Die Auswahl gilt für sämtliche Spiegel. Der Folgeauftrag des Fence-Pfads startet nach dem Lese-Fence-Signal des alten Bilds und nach dem Zeichenaufruf für das neue Bild. Bis zu zwei zusätzliche Zeichenversuche decken ein erwartetes Folgebild ab. Danach parkt der Animationsaufruf bei leerem Übergabeplatz ohne weitere Zeichenarbeit. [Avalonia-Dispatcher](https://docs.avaloniaui.net/docs/app-development/threading) · [Custom Visuals und Renderthread](https://docs.avaloniaui.net/docs/graphics-animation/custom-rendering)

`-LegacyOutputScheduling` verwendet im selben Build die bisherige Dispatcher- und Bildauswahl. Der Trace erfasst native Mailbox-Publikationen, die Wartestrecke bis zum Dispatcher sowie für jedes Fenster die fünf größten Abstände zwischen tatsächlich neuen Bildern mit Fence-Werten. Die Bildkadenz hat einen eigenen begrenzten Messpuffer, der ihren Überlauf getrennt ausweist. Ein erneut gezeichnetes Bild bleibt in der Statistik der Zeichenvorgänge sichtbar.

```powershell
./scripts/Measure-Performance.ps1 -EightLayersOnly -TraceHandoffs -SampleSeconds 60 -CompositionBackend dcomp
./scripts/Measure-Performance.ps1 -EightLayersOnly -TraceHandoffs -SampleSeconds 60 -CompositionBackend dcomp -LegacyOutputScheduling
```

Der Lastvergleich nutzte acht synthetische Full-HD-Videolayer und zwei Ausgabefenster à 640 × 360 Pixel. In beiden 60-Sekunden-Läufen war der native Windows-Kompositionstakt aktiv. Beide Fenster zeichneten dieselbe Ausgabetextur. Die getrennten Kadenzpuffer blieben vollständig.

| Planung | Neue Bilder/s je Fenster | Maximale Abstände je Fenster | Abstände über 25 ms je Fenster |
| --- | ---: | ---: | ---: |
| [Optimiert](../artifacts/performance/benchmark-09c1b29b6b64406f898982be315423ee/benchmark.json) | 59,50 / 59,48 | 40,49 / 37,84 ms | 39 / 33 |
| [Bisherig](../artifacts/performance/benchmark-8145368863d34233a7bb6691f2496801/benchmark.json) | 59,37 / 59,37 | 78,37 / 57,95 ms | 38 / 36 |

Der Fence-Wartethread stellte 3.569 von 3.570 Bildern des führenden Fensters direkt bereit. Die Zeit von der Fence-Meldung zur nativen Bereitstellung lag bei höchstens 0,19 ms. Im größten Aussetzer lagen 24,86 ms zwischen der Bereitstellung und Avalonias Übernahme. Das Lese-Fence-Signal dauerte dort 0,28 ms. Die Messung reicht bis zum Zeichnen im Avalonia-Prozess. Ein konstanter 16,7-ms-Takt bleibt offen. [Trace des optimierten Laufs](../artifacts/performance/benchmark-09c1b29b6b64406f898982be315423ee/benchmark.json)

Der zusätzliche 20-Sekunden-Lauf mit `-IndependentSnapshots` prüfte zwei separat bereitgestellte Texturen bei aktivem Windows-Kompositionstakt. Beide Fenster zeichneten 58,95 neue Bilder/s, mit maximal 70,31 und 73,43 ms Abstand. In dieser gemeinsamen Lücke lagen am ersten Fenster 55,68 ms zwischen dem Beginn seines GL-Auftrags und dem Einreichen des Schreib-Fence. Danach bereitete der UI-Dispatcher den zweiten Ausgang vor und reichte dessen Textur ein. Beide fertigen Bilder gelangten binnen 0,01 ms nach der jeweiligen Fence-Meldung in den Übergabeplatz. [Trace der getrennten Ausgabetexturen](../artifacts/performance/benchmark-dc2d2d70e77542f2873cb6c2366b6b9f/benchmark.json)

### GL-Auftrag bis zum Schreib-Fence bei getrennten Ausgabetexturen

Im archivierten 73,43-ms-Abstand zwischen neuen Bildern folgten zwei Ausgaben mit getrennten Präsentationstexturen aufeinander. Der erste GL-Auftrag für Frame 617 lief bei 8.247,14 ms an und meldete die Submission bei 8.302,82 ms. 55,49 der 55,68 ms lagen im Renderer-Callback. Davon erfasste der damalige Trace 2,51 ms für die Übernahme vorbereiteter Texturen und 0,57 ms für die Medien-Submission. Für die übrige Zeit enthielt der Trace keine einzelnen Messphasen. Der zweite Ausgang startete seinen GL-Auftrag danach. [Archivierter Lastlauf](../artifacts/performance/benchmark-dc2d2d70e77542f2873cb6c2366b6b9f/benchmark.json)

Bei kompatiblen gemappten VJ-Ausgaben erzeugt ein Drawcall die Normalmischung von zwei bis acht Videolayern. Er verwendet die vorhandenen Regeln für vorbereitete Texturen, Ebenendeckkraft, Teiltransparenz und RGBA8-Rundung pro Layer. Der Pfad unterstützt Videos ohne Effekt oder mit einem einfachen Farbpass aus Saturation, Desaturate, Invert, Brightness und Contrast. Andere Ebenenkonstellationen behalten den allgemeinen Renderer. Der Renderer kann die Mischung bei kompatiblen Ausgängen direkt in einem der zwei vorhandenen gemeinsamen Canvas-Puffer erzeugen. Jeder Ausgang führt sein eigenes Mapping, Farbkorrektur, Master und Blackout aus. [D3D11-Freigabe gemeinsamer Texturen](https://learn.microsoft.com/en-us/windows/win32/api/d3d11/nf-d3d11-id3d11device-opensharedresource)

Im ersten längeren Lauf mit der Mehrlayer-Variante trat beim ersten eigenen Mischpass eines bislang lesenden Fensters ein 206,99-ms-Abschnitt in `GlShow` auf. Im aktuellen Stand bereitet jeder kompatible Ausgabekontext das Programm vor seiner ersten Ausgabe mit einem kleinen privaten RGBA8-Draw vor. So kann er bei wechselnder Reihenfolge den Mischpass bereits verwenden. Die Zeit dafür liegt im Öffnen des Fensters. [Zwischenstand mit kaltem Shader](../artifacts/performance/benchmark-6e541a5778d2456b9c72347c398f925c/benchmark.json)

Auf demselben ANGLE-Gerät sichern ein gemeinsames Signal und eine Submission sowohl die Medienzugriffe als auch die fertige Ausgabetextur. Der native Wartethread kann bereits vor dem Flush auf dieses Signal angemeldet werden. Vorbereitete Medien behalten vorhandene Texturimporte. Die GPU-Pufferpflege kontrolliert abgelöste Texturen mit offenen Lesezugriffen. [D3D11-Fence-Signal](https://learn.microsoft.com/en-us/windows/win32/api/d3d11_3/nf-d3d11_3-id3d11devicecontext4-signal) · [D3D11-Flush](https://learn.microsoft.com/en-us/windows/desktop/api/d3d11/nf-d3d11-id3d11devicecontext-flush)

Der Lasttest zeichnet Kontextwechsel, Pufferwahl, Ressourcenpflege, Medienarbeit, Canvas-Übernahme, Komposition, Präsentation, Readback, Fence-Signal und Flush getrennt auf. `slowestGlSubmissions` erfasst je Fenster die fünf längsten Abstände vom Kontextwechsel bis zum abgeschlossenen Flush, jeweils mit Fence-Wert und Zeitanteilen. `-LegacyGlSubmission` schaltet für den Vergleich auf einzelne Videopässe, Canvas-Kopie und separate Medien- und Ausgabe-Fences zurück. `-IndependentSnapshots` fordert getrennte Ausgabetexturen an. `-IndependentCanvases` deaktiviert zusätzlich die gemeinsame Full-HD-Komposition.

```powershell
./scripts/Measure-Performance.ps1 -EightLayersOnly -TraceHandoffs -SampleSeconds 60 -CompositionBackend dcomp -IndependentSnapshots
./scripts/Measure-Performance.ps1 -EightLayersOnly -TraceHandoffs -SampleSeconds 60 -CompositionBackend dcomp -IndependentSnapshots -LegacyGlSubmission
```

Der Vergleich verwendete denselben Build, acht synthetische Full-HD-Videos und zwei Fenster à 640 × 360 Pixel. Beide Fenster hatten getrennte Ausgabetexturen und teilten bei kompatibler Geometrie die Full-HD-Komposition. Windows meldete einen aktiven Kompositionstakt und die Messpuffer liefen nicht über.

| Renderpfad | Neue Bilder/s je Fenster | Größte Bildlücke je Fenster | Längster GL-Auftrag bis `Submitted` je Fenster |
| --- | ---: | ---: | ---: |
| [Optimiert](../artifacts/performance/benchmark-04c20cf37b3849109fef9f5b62a203fa/benchmark.json) | 59,70 / 59,72 | 46,63 / 40,37 ms | 4,67 / 13,10 ms |
| [Bisherig](../artifacts/performance/benchmark-889a405998a245c9b64950e38945ce6d/benchmark.json) | 58,22 / 58,28 | 88,54 / 84,66 ms | 30,19 / 6,10 ms |

Im optimierten Stichprobenfenster entstanden 3.584 direkte Canvas-Renderings und null Canvas-Kopien. Der Vergleichspfad kopierte 3.498 Kompositionen. Beide optimierten Kontexte waren vorgewärmt. Im größten Bildabstand des optimierten Laufs vergingen nach dem Flush 17,59 ms bis zur Schreib-Fence-Meldung und nach der sofortigen Bereitstellung weitere 13,37 ms bis zur Übernahme im Avalonia-Takt. Die Zahlen messen den Weg bis zum Zeichnen im Prozess. Ein durchgehender 16,7-ms-Takt bleibt offen. [Trace des optimierten Laufs](../artifacts/performance/benchmark-04c20cf37b3849109fef9f5b62a203fa/benchmark.json)

Im ergänzenden 20-Sekunden-Lauf renderten beide Fenster auch ihre Full-HD-Komposition separat. Die beiden Ausgänge zeichneten 59,25 und 59,45 neue Bilder/s. Die maximalen Abstände lagen bei 42,15 und 52,18 ms. Beide Renderer verwendeten den Mehrlayer-Shader. [Zwei separat gemischte Full-HD-Kompositionen](../artifacts/performance/benchmark-b0f85c3edbc64ac1b3c2339d13e8a89a/benchmark.json)

### Fence-Wartezeit und Bildübernahme bei getrennten Full-HD-Kompositionen

Im archivierten 52,18-ms-Abstand für Ausgang 2 brauchte der Schreib-Fence nach dem Flush 2,68 ms bis zur Meldung. Die fertige Textur lag ab 18.308,79 ms im Übergabeplatz. Avalonia übernahm sie erst um 18.350,76 ms, nach 41,97 ms. Währenddessen meldete Windows weitere native Takte und Avalonias Renderthread zeichnete Ausgang 1. Beim zweiten Ausgang vergingen nach der Übernahme 4,11 ms bis zum Zeichenmarker, darunter 3,06 ms im Signalaufruf des Lese-Fence. Die Wartephasen um die Fenstertransaktionen lassen sich mit diesem Trace nicht auf einzelne native Aufrufe aufteilen. [Archivierter Lastlauf](../artifacts/performance/benchmark-b0f85c3edbc64ac1b3c2339d13e8a89a/benchmark.json) · [Windows-Compositor-Takt](https://learn.microsoft.com/en-us/windows/win32/api/dcomp/nf-dcomp-dcompositionwaitforcompositorclock)

Die Animation prüft bei leerem Übergabeplatz einmal den Status eines vorliegenden Schreib-Fence. Unmittelbar vor dem ersten vollständigen Zeichnen darf der Renderthread erneut prüfen. Die Abfrage liest den aktuellen Fence-Wert. Eine bestätigte Textur wird über denselben Übergabeplatz veröffentlicht und nach Scope und Bildnummer geprüft. Ein fertig gemeldetes Bild, das nach 24 ms noch im Übergabeplatz liegt, kann einmal eine gezielte Zeichenanforderung auslösen. Zwischen diesen Anforderungen liegen mindestens 100 ms pro Ausgang. Abholung oder Verwerfen beendet die Frist. Ein Einzelfenster darf ein noch ungezeichnetes Bild durch ein neueres fertiges ersetzen. Spiegel teilen weiterhin dieselbe Auswahl pro Takt. [Fence-Wert abfragen](https://learn.microsoft.com/en-us/windows/win32/api/d3d11_3/nf-d3d11_3-id3d11fence-getcompletedvalue) · [Avalonia Custom Visual invalidieren](https://api-docs.avaloniaui.net/docs/Overload_Avalonia_Rendering_Composition_CompositionCustomVisualHandler_Invalidate)

Das Lese-Fence des alten Bilds wird beim Bildwechsel vor dem regulären Ziel-Flush signalisiert. Der nächste Produzentenauftrag folgt nach dem neuen Zeichenaufruf. Bereits bestätigte Leseabschlüsse können wiederverwendet werden. Bei einem vollständig belegten Ausgabering kann der vorhandene Wartethread auf das erste registrierbare Lese-Fence-Ereignis reagieren. Die Textur hält dessen Handle bis zur bestätigten Fertigstellung oder zur Freigabe des Fence. Ein Ausgang meldet höchstens eine offene Rückgabe an. [Fence-Ereignis anmelden](https://learn.microsoft.com/en-us/windows/win32/api/d3d11_3/nf-d3d11_3-id3d11fence-seteventoncompletion)

`-LegacyFenceHandoff` behält im selben Build den nativen Schreib-Fence-Wartethread und die bisherige Bildübernahme bei. Die Meldungen `FenceObservedOnRender`, `FencePollGpuReady` und `MailboxDrawWake` unterscheiden Render-Abfragen, durch Abfrage bestätigte Bilder und gezielte Zeichenanforderungen. Beide Vergleichsläufe deaktivieren sowohl die gemeinsame Full-HD-Komposition als auch die gemeinsame Ausgabetextur.

```powershell
./scripts/Measure-Performance.ps1 -EightLayersOnly -TraceHandoffs -SampleSeconds 60 -CompositionBackend dcomp -IndependentSnapshots -IndependentCanvases
./scripts/Measure-Performance.ps1 -EightLayersOnly -TraceHandoffs -SampleSeconds 60 -CompositionBackend dcomp -IndependentSnapshots -IndependentCanvases -LegacyFenceHandoff
```

Ein Zwischenstand mit 15,5 ms bis zur Zeichenanforderung erzeugte im wiederholten 60-Sekunden-Lauf zusammen 205 zusätzliche Anforderungen an beide Fenster. Die höchste Bildlücke lag bei 65,21 ms, die bisherige Variante im vorangegangenen Lauf bei 68,38 ms. Gleichzeitig sank die Rate neuer Bilder von 56,78–56,87 auf 54,07–54,22 pro Sekunde. Daraus folgten die längere Frist, die Mindestpause und die Rückkehr zur bisherigen Position des Lese-Fence-Signals vor dem neuen Zeichenaufruf. [Zwischenstand](../artifacts/performance/benchmark-9dea00ee04c84f7490bc32b84688b521/benchmark.json) · [Bisherige Variante](../artifacts/performance/benchmark-8f3c3678e2ff47b5b791ae755bb9632e/benchmark.json)

Im finalen 60-Sekunden-Vergleich unter DirectComposition nutzten beide Läufe denselben Build, acht synthetische Full-HD-Videolayer und zwei getrennte Full-HD-Kompositionen mit getrennten Ausgabetexturen. Die nativen Windows-Takte waren in beiden Läufen aktiv und die Messpuffer erfassten den vollständigen Zeitraum.

| Bildübergabe | Neue Bilder/s je Fenster | Größte Bildlücke je Fenster | Übergabeplatz bis Übernahme (P95) |
| --- | ---: | ---: | ---: |
| [Optimiert](../artifacts/performance/benchmark-b10e762f2ccd427ead67489b2351bf0d/benchmark.json) | 59,45 / 59,55 | 90,93 / 90,68 ms | 9,26 / 10,07 ms |
| [Bisherig](../artifacts/performance/benchmark-d0a87d853f6b4c9fbb3216ca7016a424/benchmark.json) | 59,60 / 59,63 | 34,51 / 36,85 ms | 9,41 / 10,25 ms |

Der finale optimierte Lauf bestätigte zwei Bilder über die Render-Abfrage und löste eine zusätzliche Zeichenanforderung aus. Beide Fenster hatten in der größten gemeinsamen Lücke ihre Bilder bereits übernommen. Von der Übernahme bis zum Zeichnen vergingen am ersten Fenster 79,81 ms und am zweiten 76,51 ms. Der Vergleich zeigt einen etwas kürzeren Weg vom Übergabeplatz bis zur Übernahme im 95. Perzentil. Ein konstant eingehaltener 16,7-ms-Takt bleibt offen. [Trace des optimierten Laufs](../artifacts/performance/benchmark-b10e762f2ccd427ead67489b2351bf0d/benchmark.json)

Im zusätzlichen 30-Sekunden-Lauf desselben Entwicklungsstands unter WinUI zeichneten die Fenster 57,00 und 57,10 neue Bilder/s mit größten Abständen von 69,23 und 67,83 ms. Die passive Windows-Taktprobe war auch in diesem Lauf aktiv. [WinUI-Lastlauf](../artifacts/performance/benchmark-d85ede73062e43ff94529041c21c8df0/benchmark.json)

### Avalonia-Renderphase nach der Bildübernahme

Im archivierten 90,93-ms-Aussetzer hatte Avalonia beide Texturen im selben Takt übernommen. Am zuerst abgearbeiteten Fenster (Ausgang 2) lagen 74,37 ms zwischen Ende des Ziel-Updates und Beginn des gemessenen Avalonia-Zeichenkörpers. Der Fenster-Zeichenmarker folgte 76,51 ms nach der Übernahme, der des zweiten Fensters (Ausgang 1) nach 79,81 ms. Avalonia erfasst `TargetRender` erst nach dem Anlegen des Zeichenkontexts. Im Archiv bleiben die native Zielübernahme, ANGLE/Skia und die Zeitplanung des Renderthreads innerhalb dieser Lücke offen. [Archivierter Lastlauf](../artifacts/performance/benchmark-b10e762f2ccd427ead67489b2351bf0d/benchmark.json) · [Avalonia 12.1.5 Renderziel](https://github.com/AvaloniaUI/Avalonia/blob/12.1.5/src/Avalonia.Base/Rendering/Composition/Server/ServerCompositionTarget.cs)

Beim Bildwechsel verwendet das Custom Visual das beim Lesezugriff geprüfte Skia-Bild weiter. Das alte Lese-Fence nutzt den bereits geprüften Skia-Kontext desselben Renderziels. Bei Kontextwechseln und der Freigabe außerhalb des laufenden Zeichenvorgangs bleibt die vollständige Prüfung aktiv. Der reguläre Ziel-Flush reicht die Arbeit ein.

Wenn ein einzelnes Ausgabefenster ein übernommenes Bild nach 28 ms noch nicht gezeichnet hat, kann der vorhandene Fence-Wartethread die Produktion genau eines Folgebilds über den UI-Owner anfordern. Voraussetzung sind dieselbe Ausgabeidentität, ein freier Texturslot und ein leerer Übergabeplatz. Erst ein neuer Zeichenaufruf gibt eine weitere Vorproduktion frei. Ist das Folgebild beim vollständigen Zeichnen fertig, kann die bestehende Auswahl auf das neuere Bild wechseln. Spiegel behalten ihre gemeinsame Bildwahl. Blackout, Größenwechsel und Schließen entwerten offene Anforderungen.

Fluxelier priorisiert unter Windows Avalonias DXGI-Swapchain. Sie hält ihr ANGLE-Ziel zwischen Größenwechseln und reicht die GPU-Arbeit vor `Present` ein. Mit demselben Adapter kann das Custom Visual die vorhandenen GPU-Ausgabetexturen direkt lesen. Avalonia kann auf DirectComposition, WinUI oder Redirection ausweichen. `VIDEOMIXER_COMPOSITION_BACKEND=dcomp` oder `winui` priorisiert bei Bedarf den gewählten Windows-Pfad. [Avalonia 12.1.5 DXGI-Ziel](https://github.com/AvaloniaUI/Avalonia/blob/12.1.5/src/Windows/Avalonia.Win32/DirectX/DxgiRenderTarget.cs)

`-LegacyAvaloniaRender` dient dem Vergleich im selben Entwicklungsbuild. `TargetPreRender` misst die Lücke nach dem Ziel-Update je Fenster. `TargetSurfaceAcquire` und `TargetSurfaceRelease` erfassen bei DirectComposition und WinUI die native Oberflächensitzung. `VisualRenderStart`, `VisualLeaseReady`, `VisualImageReady`, `VisualDrawIssued` und `VisualLeaseReleased` teilen die Zeit im Custom Visual auf. Die native Freigabemessung umfasst bei DirectComposition auch den fensterbezogenen Commit. Die Zeitwerte messen Anwendungscode und blockierende Aufrufe auf der CPU. [DirectComposition BeginDraw](https://learn.microsoft.com/en-us/windows/desktop/api/dcomp/nf-dcomp-idcompositionsurface-begindraw) · [DirectComposition EndDraw](https://learn.microsoft.com/en-us/windows/win32/api/dcomp/nf-dcomp-idcompositionsurface-enddraw)

```powershell
./scripts/Measure-Performance.ps1 -EightLayersOnly -TraceHandoffs -SampleSeconds 60 -CompositionBackend dcomp -IndependentSnapshots -IndependentCanvases
./scripts/Measure-Performance.ps1 -EightLayersOnly -TraceHandoffs -SampleSeconds 60 -CompositionBackend dcomp -IndependentSnapshots -IndependentCanvases -LegacyAvaloniaRender
./scripts/Measure-Performance.ps1 -EightLayersOnly -TraceHandoffs -SampleSeconds 60 -IndependentSnapshots -IndependentCanvases
```

#### Vergleich unter Last

Die Läufe verwenden acht synthetische Full-HD-Videoebenen bei 30 fps Quellrate, zwei getrennte Full-HD-Kompositionen und getrennte Ausgabetexturen. Alle Zeitwerte stammen aus der Anwendung. Die Rate zählt neue Ausgabetexturen im Zeichenpfad. Scanout folgt dem Windows- und Monitortakt.

| Renderpfad | Neue Bilder/s je Fenster | Größte Bildlücke je Fenster | Vorbereitung des Renderziels (P95) |
| --- | ---: | ---: | ---: |
| [DirectComposition, archivierte 90,9-ms-Messung](../artifacts/performance/benchmark-b10e762f2ccd427ead67489b2351bf0d/benchmark.json) | 59,45 / 59,55 | 90,93 / 90,68 ms | — |
| [DirectComposition, neuer Pfad](../artifacts/performance/benchmark-a919198686f04b05b2de47cf26a5f8c7/benchmark.json) | 58,63 / 58,68 | 176,76 / 173,00 ms | 0,98 / 1,68 ms |
| [DirectComposition, `-LegacyAvaloniaRender`](../artifacts/performance/benchmark-ed9b94c24a19439a91c371a3180ef67f/benchmark.json) | 59,70 / 59,70 | 45,09 / 47,41 ms | 0,87 / 1,32 ms |
| [DXGI, explizit gewählt](../artifacts/performance/benchmark-8cceab46fea14eecbb2bbf792e929b30/benchmark.json) | 59,62 / 59,47 | 38,06 / 35,14 ms | 0,10 / 0,25 ms |
| [Automatischer Start, DXGI aktiv](../artifacts/performance/benchmark-9001a35086fd4792a2a46f4acc4899d1/benchmark.json) | 59,88 / 59,87 | 35,66 / 33,65 ms | 0,11 / 0,29 ms |

In der längsten neuen DirectComposition-Lücke blieben beide fertigen Texturen rund 142 ms im Übergabeplatz. Avalonia begann die beiden Animationen erst danach. Das native `BeginDraw` blieb am zuerst abgearbeiteten Fenster unter 0,1 ms und dauerte im gesamten Lauf höchstens 1,08 ms. Als Avalonias Renderloop an der zweiten Ausgabe ankam, hatte die erste zusätzlich 14,91 ms im Signalaufruf ihres alten Lese-Fence gebraucht. Die Vorproduktion griff in diesem Lauf einmal je Fenster bei anderen Lücken. [DirectComposition-Trace](../artifacts/performance/benchmark-a919198686f04b05b2de47cf26a5f8c7/benchmark.json)

In beiden DXGI-Läufen nutzten beide Ausgänge den direkten Fence-Pfad. Beim automatischen Start gab es 12 beziehungsweise 9 Lücken über 25 ms. Der Messlauf unterschreitet die archivierte Spitze deutlich. Einzelne Intervalle überschreiten weiterhin das 16,7-ms-Budget. [Lastlauf mit automatischem Start](../artifacts/performance/benchmark-9001a35086fd4792a2a46f4acc4899d1/benchmark.json)

### DXGI-Frame-Pacing für unabhängig gerenderte Ausgänge

Im archivierten 35,66-ms-Bildabstand waren beide Folgebilder bei 39.518,46 und 39.521,81 ms fertig. Avalonia übernahm sie bei 39.532,13 ms. Ausgang 2 zeichnete zuerst und verbrachte 7,14 ms im Signalaufruf seines alten D3D11-Lese-Fence. Sein nächster GL-Auftrag signalisierte den Schreib-Fence von 39.540,45 bis 39.545,37 ms. In diesem Zeitraum begann Ausgang 1 zu zeichnen und brauchte weitere 2,20 ms für seinen eigenen Lese-Fence. Andere archivierte Lücken von etwa 33 ms entstanden zwischen zwei Animationsaufrufen, obwohl beide Bilder bereitlagen. [Archivierter Lastlauf](../artifacts/performance/benchmark-9001a35086fd4792a2a46f4acc4899d1/benchmark.json) · [D3D11 Fence-Signal](https://learn.microsoft.com/en-us/windows/win32/api/d3d11_3/nf-d3d11_3-id3d11devicecontext4-signal)

DXGI-Ausgänge mit getrennten Bildströmen melden sich für die gemeinsame Freigabe ihrer nächsten Produktion an, wenn Avalonia bereits in demselben Takt ein frisches Bild übernommen hat. Der UI-Owner erhält die Folgeaufträge zusammen am Ende des tatsächlichen Render-Callbacks, nach dem nativen `Present` beider Fenster. Der vorhandene Scheduler prüft dann alle Ausgänge vor dem ersten GL-Auftrag und produziert in der Zeichnungsreihenfolge. So erhält das zuerst gezeichnete Fenster seinen Folgeauftrag zuerst. Ein Fenster, dessen Zeichenaufruf ausfällt, hält den Folgeauftrag seines Nachbarn nur bis zum Ende desselben Durchlaufs auf. Es nimmt nach einem tatsächlichen Zeichenvorgang wieder an der gemeinsamen Freigabe teil. Bis zu vier Texturslots pro Ausgang und ein vorliegender Folgeauftrag je Fenster begrenzen den Speicher. Einzelne Fenster und Backends ohne passenden Render-Callback starten ihre Folgeaufträge direkt.

Der Benchmark zeichnet den tatsächlichen DXGI-Callback (`DxgiCallback`) nach Avalonias nativem Warten auf. Der Abstand zweier Callbacks umfasst auch Thread-Zeitplanung und die Arbeit im vorherigen Callback. `TargetSurfaceAcquire` misst die Zielvorbereitung, `TargetSurfaceRelease` den EGL-Abschluss einschließlich `Present`. Die Messpunkte beschreiben die CPU-Aufrufe des Renderpfads. [DXGI WaitForVBlank](https://learn.microsoft.com/en-us/windows/win32/api/dxgi/nf-dxgi-idxgioutput-waitforvblank) · [Avalonia 12.1.5 DXGI-Verbindung](https://github.com/AvaloniaUI/Avalonia/blob/12.1.5/src/Windows/Avalonia.Win32/DirectX/DxgiConnection.cs)

```powershell
./scripts/Measure-Performance.ps1 -EightLayersOnly -TraceHandoffs -SampleSeconds 60 -CompositionBackend dxgi -IndependentSnapshots -IndependentCanvases -LegacyDxgiPacing
./scripts/Measure-Performance.ps1 -EightLayersOnly -TraceHandoffs -SampleSeconds 60 -CompositionBackend dxgi -IndependentSnapshots -IndependentCanvases
```

Ein Zwischenstand gab beide Folgeaufträge bereits nach dem letzten Skia-Lease frei. Unter Last erreichte er 53,65 und 52,48 neue Bilder/s bei Spitzen von 152,87 und 163,98 ms. In diesem Lauf dauerten auch Zielabschlüsse und einzelne gemessene Zeichenkörper deutlich länger. Die Freigabe am Ende des tatsächlichen Render-Callbacks ersetzt diese Variante. [Zwischenstand](../artifacts/performance/benchmark-6f1a7fd71c554b6e8ad4cf22bf3d01e8/benchmark.json)

Die Läufe verwenden acht synthetische 1080p30-Videolayer, zwei getrennte Full-HD-Kompositionen und zwei unabhängige DXGI-Ausgabetexturen. Die Ausgabezahl zählt neue, im jeweiligen Fenster gezeichnete Texturen. Die Ergebnisse variieren auch im Referenzpfad mit einzeln freigegebenen Folgeaufträgen.

| Renderpfad | Neue Bilder/s je Fenster | Größte Bildlücke je Fenster | Lücken über 25 ms je Fenster |
| --- | ---: | ---: | ---: |
| [Archivierter Start über DXGI](../artifacts/performance/benchmark-9001a35086fd4792a2a46f4acc4899d1/benchmark.json) | 59,88 / 59,87 | 35,66 / 33,65 ms | 12 / 9 |
| [Einzelne Freigabe, Vergleichslauf 1](../artifacts/performance/benchmark-b2e7c5e99f57437cb1bccc2d5a850ab2/benchmark.json) | 58,78 / 58,65 | 41,09 / 38,05 ms | 98 / 84 |
| [Einzelne Freigabe, Vergleichslauf 2](../artifacts/performance/benchmark-f18b331583bb4f7cb9506a4e84a7a7f3/benchmark.json) | 54,77 / 55,10 | 102,60 / 91,23 ms | 327 / 257 |
| [Freigabe nach `Present`, frühere Auftragsreihenfolge](../artifacts/performance/benchmark-d34df0fa5eeb4e10870c147e9433b366/benchmark.json) | 59,27 / 57,98 | 50,30 / 50,67 ms | 54 / 116 |
| [Freigabe nach `Present` in Zeichnungsreihenfolge](../artifacts/performance/benchmark-ef1e71ec3ac640b192b13d6ea8721a52/benchmark.json) | 59,80 / 59,77 | 34,29 / 33,70 ms | 12 / 14 |

Im finalen Lauf wurden je Fenster 3.560 Folgeaufträge gemeinsam freigegeben. Bei der längsten Lücke von Ausgang 1 endete der vorherige DXGI-Callback bei 37.979,51 ms. Der in diesem Takt zuerst gezeichnete Ausgang 2 startete seinen GL-Auftrag um 37.979,65 ms, Ausgang 1 um 37.981,82 ms. Beide Texturen lagen bis 37.988,90 ms bereit. Der nächste DXGI-Callback begann bei 38.009,99 ms und damit 33,53 ms nach Beginn des vorherigen. Der vorherige Callback selbst dauerte 3,05 ms. [Finaler Trace](../artifacts/performance/benchmark-ef1e71ec3ac640b192b13d6ea8721a52/benchmark.json)

Der finale Lauf lag bei den langen Bildabständen unter beiden neu erfassten Referenzläufen. Gegenüber dem früheren Archiv sank die Spitze am ersten Fenster um 1,37 ms. Am zweiten Fenster blieb sie rund 33,7 ms. Der Takt überschritt in beiden Fenstern zeitweise das 16,7-ms-Budget. [Finaler Trace](../artifacts/performance/benchmark-ef1e71ec3ac640b192b13d6ea8721a52/benchmark.json) · [Früheres Archiv](../artifacts/performance/benchmark-9001a35086fd4792a2a46f4acc4899d1/benchmark.json)

### Gleichmäßiger DXGI-Rendertakt bei 60 Hz

Im archivierten Lauf begannen drei aufeinanderfolgende DXGI-Aufrufe erst nach 32,91, 33,41 und 33,53 ms. Die vorherigen Aufrufe selbst dauerten 1,07, 1,02 und 3,05 ms. Beide Texturen lagen jeweils mindestens 21 ms vor der Wiederaufnahme im Übergabeplatz. Der passive Windows-Compositor-Takt zeigte an denselben Stellen längere Abstände. [Archivierter Lastlauf](../artifacts/performance/benchmark-ef1e71ec3ac640b192b13d6ea8721a52/benchmark.json)

Auf Windows 11 kann der DXGI-Renderthread seinen nächsten Aufruf mit einem hochauflösenden Windows-Timer einleiten. Voraussetzung sind bekannte und nahezu gleiche 60-Hz-Modi auf allen aktiven Anzeigewegen. Die Periode enthält den Bruchteilwert des Anzeigemodus, etwa bei 59,94 Hz. Bei Mischfrequenzen, dynamischen Bildraten, einer abweichenden Avalonia-Anbindung oder Timerfehlern greift das native Warten. Die Anzeigemodi werden während der laufenden Ausgabe außerhalb des Renderthreads erneut geprüft. Bei längerem Stillstand rechnet der Takt vom tatsächlichen nächsten Aufruf weiter und lässt verstrichene Intervalle aus. Avalonia steuert auf diesem Renderthread das Parken, die Ausgabeziele und `Present`. [Windows-Timer](https://learn.microsoft.com/en-us/windows/win32/api/synchapi/nf-synchapi-createwaitabletimerexw) · [QueryDisplayConfig](https://learn.microsoft.com/en-us/windows/win32/api/winuser/nf-winuser-querydisplayconfig) · [Avalonia 12.1.5 DXGI-Verbindung](https://github.com/AvaloniaUI/Avalonia/blob/12.1.5/src/Windows/Avalonia.Win32/DirectX/DxgiConnection.cs)

Der Bericht führt den aktiven Rendertakt und Abstände über 25 ms getrennt für DXGI-Aufrufe und erstmals gezeichnete Ausgabetexturen auf. Passives Windows-Timing dient zum Abgleich. Der Vergleich erfasst die Anwendung und den Compositor-Takt. Die physische Bildausgabe an den Anzeigen erfordert eine separate Messung.

```powershell
./scripts/Measure-Performance.ps1 -EightLayersOnly -TraceHandoffs -SampleSeconds 60 -CompositionBackend dxgi -IndependentSnapshots -IndependentCanvases -NativeDxgiClock
./scripts/Measure-Performance.ps1 -EightLayersOnly -TraceHandoffs -SampleSeconds 60 -CompositionBackend dxgi -IndependentSnapshots -IndependentCanvases
```

Beide 60-Sekunden-Läufe verwendeten denselben Build, acht synthetische 1080p30-Videolayer sowie zwei getrennte Full-HD-Kompositionen und DXGI-Texturen. Die Tabelle nennt die jeweils tatsächlich aktive Taktquelle.

| Takt | DXGI-Aufrufe | DXGI-Abstände über 25 ms | Neue Bilder/s je Fenster | Bildabstände über 25 ms je Fenster | Größter Bildabstand je Fenster |
| --- | ---: | ---: | ---: | ---: | ---: |
| [Natives DXGI-Warten](../artifacts/performance/benchmark-294464220b824f26acf884897ec7f708/benchmark.json) | 3.547 | 35 | 58,75 / 58,83 | 49 / 47 | 96,06 / 105,33 ms |
| [Hochauflösender Rendertakt](../artifacts/performance/benchmark-c253a073a4984b70b7ad0ed7f091b8c9/benchmark.json) | 3.598 | 1 | 59,33 / 59,52 | 41 / 28 | 41,69 / 40,41 ms |

Im zweiten Lauf meldete der parallel beobachtete Windows-Compositor zehn Abstände über 25 ms. Der längste DXGI-Aufrufabstand betrug 25,10 ms und folgte auf einen Renderdurchlauf von 24,81 ms. Bei der längsten neuen Bildlücke am ersten Fenster lag die nächste Textur bei 5.600,55 ms vor, kurz nach der Abfrage im vorherigen Takt. Das Fenster übernahm sie um 5.613,32 ms und zeichnete sie um 5.617,60 ms. Der neue Takt verkürzt die Aufruflücken. Die Wartezeit für fertige GPU-Bilder und einzelne Windows-Ausgabeaufrufe kann das 16,7-ms-Budget weiterhin überschreiten. [Finaler Trace](../artifacts/performance/benchmark-c253a073a4984b70b7ad0ed7f091b8c9/benchmark.json)

### Texturreserve für unabhängige DXGI-Ausgänge

Die Texturreserve ist im Benchmark wählbar. Im regulären Start verwendet Fluxelier den kurzen Übergabepfad mit einem wartenden Bild.

Im archivierten Lauf betrug der größte Abstand zwischen neu gezeichneten Bildern 41,69 ms am ersten Ausgang. Avalonia prüfte den Schreib-Fence bei 5.597,78 ms. Die Fertigmeldung folgte bei 5.600,55 ms, das neue Bild wurde bei 5.617,60 ms gezeichnet. Am zweiten Ausgang verzögerte ein früherer Abschluss der Zieloberfläche um 15,52 ms die Produktion des Folgebilds. [Archivierter Lastlauf](../artifacts/performance/benchmark-c253a073a4984b70b7ad0ed7f091b8c9/benchmark.json)

Ein unabhängiger DXGI-Ausgang kann hinter einem fertigen, noch wartenden Bild genau ein Folgebild in einem vorhandenen Texturning-Slot vorbereiten. Die Reserve öffnet sich für 750 ms, wenn der Ausgang zweimal innerhalb von 500 ms die bisherige Textur zeichnet, während das Folgebild am Zeichentermin noch keinen fertigen Schreib-Fence hat. Der UI-Owner darf die Vorproduktion bei freiem Slot, außerhalb des Avalonia-Renderdurchlaufs und in den ersten 12 ms nach einer neuen Zeichnung beginnen. Jedes neu gezeichnete Bild erlaubt höchstens eine solche Vorproduktion. Das fertige Folgebild wartet, bis das vorausgehende Bild den Übergabeplatz verlassen hat. Hat Avalonia den Vorgänger bereits zum Zeichnen ausgewählt, behält es diese Auswahl innerhalb des Ordnungsfensters. Bei längeren Wartezeiten erhält die aktuellere fertige Textur nach 50 ms Vorrang. Blackout, Größenwechsel und ein neuer Ausgabekontext invalidieren alte Angebote und setzen die Reservefreigabe zurück.

Der Ring bleibt auf vier Texturen begrenzt. Die Reserve kann eine zusätzliche Bildgeneration zwischen GL-Produktion und Zeichnen halten. Der Vergleich misst deshalb auch die Zeit von GL-Zeichenbeginn bis zur ersten Zeichnung dieser Generation im Ausgabefenster. `Draw issued` verwendet dieselben Marker für neu gezeichnete Texturen in beiden Varianten. Die zusätzliche Zeile `Target released` erscheint bei lückenloser Zuordnung zu den nativen DXGI-Zielabschlüssen. Diese Zeitpunkte liegen im Prozess und beschreiben keine physische Anzeige.

```powershell
./scripts/Measure-Performance.ps1 -EightLayersOnly -TraceHandoffs -SampleSeconds 60 -CompositionBackend dxgi -IndependentSnapshots -IndependentCanvases -LegacyDxgiTexturePacing
./scripts/Measure-Performance.ps1 -EightLayersOnly -TraceHandoffs -SampleSeconds 60 -CompositionBackend dxgi -IndependentSnapshots -IndependentCanvases
```

Jeweils acht synthetische 1080p30-Videolayer, getrennte Full-HD-Kompositionen und getrennte DXGI-Texturen mit hochauflösendem Takt. Alle Zahlen bezeichnen neue, im jeweiligen Fenster gezeichnete Texturen. Variante und Referenz innerhalb eines Paares liefen mit demselben Build.

| Lauf | Lücken über 25 ms je Fenster | P99 je Fenster | Größter Bildabstand je Fenster |
| --- | ---: | ---: | ---: |
| [60 s, Referenz](../artifacts/performance/benchmark-57c87c5b037843779ee9634c6a1cc06f/benchmark.json) | 138 / 105 | 33,82 / 34,17 ms | 65,49 / 73,85 ms |
| [60 s, dauerhafte Reserve](../artifacts/performance/benchmark-84afe6f87da343808e8c0c3d3b2dab1b/benchmark.json) | 43 / 23 | 26,42 / 21,63 ms | 74,39 / 106,89 ms |
| [30 s in Gegenreihenfolge, dauerhafte Reserve zuerst](../artifacts/performance/benchmark-2f6a360107b74188995e19675298065c/benchmark.json) | 3 / 4 | 21,38 / 19,09 ms | 52,90 / 42,40 ms |
| [30 s in Gegenreihenfolge, Referenz danach](../artifacts/performance/benchmark-7588cb0519054a0e9ee6312269b702d3/benchmark.json) | 3 / 0 | 18,08 / 17,32 ms | 33,53 / 19,24 ms |
| [60 s, Referenz der bedarfsgesteuerten Reserve](../artifacts/performance/benchmark-5876c869b27247ac9c8342ad6b1e2e67/benchmark.json) | 11 / 6 | 21,59 / 19,36 ms | 33,03 / 33,45 ms |
| [60 s, bedarfsgesteuerte Reserve](../artifacts/performance/benchmark-41b72be099a2482abe09f7f3786d4673/benchmark.json) | 57 / 47 | 32,42 / 31,19 ms | 164,16 / 171,52 ms |

Die dauerhafte Reserve erhöhte im ersten Paar den P95 der Zeit vom GL-Zeichenbeginn bis zur ersten Fensterzeichnung von 21,46 / 17,85 auf 34,04 / 33,02 ms. In der Gegenprobe stieg die Gesamtzahl langer Bildabstände von drei auf sieben. Die bedarfsgesteuerte Reserve reichte 274 / 179 zusätzliche Vorproduktionen ein. In diesem Lauf umfasste ein einzelner DXGI-Callback 155,47 ms, darunter 77,79 ms beim Abschluss des ersten Ziels und 73,54 ms im Zeichenpfad des zweiten Fensters. Die Kontrollmessung am Ende der DXGI-Zieloberfläche ergab für die bedarfsgesteuerte Reserve 58 / 48 lange Abstände bei 9 / 6 in der Referenz. [Finaler Reserve-Trace](../artifacts/performance/benchmark-41b72be099a2482abe09f7f3786d4673/benchmark.json)

## Renderpfad ab 0.52.1

Normal gemischte Datei-Medien mit keinem oder einem unterstützten punktweisen Farbeffekt können Quelle, Effekt und Mischung in einem Durchgang berechnen. Die gewohnten RGBA8-Zwischenschritte werden rechnerisch abgebildet. Übergänge, Loop-Crossfade, A/B-Busse, Effektpipette, temporale und andere Effektketten nutzen den allgemeinen Pfad.

Bei vollständig opaken Datei-Videos in einer 1:1-Komposition kann der SIMD-Pfad vier RGB-Pixel als drei RGBA-Texel hochladen und exakt auslesen. Auflösung und RGB-Werte bleiben erhalten. Der Decoder bereitet den angeforderten Puffer außerhalb der Render-Sperre vor. Die maximal zwei zusätzlichen RGB-Puffer pro Quelle werden bei länger fehlender Anforderung freigegeben. Transparente, skalierte und inkompatible Quellen verwenden RGBA.

Ab 0.52.2 verwenden einfache Datei-Überblendungen den direkten Normalmischpass für beide Zweige. Die bestehende Textur kann der ausgehenden Quelle folgen. Der Renderer mischt beide Ergebnisse über demselben Hintergrund und nutzt dafür ein vorhandenes Arbeitsziel. Übrige Überblendungen verwenden die zusätzlichen Show-Ziele bei Bedarf.

## Gemeinsame GPU-Texturen unter Windows

Die Avalonia-Ausgänge des Prüfstands laufen auf Intel Arc mit ANGLE/D3D11. Sie erhielten verschiedene EGL-Displays und ein GL-Texturname erlaubte keinen Zugriff auf die Texel des anderen Fensters. Avalonia 12.1.5 erstellt in diesem Modus getrennte D3D11-Kontexte. [Avalonia ANGLE-Backend](https://github.com/AvaloniaUI/Avalonia/blob/12.1.5/src/Windows/Avalonia.Win32/OpenGl/Angle/D3D11AngleWin32PlatformGraphics.cs)

Der erste Prüfaufbau benutzte EGL-Pbuffer. Bei `glFlush` las das zweite Fenster im sechsten Durchlauf das fünfte Bild. Darauf folgte ein eigener Direct3D-Fence-Prototyp mit versionierten Texturbytes und asynchroner GPU-Stichprobe. [ANGLE-Handle-Import](https://chromium.googlesource.com/angle/angle/+/HEAD/extensions/EGL_ANGLE_d3d_share_handle_client_buffer.txt)

Ab 0.52.3 öffnen zwei oder mehr lokale ANGLE-Ausgaben auf demselben DXGI-Adapter geeignete Datei-Videoquellen bis Full HD als gemeinsame Direct3D-Texturen. Der direkte Normalmischpfad und die dazugehörige einfache Datei-Überblendung verwenden die aktuelle Quellversion. Eine GPU-Fence pro Ausgabe ordnet die Renderbefehle der getrennten Queues. Der Upload-Pfad braucht weder `glFinish` noch eine CPU-Abfrage, die auf den Abschluss eines Fence-Werts wartet. [D3D11 Wait](https://learn.microsoft.com/windows/win32/api/d3d11_3/nf-d3d11_3-id3d11devicecontext4-wait) · [D3D11 Signal](https://learn.microsoft.com/windows/win32/api/d3d11_3/nf-d3d11_3-id3d11devicecontext4-signal)

Eine einzelne Ausgabe, unterschiedliche Adapter, fehlende Treiberfunktionen oder ein Interop-Fehler führen zu lokalen Uploads. Die Vorschau und Live-Quellen nutzen ihre kontextlokalen Ressourcen. Der Texturpool hält höchstens 32 aktive Ressourcen. Inaktive Texturen werden zeitgesteuert ausgemustert. Beim Wechsel der Ausgabekontexte entsteht ein neuer Pool-Zustand und jede Ausgabe räumt ihre GL-Bindungen im eigenen Callback auf. [ANGLE-D3D11-Geräte](https://chromium.googlesource.com/angle/angle/+/HEAD/extensions/EGL_ANGLE_device_d3d11.txt)

Im Entwicklungsbuild können auch allgemeine VJ-Dateivideopässe und Loop-Überblendungen den gemeinsamen Pool nutzen. Pro Ausgabekontext werden höchstens acht temporäre Texturen angelegt. Der Renderer mappt eine verfügbare Textur ohne blockierendes Warten und kopiert die Pixel unter Beachtung der Zeilenabstände. Die anschließende GPU-Kopie arbeitet aus dem Uploadpuffer, sodass die Framesperre bereits freigegeben ist. Ist kein Puffer frei, übernimmt `UpdateSubresource`. Inaktive Puffer werden nach etwa einer Sekunde freigegeben. [Direct3D Map](https://learn.microsoft.com/en-us/windows/win32/api/d3d11/nf-d3d11-id3d11devicecontext-map) · [Direct3D CopyResource](https://learn.microsoft.com/en-us/windows/win32/api/d3d11/nf-d3d11-id3d11devicecontext-copyresource)

Ein Leser wartet nur auf die letzte Schreiboperation seiner Textur, ein Schreiber auf vorherige Leser derselben Textur. Der Renderer verwendet für bereits abgeschlossene oder in der eigenen Queue berücksichtigte Fence-Werte den vorhandenen Zustand. Wiederholte Bildversionen verwenden die bereits hochgeladene Textur direkt. [Direct3D GetCompletedValue](https://learn.microsoft.com/en-us/windows/win32/api/d3d11_3/nf-d3d11_3-id3d11fence-getcompletedvalue) · [Direct3D Wait](https://learn.microsoft.com/en-us/windows/win32/api/d3d11_3/nf-d3d11_3-id3d11devicecontext4-wait)

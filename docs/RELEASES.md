# Windows-Releases · ab 0.16

Jede neue Version erhält einen lokalen Release-Build unter `artifacts/releases/`. Das aktuelle Paket `Fluxelier-0.73.0-win-x64.zip` enthält `Fluxelier.exe`, `Fluxelier.Node.exe` und die virtuelle Kamera `Fluxelier.VirtualCamera.dll`. ZIP und `.zip.sha256` liegen im selben Releaseverzeichnis. Das ZIP vollständig entpacken und beide EXEs zusammen mit ihren DLLs und Demo-Dateien im selben Ordner belassen. Alte Releaseordner bleiben erhalten. Die Veröffentlichung erfolgt lokal.

## Startvoraussetzungen

Seit 0.20 enthält derselbe Ordner zusätzlich `Fluxelier.Node.exe`. Sie startet den benannten Host-/Render-Modus; `--name`, `--port` und `--no-discovery` sind beschrieben in [NETWORK_NODES.md](NETWORK_NODES.md). Beide EXEs teilen Bibliotheken, Medien und Artwork. Der Release-Test prüft beide Apphosts mit isolierter Runtime, beide Abbruchpfade ohne Runtime sowie Metadaten und Icons. Die publizierte GPU/UI-Suite läuft über den Node-Apphost; ihre Netzwerktests binden ausschließlich Loopback.

Windows x64 mit **Microsoft.NETCore.App 10.0.x**. Die normale .NET 10 Runtime reicht aus; eine passende Desktop Runtime oder ein SDK enthält diese ebenfalls. Andere Hauptversionen oder eine ausschließlich installierte x86-Runtime reichen nicht. Das SDK ist nur für Entwickler/Builds nötig. Passende neuere 10.0-Patches werden verwendet (`LatestPatch`).

Für **Hand Cutout** und die modellbasierten Tiefeneffekte benötigt ONNX Runtime zusätzlich die Microsoft Visual C++ Redistributable für x64, ebenso die MIDI-Bibliothek ab DryWetMidi 9. Das Paket enthält die lokalen Modelle und die CPU-Inferenzbibliotheken. Die Spout-Bridge verwendet Direct3D 11 und setzt SSSE3 voraus. [.NET-Paket](https://www.nuget.org/packages/Microsoft.ML.OnnxRuntime/1.32.0) · [Windows-Voraussetzungen von ONNX Runtime](https://onnxruntime.ai/docs/install/#requirements) · [Spout und modellbasierte Tiefe](SPOUT_DEPTH.md)

Die native Apphost-EXE sucht die installierte Runtime, bevor C# oder Avalonia starten. Fehlt .NET oder das erforderliche Framework, erscheint die Windows-Fehlermeldung mit Version/Architektur und Installationshinweis; der Start bricht ab. Keine eigene verwaltete Prüfung, die selbst erst .NET benötigen würde. Kein automatischer Download oder Installer. Technische Grundlagen: [Microsoft: framework-dependent publishing](https://learn.microsoft.com/en-us/dotnet/core/deploying/) und [App-Startfehler](https://learn.microsoft.com/en-us/dotnet/core/runtime-discovery/troubleshoot-app-launch?pivots=os-windows).

FFmpeg für Video/Bild/GIF und ffprobe für Metadaten werden separat eingerichtet. Eigene Generatoren und lokale Shader funktionieren ohne diese Programme. Das Release enthält nur das ausdrücklich auszuführende optionale Skript `setup/Install-Ffmpeg.ps1`, keine Codec-Binärdateien. Weitere Hinweise: `START_HERE.txt` im Release.

Bei vollständig fehlendem .NET bezeichnet der native Windows-Dialog sein Installationsangebot als „.NET Desktop Runtime“. Diese enthält die benötigte Runtime ebenfalls; die kleinere normale .NET-10-x64-Runtime reicht für Fluxelier aus und ist separat als einzige Runtime getestet.

## Buildablauf

Zusammengehörige Änderungen werden für eine neue Version gesammelt. Dazwischen werden die betroffenen Projekte gebaut und gezielt getestet, bei Shaderänderungen mit einer GPU-Prüfung. Das Release-Skript führt die vollständige Suite für den gesammelten Stand aus.

Entwicklungsrechner mit .NET SDK laut `global.json`, PowerShell 7.2+ und für GPU-Prüfungen interaktiver Windows-Sitzung sowie separat installiertem lokalem FFmpeg:

```powershell
dotnet build Fluxelier.slnx
./scripts/Publish-Release.ps1 -Gpu
```

Der Skriptlauf führt die normalen gesperrten Restore-/Build-/Testprüfungen aus, publiziert mit `Properties/PublishProfiles/Windows-x64.pubxml`, ergänzt Demo-Daten/Lizenzen/Dokumentation, prüft den Start und optional die vollständige GPU-Suite mit der **publizierten EXE**. `-Gpu` ist für neue Versionsabgaben vorgesehen; ohne diesen Schalter wird keine GPU-Prüfung behauptet. Versionsquelle ist `Directory.Build.props`; Assembly, EXE-Dateiversion, Oberfläche und Manifest erhalten denselben Stand. Vor der nächsten Abgabe Version und Dokumentation aktualisieren. Ein vorhandener Versionsordner wird nicht überschrieben.

Produktpaket: `SelfContained=false`, `UseAppHost=true`, kein Trimming/Single-file-Bundling. Dadurch bleiben natives Rendering und Laufzeitauflösung nachvollziehbar. Das x64-Paket enthält keine .NET-Runtime/SDK, FFmpeg-/YouTube-Programme, PDB-Dateien, macOS-/Linux-Nativbibliotheken oder die ungenutzte Vorschau-DLL der Windows MIDI Services. Die normalen Buildausgaben behalten ihre Symbole für die Entwicklung.

Es werden nur vollständig geprüfte Staging-Ausgaben als neuer Versionsordner übernommen. ZIP und SHA256-Datei kommen hinzu. Das Dateimanifest erfasst relative Pfade, Größen und SHA256 sowie SDK-/Runtimeanforderung und ausgeführte Prüfungen. ZIP-Hashes erkennen Beschädigungen, sind keine Signaturen; die EXE ist derzeit nicht code-signiert. Das Verfahren hält Abhängigkeiten und Buildparameter fest, behauptet wegen Zeitstempeln/ZIP-Metadaten keine byteidentischen Archive verschiedener Läufe.

Die Auslieferung bleibt lokal. Frühere Entwicklungsstände besitzen hier keine gesicherten Quellcode-Snapshots; daraus werden keine nachträglich als alte Versionen ausgegebenen Builds erzeugt.

## Diagnose und Verifikation

**Save ▾ → System info…** zeigt App-/Runtimeversion, Architektur, GPU, erkannte Medienwerkzeuge und Logpfad. Der Text lässt sich vor dem Kopieren prüfen; keine Sessions, API-Schlüssel, Node-Einladungen oder vollständigen Umgebungsvariablen werden aufgenommen. Pfade können Benutzernamen enthalten. Änderungen an Werkzeugen erfordern einen App-Neustart.

Für headless Startdiagnose ohne GPU-/MIDI-Initialisierung:

```powershell
.\Fluxelier.exe --system-info .\system-info.json
```

`scripts/Verify-Release.ps1 -Directory <Releaseordner> -Gpu` prüft das Paket erneut. Es kopiert vorhandene .NET-10-Dateien offline in einen eigenen temporären Runtime-Ordner **ohne SDK/Desktop Runtime**, beschränkt ausschließlich die Kindprozessumgebung und überprüft die tatsächlich verwendete Runtime. Weitere Kindprozesse testen eine Installation ohne Framework und einen leeren .NET-Ordner: Fehlermeldung, Fehlercode, keine Ausführung des verwalteten Einstiegspunkts. Maschineninstallation und Registry bleiben unverändert. Bei diesen automatisierten Fehlerfällen wird der native Dialog unterdrückt und seine Diagnose auf stderr geprüft.

Der GPU-Test nutzt die kopierte Runtime, lokal eingerichtete FFmpeg-Werkzeuge, generierte Fixtures und Loopback-Nodes. Ab 0.72.0 prüft er Spout und die Tiefeneffekte über den gepackten Node-Apphost. Der Desktop-Apphost prüft zusätzlich Program und Cue-Bedienung bei 1100 × 720. Ab 0.73.0 prüft er unter Windows 11 den Bildpfad von Program zur virtuellen Kamera. Die Berichte liegen unter `artifacts/release-verification.json` und `artifacts/release-gpu/`.

# Fluxelier

[![Build](https://github.com/mburgst/Fluxelier/actions/workflows/build.yml/badge.svg)](https://github.com/mburgst/Fluxelier/actions/workflows/build.yml)
[![Lizenz: MIT](https://img.shields.io/badge/Lizenz-MIT-blue.svg)](LICENSE)

**Live-Bildmischer für Windows.** Clips in einer Matrix starten, bis zu acht Ebenen mischen, mit Effekten bearbeiten und auf mehrere Ausgaben oder Rechner verteilen. Geschrieben in C# mit .NET 10, Avalonia und OpenGL, ohne Game-Engine.

*Fluxelier is an open-source VJ tool for Windows: clip matrix, layer mixing, 81 GPU effects, MIDI/OSC control, output mapping and networked render nodes. The documentation is in German.*

![Clip-Matrix mit dem mitgelieferten Demo-Set](docs/images/matrix.png)

## Was es kann

| Bereich | Funktionen |
| --- | --- |
| **Matrix und Ebenen** | 8 Ebenen mit je bis zu 64 Clips, Blendmodi pro Clip, A/B-Gruppen, Starts im Takt des Set-Tempos · [Matrix](docs/CLIP_MATRIX.md) |
| **Quellen** | Video, GIF, Bilder, Generatoren, Live-Kameras, Spout, GLSL-, ISF- und Shadertoy-Shader, YouTube-Import · [Live-Eingänge](docs/LIVE_INPUTS.md) |
| **Effekte** | 81 GPU-Effekte pro Clip, Ebene, Gruppe und Master, dazu lokale Freistellung und Tiefenschätzung per ONNX · [Effekte](docs/EFFECTS.md) |
| **Node-Patches** | Quellen, Effekte und Mischer frei verkabeln und als Clip starten · [Node-Patches](docs/NODE_PATCHES.md) |
| **Show** | Cues mit Prepare/Go und Follow, Show Check, Wiederherstellung, Präsentationsmodus · [Show](docs/SHOW_PLAYBACK.md) |
| **Steuerung** | MIDI-Learn mit Pickup, Profil für Akai APC mini mk2, OSC/OSCQuery, Makros und Audioanalyse · [MIDI](docs/MIDI_CONTROL.md) · [Perform](docs/PERFORMANCE_CONTROLS.md) |
| **Ausgabe** | Mehrere Fenster, Slices, Warping, Soft Edge, Farbabgleich, Spout, virtuelle Kamera · [Output-Mapping](docs/OUTPUT_MAPPING.md) |
| **Netzwerk** | Render-Nodes mit gepinntem TLS, Set-Verteilung und gemeinsamer Medienzeit · [Nodes](docs/NETWORK_NODES.md) |

Alle Funktionen, die Bedienung und die bekannten Grenzen stehen in der [ausführlichen Beschreibung](docs/FEATURES.md).

## Voraussetzungen

- Windows 10 oder 11, x64, mit aktuellem Grafiktreiber. Die virtuelle Kamera braucht Windows 11.
- [.NET 10 SDK](https://dotnet.microsoft.com/download/dotnet/10.0) zum Bauen, sonst die .NET 10 Runtime
- [Visual C++ Redistributable x64](https://learn.microsoft.com/cpp/windows/latest-supported-vc-redist) für MIDI, Handerkennung und Tiefeneffekte
- FFmpeg für Video, GIF und Kameras. Das Skript unten richtet es lokal ein.

## Loslegen

```powershell
git clone https://github.com/mburgst/Fluxelier.git
cd Fluxelier
dotnet restore --locked-mode
./scripts/Install-Ffmpeg.ps1
dotnet run --project src/Fluxelier.Desktop
```

Oder `Fluxelier.slnx` in Visual Studio öffnen und `Fluxelier.Desktop` als Startprojekt wählen.

Der FFmpeg-Installer lädt einen LGPL-Build und prüft Prüfsumme und Lizenz. Beim Start der Anwendung wird nie etwas heruntergeladen. Für den YouTube-Import zusätzlich `./scripts/Install-YoutubeTools.ps1` ausführen ([Details](docs/YOUTUBE_IMPORT.md)).

## Aufbau

| Projekt | Aufgabe |
| --- | --- |
| `src/Fluxelier.Core` | Mischlogik, Sets, Cues und Undo, ohne UI-, MIDI- oder FFmpeg-Abhängigkeit |
| `src/Fluxelier.Media` | Decoder, Live-Eingänge, Import, Spout und ONNX-Modelle |
| `src/Fluxelier.Midi` | MIDI-Geräte und Controllerprofil |
| `src/Fluxelier.Network` | Node-Protokoll, OSC, Discovery und Zeitabgleich |
| `src/Fluxelier.Desktop` | Avalonia-Oberfläche und OpenGL-Renderer, nach Funktionen in Ordner gegliedert |
| `src/Fluxelier.Node` | Schlanker Starter für einen Render-Node |
| `src/Fluxelier.DemoAssets` | Erzeugt die mitgelieferten Demo-Medien |
| `native/` | C++-Quellen der Spout-Bridge und der virtuellen Kamera |

Das Projekt hieß früher **VideoMixer**. Datenordner (`%LOCALAPPDATA%\VideoMixer`), Umgebungsvariablen (`VIDEOMIXER_*`) und Protokollkennungen tragen den alten Namen weiter, damit vorhandene Sets, Medien und Nodes funktionieren.

## Prüfen

```powershell
./scripts/Verify.ps1        # Build, Unit- und Medientests
./scripts/Verify.ps1 -Gpu   # zusätzlich GPU- und UI-Tests, öffnet kurz Testfenster
```

GitHub Actions baut bei jedem Push auf `main` unter Windows und führt die Unit- und Medientests aus. Die GPU-Suite startest du lokal. Sie braucht eine interaktive Windows-Sitzung und genug Bildschirmfläche, geprüft ist sie mit 1920 × 1080 Pixeln. Versionspakete erstellt `scripts/Publish-Release.ps1` ([Ablauf](docs/RELEASES.md)).

Weitere Unterlagen: [Implementierungsplan](docs/IMPLEMENTATION_PLAN.md) · [Prüfstand](docs/VALIDATION.md) · [Leistungsmessungen](docs/PERFORMANCE_BENCHMARK.md)

## Lizenz

Eigener Code, Generatoren und Demo-Medien stehen unter der [MIT-Lizenz](LICENSE). Bibliotheken, Modelle und native Komponenten behalten ihre eigenen Lizenzen, siehe [Drittanbieter-Hinweise](THIRD_PARTY_NOTICES.md). Importierte Medien und Shader ebenso.

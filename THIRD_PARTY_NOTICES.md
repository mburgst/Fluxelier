# Drittanbieter-Komponenten

## Virtuelle Windows-Kamera

`Fluxelier.VirtualCamera.dll` enthält eigenen MIT-Code aus `native/VirtualCamera` und verwendet die in Windows 11 integrierte Media Foundation. Das Build-Skript `scripts/Build-VirtualCamera.ps1` verwendet LLVM-MinGW 20261202 x64 UCRT. Die SHA-256 der DLL lautet `57833BEC24534506F1BDCD7ABC44C3EEBC13102C125E325EEC1AD2E3BA45B575`. Die statisch eingebundenen Laufzeitanteile sind unter `licenses/SpoutBridge-LLVM-LICENSE.txt` und `licenses/SpoutBridge-COPYING.*` dokumentiert. [Microsoft Media Foundation](https://learn.microsoft.com/en-us/windows/win32/api/mfvirtualcamera/nf-mfvirtualcamera-mfcreatevirtualcamera) · [LLVM-MinGW](https://github.com/mstorsjo/llvm-mingw/releases/tag/20261202)

## SpoutDX und Depth Anything V2

Die Windows-x64-Bibliothek `Fluxelier.SpoutDX.dll` enthält den eigenen C-ABI-Adapter unter MIT und den unveränderten SpoutDX-SDK-Quellcode (BSD-2-Clause, SDK-Version 2.007.018). Der Adapter und das Build-Skript stehen unter `native/SpoutBridge` und `scripts/Build-SpoutBridge.ps1`. Das Skript prüft das SDK-Archiv für Commit `6b68a5b4fdeca6130b851e5f9366467a844860e5` gegen SHA-256 `933AE8753F3FDAAE5E8CF2CAD20783289C0E0BF64D9FC4E1ED01AD91E6FB235D`. Die Bridge wurde mit LLVM-MinGW 20261202 x64 UCRT gebaut. Ihre SHA-256 lautet `05C2FD7BA2CC3541D6E04A2ACFB2AFB4E0341973D3BEC252EDA4E1E2B1C0EB81`. Die statisch eingebundenen Laufzeitanteile und Spout sind unter `licenses/SpoutBridge-*` und `licenses/Spout2-LICENSE.txt` dokumentiert. [Spout-SDK](https://github.com/leadedge/Spout2/tree/6b68a5b4fdeca6130b851e5f9366467a844860e5) · [LLVM-MinGW](https://github.com/mstorsjo/llvm-mingw/releases/tag/20261202)

Das mitgelieferte Modell `DepthModels/depth-anything-v2-small-q4.onnx` ist der unveränderte Q4-Export von Depth Anything V2 Small der ONNX Community. Größe 27.404.416 Bytes, SHA-256 `5D55B02762E1907589158AF3E366BD61DDF648155852A07BBF5E3A074639FCF8`. Ursprungsmodell und Export stehen unter Apache-2.0. Der Lizenztext liegt in `licenses/Depth-Anything-V2-Small-LICENSE.txt`. Die Inferenz verwendet das bereits gepinnte ONNX-Runtime-Paket. [Ursprungsmodell](https://huggingface.co/depth-anything/Depth-Anything-V2-Small) · [Gepinnter ONNX-Export](https://huggingface.co/onnx-community/depth-anything-v2-small/blob/4472b7362082ad9968fee890ca0f1e5aca36b93d/onnx/model_q4.onnx)

## Hand Cutout und Video-Freistellung

Die lokale Handfreistellung verwendet zwei FP32-Modelle aus dem OpenCV Zoo. Die Modellgewichte sind unter Apache-2.0 lizenziert. Das Release enthält die Originaldateien sowie die Lizenztexte beider Modellverzeichnisse unter `licenses/`. [OpenCV Zoo](https://github.com/opencv/opencv_zoo/tree/48b10fa505aeb51fbd127fc60a5c660040e823b7/models)

| Modell | SHA-256 |
| --- | --- |
| [MediaPipe Palm Detection](https://github.com/opencv/opencv_zoo/tree/48b10fa505aeb51fbd127fc60a5c660040e823b7/models/palm_detection_mediapipe) `palm_detection_mediapipe_2023feb.onnx` | `78ff51c38496b7fc8b8ebdb6cc8c1abb02fa6c38427c6848254cdaba57fcce7c` |
| [MediaPipe Hand Pose Estimation](https://github.com/opencv/opencv_zoo/tree/48b10fa505aeb51fbd127fc60a5c660040e823b7/models/handpose_estimation_mediapipe) `handpose_estimation_mediapipe_2023feb.onnx` | `db0898ae717b76b075d9bf563af315b29562e11f8df5027a1ef07b02bef6d81c` |

Die Video-Freistellung nutzt zusätzlich das FP32-Modell `human_segmentation_pphumanseg_2023mar.onnx` mit 6.163.938 Bytes und SHA-256 `552d8a984054e59b5d773d24b9b12022b22046ceb2bbc4c9aaEaceb36a9ddf24`. Die Modellgewichte von PaddlePaddle stehen unter Apache-2.0. Die Version stammt aus dem OpenCV Zoo. Das Release enthält den unveränderten Lizenztext `licenses/OpenCV-Zoo-PP-HumanSeg-LICENSE.txt`. [Originalmodell im OpenCV Zoo](https://huggingface.co/opencv/human_segmentation_pphumanseg/blob/e876e63603f6c65c1a22576bfd5fc7c07ecf9eb9/human_segmentation_pphumanseg_2023mar.onnx) · [Lizenz](https://huggingface.co/opencv/human_segmentation_pphumanseg/blob/e876e63603f6c65c1a22576bfd5fc7c07ecf9eb9/LICENSE)

Die CPU-Inferenz verwendet `Microsoft.ML.OnnxRuntime` 1.32.0 und die transitiven Pakete `Microsoft.ML.OnnxRuntime.Managed` 1.32.0 und `System.Numerics.Tensors` 9.0.0. Alle drei Pakete stehen unter MIT. Die Lockfiles fixieren die Versionen der Binärdateien. Die Lizenztexte und Drittanbieterhinweise stehen in `licenses/`. [ONNX Runtime als NuGet-Paket](https://www.nuget.org/packages/Microsoft.ML.OnnxRuntime/1.32.0) · [Quellcode von ONNX Runtime](https://github.com/microsoft/onnxruntime/tree/fab30a46491a40f5e4c968b80e8a59acbbb91b53) · [Quellcode der .NET Runtime](https://github.com/dotnet/runtime/tree/9d5a6a9aa463d6d10b0b0ba6d5982cc82f363dc3)

## Versionshinweise

Version 0.71.0 ergänzt die schattierte Luma-Mesh-Oberfläche mit eigenem C#/GLSL-Code unter MIT. Der Flächenmodus verwendet den vorhandenen Avalonia-/Silk.NET-Renderer.

Version 0.70.0 ergänzt Luma Mesh mit eigenem C#/GLSL-Code unter MIT. Der Effekt und die synthetischen Testquellen verwenden den vorhandenen Avalonia-/Silk.NET-Renderer. [Konzeptreferenz](docs/EFFECTS.md#luma-mesh)

Version 0.69.0 ergänzt Pixel Sorting und Retro Palette mit eigenem C#/GLSL-Code unter MIT. Die Effekte verwenden die vorhandenen Renderbibliotheken. Die festen RGB-Referenzwerte für den VIC-II entsprechen der Pepto-PAL-Berechnung von Philip Timmermann. [Referenzwerte](https://raw.githubusercontent.com/VICE-Team/svn-mirror/main/vice/data/C64/pepto-pal.vpl) · [Hardware- und Palettenquellen](docs/EFFECTS.md#retro-palette)

Version 0.68.0 ergänzt Slit Scan mit eigenem C#/GLSL-Code unter MIT. Die Bildhistorie und synthetischen Testquellen verwenden den vorhandenen Avalonia-/Silk.NET-Renderer. [Konzeptreferenzen](docs/EFFECTS.md#slit-scan)

Version 0.67.0 ergänzt Light Leak und Tilt-Shift mit eigenem C#/GLSL-Code unter MIT. Beide verwenden den vorhandenen Avalonia-/Silk.NET-Renderer und synthetische Testbilder. [Konzeptreferenzen](docs/EFFECTS.md#light-leak-und-tilt-shift)

Version 0.66.0 ergänzt die Verwaltung gespeicherter Kamera-Zuordnungen mit eigenem C#-Code unter MIT. Der Dialog und die lokale Bibliothek verwenden die vorhandenen .NET- und Avalonia-Bibliotheken.

Version 0.65.0 ergänzt wiederverwendbare Eingangszuordnungen für Kameraprofil-Pakete mit eigenem C#-Code unter MIT. Quellkennungen, lokale Bibliothek und Importdialog verwenden die vorhandenen .NET- und Avalonia-Bibliotheken.

Version 0.64.0 ergänzt den Paketimport und -export für Kameraprofile mit eigenem C#-Code unter MIT. JSON-Ablage, Dateiauswahl und Zuordnung verwenden die vorhandenen .NET- und Avalonia-Bibliotheken.

Version 0.63.0 ergänzt den Import und Export einzelner Kameraprofile mit eigenem C#-Code unter MIT. JSON-Ablage und Dateiauswahl verwenden die vorhandenen .NET- und Avalonia-Bibliotheken.

Version 0.62.0 ergänzt die Kameraprofil-Bibliothek mit eigenem C#-Code unter MIT. Die Profilablage und Dialoge verwenden die vorhandenen .NET- und Avalonia-Bibliotheken.

Version 0.61.0 ergänzt die lokale Messung für den automatischen Kameraabgleich mit eigenem C#-Code unter MIT. Bildproben und Vorschau verwenden die vorhandenen Capture- und Avalonia-Bibliotheken.

Version 0.60.0 ergänzt den manuellen Kameraabgleich mit eigenem C#/GLSL-Code unter MIT. Die Korrektur im bereits dekodierten SDR-Bild und die synthetischen Testquellen verwenden die für 0.59.0 dokumentierten Bibliotheken.

Version 0.59.0 ergänzt HSL Color Mixer mit eigenem C#/GLSL-Code unter MIT. Die Korrektur und die synthetischen Testbilder verwenden die für 0.58.0 dokumentierten Bibliotheken.

Version 0.58.0 ergänzt Vintage Glass und Anamorphic Streaks mit eigenem C#/GLSL-Code unter MIT. Die beiden Effekte und synthetischen Testbilder verwenden die für 0.57.0 dokumentierten Bibliotheken.

Version 0.57.0 ergänzt Golden Hour, Matte Editorial, Bleach Bypass und Halation mit eigenem C#/GLSL-Code unter MIT. Die Foto-Looks verwenden eigene analytische Farbkurven. Halation nutzt den vorhandenen Fluxelier-Bloom-Pfad. Der Paket- und Lizenzbestand entspricht Version 0.56.0.

Version 0.56.0 ergänzt Fluid warp, Image / text mask, Relief light und HUD Scanner mit eigenem C#/GLSL-Code unter MIT. Der Import nutzt den vorhandenen PNG-Decoder aus SkiaSharp 3.119.4. Die Referenzen sind Demos von CNCD und Fairlight. [Number One / Another One](https://www.youtube.com/watch?v=TaEoAJw_0Zc) · [Sokia](https://www.youtube.com/watch?v=ilHnGKGPsy8) · [Ziphead](https://www.youtube.com/watch?v=Y_lm0cZOkeA)

Version 0.55.0 ergänzt Contour lines, Beat multi-echo und Partikellinien mit eigenem C#/GLSL-Code unter MIT, vorhandenen Paketen und synthetischen Testbildern. Die Bildreferenzen stammen aus zwei öffentlichen Demos von CNCD und Fairlight. [Sokia](https://www.youtube.com/watch?v=ilHnGKGPsy8) · [Ziphead](https://www.youtube.com/watch?v=Y_lm0cZOkeA)

Version 0.54.0 implementiert Prismatic shards, Light rays und Image to particles in eigenem C#/GLSL-Code unter MIT. Die Effekte und synthetischen Testbilder nutzen den vorhandenen Avalonia-/Silk.NET-Renderer und die geprüften Paketversionen. Die Demo dient als Bildreferenz. [Number One / Another One von CNCD und Fairlight](https://www.youtube.com/watch?v=TaEoAJw_0Zc)

Version 0.50 implementiert die Farbzuordnung, den Bildvergleich und die Matrixsuche mit eigenem MIT-Code. Als Konzeptreferenzen dienten die Handbücher von Notch, VIDVOX und Derivative. Die vorhandenen Bibliotheken und eigenen Prüfmedien genügen für Implementierung und Tests. [Notch Tritone](https://manual.notch.one/2026.2/en/docs/reference/nodes/post-fx/colour/tritone/?versionRedirect=2026.1) · [Notch Frame Difference](https://manual.notch.one/2026.2/en/docs/reference/nodes/post-fx/image-processing/frame-difference/?versionRedirect=2026.1) · [VDMX Media Bin](https://docs.vidvox.net/vdmx/vdmx_plugins#media-bin) · [TouchDesigner Search Dialog](https://derivative.ca/UserGuide/SearchReplace_Dialog)

Version 0.49 verwendet vorhandene Avalonia-Komponenten für Dialoglayout und Touch-Ziele. Ein eigener Stil zentriert das Kästchen im mitgelieferten Fluent-Theme. Die bestehenden Paket- und Lizenzversionen gelten weiter. [Avalonia 12.1.5 Checkbox](https://github.com/AvaloniaUI/Avalonia/blob/12.1.5/src/Avalonia.Themes.Fluent/Controls/CheckBox.xaml)

Version 0.48 verwendet vorhandene Avalonia-Komponenten und eigenen MIT-Code für die direkte Gruppenauswahl und ihre Vorschau in der Matrix. Die bestehenden Paket- und Lizenzversionen gelten weiter.

Version 0.47 verwendet vorhandene Avalonia-Komponenten und eigenen MIT-Code für Bereichs- und Clipgruppen in Schema 18. Die bestehenden Paket- und Lizenzversionen gelten weiter.

Version 0.46 verwendet vorhandene Avalonia-Komponenten und eigenen MIT-Code für Matrix-Farbgruppen. Die Farbwahl und die Speicherung in Schema 17 benötigen keine zusätzlichen Abhängigkeiten.

Version 0.45 verwendet die vorhandenen Avalonia-Komponenten und eigenen MIT-Code für das horizontale Scrollen der Matrix. Das USGS-Video dient der separaten lokalen Loop-Prüfung. Die reguläre Suite verwendet erzeugte Prüfmedien.

Version 0.44 ergänzt eigenen MIT-Code für die lokale Überblendungserkennung. Der bestehende FFmpeg-Build liefert die Analysebilder. Die regulären Tests verwenden eigene künstliche Muster. Das USGS-Video gilt als externes Testmedium und gehört nicht zum Release.

Version 0.43.1 verwendet für die Kapitelübernahme die vorhandenen YouTube-Metadaten und eigenen MIT-Code. Die öffentlich freigegebenen lokalen Online-Testmedien gehören außerhalb der regulären Offline-Suite zum Prüfstand. Sie sind keine Release- oder Demo-Assets. Die bereits fixierten Werkzeuge und Paketlizenzen gelten weiter.

Version 0.43 verwendet für Schreibschutz und Cue-Bedienung eigenen MIT-Code. Der erweiterte YouTube-Import nutzt das vorhandene, separat eingerichtete yt-dlp mit EJS und FFmpeg/ffprobe. Es kommen keine neuen Pakete, Nativwerkzeuge oder Fremdassets hinzu. Die Langimport-Tests verwenden erzeugtes Material.

Version 0.42 verwendet DirectShow im bereits separat eingerichteten FFmpeg-Build. Die Windows-Geräteliste, Ressourcenverwaltung und zeitbasierten GLSL-Effekte sind eigener MIT-Code. OBS Virtual Camera ist ein optionaler externer Videoeingang über Windows. Paket- und Lizenzbestand entsprechen Version 0.41.

Version 0.41 verwendet den Szenendetektor `scdet` des vorhandenen, separat eingerichteten FFmpeg. Die Retro-Effektstufen, Filmlook-Rezepte und Testbilder sind eigener MIT-Code. Die Looks verwenden analytische Kurven und eigene Parameterwerte. Paket- und Lizenzbestand entsprechen Version 0.40.

Version 0.40 ergänzt eigene Avalonia-Stile, lokale Vorschaudimmung und Tastaturbedienung. Verwendet werden die vorhandenen Avalonia-Komponenten und das Projekt-Artwork. Herstellerhandbücher im Workflow-Vergleich dienen als Funktionsreferenzen. Paket- und Lizenzbestand entsprechen Version 0.39.

Version 0.39 ergänzt eigene immutable Ausgabe-Kalibrierung, Fit/Fill-Berechnung, Avalonia-Bedienung und GLSL-Rand-/Farbkorrektur. Keine neuen direkten/transitiven Pakete, nativen Tools, Fremdassets oder Downloads. Bestehende Lockfiles und Lizenztexte gelten unverändert. Synthetische Überlappungs-, Farb- und Geometriefixtures sind eigener MIT-Code; keine Effekt- oder UI-Codeübernahme aus Referenzprodukten.

Version 0.38 ergänzt eigene C#-Node-Überwachung, einen separaten gepinnten TLS-Bildkanal und begrenztes GL-Readback im vorhandenen Renderer. RGB24/Base64 und Avalonia-Bitmaps benötigen keine zusätzliche Codec-/Netzwerkbibliothek. Keine neuen direkten/transitiven Pakete, nativen Tools, Fremdassets oder Downloads. Bestehende Lizenztexte und Lockfiles bleiben gültig; synthetische Shader-/Videofixtures sind eigener MIT-Inhalt.

Version 0.37 ergänzt eigene C#-Medienzeit-/Driftregelung, begrenztes FFmpeg-Frame-Pacing und Avalonia-Diagnose mit vorhandenen Komponenten. Keine neuen direkten/transitiven Paketversionen, nativen Tools, Downloads oder fremden Medien. Die erweiterte Alternativen-/Nutzerwunschrecherche verwendet öffentliche Primärquellen ausschließlich als Konzeptreferenzen; kein fremder Code oder Presetbestand wurde übernommen. Eigene generierte Video-/GIF-/Shader-Fixtures und synthetische Uhren/Loopback-Verbindungen prüfen den Umfang.

Version 0.36 ergänzt eigene C#-Zeitmessung, Schätzung monotoner Clock-Offsets, Arm-/Commit-Termine und Avalonia-Zeitdiagnose. Verwendet vorhandenes .NET TimeProvider/TLS, bestehenden Owner-Takt und Medienpool. Keine neuen direkten/transitiven Pakete, nativen Komponenten, Downloads oder fremden Assets. Eigene deterministische Uhr-/Loopback- und Medienfixtures; keine direkte Code-Migration.

Version 0.35 ergänzt eigene C#-Cue-Koordination und Avalonia-Bedienung auf dem vorhandenen authentifizierten TLS- und Medienpfad. Keine neuen direkten/transitiven Pakete, nativen Werkzeuge, Downloads oder fremden Assets. Bestehende Lockfiles bleiben gültig; Tests verwenden eigene generierte Medien und Loopback. Keine Code-Migration aus Drittprodukten.

Version 0.34 ergänzt eigene C#-Deployment-/Transfer-/Backup- und Bedienlogik auf dem vorhandenen .NET-TLS-/Kryptografie-/ZIP- und Paketpfad. Keine neuen direkten/transitiven Pakete, nativen Werkzeuge oder Downloads. Eigene Loopback-/Medienfixtures, keine direkte Code-Migration. Importierte Quellen und ihre Attributionen werden unverändert übertragen.

Version 0.33 ergänzt eigene C#-Ausgabeprofile, Homographie-Berechnung, Avalonia-Mapping-Bedienung und einen eigenen GLSL-Ausgabepass. Keine neuen direkten/transitiven Pakete, nativen Werkzeuge, Fremdassets oder Downloads. Bestehende Lockfiles und Lizenzen gelten unverändert; Referenzshader und Testbilder sind selbst erzeugt. Konzepte sind eigenständig umgesetzt, ohne Code-Migration aus Vergleichsprodukten.

Version 0.32 ergänzt eigene C#-Loop-Vorbereitung, Cue-Folgeaktionen und einen eigenen GLSL-Quellbild-Dissolve mit vorhandenen Medien-/Renderkomponenten. Keine neuen direkten/transitiven Pakete, nativen Werkzeuge, Fremdassets oder Downloads. Gegenüber 0.31 sind dieselben 31 Produktpakete mit identischen Versionen und SHA512-Werten vorhanden. Video-/GIF-/Alpha-Testfixtures werden mit eigenem Testcode und dem separat eingerichteten FFmpeg erzeugt.

Version 0.31 ergänzt eigene C#-Vorbereitungs-/Cue-/Gruppenlogik und einen eigenen GLSL-Dissolve auf dem bestehenden Renderer. Native Dekodierung verwendet weiterhin das separat eingerichtete FFmpeg; keine neue Bibliothek, kein Plugin, kein Download und keine fremden Demo-Assets. Der Produktgraph bleibt bei denselben 31 Paketversionen und SHA512-Werten wie 0.30. Testvideos und Referenzshader sind selbst erzeugt; keine direkte Code-Migration aus Alternativprodukten.

Version 0.30 ergänzt eigene C#-Makros, XY-Bedienung, numerische LFO-Auswertung, selektive Looks und einen begrenzten Gesture Looper. Bestehende .NET-/Avalonia-/Render-/MIDI-Komponenten und immutable Collections aus der Laufzeit; keine neuen direkten/transitiven Pakete, nativen Bibliotheken, Fremdassets oder Downloads. Konzepte sind eigenständig umgesetzt, ohne Code-Migration oder übernommene UI-Templates. Testmedien und Referenzshader sind synthetische eigene Fixtures.

Version 0.29 ergänzt eigene Recovery-/Preflight-/Diagnose-, Poster- und Bedienlogik auf bestehenden .NET-/Avalonia-/FFmpeg-Pfaden. Keine neuen direkten/transitiven Pakete, nativen Komponenten, Fremdassets oder Downloads. Lockfiles und Lizenztexte bleiben unverändert. Konzepte aus dem Alternativenvergleich werden eigenständig implementiert; keine direkte Code-Migration.

Version 0.28 ergänzt eigene C#-/GLSL-Implementierungen einer unabhängigen Clip-Vorschau, Beat-Pulse-/Bewegungseffekte und vier eigene Presets. Der Alternativenvergleich nutzt öffentliche Produktdokumentation als Ideenquelle, ausdrücklich keine direkte Code-Migration, fremden Shader, UI-Templates oder Assets. Keine neuen direkten/transitiven Pakete, nativen Komponenten oder Startup-Downloads; Lockfiles und bestehende Notices bleiben unverändert. Importierte Medien behalten ihre vorhandene Herkunft/Lizenz.

Version 0.27 ergänzt einen eigenen Sammel-Editor für Video-/GIF-Ausschnitte und atomare Platzierung auf Basis der vorhandenen Core-/Avalonia-/Medienkomponenten. Eigener C#-Code und synthetische Testfixtures unter MIT; keine neuen direkten/transitiven Pakete, nativen Bibliotheken, Fremdmedien oder Startup-Downloads. Gemeinsame Quellen behalten ihre Herkunft und Lizenzen unverändert.

Version 0.26 ergänzt eine eigene Effekt-Preset-Bibliothek mit atomarer JSON-Persistenz und isolierter GPU-Demovorschau. Eigener C#-Code, bestehende Generatoren und synthetische Testmedien unter MIT. Ausschließlich vorhandene .NET-/Avalonia-/Render-Komponenten; keine neuen direkten/transitiven Pakete, nativen Bibliotheken, Fremdinhalte oder Downloads. Die persönliche Preset-Bibliothek ändert keine Medienlizenzen oder Attributionen.

Version 0.25 ergänzt einen eigenen visuellen Clip-Ausschnitt-Editor, serialisierte Einzelbildvorschauen und einen begrenzten In-Memory-Cache. Bestehendes Avalonia/.NET sowie das bereits separat eingerichtete FFmpeg/ffprobe; keine neuen direkten/transitiven Pakete, nativen Werkzeuge oder Downloads. Eigene synthetische Video-/GIF-Fixtures bleiben MIT, importierte Medien behalten ihre vorhandenen Rechte und Attributionen.

Version 0.24 ergänzt eine eigene vierstufige SDR-Bloom-Pipeline mit separierbarem 13-Tap-Binomialfilter, zwei eigenen Glow-Presets und erhaltenem Parameter-Aufklappzustand. Eigener C#/GLSL-Code und synthetische Testfixtures unter MIT. Keine neuen direkten/transitiven Pakete, nativen Komponenten, Fremdassets oder Startup-Downloads; vorhandene Lizenzpflichten und Paket-Lockfiles bleiben unverändert.

Version 0.23 ergänzt einen eigenen GLSL-Formmasken-Shader, RGB-/Hex-Farbbedienung und begrenztes GPU-Readback im vorhandenen Rendercallback. Keine neue ColorPicker-Bibliothek, NuGet-Pakete, nativen Komponenten, Fremdassets oder Downloads. Testfarben/-shader und Dialoge sind eigener MIT-Code. Die Produkt-Paketversionen und Content-Hashes bleiben unverändert.

Version 0.22 ergänzt eigene Luma-/Chroma-Key- und Transform-Shader, benannte Effektparameter und UI-Korrekturen. Keine neuen direkten/transitiven Pakete oder nativen Komponenten. Immutable Collections stammen aus der vorhandenen .NET-Laufzeit. Das eigene Layout verwendet die bestehenden Avalonia-Eigenschaften; Referenz zur Scrollleisten-Geometrie: [Avalonia 12.1.5 ScrollViewer](https://github.com/AvaloniaUI/Avalonia/blob/12.1.5/src/Avalonia.Themes.Fluent/Controls/ScrollViewer.xaml). Kein fremdes Template oder Effektcode übernommen.

Version 0.21 ergänzt eigene Clip-Bereichs-/Wiedergabelogik mit dem bereits separat eingerichteten FFmpeg/ffprobe. Keine neuen Pakete, Codec-Binärdateien, Modelle oder Startup-Downloads. Die Resolume-Recherche in `docs/EFFECT_RESEARCH.md` verwendet öffentliche Dokumentation als Funktionsreferenz; keine kommerziellen Shader, Effekte, Assets oder Software wurden übernommen. Importierte Videos/YouTube-Dateien behalten ihre vorhandene Herkunft und Lizenz; nichtdestruktive Ausschnittsangaben ändern diese nicht.

Version 0.20 ergänzt einen separaten Node-Apphost und IPv4-LAN-Discovery mit vorhandenen .NET-Bibliotheken (Sockets, JSON, Kryptografie). Keine neuen direkten oder transitiven Paketversionen, nativen Bibliotheken oder Startup-Downloads. Der Node-Paketgraph ist mit dem Desktop-Paketgraphen identisch; beide Apphosts teilen dieselben ausgelieferten Dateien und Lizenztexte. Das neue Node-Lockfile fixiert diesen Graphen einschließlich win-x64. Discovery enthält ausschließlich Instanzname/ID und Endpunkt-Metadaten, keine importierten Fremdinhalte.

Stand: 6. November 2026. Projektcode: MIT. Diese Übersicht ersetzt nicht die vollständigen Lizenztexte für eine spätere Binärdistribution.

Version 0.19 ergänzt eigene GLSL-Blend-Implementierungen, Clip-Persistenz und Avalonia-Layouts ohne neue direkte/transitive Pakete, native Komponenten oder Fremdmedien. Mathematische Referenz für Standard-Blends: [W3C Compositing and Blending Level 1](https://www.w3.org/TR/compositing-1/#blending). Master-Fader-Abstände verwenden vorhandene Theme-Ressourcen aus [Avalonia 12.1.5 Slider](https://github.com/AvaloniaUI/Avalonia/blob/12.1.5/src/Avalonia.Themes.Fluent/Controls/Slider.xaml); kein fremdes Control-Template übernommen. Eigene Implementierung und Testshader bleiben MIT.

Version 0.18 übernimmt Fluxelier als vorläufigen Produktnamen. Bestehendes Projekticon, Medien, Lizenztexte und Abhängigkeiten bleiben erhalten. Keine neuen Pakete oder externen Inhalte. Historische Hinweise auf VideoMixer bezeichnen dasselbe Projekt; Quellenattributionen und Drittanbieter-Lizenzen werden durch die Namensänderung nicht umgeschrieben.

Version 0.17 ergänzt ein mit dem integrierten Imagegen-Werkzeug erzeugtes Projekticon ohne eingebundene Fremd-/Referenzbilder. Das unveränderte Master-PNG, Prompt und Herkunft sind in `docs/BRANDING.md` dokumentiert; die Projektgrafik wird wie die eigenen Assets unter MIT bereitgestellt. Größen- und ICO-Konvertierung erfolgen lokal mit vorhandenen Windows/.NET-Komponenten. Keine neuen Pakete, nativen Werkzeuge oder Netzabhängigkeiten zur Laufzeit. Namensvorschläge sind noch keine Produktumbenennung oder Verfügbarkeitszusage.

Version 0.16 ergänzt framework-abhängige Windows-x64-Releases und Systeminformationen ohne neue Produktabhängigkeiten. Paketversionen bleiben unverändert; das Desktop-Lockfile enthält zusätzlich den win-x64-Zielgraphen. Der native Apphost stammt aus dem verwendeten .NET SDK, unter dessen MIT-Lizenz; Runtime/SDK selbst werden nicht ausgeliefert. Native Windows-Render- und MIDI-Bibliotheken bleiben Teil der Anwendung. Debug-Symbole, macOS-Bibliotheken und die ungenutzte 32-Bit-MIDI-Bibliothek werden aus diesem x64-Paket entfernt. Neben den bestehenden nativen Notices liegen die ursprünglichen MIT-Texte von Avalonia, Silk.NET, DryWetMidi, MicroCom, Tmds.DBus, SkiaSharp und .NET unter `licenses/`; Herkunft anhand der NuGet-Repository-Commits und SHA256 stehen in `licenses/release-license-sources.json`. Releasepakete enthalten diese Texte, Produkt-Notices und das aufgelöste Paketinventar. FFmpeg bleibt optionales separates Setup und wird nicht in die ZIP aufgenommen.

Version 0.15 ergänzt portable Session-Pakete mit vorhandenen .NET-Bibliotheken (`System.IO.Compression`, SHA256 und JSON). Keine neuen direkten oder transitiven Pakete, nativen Werkzeuge oder Downloads. Paketdateien enthalten vom Nutzer importierte Medien unverändert mit vorhandenen Herkunfts-/Attributionsfeldern; deren Lizenzen bleiben eigenständig. FFmpeg, Downloader und andere Programme werden nicht mitgepackt.

## Direkt verwendete Produktpakete

Stand Dezember 2026, nach Version 0.73.0: Avalonia 12.2.2 und DryWetMidi 9.0.0 (beide MIT). Die nativen Pakete von SkiaSharp, HarfBuzzSharp, ANGLE und ONNX Runtime bleiben unverändert, ebenso ihre Hinweise unter `licenses/`. DryWetMidi 9 legt zusätzlich eine Vorschauversion der Microsoft-Komponente `Windows.Devices.Midi2` in das Buildverzeichnis. Fluxelier verwendet WinMM und lädt sie nicht; das Release-Skript entfernt sie aus dem Paket. Versionen stehen zentral in `Directory.Packages.props`.

| Paket | Version | Lizenz / Quelle |
| --- | --- | --- |
| Avalonia.Desktop / Avalonia.Themes.Fluent | 12.2.2 | MIT – https://github.com/AvaloniaUI/Avalonia |
| Silk.NET.OpenGL | 2.23.0 | MIT – https://github.com/dotnet/Silk.NET |
| Microsoft.ML.OnnxRuntime | 1.32.0 | MIT – https://github.com/microsoft/onnxruntime |
| Melanchall.DryWetMidi | 9.0.0 | MIT – https://github.com/melanchall/drywetmidi |

Transitiv: Avalonia-Module, SkiaSharp, HarfBuzzSharp, MicroCom, Silk.NET.Core/Maths, Tmds.DBus.Protocol, die verwaltete ONNX Runtime und Microsoft-Laufzeithelfer. Das vollständige aufgelöste Paketinventar steht in `docs/dependencies.csv`. Genaue Graphen samt Content-Hashes stehen in den `packages.lock.json`-Dateien.

Avalonia.Angle.Windows.Natives enthält ANGLE unter BSD-3-Clause. SkiaSharp/HarfBuzzSharp sind MIT-lizenzierte Bindings; die nativen Bibliotheken enthalten eigene Open-Source-Komponenten und Hinweise (u.a. BSD, MIT, Apache und FreeType-Lizenz). Die mit den verwendeten Windows-Paketen gelieferten vollständigen Hinweise werden unter `licenses/` aufbewahrt. Vor einer Distribution auch die Notices der konkret gepackten nativen Artefakte übernehmen. Kostenpflichtige Avalonia-Zusatzprodukte werden nicht referenziert.

## Entwicklung und Tests

Version 0.14 ergänzt eigene C#-Daten-/Importklassen für portable Shaderpakete und lokale statische Bildkanäle. Dekodierung nutzt die bereits eingerichteten FFmpeg-/ffprobe-Werkzeuge, GL-Sampler verwenden das vorhandene Silk.NET. Keine neuen NuGet-Pakete, nativen Komponenten, Downloads oder Drittanbieter-Demoassets. Tests erzeugen eigene Bitmap-/RGBA-Fixtures; Shader und Bilder importierter Pakete behalten ihre jeweils angegebenen Urheber-/Lizenzhinweise. Als technische Referenz wurde [Khronos glTexParameter](https://wikis.khronos.org/opengl/GLAPI/glTexParameter) konsultiert; kein fremder Shadercode wurde übernommen. Paketversionen, Lockfiles und native Distributionspflichten bleiben unverändert.

Version 0.13 ergänzt einen eigenen Shadertoy-Image/Common-Importer mit vorhandenen .NET-HTTP-/JSON-/Hash-Funktionen und dem bestehenden GPU-Renderer. Keine neuen NuGet-Pakete, nativen Werkzeuge oder Drittanbieter-Demos. Die API-Struktur wurde anhand des öffentlich einsehbaren [SHADERed-Shadertoy-Clients](https://github.com/dfranx/PluginShadertoy/blob/master/Shadertoy.cpp) nachvollzogen; dessen Implementierung wird nicht eingebunden. Reguläre Prüfungen verwenden ausschließlich selbst erstellten MIT-Shadercode und kontrollierte API-Antworten. Importierte Fremdshader behalten Quelltext, Herkunft, Autor und gegebenenfalls gemeldete Lizenz; fehlende Angaben bleiben unbekannt und erhalten keine MIT-Lizenz durch den Import. Kein erfolgreicher aktueller Online-API-Abruf ohne eingerichteten Schlüssel behauptet.

Version 0.12 ergänzt das eigene Projekt `Fluxelier.Network` für optionale Node-Steuerung. TCP, TLS, X.509-Zertifikate, kryptographischer Zufall, SHA256 und JSON verwenden ausschließlich die vorhandene .NET-Laufzeit. Keine zusätzlichen NuGet-Pakete, Downloads, Zertifizierungsstellen, Dienste oder Medien. Die UI verwendet das bereits enthaltene Avalonia-Fluent-Theme mit eigenen Farb-/Größenressourcen; es wurde kein fremdes Slider-Template kopiert. Grundlage für die verwendeten Theme-Ressourcen: [Avalonia 12.1.5 Slider](https://github.com/AvaloniaUI/Avalonia/blob/12.1.5/src/Avalonia.Themes.Fluent/Controls/Slider.xaml) und [Fluent-Paletten](https://docs.avaloniaui.net/docs/styling/themes). Paketversionen und bestehende Lizenzpflichten bleiben unverändert.

Version 0.11 ergänzt zwölf weitere eigene Demo-Dateien auf insgesamt 24. Alle Motive, Animationen und fünf zusätzlichen GLSL-Shader sind mit eigenem C#-/GLSL-Code erstellt, ohne fremde Medien, Schriften oder Downloads. Das vorhandene lokale FFmpeg übernimmt wie bisher die Kodierung, nun auch BMP und verlustfreies WebP mit Alpha. Keine neuen NuGet-Pakete oder Werkzeuginstallationen. Code und erzeugte Demo-Medien stehen unter MIT.

Version 0.10 ergänzt eigene C#-Werteabholung, Mapping-Verwaltung und erlernbare Banknavigation mit vorhandenen Komponenten. Keine neuen NuGet-Pakete, nativen Werkzeuge, Downloads oder Drittanbieterinhalte; das APC-Protokoll wurde nicht erweitert.

Version 0.9 ergänzt eine eigene C#-Beat-Uhr, quantisierte Startbefehle, Spaltenstarts und Transportbedienung mit vorhandenen .NET-/Avalonia-/MIDI-Komponenten. Keine neuen Pakete, Downloads oder Medien. Die neue APC-Warteanzeige verwendet die bereits integrierten Farb-/Helligkeitsnachrichten.

Version 0.5 ergänzt Bearbeitungsverlauf, Clip-Zwischenablage und sechs eigene Effekt-Presets ohne neue externe Pakete. Die Rezepte bestehen aus den vorhandenen eigenen Effekt-Shadern und sind ebenfalls MIT-lizenziert.

Version 0.6 ergänzt Ressourcenbibliothek, Suche, geteilte Vorschaubilder und abbrechbaren Dateiimport mit vorhandenen Framework-/Projektkomponenten. Keine weiteren NuGet-Pakete, nativen Werkzeuge oder Drittanbieter-Medien wurden aufgenommen. Die Bibliothek speichert Quellenherkunft und Attribution; importierte Nutzerinhalte erhalten dadurch keine MIT-Lizenz.

Version 0.7 ergänzt Mediendetails und Relinking ohne weitere NuGet-Pakete oder Downloads. Die Metadatenanalyse verwendet `ffprobe` aus demselben bereits lokal eingerichteten FFmpeg-Paket. Dessen `-version`-/`-L`-Ausgaben wurden geprüft: gleicher Build `n9.0.2-47-gb204e94e90-20261104`, LGPLv3 oder später, ohne `--enable-gpl`/`--enable-nonfree`. ffprobe bleibt wie FFmpeg ein separates, nicht im Git-Repository ausgeliefertes Werkzeug; die folgenden Distributionshinweise gelten entsprechend.

xUnit 2.9.3 und der VS-Adapter 4.0.1: Apache-2.0; Microsoft.NET.Test.Sdk 18.11.0 und dessen Komponenten: MIT. Sie gehören nicht zur Produktlaufzeit. `xunit.abstractions` 2.0.3 verwendet die upstream verlinkte Apache-2.0-Lizenz. .NET SDK/Runtime haben eigene MIT- und Drittanbieterhinweise.

## FFmpeg

FFmpeg wird als separates lokales Werkzeug eingesetzt, nicht eingebettet oder im Git-Repository ausgeliefert. `scripts/Install-Ffmpeg.ps1` bezieht den Windows-LGPL-Build der Release-Linie 9.0 von https://github.com/BtbN/FFmpeg-Builds. SHA256 und Buildoptionen werden geprüft; genaue Binärherkunft und Lizenzinformationen werden in `tools/ffmpeg/` gespeichert.

Beim geprüften lokalen Build handelt es sich um `n9.0.2-47-gb204e94e90-20261104`, mit `--enable-version3`, ohne `--enable-gpl` oder `--enable-nonfree`: **LGPLv3 oder später**. Die Lizenz ist unabhängig von der MIT-Lizenz unseres Codes. BtbN-Buildskripte und FFmpeg-Binärdateien sind nicht identisch lizenziert.

Eine spätere Weitergabe dieses Werkzeugs erfordert passende Lizenztexte, entsprechende Quellen und Buildinformationen sowie die Beachtung der eingebundenen Bibliotheken. Der lokale Installer allein erledigt diese Distributionspflichten nicht. Maßgeblich: https://ffmpeg.org/legal.html und die exakten Buildartefakte. Codec-/Patentfragen sind zusätzlich zur Softwarelizenz zu bewerten.

## Optionale YouTube-Werkzeuge · 0.8

Der C#-Importer ruft externe, separat installierte Werkzeuge auf. `scripts/youtube-requirements.txt` hält Versionen und SHA256 der zwei Python-Wheels fest; `Install-YoutubeTools.ps1` installiert sie ohne weitere Extras in `tools/youtube/`. Kein PyInstaller-Releaseprogramm und keine globalen Pakete. Keine weiteren NuGet-Abhängigkeiten.

| Komponente | Geprüfte Version | Lizenz / Nachweis |
| --- | --- | --- |
| yt-dlp, reines Python-Wheel | 2026.10.26 | Unlicense; `licenses/yt-dlp-2026.10.26-LICENSE.txt`; [Upstream-Lizenzierung](https://github.com/yt-dlp/yt-dlp#licensing) |
| yt-dlp-ejs | 0.8.0 | Unlicense AND MIT AND ISC laut Wheel-Metadaten; `licenses/yt-dlp-ejs-0.8.0-LICENSE.txt` und `licenses/yt-dlp-ejs-0.8.0-BUNDLED-NOTICES.txt`; [Upstream](https://github.com/yt-dlp/ejs/tree/0.8.0) |
| meriyah, im EJS-Skript enthalten | 6.1.4 | ISC; vollständiger Hinweis im genannten Bundle-Notice |
| astring, im EJS-Skript enthalten | 1.9.0 | MIT; vollständiger Hinweis im genannten Bundle-Notice |
| Python, vorhandene externe Laufzeit | hier 3.14.8, erforderlich ≥3.11 | PSF-Lizenz und eigene Drittanbieterhinweise; [Python-Lizenzen](https://docs.python.org/3/license.html) |
| Node.js, vorhandene externe Laufzeit | hier 24.21.0, erforderlich ≥22 | MIT und mitgelieferte Drittanbieterhinweise; [Node-Lizenzdatei](https://github.com/nodejs/node/blob/v24.21.0/LICENSE) |

EJS benötigt laut [offizieller Einrichtung](https://github.com/yt-dlp/yt-dlp/wiki/EJS) eine passende JavaScript-Laufzeit; die App aktiviert explizit Node und deaktiviert Remote-Komponenten-Downloads. Python/Node sind vom Benutzer bereitgestellte externe Laufzeiten, keine NuGet-/Produktbündel. pip gehört ausschließlich zur Einrichtung. Die gesperrten Wheels und ihre eingebetteten Lizenzangaben wurden lokal geprüft; ihre Quellen-/Versionsnachweise bleiben bei einer späteren Distribution zu übernehmen. Die GPLv3+-lizenzierten yt-dlp-PyInstaller-Binärpakete werden hier nicht verwendet. Die PyPI-Metadaten beider gesperrten Versionen meldeten am 5. November 2026 keine bekannten Schwachstellen; dies ersetzt keine künftige Aktualitätsprüfung.

Der Online-Funktionstest lädt auf ausdrücklichen Testaufruf in den ignorierten `artifacts/`-Ordner; diese Dateien sind kein Bestandteil der MIT-Demo-Medien. Titel, Kanal, Herkunft und vom Anbieter gemeldete Lizenz werden erhalten; die App vergibt keine Rechte an importierten Medien. FFmpeg/ffprobe und ihre Distributionshinweise bleiben wie oben beschrieben.

## Noch nicht integriert

- FFmpeg.AutoGen: für späteren Decoderpfad denkbar, derzeit keine Abhängigkeit.
- Shader von Shadertoy und heruntergeladene Medien: nicht Bestandteil der Projektlizenz. Keine ungeprüften Drittanbieterinhalte als Beispiele ausliefern.

Für den manuellen Shadertoy-Zugang wurde `Light Cycle` von noztol (`https://www.shadertoy.com/view/7XVSWG`) im Browser gelesen. Dessen Code und Medien werden nicht mitgeliefert und sind keine eigenen MIT-Demos. Der Browserknopf nutzt den bereits vorhandenen Avalonia-Launcher; keine Browser-/WebView-Pakete oder Erweiterungen werden installiert.

Die acht Demo-Generatoren, alle 30 Effekt-Shader, `samples/pulse.frag` sowie die 24 Medien unter `samples/demos/` sind eigens für dieses Projekt erstellt und MIT-lizenziert. Keine Resolume-, Shadertoy- oder anderen fremden Demo-Assets wurden übernommen. `Fluxelier.DemoAssets` erzeugt die MP4-/GIF-/PNG-/JPEG-/BMP-/WebP-/GLSL-Beispiele mit eigenem C#-Code und dem bereits eingerichteten FFmpeg; es ergänzt keine NuGet-Abhängigkeiten. Herkunft, Erzeugungsbefehl und MIT-Lizenz liegen dem Demo-Ordner bei.

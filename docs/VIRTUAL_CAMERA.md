# Virtuelle Kamera unter Windows 11

Seit Version 0.73.0 enthält das Windows-x64-Release die virtuelle Kamera. Die Fluxelier-Desktop-App kann Program unter Windows 11 als Kamera mit 1280 × 720, 30 fps und NV12 bereitstellen. Sie sendet den Mix inklusive Clip-, Ebenen- und Master-Effekten, Master-Fader und Blackout. Die Ausgabe verwendet den Program-Canvas mit schwarzen Rändern, wenn das Seitenverhältnis von 16:9 abweicht.

## Elgato Facecam in Teams verwenden

1. In Fluxelier **Live inputs… → Windows video input…** öffnen, die **Elgato Facecam MK.2** als Clip platzieren und in der Matrix starten. Die gewünschten Effekte hinzufügen. Die Windows-Live-Eingänge verwenden das bereits für Fluxelier eingerichtete FFmpeg. [Live-Eingänge](LIVE_INPUTS.md)
2. **Live inputs… → Virtual camera output… → Set up and start…** wählen. Windows fragt einmal nach Administratorfreigabe. Danach reicht **Start camera**. Die Schnittstelle nutzt die mit Fluxelier ausgelieferte Kamerakomponente und Windows Media Foundation. [Virtuelle Kameras in Windows](https://learn.microsoft.com/en-us/windows/win32/api/mfvirtualcamera/nf-mfvirtualcamera-mfcreatevirtualcamera)
3. In der Teams-Desktop-App **Einstellungen → Geräte → Kamera** öffnen und **Fluxelier (Windows virtuelle Kamera)** auswählen. Der Zusatz zum Namen richtet sich nach der Windows-Sprache. Das Ergebnis in der Vorschau prüfen und das Mikrofon separat auswählen. [Teams-Geräteeinstellungen](https://support.microsoft.com/de-de/teams/notifications-settings/manage-your-device-settings-in-microsoft-teams)

Der DirectShow-Eingang verarbeitet die Kamera derzeit mit 640 × 360 und bis zu 30 fps. Die ausgegebene 720p-Mischung kann höher aufgelöste Titel und andere Quellen enthalten. Die Details des Kamerabilds bleiben durch das Eingangsraster begrenzt.

**Stop camera** und das Schließen von Fluxelier entfernen die Kamera aus der laufenden Windows-Sitzung. Der Dialog kann während der Ausgabe geschlossen werden. **Remove registration** entfernt auf Wunsch mit Administratorfreigabe die Windows-Registrierung des Kameramoduls für dein Konto. Beim nächsten Start fragt Fluxelier erneut nach der Einrichtung. Die Geräteausgabe startet ausschließlich manuell. Sie gehört zum aktuellen Windows-Konto und wird in Sets und Paketen nicht gespeichert.

## Technik und Prüfung

Die mitgelieferte Media-Foundation-Quelle läuft im Windows Camera Frame Server. Die Registrierung lädt die Datei aus einem administrativ geschützten Ordner unter `Program Files`. Der Dienst erstellt pro Konto einen geschützten gemeinsamen Speicher für das jeweils jüngste Bild. Fluxelier liest Program nur in GL-Callbacks und bei aktiver Abfrage aus. Spout und die virtuelle Kamera verwenden dasselbe GL-Ziel für den Export. Die Konvertierung nach NV12 findet außerhalb des Render-Callbacks statt. Blackout, Kontextverlust und alte Renderdaten führen zu Schwarz.

`Fluxelier.exe --smoke-test <report.json> virtual-camera` prüft den Bildpfad mit einem erzeugten Testmuster und einem Media-Foundation-Leser. `virtual-camera-windows` prüft zusätzlich die Windows-Geräteerkennung und die Bildausgabe über die bereits für diesen Build registrierte Kamera. Mit dem eingerichteten FFmpeg verwendet dieser Test einen separaten DirectShow-Leser. Die automatische Prüfung verwendet keine physische Kamera.

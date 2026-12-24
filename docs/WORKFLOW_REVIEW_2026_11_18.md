# Fluxelier im Live-Betrieb

18. November 2026 · Ausgangspunkt ist Fluxelier 0.39. Die Prüfung verbindet eine Quellcode-Sichtung mit öffentlich zugänglichen Herstellerhandbüchern. Die Aussagen zu anderen Produkten beziehen sich auf dokumentierte Bedienabläufe. Die Prioritäten sind aus diesen Abläufen und dem Fluxelier-Code abgeleitet.

Fluxelier bietet bereits Clip-Audition, A/B-Mischung, vorbereitete Cues mit Follow, Ausgabeprofile und Node-Monitoring. Der größte unmittelbare Gewinn liegt darin, Start, Wiedergabestatus und Blackout in einer dicht belegten Matrix schneller erfassbar zu machen. [Implementierungsstand](IMPLEMENTATION_PLAN.md)

## Bedienoberfläche für dunkle Räume

Warmes Graphit bildet die Grundfläche, abgestufte Grautöne trennen Bedienelemente und Bernstein akzentuiert wichtige Aktionen und Wartezustände. Clip-Vorschaubilder tragen die Medienfarben. Kurze Beschriftungen und Symbole unterscheiden Wiedergabe, Pause, Warteschlange und Blackout auch bei ähnlichen Farbtönen. Ein eigener sichtbarer Tastaturfokus hilft, vor dem Auslösen die richtige Kachel zu erkennen. Als Entwurfsmaßstab dienen die W3C-Kriterien für Kontrast, Farbgebrauch und sichtbaren Fokus. [WCAG 2.2](https://www.w3.org/TR/WCAG22/)

**Booth view** dimmt die Program-Vorschau und die Clipbilder der Matrix im Hauptfenster. Die Einstellung gilt für die laufende Anwendung. **F12** schaltet dort Blackout. Der geplante **Performance-Schreibschutz** ist ein eigenes Funktionspaket gegen versehentliche Änderungen am Set während einer Show.

## Beobachtungen bei anderen Werkzeugen

| Werkzeug | Dokumentierter Ablauf | Ansatz für Fluxelier |
| --- | --- | --- |
| Resolume Arena und Avenue | Bedienfelder lassen sich ausblenden, verschieben und als Layout speichern. Farben organisieren Clips, Ebenen und Spalten. Tastaturbefehle lassen sich frei zuordnen. | Primäre Show-Aktionen an festen Positionen halten. Clip-Farben als Orientierung nutzen und Wiedergabestatus durch Text und Form sichtbar machen. [Layouts](https://resolume.com/support/en/layouts), [Tastaturbelegung](https://resolume.com/support/keyboard-shortcuts) |
| QLab | Show Mode schützt die Cue-Liste vor versehentlichem Verschieben, Löschen und Bearbeiten per Maus oder Tastatur. Cue Carts bieten vergrößerbare Startflächen. | Einen ausdrücklichen Performance-Schreibschutz für Matrix und Set einführen. Start, Stop, Fader, Cue-Go und Blackout bleiben während der Show schnell erreichbar. [Workspace](https://reference.qlab.app/docs/v5/fundamentals/workspace/), [Cue Carts](https://reference.qlab.app/docs/v5/fundamentals/cue-carts/) |
| TouchDesigner | Perform Mode zeigt eine für die Vorführung vorbereitete Bedien- oder Ausgabefläche separat von der Autorenumgebung. | Die bestehende Matrix, den Transport und die Cue-Bedienung als kompakte Oberfläche für den Auftritt zusammenführen. [Perform Mode](https://learn.derivative.ca/courses/100-fundamentals/lessons/105-comps-interfaces-organization-outputs/topic/perform-mode-output-basics/) |
| Millumin | Mehrere Boards gliedern die Show. Spalten tragen Titel und Notizen. Silent Edition erlaubt Vorbereitung im Workspace bei weiterlaufender Ausgabe. | Cue-Abschnitte, Notizen und ein festes Now/Next in einem Browser gruppieren. Für eine spätere Probe eines vollständigen Cues auf der isolierten Clip-Audition aufbauen. [Dashboard](https://help.millumin.com/docs/playback/dashboard/) |
| QLab Devamp | Ein Devamp-Cue kann am Ende der gerade laufenden Wiederholung oder des aktuellen Abschnitts eine Aktion auslösen. | Lokalen Video- und GIF-Cues ein bewusstes „Nach dieser Runde weiter“ anbieten. Den Folge-Cue früh vorbereiten und bei verpasster Bereitschaft sichtbar abbrechen. [Devamp](https://qlab.app/docs/v5/other-cues/devamp-cues/) |

## Optimierungskandidaten im Quellcode

- **Matrix bei Live-Eingaben gezielt aktualisieren.** `MainWindow.OnChanged` ruft `Refresh` auf. Auch ein Faderschritt erreicht dadurch alle sichtbaren Layer-Zeilen und aktualisiert Cliptexte, Tooltips und Posterbindungen erneut. Ein Profil mit dicht belegter Matrix und synthetischem MIDI-Eingang kann Aufrufzahl, UI-Thread-Zeit und Allokationen je Aktion erfassen. Danach lassen sich Fader-, Transport-, Auswahl- und Medienänderungen an die betroffenen Ansichten weitergeben. `ChangeKind.Parameter` wird für unterschiedliche Werte verwendet. Ein feinerer Änderungshinweis muss deshalb auch Umbenennungen, Farbe und Effektparameter korrekt aktualisieren. [MainWindow.cs](../src/Fluxelier.Desktop/MainWindow.cs), [MixerEngine.cs](../src/Fluxelier.Core/MixerEngine.cs)
- **Bankwechsel separat messen.** `RebuildRows` erzeugt beim Bankwechsel sämtliche sichtbaren Zeilen samt Kacheln und Drag-Handlern neu. Ein Wechseltest mit voller Matrix soll Layoutzeit, Fokus und Vorschau-Aktualisierung erfassen. Sind die Kosten relevant, können bestehende Zeilen neue Slotadressen erhalten. Launch-, Drop- und Auswahlziele müssen nach jedem Wechsel die gerade sichtbare Bank adressieren. [MainWindow.cs](../src/Fluxelier.Desktop/MainWindow.cs), [ClipMatrix.cs](../src/Fluxelier.Desktop/Matrix/ClipMatrix.cs)
- **Vorschau-Taktung messen.** Das Hauptfenster und jedes geöffnete Ausgabefenster berechnen die Komposition in ihrem GL-Kontext. Ein optionaler Vorschau-Takt könnte Rechenzeit sparen, wenn Ausgaben und Medienlast hoch sind. Vor einem Eingriff die Kosten bei 1, 2, 4 und 8 Videospuren messen sowie Shader-Kompilierung, Poster, Farbpipette und Monitoring berücksichtigen. [MixerSurface.cs](../src/Fluxelier.Desktop/Rendering/MixerSurface.cs)
- **Lesbarkeit mit dichten Zuständen prüfen.** In der Ausgangsversion verwendete die Fußzeile eine feste Ebenenzahl und Mute war in der Zeile vor allem an der Farbe erkennbar. Bei einer vollen Matrix gleichzeitig Auswahl, Tastaturfokus, Pause, wartenden Start und Blackout prüfen. Kompakte Fenster und 125–150 % Windows-Skalierung sind sinnvolle Prüfgrößen. [MainWindow.cs](../src/Fluxelier.Desktop/MainWindow.cs), [LayoutSmokeTest.cs](../src/Fluxelier.Desktop/Diagnostics/SmokeTests/LayoutSmokeTest.cs)

## Reihenfolge für den weiteren Ausbau

1. **Performance-Schreibschutz (F04).** Laufzeitmodus mit abgesicherten Edit-Aktionen einschließlich Import, Verschieben, Löschen, Undo und Mapping-Bearbeitung. Maus, Touch, Tastatur, Kontextmenüs und Drag-Drop anhand derselben Regeln prüfen. Der Modus hält Start, Stop, Fader, Cue-Auslösung und Blackout erreichbar.
2. **Parameter- und Mapping-Inspektor (F05).** Für einen gewählten Regler Grundwert, wirksamen Wert, Treiber, MIDI-Pickup und manuelle Übernahme gemeinsam zeigen. Der Sprung zur zuständigen Zuordnung spart in der Show die Suche durch mehrere Dialoge.
3. **Cue-Browser (F02), danach Loop-Ende-Aktionen (F03).** Abschnitte und Now/Next zunächst als Ansicht auf vorhandene Cue- und Clip-IDs aufbauen. Loop-Ende als ausdrücklich gewählte lokale Follow-Bedingung mit Prepare und Abbruch bei verpasster Deadline umsetzen.

Die Paketnummern gehören zum bestehenden Ausbauplan. [Weitere Werkzeuge und Nutzerwünsche](ALTERNATIVES_WORKFLOWS_AND_REQUESTS.md)

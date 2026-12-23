# Einzelanalyse der VJ-, Visual- und Mapping-Werkzeuge

**Neueste Fortsetzung gegen 0.38:** [Weitere Show-/Medienwerkzeuge und öffentliche Nutzerwünsche](ALTERNATIVES_WORKFLOWS_AND_REQUESTS.md) ergänzt elf Referenzen mit aktuellem Quellcode-Abgleich und zwanzig priorisierten Umsetzungspaketen.

**Aktualisierung 10. November 2026:** [Vertiefung gegen Fluxelier 0.37 und öffentliche Nutzerwünsche](ALTERNATIVES_UPDATE_2026_11.md) ergänzt HeavyM/NestDrop, korrigiert die aktuelle UltimateVJ-Library-Einordnung und enthält priorisierte Anschlussaufgaben. Die nachfolgende Ausgangslage bleibt ein historischer Vergleich gegen 0.28; inzwischen umgesetzte Etappen stehen im Implementierungsplan.

Stand: **9. November 2026**, Vergleichsbasis **Fluxelier 0.28.0**. Diese Untersuchung vertieft [ALTERNATIVES_REVIEW.md](ALTERNATIVES_REVIEW.md). Sie untersucht kostenlose, eingeschränkt kostenlose und kommerzielle Programme als Konzeptquellen. Es geht um eigenständige Funktionen und Arbeitsabläufe, nicht um Code-, Shader-, Asset- oder UI-Migration.

## Untersuchungsumfang und Aussagekraft

Ausgewertet wurden öffentliche Handbücher, Projekt-Dokumentationen, Hersteller-Funktionsseiten und einzelne Änderungsprotokolle. Die Programme wurden **nicht installiert oder im praktischen Vergleich vermessen**. Ein dokumentiertes Feature belegt weder dessen Zuverlässigkeit noch unsere Fähigkeit, die genannte Leistung zu erreichen. Detailangaben können zudem einen Entwicklungsstand beschreiben, der noch nicht im Download enthalten ist.

18 Werkzeuge sind einzeln eingeordnet. Für 17 ergeben sich konkrete, belegbare Konzepte; bei EWOCvj2 bleiben erhebliche Dokumentationslücken. Der geteilte ChatGPT-Link liefert beim aktuellen Abruf nur eine Hülle, keinen auswertbaren Gesprächsinhalt. Die Untersuchung verwendet daher den bisherigen Werkzeugkatalog und eigenständig recherchierte Primärquellen. GrandVJ konnte inzwischen über die offizielle VJ-Unterseite genauer berücksichtigt werden.

**Leseschlüssel:** „Dokumentiert“ beschreibt das andere Produkt. „Für Fluxelier“ ist unsere eigene Produktentscheidung. „Erster sinnvoller Umfang“ beschreibt geplante Arbeit, keine schon ausgelieferte Funktion. Die Quellen stehen jeweils direkt bei den belegten Angaben. Preise und Versionsnummern sind kein Auswahlkriterium; wichtiger sind Workflow, Nutzen und technische Anschlussfähigkeit.

## Ausgangslage bei uns

Fluxelier besitzt bereits eine starke Grundlage: acht dynamische Ebenen mit bis zu 64 Platzierungen pro Ebene, unabhängige Clip-Einstellungen und Ausschnitte, 24 Blend-Modi, 33 geordnete Effekte auf Clip/Ebene/Master, benannte Parameter, MIDI-Learn/Pickup, Ressourcen- und Effektpreset-Bibliotheken, quantisierte Starts, isolierte Clip-Vorschau und explizit gepaarte Render-Nodes.

Die größten Lücken liegen bei **Übergängen und Medienvorbereitung**, **gemeinsamer Parametersteuerung**, **vollständigen Looks/Cues**, **Ausgabegeometrie** und **Betriebssicherheit**. Mehr Einzel-Effekte allein lösen diese Lücken nicht. Die beiden Beat-Effekte sind noch keine allgemeine Modulationsarchitektur. Die Clip-Audition zeigt eine isolierte Quelle mit eingefrorenen Effekten auf Schwarz; sie ist keine Vorschau der kompletten laufenden Mischung. Nodes besitzen noch keine Medienverteilung, Panorama-Geometrie oder Frame-Synchronisierung.

## 1. UltimateVJ — Parameteranimation und sichere Projektarbeit

**Dokumentiert:** Numerische Parameter können über Wellenformen, Clipposition, Hüllkurven oder Audio getrieben werden. Manuelle Grundwerte und temporär berechnete Werte bleiben getrennt; nicht verfügbare Treiber haben definierte Rückfälle. Die Bibliothek verbindet Suche, Typfilter, Favoriten, zuletzt ausgelöste Clips und Collections. Diese Bibliotheksseite ist ausdrücklich als Entwicklungsdokumentation gekennzeichnet. [Animation](https://ultimatevj.com/docs/effects/animation-and-modulation/), [Library/Collections](https://ultimatevj.com/docs/using-ultimate-vj/library-and-collections/).

Die Speicherdokumentation beschreibt atomare Dateien, periodische Recovery, Besitzkennzeichen zur Unterscheidung laufender Instanzen und eine Wiederherstellung, die das ursprüngliche Showfile nicht still überschreibt. Unterschiedliche Preset-Arten trennen Show, Look und Ausgabeaufbau. [Sets und Speicherung](https://ultimatevj.com/docs/files/sets-presets-and-storage/).

**Für Fluxelier:** Das wichtigste Konzept ist eine eindeutige Antwort auf „Wer steuert diesen Wert gerade?“. Jeder geeignete Regler sollte Grundwert, wirksamen Wert, Treiber und manuelle Übernahme anzeigen. Abschalten der Animation stellt den Grundwert wieder her. Ein Suchfilter darf weder Clip-IDs noch die APC-Belegung umnummerieren. Recovery verdient einen eigenen Einstieg beim nächsten Start, getrennt vom bewussten Speichern.

**Erster sinnvoller Umfang:** LFO für vorhandene numerische Effektparameter; Anzeige „Manuell / LFO / übernommen“, Min/Max, Beat-/Sekunden-Uhr. Dazu eine begrenzte, atomare Recovery-Datei je Session/Instanz. Favoriten und Collections gehören an Ressourcen bzw. eine ausdrücklich gewählte Platzierung, nicht versehentlich an beide.

**Abgrenzung:** Keine automatischen Netzwerkverbindungen nach dem Laden. Keine endlos wachsende Recent-Liste. Die beschriebenen Entwicklungsfeatures sind keine Zusage zum aktuellen UltimateVJ-Binary. Priorität bei uns: **sehr hoch**.

## 2. Phosphor — einheitliche Bedienung und Installationsbetrieb

**Dokumentiert:** Ein Listen-/Learn-Ablauf gilt für Regler, Buttons, Pads und Clips. Zuordnungen zeigen ihre Quelle und erlauben Umkehrung/Bereichsbegrenzung. Eigene Bedienflächen können mehrere Parameter gemeinsam beeinflussen; Modulation, quantisierte Starts, Trigger-Arten und Controller-Rückmeldungen sind beschrieben. [MIDI-Workflow](https://phosphorfx.com/guides/midi-controller-vj/).

Die Installationsanleitung beschreibt exportierte Shows, gesperrte Bedienung, Autopilot, Wiederherstellungs-Snapshots, Watchdog und Telefonsteuerung. Die Mapping-Anleitung beschreibt Oberflächen, Mesh, Masken, Edge-Blending und Ausgangsfarbkorrektur. Das sind Herstellerangaben; insbesondere die Installations-/Mapping-Anleitungen beziehen sich auf Macs, weshalb allgemeine Plattformwerbung nicht als Nachweis identischer Windows-Funktionen dient. [Installation](https://phosphorfx.com/guides/installation-that-runs-itself/), [Mapping](https://phosphorfx.com/guides/projection-mapping/).

**Für Fluxelier:** Unsere bestehenden MIDI-Wege sollten als einheitliches UI-Konzept sichtbar werden: kleine Zuordnungsanzeige am Control, direktes Bearbeiten und ein eigener Monitor für eingehende Nachrichten und wartenden Pickup. Eine Performance-Seite kann aus vorhandenen Parameteradressen aufgebaut werden. Für Dauerbetrieb sind Wiederherstellung und ein bewusst aktivierter Nur-Abspielen-Modus wertvoll.

**Erster sinnvoller Umfang:** Anheftbare Controls, acht benennbare Makros, Zuordnungsanzeige und Show-Preflight. Später ein explizites Installationsprofil mit festgelegtem Startprojekt und Ausgaben.

**Abgrenzung:** Watchdog und Wiederaufnahme sind ein eigener Betriebsmodus; sie dürfen nicht heimlich lokale Wiedergabe oder Node-Befehle erneut auslösen. Telefonzugang bleibt authentifiziert und opt-in. Kein Grund für Accounts oder Cloud-Zwang. Priorität: **Bedienung hoch, Installationsautomatik später**.

## 3. Ghost Arcade — Makros, Decks und realistische Leistungsdiagnose

**Dokumentiert:** Die Makro-Dokumentation beschreibt acht globale Regler mit mehreren Zielparametern, individuellen Bereichen und festen Zielbindungen. Fehlende Ziele werden sichtbar. Ein Parameter besitzt eine eindeutige Makro-Zuständigkeit. Zugleich nennt das Handbuch Grenzen: Makros steuern dort derzeit numerische Effektparameter, nicht pauschal sämtliche Ebenen- und Instrumentwerte. [Makros und Snapshots](https://ghostarcade.live/docs/macros-snapshots).

Die Leistungsdokumentation unterscheidet hardwarebeschleunigte Standardcodecs, HAP-Pfade und Fallbacks. Sie behandelt begrenztes Vorbereiten von Clips und unterschiedliche Belastungen bei kalten/warmen Starts, Spaltenstarts und unterbrochenen Übergängen. Die Produktbeschreibung ergänzt Decks, Crossfader, Touch-Bedienung und Mapping. [Performance](https://ghostarcade.live/docs/performance), [Produkt](https://ghostarcade.live/).

**Für Fluxelier:** Besonders passend sind acht Makros für die acht LPD8-Regler. „Energy“ könnte Bloom, Sättigung und Bewegungsstärke mit unterschiedlichen Bereichen verändern. Ziele dürfen nicht der zufälligen Inspector-Auswahl folgen. Zusätzlich sollte die UI zeigen, ob ein Clip vorbereitet ist und welcher Teil des Bildpfads langsam ist.

**Erster sinnvoller Umfang:** Makroliste mit Zielnamen, Bereichen, invertierter Zuordnung und fehlenden Zielen; statischer Grundwert plus eindeutig geregelte Live-Steuerung. Medienstatus zunächst „nicht vorbereitet / wird vorbereitet / bereit / Fehler“, gekoppelt an Quelle, Range und Qualitätsstufe.

**Abgrenzung:** Hardware-Decoding ist kein Synonym für HAP und keine automatische Lösung aller Ruckler. Wir brauchen Messungen des vollständigen Wegs bis zum sichtbaren Bild. Stage-Simulatoren und 3D-Venue-Modelle hätten aktuell deutlich weniger Nutzen. Priorität: **sehr hoch**.

## 4. SynapseRack — Verbindungen verständlich machen, Loops verbessern

**Dokumentiert:** Mixer, Knoten, Gruppen und eigene Panels verbinden Bildverarbeitung mit Kontrollsignalen. Der MIDI-Learn-Modus markiert zuweisbare Elemente; ein Pad-Grid lässt sich über vier Eckpunkte einlernen. Das Handbuch benennt auch Fallstricke: Geräte werden bei bestimmten Zuordnungen nicht unterschieden, und sehr geringe Note-Velocity kann unter der Button-Schwelle bleiben. [Produkt](https://synapserack.com/en/), [MIDI-Mapping](https://synapserack.com/en/docs/midi-mapping/).

Crossfade Loop überlagert Ende und Anfang eines Videos. Die Dauer beträgt fest zehn Prozent der Cliplänge; die Einstellung wird als Materialeigenschaft wiederverwendet. Das Handbuch nennt eine mögliche noch nicht vorbereitete Überlagerung beim zu frühen Aktivieren. [Crossfade Loop](https://synapserack.com/en/docs/crossfade-loop/).

**Für Fluxelier:** Der visuelle Learn-Modus ist eine gute Verbesserung, während wir unsere Geräteidentität, Pickup- und Note-Gate-Regeln behalten sollten. Noch wertvoller für die YouTube-/Demoscene-Ausschnitte ist ein optional geglätteter Loop. Bei uns muss er zur **Platzierung mit ihrem In/Out** gehören, damit zwei Ausschnitte derselben Datei unabhängig bleiben.

**Erster sinnvoller Umfang:** Loop-Überblendung mit einstellbarer Dauer und eigener Vorschau, begrenzt durch Ausschnittlänge und Decoderbudget. Bei fehlender Vorbereitung klare Rückmeldung statt unerwartetem halbfertigem Übergang. Einstellungen erhalten ein Undo; Live-Position und andere Platzierungen bleiben erhalten.

**Abgrenzung:** Ein frei programmierbarer Knoteneditor ist hierfür nicht erforderlich. Grid-Learn wäre nur für zusätzliche Controller sinnvoll; das APC-Profil bleibt der schnelle Standard. Priorität: **Loops hoch, Patch-Editor später**.

## 5. Splode Lab Live — schnelle Experimente und Bewegungsrezepte

**Dokumentiert:** Die kostenlose Beta kombiniert Clip-Decks, Shader, MilkDrop, JavaScript und Livequellen mit MIDI/OSC und Videoaustausch. Decks können unterschiedlich gestaltet werden. Der Entwickler beschreibt außerdem textbasierte Vōdl-Choreografien mit Ausdrücken, Oszillatoren, Hüllkurven und Hot-Reload. [Produkt](https://splodelab.com/), [Entwickler-Dokumentation](https://addr010.github.io/splodelab-releases/).

**Für Fluxelier:** Der attraktive Teil ist, mit wenig Vorbereitung einen lebendigen Look zu erzeugen. Dafür brauchen wir zuerst gute Rezepte: „über vier Beats hineinzoomen“, „Titel in zwei Takten einblenden“, „Farben je Takt wechseln“. Solche Rezepte sollten die gleichen gespeicherten Treiber benutzen wie der normale Parameter-Editor. Dazu passen eigene Text-/Titelquellen und visuell erkennbare Performance-Bänke.

**Erster sinnvoller Umfang:** Eine kleine Bibliothek eigener Bewegungsrezepte mit verständlichen Vorschauen, Parametern und Reset. Text als echte Quelle mit Schriftwahl, Ausrichtung, transparentem Hintergrund und optionalem Ein-/Ausblenden; keine fest gerasterten Fremdvorlagen.

**Abgrenzung:** Eine JavaScript-Laufzeit, MilkDrop-Kompatibilität und beliebiger Hot-Reload wären drei zusätzliche Projekte. Sie sollten nicht vorausgesetzt werden, um einfache Animationen zu ermöglichen. Geänderte Shader müssen weiterhin vor Veröffentlichung kompilieren. Die betrachteten Quellen sind überwiegend Entwickler-Funktionsbeschreibungen, keine vollständige Referenz sämtlicher Fehlerfälle. Priorität: **Rezepte/Text mittel bis hoch, Skriptlaufzeit niedrig**.

## 6. vimix — Geometrie direkt im Bild bearbeiten

**Dokumentiert:** vimix stellt räumliches Mischen und die direkte Bearbeitung von Bildgeometrie in den Mittelpunkt. Das ältere Handbuch zeigt getrennte Ansichten für Deckkraft, Geometrie, Ebenenreihenfolge und Textur/Masken, Gruppenbearbeitung und numerische Werte. Es beschreibt auch Aufnahmeparameter und die Abwägung zwischen Bildrate und korrekter Laufzeit bei überfülltem Aufnahmebuffer. Das Wiki bezeichnet sich inzwischen selbst als veraltet; die neue Projektdokumentation ist noch im Aufbau. [Projekt](https://brunoherbelin.github.io/vimix/), [älteres Handbuch](https://github.com/brunoherbelin/vimix/wiki/User-manual), [neue Dokumentation](https://brunoherbelin.github.io/vimix-docs/).

**Für Fluxelier:** Transform und Shape mask sind vorhanden, aber Griffe im Bild wären intuitiver als ausschließlich Zahlenregler. Verschieben, Skalieren, Drehen und Drehpunkt sollten direkt in einer Editor-Vorschau möglich sein. Zahlen bleiben für genaue Anpassung verfügbar. Die Matrix muss dabei nicht durch eine räumliche Mixerfläche ersetzt werden.

**Erster sinnvoller Umfang:** Ein klarer „Transform bearbeiten“-Modus mit großen Griffen, optionalem Raster, Seitenverhältnissperre und Reset. Eine Drag-Geste entspricht genau einem Undo. Vorschau und Apply müssen das ursprüngliche Effektziel prüfen; keine heimlichen Live-Starts.

**Abgrenzung:** Aufnahme ist ein eigener Ausgabeabnehmer mit begrenzter Queue; ein langsamer Encoder darf die Show nicht blockieren. Die genaue heutige vimix-UI lässt sich aus dem älteren Wiki nicht vollständig ableiten. Priorität: **direkte Manipulation hoch, Recording anschließend**.

## 7. EWOCvj2 — Recherchegrenze sichtbar halten

**Belegbar:** Das offizielle Repository beschreibt einen modernen offenen Videomixer im Beta-Stadium, verweist auf externe Dokumentation und empfiehlt einen Entwicklungsbuild von der Website. Die verlinkten Projekt-/Dokumentationsseiten waren beim wiederholten Abruf nicht erreichbar. Die Repository-Beschreibung allein reicht für belastbare Aussagen über Loopstation, Automationsumfang, Übergangsverhalten oder aktuelle Controller-Unterstützung nicht aus. [Offizielles Projekt und README](https://github.com/paleajed/EWOCvj2).

**Für Fluxelier:** Aus diesen begrenzten Belegen leite ich bewusst keine weitere Funktionspriorität ab. Die Tatsache, dass das Repository Integrationsbestandteile enthält, beweist nicht, wie gut ein konkreter Workflow funktioniert. Eine allgemeine Mixeridee wäre ohnehin bereits durch mehrere bessere Quellen abgedeckt.

**Offener Vergleich:** Sobald die Dokumentation zugänglich ist, wären die interessanten Fragen: Wie werden Clipvarianten organisiert? Gibt es Aufzeichnung und Wiederholung von Gesten? Wie verhalten sich Vorschau, Loopgrenzen, Deckwechsel und laufende Medien bei Änderungen? Welche Teile bleiben unter Last reaktionsfähig? Diese Punkte sind **Prüffragen, keine bestätigten Features**.

**Entscheidung:** EWOCvj2 bleibt im Katalog, erhält aber keine scheinpräzise Bewertung und keinen eigenen Implementierungsauftrag. Das ist eine Lücke der vorliegenden Recherche, keine negative Qualitätsbewertung des Programms. Priorität: **weitere Belege abwarten**.

## 8. TiXL / Tooll3 — selektive Snapshots und Look-Morphing

**Dokumentiert:** TiXL kombiniert wiederverwendbare Operatoren, prozedurale Animation und Keyframes. Presets betreffen Operatoren; Snapshots fassen ausgewählte Instanzparameter zusammen. Einzelne Parameter können ausdrücklich einbezogen oder ausgeschlossen werden. Geänderte Werte sind sichtbar, Variationen lassen sich überblenden, und APC-Mini-Steuerung wird beschrieben. [Einführung](https://help.tixl.app/), [Presets und Snapshots](https://help.tixl.app/using/PresetsAndSnapshots/).

**Für Fluxelier:** Unsere Effektpresets beantworten „Welche Kette möchte ich einsetzen?“. Ein Look-Snapshot beantwortet etwas anderes: „Welche Werte bestimmter vorhandener Effekte möchte ich später wieder abrufen?“. Das kann mehrere Ebenen umfassen, ohne Clips neu zu laden oder die ganze Session zurückzusetzen. Besonders nützlich wäre die Auswahl „nur Farbe und FX, keine Masterdeckkraft, keine Medien, kein Blackout“.

**Erster sinnvoller Umfang:** Benannte Looks mit einer expliziten Liste stabiler Zieladressen. Recall verändert nur diese Ziele; fehlende Ziele werden vorab angezeigt. Eine Vorschau der erfassten Werte und „vom gespeicherten Look verändert“ verhindern versehentliches Überschreiben. Danach Morphing zwischen kompatiblen numerischen Parametern.

**Abgrenzung:** Blend-Modi, Boolesche Werte und Ressourcen dürfen nicht wie kontinuierliche Zahlen interpoliert werden. Unterschiedliche Effektketten erfordern entweder harte Zustandswechsel oder eine echte Bildüberblendung. Keine Live-Hover-Experimente auf dem Program-Ausgang. Das TiXL-APC-Konzept ersetzt nicht unsere feste Zuordnung der neun Fader. Priorität: **hoch**.

## 9. cables.gl — wiederverwendbare Bausteine mit klarer Oberfläche

**Dokumentiert:** Aus mehreren Operatoren lassen sich Subpatch-Operatoren erzeugen. Veröffentlichte Variablen erlauben die Anbindung von außen. Ein Profiler analysiert die CPU-Kosten von Operatoren und Unterpatches. Das ist eine andere Tätigkeit als das bloße Abspielen von Clips. [Subpatches](https://cables.gl/docs/5_writing_ops/patchingops/subpatchops), [Variablen](https://cables.gl/docs/4_export_embed/dev_embed_vars/dev_embed_vars), [Profiler](https://cables.gl/docs/9_performance_optimization/01_tools/02_profiler/profiler_howto).

**Für Fluxelier:** Wiederverwendbare „Visual-Instrumente“ wären sinnvoll: intern eine Kombination eigener Generatoren und Effekte, außen wenige benannte Regler wie Density, Speed und Palette. Auch eine komplexe Kreation sollte in der Matrix wie eine normale Quelle verwendbar sein. Das einfache Außeninterface ist dabei wichtiger als die spätere grafische Verkabelung.

**Erster sinnvoller Umfang:** Eigene Generator-Presets mit benannten, typisierten Eingängen, stabilen Schlüsseln und Versionskennzeichen. Später zusammengesetzte Instrumente mit expliziten Ein-/Ausgängen. Die technische Auswertung kann zunächst ohne grafischen Patch-Editor entstehen.

**Abgrenzung:** Nicht die Browser-/JavaScript-Engine einbetten und nicht jedes neue Instrument zu einem beliebigen Programm mit Datei-/Netzwerkzugriff machen. CPU-Profiling allein sagt nichts über die gesamten GPU-Kosten aus. Typfehler, fehlende Ressourcen und Zyklen müssen vor dem Start verständlich gemeldet werden. Priorität: **Architektur vorbereiten, Autoreneditor später**.

## 10. Hydra — Feedback und Bild-zu-Bild-Modulation

**Dokumentiert:** Hydra verknüpft Quellen, Transformationen und Bildoperationen in einer live codierbaren Videosynthese. Mehrere virtuelle Ausgänge können wieder als Quelle dienen. Die Modulationsoperationen verwenden ein Bild, um die Geometrie eines anderen zu verändern; das unterscheidet sich vom Mischen ihrer Farben. [Überblick](https://hydra.ojack.xyz/docs/), [Ausgänge](https://hydra.ojack.xyz/docs/docs/learning/video-synth-basics/outputs/), [Modulation](https://hydra.ojack.xyz/docs/docs/learning/video-synth-basics/modulate/).

**Für Fluxelier:** Das eröffnet sichtbar neue Looks: Nachleuchten, Trails, Zoom-Feedback, rotierende Rückkopplungen und Displacement durch eine andere Bildquelle. Anders als ein weiterer einfacher Farbfilter können diese Effekte den zeitlichen Charakter des Materials verändern. Eine kontrollierte Feedback-Stufe passt zu unseren geordneten Effektketten.

**Erster sinnvoller Umfang:** Ein eigener Feedback-Effekt mit Decay, Zoom, Rotation und Reset, zunächst mit genau definiertem Speicher je Instanz und Auflösungsbudget. Danach Noise-Displacement; externe Layer-/Bild-Eingänge erst mit einem ausdrücklichen Ressourcenmodell.

**Abgrenzung:** Parameter-Modulation und Bild-Modulation sind verschiedene Funktionen. Ein gewöhnlicher Effektgraph darf keine unkontrollierten Zyklen bekommen; Feedback braucht eine ausdrücklich um ein Bild verzögerte Verbindung. Bei Stop, Quellenwechsel, Resize und Context Loss müssen Speicher und Reset-Semantik klar sein. Vorschau und Live benötigen getrennte Historien. Priorität: **mittel bis hoch**.

## 11. TouchDesigner — Zuständigkeit von Parametern und Messbarkeit

**Dokumentiert:** Parameter-Binding verbindet mehrere Bedienelemente mit einer zentralen Wertquelle und kennzeichnet gebundene Parameter. Performance Monitor und Probe helfen, Auswertungsreihenfolge, Laufzeiten und Speicherlast zu verstehen. Dabei ist die Unterscheidung CPU/GPU ausdrücklich wichtig; der normale Performance Monitor ist kein vollständiges GPU-Profil. [Binding](https://derivative.ca/UserGuide/Binding), [Performance Monitor](https://docs.derivative.ca/Performance_Monitor), [Probe](https://derivative.ca/UserGuide/Palette%3Aprobe).

**Für Fluxelier:** Inspector, Makro-Seite, MIDI und spätere OSC-Steuerung müssen dieselbe fachliche Adresse bedienen, nicht jeweils eigenen Zustand speichern. Ein Diagnosefenster sollte schlechte Bildrate aufschlüsseln: Decode-Wartezeit, Upload, Effekte, Komposition, UI, Ausgabe. „60 FPS“ allein verdeckt späte oder wiederholte Medienframes.

**Erster sinnvoller Umfang:** Eine zentrale Parameterbeschreibung mit Typ, Einheit, Bereich, neutralem Wert und erlaubten Steuerquellen; dazu begrenzte Diagnosesnapshots mit Median/hohen Perzentilen, wiederholten Frames und Pufferbelegung. Messpunkte dürfen den Renderpfad nicht durch synchrone GPU-Abfragen ausbremsen.

**Abgrenzung:** Keine zweite universelle 3D-/Sensor-Entwicklungsumgebung bauen. Bidirektionale Bindung ist nicht immer eine gute Makroregel: Bei mehreren Zielbereichen lässt sich ein manuell geänderter Zielwert nicht eindeutig in einen einzigen Makrowert zurückübersetzen. Zuständigkeit und Übernahme müssen dafür bewusst definiert werden. Priorität: **Grundlagen sehr hoch, universelle Graphen später**.

## 12. Resolume — fein definierte Performance-Aktionen

**Dokumentiert:** Clip-Trigger können normal, umschaltend oder gehalten sein. Fader-Start, Ausnahmen von Spaltenstarts, anpassbare Thumbnails, Auto-Pilot und individuelle Übergangsdauer sind beschrieben. Parameteranimation kann Zeit, Beat, Clipposition oder analysierten Ton verwenden; auch Auswahlwerte und Bypass besitzen eigene Regeln. [Clips](https://resolume.com/support/en/clips), [Parameteranimation](https://resolume.com/support/en/parameter-animation).

**Für Fluxelier:** Besonders nützlich wären „Ebene von Spaltenstart ausschließen“ für ein Logo oder einen Hintergrund, ein selbst gewähltes Posterframe pro Ausschnitt und unterschiedliche Trigger-Arten. Zwei Ausschnitte derselben Datei brauchen unterscheidbare Vorschauen. Ein Clip-Übergang sollte einen Layer-Standard erben können, aber pro Platzierung ausdrücklich überschreibbar sein. Der gespeicherte **Blend-Modus** bleibt davon getrennt: Er beschreibt die Mischung mit unteren Ebenen, nicht den zeitlichen Wechsel zum nächsten Clip.

**Erster sinnvoller Umfang:** Spaltenstart-Schutz und Posterwahl; anschließend Cut/Fade mit Dauer, klarer Vererbung und vorbereiteter Zielquelle. Toggle/Hold benötigen einen sichtbaren Status und eine klare Regel für Note-Off nach Bankwechsel oder nach bereits ersetztem Clip.

**Abgrenzung:** „Freie Ebene automatisch belegen“ und automatische Verteilung nach unten widersprechen unserem gewünschten Workflow. Auch Schnappschüsse sollen nur am gewählten Ziel eingefügt werden. Keine UI-Kopie. Späterer Auto-Pilot darf nach Stop oder Projektwechsel keine alten Starts wiederbeleben. Priorität: **sehr hoch**.

## 13. VDMX — Gesten aufnehmen und als Steuerquelle wiederverwenden

**Dokumentiert:** VDMX verbindet wiederverwendbare UI-Controls mit typisierten Datenempfängern und Sendern. LFO, Step-Sequencer, Cue List, Kommunikationsmonitor und eigene Control Surfaces nutzen dieses Modell. Der Data Looper nimmt Steuerwerte in Tracks auf und spielt sie an einer gewählten Uhr quantisiert wieder ab; Aufnahme-, Overdub- und manuelle Modi sind beschrieben. [Datensteuerung](https://docs.vidvox.net/vdmx/vdmx_data_io), [Plugins und Data Looper](https://docs.vidvox.net/vdmx/vdmx_plugins).

**Für Fluxelier:** Eine aufgenommene Reglerbewegung ist oft musikalischer und schneller erstellt als eine gezeichnete Kurve. Beispiel: vier Takte am LPD8 die Farbe und das Zoom-Makro bewegen, danach beide Bewegungen loopen lassen und mit den Händen andere Clips starten. Damit würde vorhandene Hardware stärker genutzt, ohne eine komplette Video-Timeline bauen zu müssen.

**Erster sinnvoller Umfang:** Aufnahme eines einzelnen Makros über 1/2/4/8 Takte, Start am nächsten Takt, sichtbarer Countdown, begrenzte Samplezahl und Play/Stop/Replace. Gespeichert wird die Kurve als eine Bearbeitung; das Abspielen schreibt nicht fortlaufend History. Mehrere Spuren und Overdub kommen später.

**Abgrenzung:** Kein zweites Steuersystem neben MIDI und Effekten. Der Recorder erzeugt einen Treiber für dieselben Zieladressen. Manueller Eingriff und Wiederaufnahme brauchen klare Regeln; eine Aufnahme darf bei Projektwechsel oder entferntem Ziel nicht weiterlaufen. Priorität: **hoch, nach Makro-/Treibergrundlage**.

## 14. MadMapper — Show-Inhalt und realen Ausgabeaufbau trennen

**Dokumentiert:** MadMapper bietet Oberflächen, Mesh-Warping, Béziermasken, Soft-Edge, Ausgangskalibrierung, Testbilder und Cues. Die Cue-Dokumentation unterscheidet vollständige Szenen von selektiv gespeicherten Parametern; so können beispielsweise Medienzuordnung und Oberflächenfarben getrennt abgerufen werden. [Funktionen](https://madmapper.com/madmapper/features), [Szenen-/Cue-Erklärung](https://madmapper.com/madmapper/faq), [Cue-Handbuch](https://download.madmapper.com/guides/Scenes%20and%20Cues.pdf).

**Für Fluxelier:** Der Veranstaltungsort braucht ein eigenes Ausgabeprofil. Darin stehen Screens, Quellrechtecke, Auflösungen, Warps, Masken und Kalibrierung. Ein anderes Set auf derselben Bühne darf die Geometrie nicht versehentlich verlieren. Ein Look-Recall darf weder einen Projektor verschieben noch dessen Kalibrierung ersetzen.

**Erster sinnvoller Umfang:** Virtuelle Leinwand mit benannten Screens und Quellrechtecken; zunächst lokal. Testbild, Bildschirmidentifikation und Vier-Punkt-Korrektur mit Vorschau/Apply. Danach Mesh, Masken und Edge-Blending inklusive getrennter Farb-/Helligkeitskorrektur.

**Abgrenzung:** Edge-Blending ist keine bloße Alpha-Rampe: Überlappung, Gamma und Schwarzwert müssen praktisch geprüft werden. Automatische 3D-Kalibrierung und Scanning sind deutlich größere Projekte. Ausgangsgeometrie gehört hinter die künstlerische Mischung; das abschließende Blackout muss sämtliche Ausgänge sicher verdunkeln. Priorität: **hoch für den Mehrschirmweg**.

## 15. Millumin / MilluNode — Editieren und verteiltes Abspielen

**Dokumentiert:** Millumins Dashboard unterstützt mehrere Boards und Silent Edition: Änderungen werden in der Arbeitsansicht vorbereitet, während die laufende Ausgabe bestehen bleibt. MilluNode-Ausgänge erscheinen im Controller ähnlich lokalen Ausgängen; Medien werden auf die Nodes übertragen, Rendering kann zurückbeobachtet werden und Projekte können autonom laufen. Die Help-Seite bezeichnet MilluNode weiterhin als Beta. [Dashboard/Silent Edition](https://help.millumin.com/docs/playback/dashboard/), [MilluNode](https://www.millumin.com/millunode/), [Status](https://help.millumin.com/docs/millunode/getting-started/).

**Für Fluxelier:** Das ist die direkteste Referenz für den gewünschten Control-Laptop mit drei Renderrechnern. Der Anwender sollte mit „links / Mitte / rechts“ arbeiten können, während IP, Medienkopien und tatsächliche Auflösung im Ausgabeprofil liegen. Vor einem Cue muss sichtbar sein, welcher Node das richtige Medium und die benötigten Funktionen bereit hat.

**Erster sinnvoller Umfang:** Inhaltshashes und Medienmanifest, ausdrücklich ausgelöste Übertragung, Fortschritt und atomare Veröffentlichung. Anschließend Prepare/Ready/Go für unveränderliche Cue-Versionen. Rückmeldungen zeigen Ausgabestatus, Projekt-/Medienversion und Fehler; eine sparsame Node-Vorschau folgt getrennt davon.

**Abgrenzung:** Das ist weder Netzwerkvideo noch automatisch Frame-Synchronisierung. Unterschiedliche Rechner/Grafikkarten benötigen messbare Uhr- und Ausgabecharakteristik. Ein verlorenes Acknowledgement erlaubt kein blindes Replay. „Silent Edition“ einer vollständigen Show ist deutlich größer als unsere schon isolierte Clip-Vorschau. Priorität: **hoch für Nodes; vollständiger Blind-Editor später**.

## 16. Synesthesia — musikalisch sinnvolle Regler und selektive Presets

**Dokumentiert:** Szenen besitzen eigene gruppierte Controls, ergänzt durch globale und medienbezogene Controls. Presets können Scene-, Meta- und Media-Anteile getrennt anwenden. Favoritenplätze und Playlists rufen Szene/Preset-Kombinationen ab; die Dokumentation beschreibt auch musikalisch angeregte Wechsel. Eigene Szenen deklarieren ihre Controls als Metadaten für Shader-Uniforms. [Controls](https://app.synesthesia.live/docs/manual/controls.html), [Presets und Playlists](https://app.synesthesia.live/docs/manual/presets.html), [Szenen erstellen](https://app.synesthesia.live/docs/tutorials/first_scene.html).

**Für Fluxelier:** Ein Generator sollte sich über künstlerisch sinnvolle Werte steuern lassen: Geschwindigkeit, Dichte, Symmetrie, Farbpalette und Energie. Gemeinsame Makronamen erleichtern den Wechsel zwischen ganz unterschiedlichen Quellen. Selektive Presets passen zu unserem Wunsch, Clip/Layer/Master getrennt zu behandeln und Live-Fader nicht unbeabsichtigt zurückzusetzen.

**Erster sinnvoller Umfang:** Eigene Generator-Controls mit klaren Standardwerten und MIDI-Zielen; kuratierte Variationen mit verständlichen Namen. Eine begrenzte Variation-Funktion darf nur ausdrücklich freigegebene Parameter verändern, unterstützt Sperren und erzeugt einen Undo-Schritt.

**Abgrenzung:** Audioanalyse wäre optionaler **Eingang als Steuerquelle**, weiterhin ohne Audioausgabe. Stille, fehlendes Gerät und fehlender Beat sind unterschiedliche Zustände. Ein BPM-LFO bleibt auch ohne Ton bedienbar. Fremde Szenenbibliotheken werden nicht übernommen. Priorität: **Generatorbedienung hoch, Audioanalyse danach**.

## 17. Isadora — eindeutige Cues und benannte Ausgänge

**Dokumentiert:** Szenen können linear oder frei angesprungen werden, mit getrennten Fade-In/Fade-Out-Zeiten. Background Scenes und Blind Mode trennen laufende Teile von vorbereiteten Änderungen. Stage Setup ordnet virtuelle und physische Ausgänge zu und bietet Keystone-/Blend-Werkzeuge. [Cueing](https://troikatronix.com/isadora/cueing-show-control/), [Stages und Routing](https://troikatronix.com/isadora/multi-projector-setups-blending-and-routing/).

**Für Fluxelier:** Die wichtigste Idee ist eine klar sichtbare Showfolge mit „Jetzt“, „Als Nächstes“ und „Go“. Ein Cue kann mehrere stabile Clip-IDs plus ausgewählte Looks enthalten. Dauerhaft sichtbare Teile, etwa Logo oder Hintergrund, sollen außerhalb dieser Wechsel bleiben können. Ausgänge bekommen fachliche Namen, unabhängig von der Windows-Monitornummer.

**Erster sinnvoller Umfang:** Cue-Liste mit manueller Freigabe, nächstem Cue, optionaler Vorbereitungsphase und gezielten Startgruppen. Eine Notiz pro Cue kann Bedienhinweise enthalten. Der nächste Cue darf bearbeitet werden, ohne den aktuellen zu verändern.

**Abgrenzung:** Ein Cue ist kein unkontrolliertes Zurückladen der gesamten Projektdatei. In einer unterbrochenen Überblendung muss definiert sein, welches Bild als Ausgang für den nächsten Übergang gilt. OSC/MIDI-Show-Control können später dieselben Aktionen auslösen; dafür ist keine Kopie des Actor-Systems erforderlich. Priorität: **hoch nach Start-/Übergangsgrundlage**.

## 18. GrandVJ — Browser-Vorhören und instrumentartige Trigger

**Dokumentiert:** Die nun erreichbaren offiziellen Seiten beschreiben A/B-Mischen mit unabhängiger Vorschau, eine Browser-Vorschau für Medien/Effekte/Übergänge, Synth-/Mixer-Modus, MIDI-Feedback sowie Ausgabezuordnung. Die Seiten nennen unterschiedliche Release-Stände und enthalten historische Formate; sie sind keine belastbare vollständige Kompatibilitätsliste für heutige Systeme. [Produkt](https://vj.arkaos.com/grandvj/about), [Detailfunktionen](https://vj.arkaos.com/grandvj/detailed-features).

**Für Fluxelier:** Das DJ-Prinzip ist überzeugend: auswählen, vorab ansehen, vorbereiten, bewusst auf die Ausgabe bringen. Unsere Clip-Audition deckt davon bereits einen Teil ab. Als nächster Schritt wäre dieselbe sichere Voransicht aus der Medienbibliothek hilfreich, ohne zuerst einen Matrixplatz belegen zu müssen. Danach kann eine komplette A/B-Gruppe vorbereitet werden.

**Erster sinnvoller Umfang:** Ressourcen-Audition mit ausdrücklichem Einfügeziel und weiterlaufender Show; anschließend eine vorbereitete Gruppe, die per zusätzlichem Crossfader eingeblendet werden kann. Für Pads sind gehaltene und umschaltende Trigger interessant, nicht nur Neustart.

**Abgrenzung:** Keine implizite automatische Ebenenzuteilung. Unsere acht Layerfader bleiben Layerfader und der neunte Master. Ein A/B-Regler wird zusätzlich gemappt. Historische Flash-/Quartz-Composer-Unterstützung ist kein sinnvoller neuer Formatfokus. Priorität: **Bibliotheksvorschau hoch, A/B danach**.

## Konkrete Verbesserungen vorhandener Fluxelier-Funktionen

Diese Liste ist unser abgeleiteter Entwurf. Sie beschreibt keine weiteren behaupteten Funktionen der untersuchten Programme.

| Vorhanden | Verbesserung | Praktischer Gewinn |
| --- | --- | --- |
| Clip- und Ressourcenbibliothek | Favoriten, Tags, Collections, begrenztes Recent; unabhängig von Matrixreihenfolge | Große Sets finden, ohne APC-Adressen zu verschieben |
| Kachel-Thumbnails und Ausschnitte | Posterframe je Platzierung innerhalb ihres Bereichs; sichtbare Range-/Loop-/Once-Kennzeichnung | Verschiedene Teile desselben Videos sofort unterscheiden |
| Clip-Audition | Einstieg aus Bibliothek; klarer Titel „Quelle mit Look“, später separate Mischungs-Vorschau | Keine Verwechslung isolierter Quelle mit tatsächlichem Blend-Ergebnis |
| Clip/Layer/Master-Effekte | Aktuellen Scope, Vererbung und wirksame Reihenfolge sichtbar machen | Verstehen, warum derselbe Clip auf zwei Ebenen unterschiedlich aussieht |
| Effektsuche und geordnete Ketten | Kategorien, Favoriten, angeheftete Parameter, Reset auf Neutralwert, Vergleich mit gespeichertem Look | Weniger Scrollen und weniger Fehlbedienung |
| MIDI-Learn und Pickup | Ziel-Overlay, Geräte-/Kanal-/CC-Anzeige, Pickup-Richtung, Testmonitor und Konfliktanzeige | LPD8/APC-Mappings nachvollziehen statt raten |
| Numerische Effektparameter | Einheit und neutralen Wert anzeigen; Grundwert und momentan wirksamen Wert trennen | Prozentangaben wie „50 % = neutral“ nicht bei jedem Effekt neu lernen |
| Transform/Shape mask | Direkte Griffe in isolierter Vorschau plus Zahlenwerte | Touch-Bedienung und präzises Positionieren kombinieren |
| BPM/Startgrid | Sichtbar getrennte Startquantisierung, Effektuhr und spätere Medienspeed-Synchronisierung | „Beat-synchron“ wird keine mehrdeutige Zusage |
| Program-FPS und Medienfehler | Decode-/Upload-/Renderzeiten, wiederholte Frames und Vorbereitungsstatus | Ruckeln einer Ursache zuordnen |
| Node-Verbindung und Discovery | Fähigkeits-/Medienstatus und Ausgabeprofil nach authentifiziertem Pairing | Vor dem Start erkennen, welcher Rechner bereit ist |
| Touch-freundliche Matrix | Arbeitsbereiche „Mix“, „Perform“, „Outputs“ mit geteiltem Zustand | Mehr Funktionen aufnehmen, ohne den Clip-Inspector weiter zu überladen |

Für den UI-Ausbau gilt: Labels links, Werte rechts, gleiche Control-Höhen und Baselines, gemeinsame Slider-/Zahlen-Spalten, reservierter Scrollleistenbereich, textlich erkennbare Zustände zusätzlich zu Farbe. Große Hauptaktionen bleiben direkt erreichbar. Detailoptionen werden nach Aufgabe aufgeklappt, nicht in immer längeren Button-Reihen ergänzt. Layoutprüfung bei 1100×720 und 1600×960 bleibt Bestandteil der Abnahme; physische Touch-/DPI-Prüfung ist davon getrennt.

## Effekt- und Quellenausbau mit dem größten Zusatznutzen

Chromatic aberration, Pixelate, Invert, Halftone, Keying, Transform, Shape mask und Bloom sind bereits enthalten. Die nächste Auswahl soll neue Ausdrucksmöglichkeiten erschließen statt bestehende Filter unter neuen Namen zu duplizieren.

| Ausbau | Nutzen und erste Grenze | Voraussetzungen |
| --- | --- | --- |
| Feedback / Trails / Afterimage | Bewegung hinterlässt gestaltbare Spuren; begrenzte History und expliziter Reset | Kontextlokale persistente Renderziele, eigene Preview-History |
| Noise-/Bild-Displacement | Eine Quelle verformt eine andere; zuerst internes Noise | Später typisierte Ressourcen-/Bild-Eingänge |
| Text / Titel / Countdown | Praktische Bühneninhalte und kombinierbare generative Quelle | Textlayout, Font-Herkunft, transparente Textur, verständliche Controls |
| Gradient-/Palette-Map | Schneller Wechsel der gesamten Farbwelt | Farbparameter und Interpolation explizit modellieren |
| Dither / ASCII / Richtungsblur / Glitch | Ergänzende Looks mit eigenem Charakter | Alpha-/Auflösungstests, begrenzte Kosten, Originalrezepte |
| Bildmasken | Logo-/Form-Aussparungen jenseits Rechteck/Ellipse | Ressourcenreferenzen, Relink und portable Pakete erweitern |
| ISF-Teilmenge | Shader erhalten beschriebene Parameter und Kategorien | Eigener validierender Adapter; keine Zusage „vollständig kompatibel“ |
| Spout-/Kameraquelle | Livebilder und andere Kreativprogramme in dieselbe Matrix bringen | Explizite Auswahl, Ausfallverhalten, Abhängigkeitsprüfung |

ISF beschreibt Generatoren, Effekte und Übergänge samt Metadaten und typisierten Eingängen; Multipass und persistente Puffer sind zusätzliche Anforderungen. Ein erster Adapter sollte seine erlaubte Teilmenge eindeutig benennen und andere Dateien atomar ablehnen. Das ersetzt weder Shadertoy-Buffer-Unterstützung noch übernimmt es automatisch die Lizenz eines gefundenen Shaders. [ISF-Spezifikation](https://docs.isf.video/ref_json.html).

## Priorisierung und konkrete Arbeitspakete

**P0** zuerst: sichere Grundlage und unmittelbar häufige Bedienung. **P1** anschließend: neue zusammenhängende Performance-/Ausgabefähigkeiten. **P2** später: umfangreiche Autoren-/Integrationsfunktionen. Die Reihenfolge ist eine Empfehlung aus dem Vergleich, kein Fertigstellungsversprechen. Aufwand: S = lokal begrenzt, M = mehrere bestehende Komponenten, L = neuer Zustands-/Renderpfad, XL = mehrere eigenständige Meilensteine.

| ID | Arbeitspaket | Prio / Aufwand | Abhängigkeit und prüfbarer erster Umfang |
| --- | --- | --- | --- |
| F01 | Recovery und Show-Preflight | P0 / M | Getrennte atomare Snapshots, Instanzbesitz, begrenzte Aufbewahrung; Recovery überschreibt Original nicht. Fehlende Medien/Shader/Tools vor dem Gig sichtbar. |
| F02 | Medienbereitschaft und Diagnose | P0 / L | Zuerst messen; anschließend begrenzter Prepared-Pool für explizit nächste Clips. Status an Quelle/Range/Qualität binden, Cache bei Änderung verwerfen. |
| F03 | Bibliotheksvorschau und Posterwahl | P0 / M | Bestehende isolierte Preview-/Thumbnail-Pfade; Auswahl erzeugt weder Live-Start noch Matrixplatz. Poster pro Placement und Source-Revision. |
| F04 | Performance-Controls und Makros | P0 / M–L | Gemeinsame stabile Zieladressen, acht Makros und XY; Bereiche, fehlende Ziele, klare Zuständigkeit, eine Edit-Geste pro Undo. |
| F05 | Allgemeine Parameter-Treiber | P0 / L | Grundwert getrennt von Ergebnis; zunächst numerische FX-Parameter, LFO/Beat/Range/Phase. Keine History pro Frame, keine rekursiven Zyklen. |
| F06 | Selektive Look-Snapshots | P1 / L | F04/F05-Zielmodell; nur ausdrücklich erfasste Werte, keine Decoder-Neustarts. Recall und Morph semantisch trennen. |
| F07 | Clip-Übergänge und Loop-Crossfade | P1 / L | F02, begrenzte gleichzeitige Decoder; zuerst Cut/Fade. Bei schnellen erneuten Starts kein unbeschränktes Ansammeln auslaufender Quellen. |
| F08 | Trigger-Arten und Spaltenstart-Schutz | P0–P1 / M | Schutz zuerst; Hold/Toggle danach mit Besitzer des Press/Release-Paars und quantisiertem Abbruch. Start-/Endmodus getrennt. |
| F09 | Gruppen und A/B | P1 / L | Eigene Gruppen-IDs, definierte FX-/Alpha-Reihenfolge und Zwischenziele; acht Ebenen bleiben unabhängig bedienbar. |
| F10 | Cues und Follow-Actions | P1 / L | F02/F07; zuerst manuelles Prepare/Go, danach feste Follow-Ziele und Dauer. Stop/Projektwechsel cancelt, keine Wiederbelebung durch Undo. |
| F11 | Gesture Looper / Step-Sequencer | P1 / M–L | F04/F05; zuerst ein Makro aufnehmen, Taktstart, Samplelimit, Commit als eine Bearbeitung. |
| F12 | Ausgabeprofile und Slices | P1 / L | Virtuelle Leinwand und Screen-IDs, native Ausgabeauflösung unabhängig vom Quellrechteck; lokale Testbilder zuerst. |
| F13 | Vier-Punkt-Warp, Masken, Soft-Edge | P1 / XL | F12; getrennte Schritte, Draft/Apply, Geometrievalidierung, Kalibrierung; Blackout bleibt abschließend. |
| F14 | Node-Medien und vorbereitete Cues | P1 / XL | Authentifizierter Fähigkeitscheck, Manifest/Hashes, Übertragungsbudget, atomare Veröffentlichung, unveränderliche Cue-Version. |
| F15 | Generator-Controls, Text und Rezepte | P1 / M–L | F04/F05 für Steuerung wiederverwenden; eigene Assets, transparente Titel, stabile benannte Inputs. |
| F16 | Feedback und Ressourcen-FX | P1 / L | Begrenzte kontextlokale History; Ressourcenobjekte separat versionieren, Preview vollständig isoliert. |
| F17 | MIDI Clock / OSC | P1 / L | Clock-Master-Wechsel und Signalverlust definieren; OSC explizit aktiviert und begrenzt, dieselben Core-Aktionen. Link gesondert prüfen. |
| F18 | Spout / Kamera / ISF | P1–P2 / XL | Drei einzelne Integrationen; Paket-/Lizenzprüfung vor jeder neuen Abhängigkeit, klare Teilmengen und Geräteausfälle. |
| F19 | Audioanalyse als Kontrollsignal | P2 / M–L | Optionaler Eingang, Bänder/Pegel/Glättung; keine Audioausgabe. Fehlt das Gerät, bleibt BPM/MIDI bedienbar. |
| F20 | Recording und Hardware-Decoding | P2 / XL | Getrennte Projekte. Aufnahme begrenzt und asynchron; Decoder-Auswahl nach F02-Messungen und realen Lastfixtures. |
| F21 | Patch-Editor / Instrument-Designer | P2 / XL | Erst F04/F05/F16 und typisierte Operatoren; veröffentlichte Inputs, Zyklenkontrolle, eigene Ansicht. |

Die frühere lineare Liste im Kurzvergleich wird hiermit präzisiert: Recovery, Diagnose und häufige UI-Verbesserungen laufen vor bzw. neben den kreativen Grundlagen. Ein gewaltiger Modulationsgraph muss nicht vollständig fertig sein, bevor wir Posterwahl, Spaltenschutz oder bessere Mappings liefern können.

## Technischer Anschluss an den vorhandenen Code

Diese Zuordnung wurde gegen den aktuellen Repository-Stand geprüft; sie ist ein Entwurf für kommende Änderungen, keine neue API-Zusage.

| Grundlage | Heute | Nächste Entwicklung / unveränderter Vertrag |
| --- | --- | --- |
| Parameter und Controls | `Core/Models.cs`, `EffectParameters.cs`, `MidiControl.cs`, `MixerEffects.cs` | `ControlTarget` enthält für Launches auch Slot-Adressen. Makros/Cues müssen bewusst stabile fachliche Zielidentitäten bekommen; nicht pauschal Slot-Koordinaten übernehmen. Alte gespeicherte Targets bleiben lesbar. |
| Beat-Auswertung | `Core/BeatClock.cs`, `BeatModulation.cs` | Reine Auswertung als Vorbild; Uhr einmal ablesen, Ergebnisse getrennt vom Projektmodell. Vorschau kann eigene Zeitbasis besitzen, keine implizite Live-Clock-Kopplung. |
| Undo und Speicherung | `Core/EditHistory.cs`, `ProjectStorage.cs`, `PresetLibrary.cs` | Modelländerungen mit expliziter Migration; alte Schema-9-/Preset-2-Dateien erhalten. Persönliche Presets, projektgebundene Looks und Recovery bleiben unterschiedliche Besitzbereiche. |
| Medien | `Media/MediaPool.cs`, `FfmpegFrameSource.cs`, `DecodeSettings.cs` | Heute ein aktiver Decoder pro Medienebene. Preload/Transitions sind eine echte Erweiterung dieses Vertrags, kein zusätzlicher Hintergrundprozess ohne Budget. Serielle Bereinigung und Live-Identität erhalten. |
| Isolierte Vorschau | `Core/ClipAudition.cs`, `Media/ScrubPreview.cs`, Desktop-Vorschaufenster | Weiterhin eigene Engine/Medien/Bitmaps. Eine vorbereitete Live-Quelle ist eine andere Rolle als ein Decoder im Editor. Übergabe nur über klaren Commit, nicht durch gemeinsame mutable Objekte. |
| Renderer | `Desktop/Rendering/MixerSurface.cs`, `BloomPipeline.cs` | Gruppen, Feedback und Output-Warp benötigen ausdrückliche Pass-/Lifetime-Regeln. GL nur in Kontextcallbacks, Alpha vormultipliziert, Speicher begrenzt. |
| Netzwerk | `Network/NodeProtocol.cs`, `NodeClient.cs`, `NodeSession.cs` | Neues Fähigkeits-/Manifest-/Cue-Protokoll explizit versionieren. Discovery bleibt untrusted Metadaten; Geheimnisse nie speichern/loggen; keine automatische Wiederholung unklar bestätigter Starts. |
| Bedienung | `Desktop/EffectRack.cs`, `MediaLibraryWindow.cs`, gemeinsame UI-Helfer | Zusätzliche Arbeitsbereiche lesen denselben Core-Zustand. Kein separater Wert pro Inspector-/Makro-/MIDI-Control. |

Ein universeller Parametergraph sollte klein anfangen: **ein klarer Treiber pro Ziel**, nachvollziehbare Bereichsabbildung und manuelle Übernahme. Erst danach mehrere kombinierte Quellen, additive Modulation und verschachtelte Makros. Sonst werden Konflikte zwischen MIDI-Pickup, Modulator, Cue und Maus praktisch unbedienbar.

## Was den gewünschten Mehrschirmbetrieb voranbringt

1. **Benannte Ausgänge:** links, Mitte, rechts, jeweils eigener Node/Display mit seiner nativen Auflösung.
2. **Zwei Routingarten:** eigene Komposition je Ausgang oder Quellrechteck einer gemeinsamen virtuellen Leinwand. Die 4K-Mitte ist nicht automatisch physisch doppelt so breit wie ein 1080p-Seitenschirm; Geometrie und Pixeldichte sind getrennt.
3. **Medienmanifest:** Dateien, Shader, statische Kanäle und benötigte Fähigkeiten vorab prüfen. Fehlende Inhalte explizit übertragen oder auf zulässigem gemeinsamem Storage zuordnen.
4. **Prepare/Ready/Go:** Teilnehmer und Cue-Version festhalten; alle benötigten Nodes bestätigen Bereitschaft. Bei Ausfall klare Entscheidung über Teilstart statt heimlicher Annahme.
5. **Beobachtung:** niedriger priorisierte Status-/Preview-Daten; langsame Vorschau blockiert nie Rendering oder Steuerung.
6. **Synchronisierung als eigener Meilenstein:** gemessene Uhrabweichung, geplanter Start und Jitter zuerst. Das ist noch keine Frame- oder Scanout-Synchronisierung. Bereits gestartete Nodes laufen bei Verbindungsverlust entsprechend dem bestehenden Vertrag weiter.

Damit entsteht schrittweise der gewünschte kleine Medienserver. NDI-Streaming wäre eine alternative Transportfunktion, kein Ersatz für lokale Medien, Ausgabeprofile oder abgestimmte Starts.

## Empfohlene Umsetzung in zusammenhängenden Etappen

**Etappe A – verlässlich vorbereiten und bedienen:** Recovery/Preflight, Diagnose, Bibliotheks-Audition, individuelle Poster und Spaltenstart-Schutz. Zeitgleich das minimale gemeinsame Adressmodell für neue Controls festlegen. Ergebnis: weniger Überraschungen während einer Show und besser erkennbare Clips.

Umgesetzt in **0.29**: [Bedienung und konkrete Grenzen](SHOW_PREPARATION.md). Diagnose misst CPU-Callbacks und aktive Decoder; ein Prepared-Pool gehört weiterhin zu Etappe C. Das minimale gemeinsame Adressmodell baut auf bestehenden `ControlTarget`-IDs und benannten Parametern auf.

**Etappe B – Looks spielen:** acht Makros, XY, allgemeine numerische Modulation, selektive Looks und ein einfacher Gesture Looper. Ergebnis: die vorhandenen Effekte und beide Controller werden deutlich ausdrucksstärker, ohne die Matrix mit zusätzlichen Spezialknöpfen zu belasten.

Erster zusammenhängender Umfang in **0.30 umgesetzt**: [Perform](PERFORMANCE_CONTROLS.md), mit festen Ziel-IDs, einem Treiber je Parameter, gespeicherten manuellen Übernahmen, numerischem Look-Recall und einer begrenzten Makrospur. Look-Morphing, mehrspurige Gesten und Step-Sequencer bleiben eigenständige Ausbauschritte.

**Etappe C – musikalisch wechseln:** begrenzte Medienvorbereitung, Clip-/Loop-Übergänge, Gruppen/A-B und Cues. Ergebnis: vom abrupten Clipstarter zum bewusst spielbaren Mixer. Vorbereitung und Übergänge müssen gemeinsam unter Last getestet werden.

Erster zusammenhängender Umfang in **0.31 umgesetzt**: [Show](SHOW_PLAYBACK.md), mit vorbereitetem ersten Frame, Decoder-Übergabe, Cut/Fade, zwei A/B-Gruppen und Cue-Liste samt Prepare/Go und optionalem Look. Acht synthetische aktive plus acht zusätzliche Decoder und parallele Fades auf zwei GL-Flächen sind funktional geprüft. 0.32 ergänzt vorbereitete Loop-Crossfades mit gemeinsamem Decoderbudget und automatische Next-/Jump-Folgen in Sekunden oder Beats. Gruppen-FX und weitere Übergangstypen bleiben offen; keine 4K-Leistungszusage.

**Etappe D – Bühnen und mehrere Rechner:** Ausgabeprofile, lokale Slices/Warps, dann dieselbe Geometrie auf gepaarten Nodes, Medienverteilung und vorbereitete Cues. Unabhängige Screens und Panorama benutzen dasselbe Ausgabemodell.

**0.36 ergänzt Uhrabgleich und terminierte Node-Starts:** fünf begrenzte Zeitproben je Node, Arm/Commit für einen gemeinsamen zukünftigen Termin, Owner-Deadline-Prüfung und sichtbare Startabweichung. Keine OS-Zeitänderung, Catch-up-Starts oder Genlock-/Driftkorrektur-Zusage. [Bedienung und Grenzen](NODE_TIMING.md).

**0.35 ergänzt gemeinsam vorbereitete Node-Cues:** eigene Cue-Zuordnung je Teilnehmer, gehaltene erste Medienframes, frische All-Ready-Barriere und einmalige explizite Freigabe. Bei Ausfall während Go sind Teilstarts/unbestätigte Ergebnisse sichtbar; keine automatische Wiederholung oder Frame-Synchronisation. [Vertrag und Grenzen](NODE_CUES.md).

**0.34 ergänzt Node-Deployment:** authentifizierte Paket-/Medienverteilung, Hintergrundprüfung, getrennte Aktivierung je Node samt vorherigem Set-Backup und Auswahl der übertragenen Profil-ID. Bereitschaft bedeutet validierte Dateien; vorbereitete Node-Cues folgen in 0.35, Zeitsynchronisierung bleibt offen. [Bedienung und Protokoll](NODE_DEPLOYMENT.md).

Erster Umfang in **0.33 umgesetzt**: [Outputs & mapping](OUTPUT_MAPPING.md), gemeinsame Canvas, acht Profile mit Ebenenauswahl und je acht Slices, Ausschnitte/Rotation/Spiegelung/projektiver Warp, vier lokale Ausgabefenster und Kalibrierbilder. Desktop und Node teilen das Modell; Transfer erfolgt vorerst über lokal geöffnete Sets/Pakete. Medienbereitstellung folgt in 0.34, gemeinsame vorbereitete Node-Cues in 0.35. Remote-Geometriebearbeitung und eine kontinuierlich gemeinsame Medienzeit bleiben weitere D-Schritte; Clock-Abgleich und Starttermine folgen in 0.36.

**Etappe E – neue Bildquellen und Autorenwerkzeuge:** Feedback, Text/Generatorrezepte, Spout/Kamera, begrenztes ISF; später Audioanalyse, umfassendere Automation und Patch-Editor. Einzelne überschaubare Kreativfunktionen können früher eingeschoben werden, sobald ihr Ressourcenvertrag steht.

## Was wir vorerst nicht priorisieren sollten

Ein vollständiger 3D-Bühnenbaukasten, universelles Skripting, KI-/Cloud-Generierung, eigene Mobil-App, umfassendes Lichtpult, beliebige native Effektplugins und vollautomatische Projektorvermessung würden die Kernarbeit stark ausweiten. Sie bleiben mögliche Richtungen, sollten aber erst nach einem belastbaren Mixer-/Ausgabekern beginnen.

„Kostenlos“ ist weiterhin ein Angebotsmerkmal, keine Freigabe zum Einbauen einer Laufzeit oder zum Verteilen von Assets. Diese Recherche übernimmt ausschließlich Konzepte. Jede tatsächliche neue SDK-/Paketintegration erhält die bestehende Abhängigkeitsprüfung; fremde Medien behalten ihre Herkunft und Lizenz. Keine neue Dependency wurde für diese Untersuchung hinzugefügt.

## Abnahme der späteren Implementierungen

Für jedes Paket gehören positive **und** unterbrochene Abläufe zur Abnahme: Projektwechsel, gelöschte Ziele, schnelle Wiederholungen, Abbruch, Undo/Redo, fehlende Medien, Gerätereconnect und Kontextverlust. Live-Fader, Blackout, pausierte Decoder und vorhandene IDs dürfen nicht durch fremde Edit-Aktionen zurückgerollt werden. Tests verwenden eigene Medien, keine echten MIDI-Controller oder physisches LAN in regulären Suiten.

Synthetische GPU-Tests belegen korrekte Pixel/Zustände, keine Leistung mit acht realen 4K-Videos. Ein späterer Leistungsvergleich muss Quellcodec, Auflösung, Bildrate, GPU, Decoderpfad, Anzahl aktiver/preparierter Clips und Ausgänge nennen. Sichtbare Startlatenz ist getrennt von Command-Quantisierung zu messen.

Die Recherche verglich ursprünglich Stand 0.28; die Umsetzung von Etappe A/B/C ist oben und in den verlinkten Bedienverträgen nachgeführt. Für jede Produktversion gelten Build, Verify einschließlich GPU und lokale Veröffentlichung beider frameworkabhängigen Apphosts gemäß [RELEASES.md](RELEASES.md).

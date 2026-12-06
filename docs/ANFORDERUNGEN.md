# QuestFPV – Anforderungen (Stand 02.12.2026, fpv108+)

Aktueller Stand aller Wünsche, ältere Fassungen sind eingearbeitet. **Neuere Aussagen schlagen ältere.**
Status: ✅ bestätigt · 🟡 umgesetzt, auf der Brille ungetestet · ❌ offen

---

## 0. Grundregeln

- Vorbild Fluggefühl: originales **Liftoff** (direkt, intuitiv, spaßig).
- Fluggefühl: Physik wie echt (Motor-Hochlauf, Schub ~ Drehzahl²), aber keine Bild-/Eingabe-Latenz. Regler: Drehtempo, Expo, Power, **Grip in Kurven**
  (Rotor-Drag, weniger = mehr Schwung/Drift), **Motor-Trägheit** (ein Wert für Drehung und Schub wie bei echten
  Motoren, Standard 18 ms, runter 1,6×; die Stick-Eingabe selbst wird nie verzögert). Gaskurve fest wie echt
  (Schub ~ Gas²), kein Menüpunkt.
  Gleiche Rates für alle Drohnen (kein Whoop-Aufschlag mehr).
- **Kein Entwicklermodus**, **boundaryless**. Einzelspieler bleibt komplett offline; Netz nur über „Mehrspieler“
  (deshalb INTERNET im Manifest, Mikrofon und Telemetrie weiterhin entfernt).
- Texte **kurz und prägnant, aber nicht zu kurz** (z. B. „Alles zurücksetzen“, „Tor löschen (gegriffen)“).
- **Neue APK:** Rates und Fluggefühl auf Standard. Stick-Kalibrierungen (gehören zur Hardware), Strecken, Tasten-Zuweisungen und alle
  übrigen Einstellungen bleiben.
- Code sauber, Kommentare nur wo die Logik nicht offensichtlich ist.
- Claude führt das Projekt, fragt nur bei echten Unklarheiten (ja/nein).
- Zugriff nur über die Konsole; keine Screenshots, keine Maus, keine Quest-Screenshots holen; nur Nötiges löschen.
- Git verwaltet der Nutzer selbst (https://github.com/Riegelknight/QuestFPV). Claude committet / pusht nicht.

---

## 1. Ansichten & Welten

- Start immer in **Mixed Reality** in **LOS**. Welten: Mixed Reality (Whoop), Stadt, Dschungel, Arena, Bergtal
  (12× Riese, 5"-Drohne).
- **Bergtal**: großes Low-Poly-Tal nach dem Vorbild klassischer Zwei-Basen-Täler (Valhalla-artig, eigene Geometrie,
  keine Originalnamen/-modelle): Felswände mit Schnee, Wasserfall hinter der blauen Basis, Fluss zwischen zwei Hügeln
  in einen See, Felsüberhang über dem Fluss, zwei Basistürme (rot/blau) mit Startrampe davor, Wrack zwischen zwei
  Hügeln mit je einem Tunnel Richtung rote / blaue Basis, zwei Außenposten, alte Mauer, Bäume, Felsen.
  Für Freiflug, Strecken, Combat und Capture the Flag (Flagge auf dem hohen Hügel, Spawns in den Basen/Außenposten).
- **LOS**, **Leinwand 2D / 3D** (randlos, an der Blickposition; derselbe Knopf noch mal = neu ausrichten),
  **FPV** (direkt aus der Drohnenkamera, Raum bleibt stehen). Gegen Motion Sickness wie eine echte FPV-Brille
  (Einstellungen): Blick fest (Standard; Kopfdrehung dreht das Bild mit, kein Umschauen in der Drohne; aus =
  frei umschauen), FPV-Bildgröße (Standard 80°, schwarzer Brillenrahmen fest vor den Augen; 110 = voll). Die eigene Drohne
  ist im FPV und auf der 3D-Leinwand **nie** zu sehen (keine Einstellung mehr); auf der 2D-Leinwand schon. Das OSD sitzt im FPV fest vor den Augen, dreht nie mit der Drohne.
- Leinwand (2D/3D) nur im Mixed-Reality-Raum; in den virtuellen Welten nur LOS und FPV (Ansicht-Taste wechselt
  dort LOS <> FPV; im Menü sind die Leinwand-Knöpfe dort ausgegraut). Aktuelle Welt / Ansicht = „> Name <“, immer einzeilig (Schrift
  wird bei Bedarf kleiner).
  Ausgegraute Knöpfe: fast so dunkel wie das Menü, graue Schrift.
- **Frei durch die Welt (virtuelle Welten, nicht gearmt, LOS / Leinwand):** nur rechter Stick bzw. rechtes
  Stick-Pad beim Hand-Tracking (links wird gearmt); sobald gearmt, steht man sofort still: vor/zurück = fliegen in Blickrichtung (nach oben schauen + vor = steigen), links/rechts = Welt um dich
  drehen. Augen bleiben über dem Boden. Die Drohne bekommt bis zum Abheben kein Pitch/Roll. Rechter Stick drücken = zurück zum Start, neue Welt
  ebenso. Nicht mit Neigungssteuerung.
- Fadenkreuz und OSD nur im Kamerabild (Leinwand / FPV), nie im LOS. Fadenkreuz: vier Striche und Punkt, ändert sich
  nie (das Laden zeigt das OSD). Nicht gearmt: unten gelb „Lower gas to arm“. OSD: Zeit, km/h, Höhe, Gas; unten
  Ladebalken (orange / „RAKETE BEREIT“ rot), Wand-Cooldown und Lebensbalken (grün/gelb/rot). Flugmodus nur kurz beim
  Wechsel. Tafel an der Plattform (LOS): zuerst Status und Meldungen, dann Rennen, im Flug km/h + Höhe, Waffe, Leben,
  Mehrspieler-Liste.
- MR-FPV-Hintergrund: mit Voxel-Raum Wolkenhimmel über weichem Horizont (einmal in eine Cubemap vorgerendert, sonst kostet das Rauschen in FPV zu viel GPU → Ruckeln; dreht sich langsam = ziehende Wolken; Richtung aus dem Vertex, nicht aus Texturkoordinaten – sonst Panel-Kanten); ohne Scan Meta-Vaporwave-Himmel und ein
  Blueprint-Boden bis zum Horizont. Man kann nie unter das Bodenniveau fliegen.

## 2. Menü

- Hauptmenü startet mit **Umgebung**, dann **Ansicht**, dann **Strecken** (Name der geladenen Strecke sichtbar;
  Strecke speichern · Strecke laden · Zurücksetzen), dann Steuerung / Fluggefühl / Einstellungen.
- **Statisches Layout:** Knöpfe bleiben an ihrem Platz, nicht verfügbare sind ausgegraut.
- Das offene Menü bleibt dort stehen, wo es geöffnet wurde, auch im FPV (an den Kopf gekoppelt verursachte es
  Kopfschmerzen); der schwarze Brillenrahmen ist dabei aus.
- Zurücksetzen-Popup: **Alles zurücksetzen** · **Startplattform zurücksetzen** · Abbrechen.
- Speichern: neue Strecke → Namenseingabe; bestehende → Überschreiben-Abfrage.
- Strecke laden: Liste, Zurück · Strecke laden · Strecke löschen (ausgegraut ohne Auswahl). Ungespeichertes →
  Warnung. Löschen entfernt nur den Eintrag, die offene Strecke bleibt (verliert nur den Namen).
- Umschalt-Optionen mit Pfeilen, Zahlenwerte mit Plus/Minus.
- Hände, Strahlen und Trefferpunkte immer vor dem Menü und nie von der Karte verdeckt (Hände unter der Karte, Kopf
  darüber: trotzdem sichtbar). Strahl links gelb, rechts cyan, endet auf der Menüfläche; der getroffene Knopf wird in
  der Handfarbe hinterlegt.
- Hände/Controller: vor dir immer, außer im FPV im echten Raum (dort nur bei offenem Menü). An deiner echten Stelle
  (für die Drohnenkamera) nur im Mixed-Reality-Raum – in einer virtuellen Welt stehst du nirgends darin.

## 3. Steuerung

- **Kein Arm-Knopf:** live, sobald Gas einmal auf null war; bleibt an bis zum Crash. Hand-Tracking armt nur, wenn die linke Hand den Gas-Ball hält und 0,3 s unten hält (ein losgelassener Ball steht auf null; eine zurückgezogene Hand zieht den Ball kurz mit nach unten – das zählt nicht). Wechselt die Steuerung, während die Drohne steht, muss neu gearmt werden.
- Eingabe wird **automatisch** erkannt; ein verbundener Bluetooth-Controller wird sofort genutzt.
- Steuerungsmenü: Quest-Controller · Quest-Neigung · Hand-Tracking · RC-Sender · Bluetooth-Gamepad.
- **Quest-Controller (fest):** A Neustart · B Ansicht · Menütaste Menü (2 s = Beenden) · Y/X halten Kamera ·
  rechter Trigger Schuss (halten = Rakete) · linker Trigger Tor setzen/löschen (im Flug: Tor spawnen / löschen;
  Combat: Wand) · Grips greifen · rechter Stick drücken = Ansicht zentrieren. Kein Turtle-Modus mehr.
  Beschriftung am Controller: eine pro Taste, zwei Funktionen direkt untereinander; die Linie geht von der Taste
  erst nach außen (weg vom Controller), dann zur Beschriftung.
- **Tor an der Drohne (im Flug):** Quest linker Trigger bzw. zuweisbare Taste („Tor an Drohne setzen / löschen“,
  Flug-Gruppe, darf eine Bau-Taste teilen). Setzt ein Tor genau um die Drohne, ausgerichtet wie die Kamera; nahe
  einem Tor löscht dieselbe Taste es. Aus, solange die Strecke fertig ist (gespeichert oder nicht). Jede Änderung
  bricht den Lauf ab, gezählt wird erst wieder nach Reset.
- **Gamepad / RC-Sender:** keine Taste fest im Code. Vorbelegt nur Neustart + Tor löschen (gleiche Taste) und
  Menü. Eine Taste darf mehreren Funktionen verschiedener Zustände dienen.
  **Seite „Tasten zuweisen“:** links die Funktion, rechts alle ihre Tasten (antippen = entfernen) und „Zuweisen“
  (fügt eine weitere hinzu), unten „Auf Standard zurücksetzen“. **Mehrfachbelegung:** beliebig viele Tasten pro
  Funktion (z. B. Menü auf Schalter hoch UND runter); ausgelöst wird bei jeder steigenden Flanke einer davon
  (jede Taste für sich – ein Schalter mit beiden Stellungen löst bei jedem Umlegen aus). **Tausch:** liegt die Taste
  schon auf einer anderen Funktion (gleiche Gruppe oder Menü), tauschen die beiden (die andere bekommt die letzte
  Taste dieser Funktion). Gespeichert als Liste (alte Einzelzuweisungen werden einmal übernommen).
  **3-Positions-Schalter:** automatisch erkannt (Schalter ruht in der Mitte): Mitte → oben und Mitte → unten sind
  zwei eigene Eingänge (z. B. Kamera hoch / runter), Mitte = nichts. Die Zuweisung merkt sich die Richtung (+ / −).
  Erkannt wird die Mitte bei −1…1-Achsen (0) und bei Androids 0…1-Achsen (0,5).
- Android-Sender: das Layout liest alle 48 Android-Achsen und alle 224 Tastencodes, damit jeder Kanal in der
  Übersicht erscheint und zuweisbar ist. Namen neutral (X, Y, Z, Rx, Ry, Rz, S1–S5, G1…, A3…, Taste n, K<Code>),
  nicht Androids Joystick-Bedeutung („Throttle“ usw.).
  Erkannt wird ab 30 % Bewegung.
  **Mehrere Geräte pro Sender:** Bluetooth-Sender (z. B. BETAFPV) melden sich als Haupt-Joystick, namenloser
  Zweit-Joystick („Device 0x…“, Nummer wechselt) und „Stift“ (Pen: barrel1–4, tip, eraser). Zuweisung und
  Kanal-Anzeige nehmen alle dazu (Stift nur Tasten); gespeichert wird das Gerät als Art + Name, der Zweit-Joystick als
  „~phantom“.
  **Standardbelegung ohne Kalibrierung:** AETR (Roll X, Pitch Y), BetaFPV fest Gas = Rx, Yaw = Ry. Das automatische
  Nachlernen der Yaw-Achse ist für BetaFPV aus und überspringt bei anderen Sendern Achsen, die nur das Gas doppelt
  melden (hatte nach jeder Neuinstallation Yaw auf eine zweite Gas-Achse gelegt).
- **Sticks einlernen** (8 Schritte, jeweils kurz am Anschlag halten): Gas runter + loslassen (Mitte), Gas hoch,
  Yaw links/rechts, Pitch runter/hoch, Roll links/rechts. Zählt nur nach Bewegung + Stillstand am Anschlag,
  weiter erst nach Rückkehr über die Mitte, keine Achse doppelt, Schalter zählen nicht. „Standard-Sticks“
  setzt zurück. Kanal-Anzeige zeigt nur Kanäle, die senden (Tasten als Kanal AN/AUS).
- **Hand-Tracking:** Menü = Daumen + Mittelfinger (beide Hände; zusätzlich die System-Geste). Nicht gearmt:
  Daumen + Zeigefinger = Tor setzen / greifen, andere Hand löscht das gehaltene Tor; beide Handflächen hoch =
  Stick-Pads neu setzen (beide mittig unter den Händen). Gearmt: Daumen + Zeigefinger = Reset. Pads neu setzen: beide parallel, nach vorn = rechtwinklig zur Linie zwischen den
  Händen (unabhängig von Kopf und Handflächen). Sticks ändern sich nur, wenn eine Hand an ihrem Ball ist; verliert das
  Tracking eine Hand (z. B. Blick nach oben), lässt sie nur los (Gas bleibt), nie Disarm. Nach jedem
  Wechsel der Bedeutung muss die Geste erst losgelassen werden. Pad-Größe einstellbar. Reset setzt das Gas
  der Pads nicht auf null.

## 4. Strecken

- Reihenfolge = Flugreihenfolge, Tore dürfen mehrfach vorkommen. Normal: Start beim Abheben, Ende „Ziel“.
  Endlos (ab 2 Toren): zurück durchs erste Tor, Zeit ab „Start“.
- Im Rennen zählt ein Tor aus beiden Richtungen, egal wie es beim Erstellen durchflogen wurde (das Erstellen selbst
  merkt sich die Richtung weiter wie bisher).
- Tor-Farben: gelb = greifbar/gehalten (hat Vorrang). Beim Erstellen: alle orange, durchflogen → grün; sind alle
  durchflogen, wird das ZUERST durchflogene Tor rot (durchfliegen = Endlos, sonst Reset = Normal mit Ziel). Im Rennen
  (nach Reset, bzw. bei Endlos sofort): alle grün, nur das nächste Tor orange – rot, wenn es das Ziel ist (letztes Tor
  der normalen Strecke; bei Endlos das Start/Ziel-Tor – auch direkt nach dem Reset, es ist nie orange). Normal fertig: alle grün bis Reset.
- Strecken mit Namen speichern/laden, Ghost pro Strecke und Drohne. Voxel werden mit der Strecke gespeichert.
- **Startplattform:** orange mit weißem Pfeil, wird gelb wenn greifbar; Greifbereich leicht größer als die
  Platte. Im Raum 5": 36 cm, Whoop 12 cm, virtuelle Welten 1,2 m. Drohne steht sichtbar darauf.

## 5. Drohnen

- Favoriten (Standard, nicht mehr anfassen): Whoop **Lippe Flach**, 5" **Chameleon Ti**. Dazu je 3 echt neue
  Entwürfe (keine Abwandlungen): Whoop **Bumper**, **Kugel**, **Gitter**; 5" **Deadcat GPS**, **H-Rahmen**, **Cine-Schutz**.
- Einheitliche Farben: Props vorne grün / hinten rot · Kamera orange, Linse schwarz · Akku blau, Strap schwarz ·
  Frame schwarz · Motoren braunrot · Whoop: Canopy + vordere Ducts weiß, hintere Ducts blau.
- Props: Zylinder-Nabe, 3 ovale Blätter mit Steigung, gegenüberliegendes Paar gespiegelt und gegenläufig.
- Whoop: Platte mit 4 Armen, Ducts darauf mit eigenen Streben, Canopy ragt nicht in die Ducts.
- 5": optisch breiter (Props treffen den Rumpf nicht), Stack gerade ausgerichtet mit FC + ESC.
- Alle Teile einzeln (zerbrechen beim Crash), Hitbox endet am tiefsten Punkt des Modells.

## 6. Schaden

- Leichte Crashs kosten Leben, harte zerstören sofort; Zerfall in Baugruppen / Einzelteile.
- Kein Schaden, solange nicht gearmt, in der 1. Sekunde nach dem Respawn und durch eigene Trümmer.
- Zerplatzen ist gewollt (auch in Einzelteile), darf aber nicht ruckeln: jedes Stück ist ein einziges Objekt
  (Meshes verschmolzen, ein Collider), höchstens 28 Stücke pro Crash.
- Trümmer bleiben 20 s (Haufen-Gimmick), insgesamt höchstens 120 Stücke; was 30 m unter die Absturzstelle fällt, ist weg.
- Bodenplatte im Raum nur, solange es keine Voxel gibt; mit Voxeln sind sie der Boden (Lücke = Void, Trümmer fallen 30 m und verschwinden). Menü liegt immer über Boden und Voxeln.

## 7. Echter Raum (Voxel)

- Kein OS-Raumscan (für Sideload gesperrt). Quelle ist das **Tiefenbild** selbst (Meta EnvironmentDepthManager,
  Hände vom System entfernt): pro neuem Bild ein 96×96-Raster (~9000 Messungen) per Compute-Shader, ohne Stocken
  zurückgelesen. Vorher wird die Geometrie gegen den System-Raycast geprüft (auch welche Seite oben ist); passt sie
  nicht, übernehmen Einzelstrahlen (alter Weg, ~50× weniger Messungen). Die Wartezeit auf das Tiefenbild zählt erst, wenn es gestartet ist (nicht während der Berechtigungsabfrage); die Prüfung wartet auf genug Proben; aus den Einzelstrahlen wird alle 20 s erneut aufs Tiefenbild geprüft.
- Ein festes Raster für alle: **10 cm** Voxel (5 cm getestet und verworfen: mehr Löcher, Voxel räumten sich langsamer,
  Brille am Limit), keine Auswahl im Menü, keine Blöcke (Cluster ausprobiert, verworfen). Das Netz fasst gleiche Flächen
  zu großen Rechtecken zusammen (Greedy Meshing: viel weniger Dreiecke zum Zeichnen und für die Kollision). Die Kollision
  wird im Hintergrund gekocht, höchstens 2 Chunks gleichzeitig und jeder höchstens zweimal pro Sekunde (sonst sind bei
  ständigen Änderungen alle Kerne belegt und die ganze Brille stockt, Passthrough inklusive). Das Blaupausen-Raster kommt
  aus dem Shader: eine Linie pro Voxelkante im Raum der Voxel, plus 1-m-Linien. Gespeichert und übers Netz geschickt
  wird nur in einem kompakten Format mit Kennung (pro Chunk 512 Byte Bits); alles andere (auch die 5-cm-Testräume) wird nicht geladen. Der Scan hat ein
  festes Zeitbudget (2 ms) pro Bild.
- Dünne Flächen: Freiraum wird bis 1 Voxel + Sensorrauschen (1,2 cm × d²) vor der Messung geräumt (vorher 10 cm +
  Rauschen: davor bildeten sich mehrere Lagen). Hinter einer gemessenen Fläche wird **nichts** verändert – ein dahinter
  gescannter Raum bleibt unangetastet.
  Qualität nach Entfernung (Meta: Genauigkeit fällt ab ~4 m stark): Treffer zählen nah (≤3 m) dreifach, bis 5 m
  doppelt, bis 8 m einfach; weiter weg nur Freiraum. Freiraum wird nur bis zu einem Rauschabstand vor der Oberfläche
  geräumt (wächst mit der Entfernung²).
- Jedes Voxel merkt sich, aus welcher Nähe es am besten gesehen wurde; deutlich fernere Messungen ändern es nicht
  mehr. Nah gescannte Details bleiben, wenn man sie später von weitem ansieht.
- Ein Treffer setzt das Voxel einen halben Voxel IN die Oberfläche (Normale aus den Nachbarmessungen): die Voxelfläche liegt auf der echten Fläche, am Boden auf Bodenhöhe.
- Gezählt wird pro Tiefenbild (durchschaut −1, Treffer gewinnt im selben Bild). Kanten mit großem
  Tiefensprung (Stereo-„fliegende Pixel“) werden übersprungen.
- Nur was gesehen wird ändert sich; Verdecktes / außerhalb des Blickfelds bleibt.
- Zeitbudget 2 ms Scan (höchstens 45 % für Oberflächen, der Rest räumt frei – sonst bleiben Voxel kleben) + 1 ms Mesh pro Frame; Kollision wird im Hintergrund-Thread gebacken (kein Ruckeln).
- Scan nur im Raum: **LOS** immer, ohne Pause (auch im Flug und mit fertiger Strecke – wer durchs Bild läuft, ist
  sofort ein Hindernis); **Leinwand** nur bis die Strecke geflogen ist und nur bei Kopfbewegung (Kopf 0,5 s still,
  2 cm / 2° → Scan ruht); **FPV** nie. Tiefensensor sonst aus.
- Körperzone: 50 cm um den Kopf, 15 cm um Hände/Controller → keine Voxel. Startbereich bleibt frei.
- Hände, Controller und Kopf sind Kollisionskörper (nur im Raum), im FPV als Hände sichtbar.

## 8. Mehrspieler (Rennen bis 12, Combat und Capture the Flag bis 8 Spieler)

- Direkt per UDP (IPv6/IPv4, Port 47777), kein Relay, kein Server. Host = Sternmitte, leitet weiter.
- **Spielerzahl je Modus bei gleicher Datenmenge:** Der Host leitet jede Position an jeden weiter (Verkehr wächst mit
  Spieler²). Rennen: kleine Pose (22 Byte, 12 Hz) → 12 Spieler; Combat/CTF: Zustand mit Tempo (26 Byte, 25 Hz)
  → 8 Spieler (CTF 4 gegen 4). Beides ≈ 37 kB/s (~0,3 Mbit/s) Senden beim Host. Dafür: Positionen bündelt der Host
  alle 25 ms zu einem Paket je Spieler (statt eins pro Spieler und Nachricht), Drehungen in 8 statt 16 Byte, Tempo
  als Half-Float; im Combat-Rennen keine doppelte Rennpose mehr. Schusslichter nur noch bei Raketen. Wände: alle
  zusammen ≈ 100 (25 je Spieler bis 4 Spieler, darüber weniger).
- **Karte für Neue:** wird schon beim Hosten einmal gepackt (kein Hänger im Flug beim ersten Beitritt) und an alle
  Neuen höchstens mit ~2 Mbit/s verschickt – zeitbasiert, unabhängig von fps und Anzahl gleichzeitig Beitretender
  (die warten dann nur etwas länger); eine langsame Host-Leitung lässt so die anderen Drohnen nicht ruckeln.
- **Spielername** (Menüpunkt über „Zurück“ auf der Mehrspieler-Seite, vor Hosten/Beitreten; zeigt danach den
  Namen): öffnet ein Fenster „Spielername“ mit leerem Textfeld und darunter „OK“ / „Abbrechen“; die Systemtastatur
  geht sofort mit auf, das Getippte steht im Feld. Bestätigen dort (oder OK) speichert und schließt das Fenster.
  Solange die Systemtastatur offen ist, sind die eigenen Hände, Strahlen und Menü-Gesten aus (sie bringt ihre eigenen). Höchstens 16 Zeichen, keine <>-Zeichen. Leer oder im Spiel schon vergeben (Groß-/Kleinschreibung
  egal) = wie bisher „Pilot NN“ (der Host vergibt ihn und meldet ihn zurück). Namen gehen nur einmal beim
  Beitreten übers Netz, danach trägt jede Nachricht nur die 1-Byte-Spielernummer.
- NetworkManager entsteht erst auf der Seite „Mehrspieler“; Zurück ohne Spiel räumt ihn weg.
- Beitreten: im WLAN automatisch per Broadcast (Port 47778), übers Internet per Adresse (IPv6 + Port,
  Tastatur oder „Einfügen“). Der Host-Router muss eingehend UDP 47777 erlauben.
- Eine Sitzung, ein Modus; Moduswechsel beendet die Sitzung. Getrennte Assemblies (FPVSim.Net,
  FPVSim.Net.Race, FPVSim.Net.Combat), Race kennt Combat nicht und umgekehrt; nur Combat lässt beide
  Schichten nebeneinander auf einer Sitzung laufen (eigene Nachrichtennummern).
- Mehrspieler schränkt den Einzelspieler nicht ein: ohne laufendes Spiel existiert kein Netzwerk-Code.
- **Menü Mehrspieler:** „Rennen hosten“ (nur mit fertiger Strecke), „Combat hosten“ (immer),
  „Capture the Flag hosten“ (nur in Stadt, Dschungel, Arena), „Spiel beitreten“ (Adresse / WLAN-Liste).
  Nach dem Hosten Einblendung mit großer Adresse (Menütaste schließt). Im Hauptmenü oben „Mehrspieler läuft“
  mit Adresse und „Host beenden“.
- **Rennen:** gehostet wird die offene Strecke in ihrer Welt; im Raum mit Voxeln (ohne Voxel nur die Tore).
  Beitreten lädt diese Karte (gepackt, Hash-Prüfung) als eigene Arbeitsstrecke; nicht gespeicherte eigene
  Strecke wird vorher zum Speichern angeboten. Nach dem Verlassen bleibt die Strecke bei allen bestehen.
  Während des Spiels: kein Bauen, keine andere Strecke/Welt. Eigene Physik und Zeit lokal; andere Drohnen nur
  sichtbar (12 Hz). Tore, Runden, Bestzeiten zuverlässig; jede Brille führt die Tabelle selbst, keine Prüfung. Bestzeitenliste am
  Rand (OSD bzw. Infotafel).
- **Combat** (jeder gegen jeden, Schuss/Rakete und Wand; Vorbild Velocidrone Combat): jede Brille spielt ihr eigenes
  Spiel, kein Schiedsrichter. Übertragen: Position (25 Hz) und Ereignisse (zuverlässig). Jeder Schuss fliegt auf jeder
  Brille; wen sie dort trifft, der entscheidet selbst (34 % Schaden), meldet Leben/Abschuss und kommt nach 3 s
  selbst zurück. Flagge: wer sie berührt, nimmt sie und meldet es (gleichzeitig: kleinere Spielernummer gewinnt);
  Träger meldet Fallenlassen und Touchdown; Punkt = alle setzen sich selbst auf ihre Basis zurück. Punkte zählt jede
  Brille aus denselben Meldungen. Der Host schickt nur Karte und aktuellen Stand an Neue.
  - **Capture the Flag:** in der Welt des Hosts (Stadt, Dschungel, Arena, Bergtal; nicht im echten Raum). Jede Welt hat ein festes
    Combat-Layout: Flagge in der Mitte (Arena: auf dem Parkdeck), **Team Rot gegen Team Blau** mit je einer Basis
    (gegenüber; Bergtal: die zwei Basistürme). Die Basis ist der Spawn des Teams: der erste in der Mitte, die anderen im
    Ring darum. Teams verteilt der Host: jeder Neue kommt ins kleinere Team (gehen aus einem Team zwei, füllen die
    nächsten zwei Neuen dieses Team wieder auf); kein Umsortieren laufender Spieler. Schüsse von Teamkollegen
    schaden nicht (die eigene Rakete schon). Flagge berühren = aufnehmen, Punkt nur per **Touchdown**: die Flagge in
    die Basis des anderen Teams bringen = Punkt fürs Team. Spielstand „Rot x : y Blau“ oben in der Liste.
    Später: 2-gegen-2-Teams.
    Abgeschossen: Flagge bleibt schwebend an der Stelle (leichtes Wippen), jeder kann sie aufnehmen; nach 15 s
    fliegt sie sichtbar zurück in die Mitte. Punkt erzielt: neue Runde – alle Spieler zurück auf ihre Basis, volles Leben.
    Flaggenträger: für alle sichtbar (Flagge aufrecht über der Drohne, rote Outline + roter Diamant – beides auch
    durch Wände, aber unter Menü/OSD –, Lichtsäule, „[FLAGGE]“ am Namen), fliegt mit
    80 % Schub – die Flagge hat spürbar Gewicht, man muss mehr Gas geben; bewusst ohne automatischen Ausgleich (auch nicht im Angle-Modus) – und verliert langsam 1 Leben pro Sekunde (von 100; rechnet er selbst; bei 0: Flagge fällt). Keine Regeneration; Reset jederzeit = nach 3 s volles Leben. Boost-Ringe auf halbem Weg zwischen jeder
    Basis und der Flagge: durchfliegen = 3 s 160 % Schub + Schub nach vorn (nur lokal, nichts übers Netz).
    Rand-Liste zeigt das eigene Leben.
    Flagge, Basen (und spätere Events) gibt es nur während des Spiels. CTF spielt ohne Strecke: Hosten oder
    Beitreten entfernt die offene Strecke (vorher Warnung mit Speichern / Verwerfen / Abbrechen); nach dem
    Spiel bleibt die Welt ohne Strecke.
  - **Combat:** Welt und Strecke des Hosts wie beim Rennen, dazu Raketen; Respawn auf der Startplattform.
  - **Respawn (Combat und CTF):** nach dem Zerstören 3 s Wartezeit (Countdown im OSD), dann zurück. Reset ist jederzeit
    möglich: die Drohne geht sofort kaputt (zählt als Tod, kein Abschuss für andere), danach dieselben 3 s.
    Fertige Strecke: Zeiten und Bestzeitenliste zählen; unfertige oder keine Strecke: nur Abschüsse.
  - **Zwei Waffen auf zwei Tasten** (kein Wechseln):
    - **Schuss / Rakete** (Schießen-Taste; auch im Einzelspieler): loslassen feuert. Keine Sperre und kein Cooldown: jeder Druck lädt, jedes Loslassen feuert. Quest-Trigger: erst fast ganz durchgedrückt (über 92 %) zählt als Druck/Laden, das erste Stück zurück (unter 88 %) feuert – für schnelle Folgeschüsse muss er nicht ganz losgelassen werden. Kurz = schneller Schuss
      (180 m/s, 30 Schaden = 3–4 Treffer). 1,7 s halten = aufgeladen (Vibration, OSD „RAKETE BEREIT“) = Rakete
      (langsamer, 75 m/s): startet an der Mündung wie die Schüsse; Modell mit Nase, Ring, Leitwerk und flackernder
      Flamme; dreht sich um eine Achse leicht neben der Mitte (eiert) und zieht dabei eine leichte Spirale um die
      Fluglinie (Treffer-Prüfung bleibt gerade); der Rauch beginnt direkt an der Düse, folgt der Spirale und bleibt
      nach dem Einschlag kurz stehen. Große Explosion (mehrere Feuerbälle, Druckring, Rauchwolke, so groß wie der
      Radius) mit **Flächenschaden** im Radius 3,5 m: 100 in der Mitte, quadratisch fallend bis 0 am Rand – auch für
      dich selbst (in eine Wand direkt vor dir ≈ 95). Licht nur bei Raketen. Eigene Schüsse treffen dich nie; eigener Raketentod gibt niemandem einen Abschuss. Im Einzelspieler
      zieht der Treffer Leben ab, bei 0 ist die Drohne kaputt.
      Gegner-Drohnen haben auf der eigenen Brille keine Kollision: Schüsse und Raketen gehen dort trotzdem sichtbar
      hoch (Abstandsprüfung), den Schaden entscheidet der Getroffene auf seiner Brille. Alles kommt aus einem kleinen
      Geschütz unten vorne am Frame (nur in Combat sichtbar), gezielt in Kamerarichtung (neigt sich mit dem
      Kamerawinkel). Beim Aufladen glüht die Mündung – das sehen auch die anderen Spieler. Raketen in der Luft
      lassen sich mit Schüssen oder Raketen abschießen, auch die eigenen (nur Abstandsprüfung, kostet nichts).
      Am Ende der Reichweite oder mehr als 300 m vom Abschusspunkt entfernt verschwinden Schüsse und Raketen still,
      statt am Horizont zu explodieren. Nur die aufgeladene Rakete zerstört eine Wand (auf jeder Brille
      gleich, weil jede Rakete überall fliegt). Ladebalken unten im OSD.
    - **Wand** (nur in Combat; Quest: linker Trigger, da im Mehrspieler nicht gebaut wird; RC/Gamepad: „Wand
      (halten)“ zuweisbar; Tastatur Q): Neon-Gitter im 16:9-Format (wie ein Bildschirm), für alle gleich (sanftes Cyan); kommt aus dem Geschütz, startet als
      Punkt und öffnet sich in 0,3 s auf die volle Größe (3,5 m hoch). Erst dann ist es setzbar – früher losgelassen
      wird es gesetzt, sobald es offen ist. Danach fliegt es langsamer werdend weiter (1 s) und löst sich dann auf
      (0,7 s); in den ersten 0,25 s des Auflösens kann man es noch setzen (es zieht sich wieder zusammen). Einstellung „Combat: Wand-Netz
      folgt dem Blick“ (Standard an): das Netz bleibt bis zum Loslassen an der eigenen Drohne und Blickrichtung
      gelockt und entfernt sich nur mit 30 m/s – abschießen, 180 drehen, dann platzieren; die anderen sehen es an
      deiner Drohne mitschwenken. Aus: frei abgeschossen (30 m/s plus eigenes Tempo), fliegt gerade weiter; loslassen = es
      härtet zur festen Wand (ruhiges Blaugrau, matt, leuchtender Rahmen – erkennbar kein
      Teil der Map, aber angenehm fürs Auge; neutral: egal wer sie gesetzt hat, jeder kann jede zerstören, auch die
      eigenen; hält Schüsse ab, Eingänge zubauen, nach einem
      180er vor dem Verfolger platzieren – Aufprall wie Boden). Alle sehen schon das fliegende Gitter und können eine
      Rakete aufladen. Zu lange gehalten: das Gitter löst sich sichtbar auf, kein Cooldown.
      Balance-Werte (Tempo, Wachstum, Flugzeit) stehen gesammelt oben in Barrier. Jeder Punkt im CTF
      (Touchdown) räumt alle Wände aller Spieler weg. Beliebig viele (Basis ausbauen); nach jedem Setzen 1 s Cooldown; Obergrenze ≈ 100 für alle zusammen (bis 4 Spieler 25 je Spieler, darüber 100 / Spieler, mindestens 10; dann
      verschwindet die älteste), damit die Brille nicht ins Ruckeln kommt. Jede Wand hat eine Nummer des Besitzers. Auf allen
      Brillen gleich (Start, Setzen, Entfernen werden gemeldet).
  - Später: weitere Waffen und Gadgets, Power-ups, Events.

## 9. Veröffentlichung

- Kostenlos auf GitHub, README knapp auf Englisch, GPL-3.0. Diese Datei ist intern.


## 10. App-Auftritt

- Eigenes App-Icon (Assets/FPVSim/Branding/AppIcon.png: Neon-Quad von oben, „FPV“), von den Setups für alle
  Plattformen gesetzt. PICO (Unity 2022 Personal, Startbild nicht abschaltbar): schwarz, helles Logo, ohne
  Zoom-Animation und Unschärfe-Überlagerung.

# QuestFPV – Anforderungen (Stand 12.12.2026, fpv140+)

Aktueller Stand aller Wünsche, ältere Fassungen sind eingearbeitet. **Neuere Aussagen schlagen ältere.**
Status: ✅ bestätigt · 🟡 umgesetzt, auf der Brille ungetestet · ❌ offen

---

## 0. Grundregeln

- Vorbild Fluggefühl: originales **Liftoff** (direkt, intuitiv, spaßig). Ziel ist nicht „wie in echt“, sondern
  **besser als in echt**: keine Latenz, echtes 3D im FPV – nur so, dass es keine Motion Sickness macht.
- Fluggefühl: Physik wie echt (Motor-Hochlauf, Schub ~ Drehzahl²), aber keine Bild-/Eingabe-Latenz: Idealbedingungen,
  keine simulierte Funk-/Videoverzögerung, kein Bildrauschen. Die ganze Physik (Flug + PhysX) läuft einmal pro
  gerendertem Bild, direkt nach dem Lesen der Sticks und vor dem Zeichnen (kein Fixed-Step: der lief vor dem Input =
  ein Frame zu spät, plus Interpolation = bis zu ein Schritt alt). Langsamere Frames werden in Schritte ≤ 1/90 s geteilt;
  Flugmodell 4 Unterschritte pro Schritt. Tore/Zeitmessung ebenfalls pro Bild. Regler: Drehtempo, Expo, Power, **Grip in Kurven**
  (Rotor-Drag, weniger = mehr Schwung/Drift), Schwerkraft 100 % (echt), **Motor-Trägheit** (ein Wert für Drehung und Schub wie bei echten
  Motoren, Standard 18 ms, runter 1,6×; die Stick-Eingabe selbst wird nie verzögert). Gaskurve fest wie echt
  (Schub ~ Gas²), kein Menüpunkt.
  Gleiche Rates für alle Drohnen (kein Whoop-Aufschlag mehr).
- Luftmodell nach libfpv (an echten Quads und Blackbox-Logs kalibriert, GPL-3.0/MIT): Rahmen-Drag 0,5·ρ·Cd·A·v² je
  Achse (Cd 1,2, Flächen echter Frames: 5" 0,0095/0,0085 m², Whoop 0,0022/0,0045 m²); Schub fällt mit dem axialen
  Anströmen um 1 − (v/v0)², v0 = 0,9 × Steigungsgeschwindigkeit; Rotor-Drag je Motor c·ω·v quer zur Propellerebene
  mit c = k·sqrt(ρ·A·Tmax/2)/ωmax (k 0,6 offen, 1,0 Whoop mit Duct; ≈ 0,27 N pro m/s beim 5" im Schwebeflug wie
  gemessen). Ergebnis bei Power 100 % (Standard) ≈ 140 km/h Spitze beim 5", ≈ 63 km/h beim Whoop. Whoop: 34 g Schub pro Motor, Steigung 1,9".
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
  Für Freiflug, Strecken, Combat und Touchdown (Flagge auf dem hohen Hügel, Spawns in den Basen/Außenposten).
- **LOS**, **Leinwand 2D / 3D** (randlos, an der Blickposition; derselbe Knopf noch mal = neu ausrichten),
  **FPV** (direkt aus der Drohnenkamera, Raum bleibt stehen; sanftes 3D: Augenabstand 30 % eines Menschen, beim Whoop 12 %.
  Getestet und verworfen: 100 % – Fadenkreuz/OSD und Welt lassen sich nicht gleichzeitig scharf sehen (Schielen,
  Augenschmerzen), auch nicht mit einem HUD, das der Tiefe voraus folgt). Gegen Motion Sickness wie eine echte FPV-Brille
  (Einstellungen): Blick fest (Standard; Kopfdrehung dreht das Bild mit, kein Umschauen in der Drohne; aus =
  frei umschauen), FPV-Bildgröße (Standard 80°, schwarzer Brillenrahmen fest vor den Augen; 110 = voll). Die eigene Drohne
  ist im FPV und auf der 3D-Leinwand **nie** zu sehen (keine Einstellung mehr); auf der 2D-Leinwand schon. Das OSD sitzt im FPV fest vor den Augen, dreht nie mit der Drohne. Stick-Ausschläge erscheinen nie im OSD.
- Leinwand (2D/3D) nur im Mixed-Reality-Raum; in den virtuellen Welten nur LOS und FPV (Ansicht-Taste wechselt
  dort LOS <> FPV; im Menü sind die Leinwand-Knöpfe dort ausgegraut). Aktuelle Welt / Ansicht = „> Name <“, immer einzeilig (Schrift
  wird bei Bedarf kleiner).
  Ausgegraute Knöpfe: fast so dunkel wie das Menü, graue Schrift.
- Menü per Stick / Steuerkreuz: ausgegraute Knöpfe und Zeilen ohne bedienbaren Knopf werden übersprungen (z. B.
  leere WLAN-Plätze); wird der markierte Knopf grau, springt die Markierung zum nächsten bedienbaren.
- **Frei durch die Welt (virtuelle Welten, nicht gearmt, LOS / Leinwand):** nur rechter Stick bzw. rechtes
  Stick-Pad beim Hand-Tracking (links wird gearmt); sobald gearmt, steht man sofort still: vor/zurück = fliegen in Blickrichtung (nach oben schauen + vor = steigen), links/rechts = Welt um dich
  drehen. Augen bleiben über dem Boden. Die Drohne bekommt bis zum Abheben kein Pitch/Roll. Rechter Stick drücken = zurück zum Start, neue Welt
  ebenso. Nicht mit eingeschalteter Neigungssteuerung.
- Fadenkreuz und OSD nur im Kamerabild (Leinwand / FPV), nie im LOS. Fadenkreuz, OSD mit allen Einblendungen und Brillenrahmen liegen auf
  **einer** Tiefe (40 m, wie das Auge es sieht) – vorher Fadenkreuz ~40 m, OSD 3 m, Rahmen 0,3 m: jede Einblendung
  (Crash, Respawn) ließ die Augen zwischen zwei Tiefen springen = Kopfschmerzen. Fadenkreuz: vier Striche und Punkt, ändert sich
  nie (das Laden zeigt das OSD). Nicht gearmt: unten gelb „Lower gas to arm“. OSD: Zeit, km/h, Höhe, Gas; unten
  Ladebalken (orange / „RAKETE BEREIT“ rot), Wand-Cooldown und Lebensbalken (grün/gelb/rot). Flugmodus nur kurz beim
  Wechsel. Tafel an der Plattform (LOS): zuerst Status und Meldungen, dann Rennen, im Flug km/h + Höhe, Waffe, Leben,
  Mehrspieler-Liste.
- MR-FPV-Hintergrund (auch Leinwand): mit Voxel-Raum blauer Himmel mit einzelnen, langsam ziehenden Wolken über
  weichem Horizont, unten dunkle Leere. Die Wolken kommen aus einer nahtlos kachelnden Rauschtextur (beim Start einmal
  auf der GPU erzeugt, 1024², Mipmaps): ein Texturzugriff pro Pixel, keine Würfelseiten, keine Kanten (früher: der
  ganze Himmel in eine Cubemap gebacken – deren sechs Seiten waren als Flicken mit Kanten zu sehen); ohne Scan
  Meta-Vaporwave-Himmel und ein Blueprint-Boden bis zum Horizont. Man kann nie unter das Bodenniveau fliegen.
- Hauptmenü startet mit **Umgebung**, dann **Ansicht**, dann **Strecken** (Name der geladenen Strecke sichtbar;
  Strecke speichern · Strecke laden · Zurücksetzen), dann Steuerung / Fluggefühl / Einstellungen.
- **Statisches Layout:** Knöpfe bleiben an ihrem Platz, nicht verfügbare sind ausgegraut.
- Das offene Menü bleibt dort stehen, wo es geöffnet wurde, auch im FPV (an den Kopf gekoppelt verursachte es
  Kopfschmerzen); der schwarze Brillenrahmen ist dabei aus.
- Zurücksetzen-Popup: **Alles zurücksetzen** · **Startplattform zurücksetzen** · Abbrechen.
- Speichern: neue Strecke → Fenster „Strecke benennen“ (Textfeld mit Namensvorschlag, Systemtastatur geht sofort auf,
  Bestätigen dort speichert; Hinweis, falls der Name eine gespeicherte Strecke ersetzt; darunter nur „Zurück“);
  bestehende → Überschreiben-Abfrage.
- Strecke laden: Liste, Zurück · Strecke laden · Strecke löschen (ausgegraut ohne Auswahl). Ungespeichertes →
  Warnung. Löschen entfernt nur den Eintrag, die offene Strecke bleibt (verliert nur den Namen).
- An / Aus: Schiebeschalter (Knopf gleitet von links = aus nach rechts = an, grüne Bahn). Mehrere Möglichkeiten zum
  Durchschalten: Pfeile. Zahlenwerte: Plus / Minus.
- Hände, Strahlen und Trefferpunkte immer vor dem Menü und nie von der Karte verdeckt (Hände unter der Karte, Kopf
  darüber: trotzdem sichtbar). Strahl links gelb, rechts cyan, endet auf der Menüfläche; der getroffene Knopf wird in
  der Handfarbe hinterlegt. Drei völlig unabhängige Zeiger: linke Hand gelb, rechte Hand cyan, Stick-Navigation orange;
  jeder bestätigt nur sein eigenes Ziel (Hand: ihr Trigger / ihr Pinch, Stick-Cursor: OK). Vor jedem Zielen werden die
  Knopf-Kollider auf die aktuelle Menüposition gebracht (bei pausierter Physik sonst veraltet).
- Hände/Controller: vor dir immer, außer im FPV im echten Raum (dort nur bei offenem Menü). An deiner echten Stelle
  (für die Drohnenkamera) nur im Mixed-Reality-Raum – in einer virtuellen Welt stehst du nirgends darin.

## 3. Steuerung

- **Kein Arm-Knopf:** live, sobald Gas einmal auf null war; bleibt an bis zum Crash. Hand-Tracking armt nur, wenn die linke Hand den Gas-Ball hält und 0,3 s unten hält (ein losgelassener Ball steht auf null; eine zurückgezogene Hand zieht den Ball kurz mit nach unten – das zählt nicht). Wechselt die Steuerung, während die Drohne steht, muss neu gearmt werden.
- Eingabe wird **automatisch** erkannt; ein verbundener Bluetooth-Controller wird sofort genutzt.
- Steuerungsmenü: Quest-Controller · Hand-Tracking · RC-Sender · Bluetooth-Gamepad. Die Knöpfe zeigen nur die
  Einstellungen dazu; welche Steuerung fliegt, erkennt das Spiel selbst.
- **Neigungssteuerung** (Schalter auf der Quest-Controller-Seite, Standard aus): Kippen der Controller steuert
  zusätzlich zu den Sticks – beides addiert sich (links kippen: Gas / Yaw, rechts: Pitch / Roll), ein Stick wirkt
  also auch beim Kippen. Linken Stick drücken = aktuelle Haltung als „gerade“. „Vollausschlag bei“ einstellbar. Die
  Stick-Anzeige im Menü zeigt die Summe. Freies Umherfliegen in den Welten nicht mit Neigung.
- **Keine Totzonen** bei Sticks, Gamepad und RC-Sender: das Spiel nimmt alles, was ankommt (Totzonen gehören ins
  Betriebssystem / den Sender). Nur beim Kippen 1,5° (eine Hand hält nie ganz still) und bei den Hand-Pads.
- **Quest-Controller (fest):** A Neustart · B Ansicht · Menütaste Menü (2 s = Beenden) · Y/X halten Kamera ·
  rechter Trigger Schuss (halten = Rakete) · linker Trigger Tor setzen/löschen (im Flug: Tor spawnen / löschen;
  Combat: Wand) · Grips greifen · rechter Stick drücken = Ansicht zentrieren. Kein Turtle-Modus mehr.
  Beschriftung am Controller: eine pro Taste, zwei Funktionen direkt untereinander; die Linie geht von der Taste
  erst nach außen (weg vom Controller), dann zur Beschriftung.
- **Tor an der Drohne (im Flug):** Quest linker Trigger bzw. zuweisbare Taste („Tor an Drohne setzen / löschen“,
  Flug-Gruppe, darf eine Bau-Taste teilen). Setzt ein Tor genau um die Drohne, ausgerichtet wie die Kamera; nahe
  einem Tor löscht dieselbe Taste es. Aus, solange die Strecke fertig ist (gespeichert oder nicht). Jede Änderung
  bricht den Lauf ab, gezählt wird erst wieder nach Reset.
- **Gamepad / RC-Sender – Standardbelegung** (echte Zuweisungen, stehen in „Tasten zuweisen“ und lassen sich dort
  ändern; einmal beim ersten Sender und mit „Auf Standard zurücksetzen“). Sender (BETAFPV-Belegung): Button 0 = Schießen; Button 1 = Wand
  und Tor an Drohne (nie gleichzeitig gebraucht); Button 0 und 1 löschen außerdem das Tor in der Hand;
  3-Positions-Schalter Achse 6: Mitte → oben Kamera hoch, Mitte → unten Kamera runter; 3-Positions-Schalter Achse 5:
  Mitte → oben Menü, Mitte → unten Ansicht; 2-Positions-Schalter Achse 2: Neustart bei jedem Umlegen. Sticks AETR:
  Roll Achse 0, Pitch Achse 1, Gas Achse 3, Yaw Achse 4, jeweils voller Bereich −1…1. Eine Achse, auf der beim Sender
  ein Stick liegt, wird nie belegt. Gamepad: A Neustart, Start Menü. Tor löschen liegt nie auf der Neustart-Taste.
  Eine Taste darf mehreren Funktionen dienen, die nie gleichzeitig gebraucht werden: Wand nur im Combat, Tor an Drohne
  nur allein, Tor löschen nur beim Bauen, Menü überall (sonst wird getauscht).
  „Tasten zuweisen“ gibt es nur bei RC-Sender und Gamepad; die Quest-Controller sind fest und sinnvoll belegt.
  **Seite „Tasten zuweisen“:** links die Funktion, rechts alle ihre Tasten (antippen = entfernen) und „Zuweisen“
  (fügt eine weitere hinzu), unten „Auf Standard zurücksetzen“. **Mehrfachbelegung:** beliebig viele Tasten pro
  Funktion (z. B. Menü auf Schalter hoch UND runter); ausgelöst wird bei jeder steigenden Flanke einer davon
  (jede Taste für sich – ein Schalter mit beiden Stellungen löst bei jedem Umlegen aus). **Tausch:** liegt die Taste
  schon auf einer anderen Funktion (gleiche Gruppe oder Menü), tauschen die beiden (die andere bekommt die letzte
  Taste dieser Funktion). Gespeichert als Liste.
  **Schalter:** jede Zuweisung merkt sich, wo der Schalter ruhte und wohin er bewegt wurde (+ / −). Das passt für
  Tasten, 2-Positions-Schalter und 3-Positions-Schalter gleich: bei einem 3-Positions-Schalter sind Mitte → oben und
  Mitte → unten zwei eigene Zuweisungen (z. B. Kamera hoch / runter). Keine eigene Erkennung der Schalterart.
- Android-Sender: das Layout liest alle 48 Android-Achsen und alle 224 Tastencodes, damit jeder Kanal in der
  Übersicht erscheint und zuweisbar ist. Benannt **wie in Liftoff**, ab 0 gezählt: Achsen „Achse 0, 1, 2 …“
  (X, Y, Z, Rx, Ry, Rz, Throttle …; beim BETAFPV ist der 2-Positions-Schalter SD „Achse 6“), Tasten „Button 0, 1 …“
  (Androids BUTTON_1 = Button 0), Gamepad-Tasten „Button A“ usw. – nicht Androids Joystick-Bedeutung („Throttle“). Beim Verbinden steht im Log, was Android selbst vom Gerät meldet
  (alle Achsen mit Bereich, alle möglichen Tastencodes): so sieht man, ob ein Schalter überhaupt bei Apps ankommt.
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

- Genau zwei Drohnen, je ein Modell (keine Modellauswahl): 5" **Chameleon Ti** und Whoop **Lippe Flach**. Im Menü
  nur die Wahl, welche der beiden in den Welten / im Mixed Reality fliegt.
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
  ständigen Änderungen alle Kerne belegt und die ganze Brille stockt, Passthrough inklusive). Aussehen: sehr helles, sanftes Blau
  (wenig Blauanteil, angenehm fürs Auge), weiche weiße Linien nur an echten Kanten der Form (wo die Fläche nach außen
  oder innen abknickt) – nie quer über eine durchgehende Fläche, kein Raster. Wände etwas dunkler als Böden. Jede
  Fläche bekommt beim Bauen mit, an welchen Randzellen sie endet; der Shader zeichnet nur dort. Gespeichert und übers Netz geschickt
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

## 8. Mehrspieler (Rennen bis 12, Combat und Touchdown bis 8 Spieler)

- Direkt per UDP (IPv6/IPv4, Port 47777), kein Relay, kein Server. Host = Sternmitte, leitet weiter.
- **Spielerzahl je Modus bei gleicher Datenmenge:** Der Host leitet jede Position an jeden weiter (Verkehr wächst mit
  Spieler²). Rennen: kleine Pose (22 Byte, 12 Hz) → 12 Spieler; Combat/Touchdown: Zustand mit Tempo (26 Byte, 25 Hz)
  → 8 Spieler (Touchdown 4 gegen 4). Beides ≈ 37 kB/s (~0,3 Mbit/s) Senden beim Host. Dafür: Positionen bündelt der Host
  alle 25 ms zu einem Paket je Spieler (statt eins pro Spieler und Nachricht), Drehungen in 8 statt 16 Byte, Tempo
  als Half-Float; im Combat-Rennen keine doppelte Rennpose mehr. Schusslichter nur noch bei Raketen. Wände: alle
  zusammen ≈ 100 (25 je Spieler bis 4 Spieler, darüber weniger).
- **Karte für Neue:** wird schon beim Hosten einmal gepackt (kein Hänger im Flug beim ersten Beitritt) und an alle
  Neuen höchstens mit ~2 Mbit/s verschickt – zeitbasiert, unabhängig von fps und Anzahl gleichzeitig Beitretender
  (die warten dann nur etwas länger); eine langsame Host-Leitung lässt so die anderen Drohnen nicht ruckeln.
- **Spielername** (Menüpunkt über „Zurück“ auf der Mehrspieler-Seite, vor Hosten/Beitreten; zeigt danach den
  Namen): öffnet ein Fenster „Spielername“ mit Textfeld und darunter nur „Zurück“ (wie überall; raus, auch wenn die
  Tastatur nicht aufgeht); die Systemtastatur geht sofort mit auf, das Getippte steht im Feld. Bestätigen dort
  speichert und schließt das Fenster. Gleiches Fenster wie „Strecke benennen“.
  Solange die Systemtastatur offen ist, sind die eigenen Hände, Strahlen und Menü-Gesten aus (sie bringt ihre eigenen). Höchstens 16 Zeichen, keine <>-Zeichen. Leer oder im Spiel schon vergeben (Groß-/Kleinschreibung
  egal) = wie bisher „Pilot NN“ (der Host vergibt ihn und meldet ihn zurück). Namen gehen nur einmal beim
  Beitreten übers Netz, danach trägt jede Nachricht nur die 1-Byte-Spielernummer.
- NetworkManager entsteht erst auf der Seite „Mehrspieler“; Zurück ohne Spiel räumt ihn weg.
- **Fremder Voxelraum:** wer einem Spiel im echten Raum beitritt, bekommt die Abfrage „Raum des Hosts“: „Als
  virtuelle Welt“ (kein Passthrough, Voxel und Blaupausen-Boden in jeder Ansicht, auch LOS; der eigene Raum wird dabei
  nicht gescannt) oder „Mixed Reality“ (wie bisher: Voxel nur in der Drohnenkamera). Jede Brille legt ihren Nullpunkt
  selbst fest, darum passt der Host-Raum meist nicht zum echten. Spielende = wieder der echte Raum.
- Beitreten: im WLAN automatisch per Broadcast (Port 47778), übers Internet per Adresse (IPv6 + Port,
  Tastatur oder „Einfügen“). Der Host-Router muss eingehend UDP 47777 erlauben.
- Eine Sitzung, ein Modus; Moduswechsel beendet die Sitzung. Getrennte Assemblies (FPVSim.Net,
  FPVSim.Net.Race, FPVSim.Net.Combat), Race kennt Combat nicht und umgekehrt; nur Combat lässt beide
  Schichten nebeneinander auf einer Sitzung laufen (eigene Nachrichtennummern).
- **Eine Drohne für alle:** jeder fliegt die Drohne, die der Host gerade fliegt (fair; im Menü ist die Drohnenwahl
  während des Spiels gesperrt). Danach wieder die eigene Wahl.
- Die Drohnen der anderen sind zu hören (gleicher Motorsound, etwas leiser, räumlich, aus ihrem Tempo – Motordaten
  werden nicht gesendet).
- Mehrspieler schränkt den Einzelspieler nicht ein: ohne laufendes Spiel existiert kein Netzwerk-Code.
- **Menü Mehrspieler:** „Rennen hosten“ (nur mit fertiger Strecke), „Combat hosten“ (immer),
  „Touchdown hosten“ (nur in den virtuellen Welten), „Spiel beitreten“ (Adresse / WLAN-Liste).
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
  Brille; wen sie dort trifft, der entscheidet selbst (Schuss 30, Rakete bis 100 Schaden), meldet Leben/Abschuss und kommt nach 3 s
  selbst zurück. Flagge: wer sie berührt, nimmt sie und meldet es (gleichzeitig: kleinere Spielernummer gewinnt);
  Träger meldet Fallenlassen und Touchdown; Punkt = alle setzen sich selbst auf ihre Basis zurück. Punkte zählt jede
  Brille aus denselben Meldungen. Der Host schickt nur Karte und aktuellen Stand an Neue.
  - **Touchdown:** in der Welt des Hosts (Stadt, Dschungel, Arena, Bergtal; nicht im echten Raum). Jede Welt hat ein festes
    Combat-Layout: Flagge in der Mitte (Arena: auf dem Parkdeck), **Team Rot gegen Team Blau** mit je einer Basis
    (gegenüber; Bergtal: die zwei Basistürme). Die Basis ist der Spawn des Teams: der erste in der Mitte, die anderen im
    Ring darum. Teams verteilt der Host: jeder Neue kommt ins kleinere Team (gehen aus einem Team zwei, füllen die
    nächsten zwei Neuen dieses Team wieder auf); kein Umsortieren laufender Spieler. Schüsse von Teamkollegen
    schaden nicht (die eigene Rakete schon). Flagge berühren = aufnehmen, Punkt nur per **Touchdown**: die Flagge in
    die Basis des anderen Teams bringen = Punkt fürs Team. Spielstand „Rot x : y Blau“ oben in der Liste.
    Abgeschossen: Flagge bleibt schwebend an der Stelle (leichtes Wippen), jeder kann sie aufnehmen; nach 15 s
    fliegt sie sichtbar zurück in die Mitte. Punkt erzielt: neue Runde – alle Spieler zurück auf ihre Basis, volles Leben.
    Flaggenträger: für alle sichtbar (Flagge aufrecht über der Drohne, rote Outline + roter Diamant – beides auch
    durch Wände, aber unter Menü/OSD –, Lichtsäule, „[FLAGGE]“ am Namen), fliegt mit
    80 % Schub – die Flagge hat spürbar Gewicht, man muss mehr Gas geben; bewusst ohne automatischen Ausgleich (auch nicht im Angle-Modus) – und verliert langsam 1 Leben pro Sekunde (von 100; rechnet er selbst; bei 0: Flagge fällt). Keine Regeneration; Reset jederzeit = nach 3 s volles Leben. Boost-Ringe auf halbem Weg zwischen jeder
    Basis und der Flagge: durchfliegen = 3 s 160 % Schub + Schub nach vorn (nur lokal, nichts übers Netz).
    Rand-Liste zeigt das eigene Leben. **Spielende bei 5 Touchdowns:** groß „TEAM ROT GEWINNT“ in Teamfarbe für 15 s;
    danach gibt es keine Flagge mehr, alle fliegen frei weiter (Wände weg, keine neuen; schießen geht noch, schadet
    aber keinem anderen; kein Zurücksetzen auf die Basis). In der
    Liste steht dauerhaft „TEAM ROT HAT GEWONNEN“ (auch für Nachzügler, aus dem Spielstand). Neues Spiel = Host beenden
    und neu hosten – bewusst kein flüssiges Weiter, damit der Sieg Gewicht hat.
    Flagge, Basen (und spätere Events) gibt es nur während des Spiels. Touchdown spielt ohne Strecke: Hosten oder
    Beitreten entfernt die offene Strecke (vorher Warnung mit Speichern / Verwerfen / Abbrechen); nach dem
    Spiel bleibt die Welt ohne Strecke.
  - **Combat:** Welt und Strecke des Hosts wie beim Rennen, dazu Raketen; Respawn auf der Startplattform.
  - **Respawn (Combat und Touchdown):** nach dem Zerstören 3 s Wartezeit (Countdown im OSD), dann zurück.
    **Spawn-Schutz:** nach jedem Spawn (auch neue Touchdown-Runde) 2 s kein Schaden, Schüsse und Raketen fliegen durch die
    Drohne, keine Kollision mit Drohnenteilen – so können mehrere auf derselben Plattform starten. Selbst schießen geht
    sofort (gegen Spawncamper). Solange er läuft, ist die Drohne durchsichtig (eigene und bei allen anderen; kein
    Blinken). Die anderen Brillen kennen den Schutz aus der Respawn-Meldung.
  - **Menü im Mehrspieler:** pausiert nicht (das Spiel der anderen läuft weiter). Die eigene Drohne bleibt auf der
    Stelle stehen, kann aber abgeschossen werden; Respawn-Timer und Spawn-Schutz laufen weiter (nach einem Abschuss
    steht man also auf seiner Startplattform). Im Einzelspieler hält das Menü das Spiel an.
  - **Combat-Ende (jeder gegen jeden):** bei 10 Abschüssen steht der Name des Gewinners 15 s groß in seiner Farbe, in
    der Liste dauerhaft „NAME HAT GEWONNEN“. Danach fliegt man frei weiter: schießen geht noch (wie im Einzelspieler,
    schadet aber keinem anderen mehr; nur die eigene Rakete trifft einen selbst), keine Wände mehr – das Spiel ist
    vorbei, neu = Host beenden und neu hosten. Reset ist jederzeit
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
      Kamerawinkel). Beim Aufladen glüht die Mündung als Kugel, die mit der Ladung wächst; voll geladen bleibt sie gleich
      groß und wechselt nur die Farbe (orange → rot), kein Blinken – das sehen auch die anderen Spieler. Raketen in der Luft
      lassen sich mit Schüssen oder Raketen abschießen, auch die eigenen (nur Abstandsprüfung, kostet nichts).
      Am Ende der Reichweite oder mehr als 300 m vom Abschusspunkt entfernt verschwinden Schüsse und Raketen still,
      statt am Horizont zu explodieren. Nur die aufgeladene Rakete zerstört eine Wand (auf jeder Brille
      gleich, weil jede Rakete überall fliegt). Ladebalken unten im OSD.
    - **Wand** (nur in Combat; Quest: linker Trigger, da im Mehrspieler nicht gebaut wird; RC/Gamepad: „Wand
      (halten)“ zuweisbar; Tastatur Q): Neon-Gitter im 16:9-Format (wie ein Bildschirm), für alle gleich (sanftes Cyan); kommt aus dem Geschütz, startet als
      Punkt und öffnet sich in 0,3 s auf die volle Größe (3,5 m hoch), danach fliegt es langsamer werdend weiter, bis man
      loslässt. Losgelassen, wenn es ganz offen ist: wird immer gesetzt. Losgelassen, solange es sich noch öffnet:
      abgebrochen, es löst sich auf (0,7 s), keine Wand, kein Cooldown (kein Spammen). Einstellung „Combat: Wand-Netz
      folgt dem Blick“ (Standard an): das Netz bleibt bis zum Loslassen an der eigenen Drohne und Blickrichtung
      gelockt und entfernt sich nur mit 30 m/s – abschießen, 180 drehen, dann platzieren; die anderen sehen es an
      deiner Drohne mitschwenken. Aus: frei abgeschossen (30 m/s plus eigenes Tempo), fliegt gerade weiter; loslassen = es
      härtet zur festen Wand (ruhiges Blaugrau, matt, leuchtender Rahmen – erkennbar kein
      Teil der Map, aber angenehm fürs Auge; neutral: egal wer sie gesetzt hat, jeder kann jede zerstören, auch die
      eigenen; hält Schüsse ab, Eingänge zubauen, nach einem
      180er vor dem Verfolger platzieren – Aufprall wie Boden). Alle sehen schon das fliegende Gitter und können eine
      Rakete aufladen.
      Balance-Werte (Tempo, Wachstum, Abbremsen) stehen gesammelt oben in Barrier. Jeder Punkt im Touchdown
      (Touchdown) räumt alle Wände aller Spieler weg. Beliebig viele (Basis ausbauen); nach jedem Setzen 1 s Cooldown; Obergrenze ≈ 100 für alle zusammen (bis 4 Spieler 25 je Spieler, darüber 100 / Spieler, mindestens 10; dann
      verschwindet die älteste), damit die Brille nicht ins Ruckeln kommt. Jede Wand hat eine Nummer des Besitzers. Auf allen
      Brillen gleich (Start, Setzen, Entfernen werden gemeldet).
  - Es gibt genau drei Dinge: Schuss, Rakete, Wand. Keine weiteren Waffen, Power-ups oder Events geplant.
  - Hand-Tracking hat im Combat bewusst keine Waffen (zum Rumfliegen gedacht); beitreten kann man trotzdem.

## 9. Veröffentlichung

- Kostenlos auf GitHub, README knapp auf Englisch, GPL-3.0. Diese Datei ist intern.


## 10. App-Auftritt

- Eigenes App-Icon (Assets/FPVSim/Branding/AppIcon.png: Neon-Quad von oben, „FPV“), von den Setups für alle
  Plattformen gesetzt. PICO (Unity 2022 Personal, Startbild nicht abschaltbar): schwarz, helles Logo, ohne
  Zoom-Animation und Unschärfe-Überlagerung.

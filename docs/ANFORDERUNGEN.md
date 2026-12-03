# QuestFPV – Anforderungen (Stand 02.12.2026, fpv108+)

Aktueller Stand aller Wünsche, ältere Fassungen sind eingearbeitet. **Neuere Aussagen schlagen ältere.**
Status: ✅ bestätigt · 🟡 umgesetzt, auf der Brille ungetestet · ❌ offen

---

## 0. Grundregeln

- Vorbild Fluggefühl: originales **Liftoff** (direkt, intuitiv, spaßig).
- **Offline**, **kein Entwicklermodus**, **boundaryless**. Die Brille bleibt offline.
- Texte **kurz und prägnant, aber nicht zu kurz** (z. B. „Alles zurücksetzen“, „Tor löschen (gegriffen)“).
- **Neue APK:** Rates, Fluggefühl und Stick-Kalibrierungen auf Standard. Strecken, Tasten-Zuweisungen und alle
  übrigen Einstellungen bleiben.
- Code sauber, Kommentare nur wo die Logik nicht offensichtlich ist.
- Claude führt das Projekt, fragt nur bei echten Unklarheiten (ja/nein).
- Zugriff nur über die Konsole; keine Screenshots, keine Maus, keine Quest-Screenshots holen; nur Nötiges löschen.
- Git verwaltet der Nutzer selbst (https://github.com/Riegelknight/QuestFPV). Claude committet / pusht nicht.

---

## 1. Ansichten & Welten

- Start immer in **Mixed Reality** in **LOS**. Welten: Mixed Reality (Whoop), Stadt, Dschungel, Arena
  (12× Riese, 5"-Drohne).
- **LOS**, **Leinwand 2D / 3D** (randlos, an der Blickposition; derselbe Knopf noch mal = neu ausrichten),
  **FPV** (direkt aus der Drohnenkamera, Kopf frei zum Umschauen, Raum bleibt stehen).
- **Frei durch die Welt (virtuelle Welten, vor dem Abheben, LOS / Leinwand):** nur rechter Stick (links wird
  gearmt): vor/zurück = fliegen in Blickrichtung (nach oben schauen + vor = steigen), links/rechts = Welt um dich
  drehen. Augen bleiben über dem Boden. Die Drohne bekommt bis zum Abheben kein Pitch/Roll. Rechter Stick drücken = zurück zum Start, neue Welt
  ebenso. Nicht mit Hand-Tracking oder Neigungssteuerung.
- Fadenkreuz und OSD nur im Kamerabild (Leinwand / FPV), nie im LOS.
- MR-FPV-Hintergrund: mit Voxel-Raum Wolkenhimmel über weichem Horizont (einmal in eine Cubemap vorgerendert, sonst kostet das Rauschen in FPV zu viel GPU → Ruckeln; dreht sich langsam = ziehende Wolken; Richtung aus dem Vertex, nicht aus Texturkoordinaten – sonst Panel-Kanten); ohne Scan Meta-Vaporwave-Himmel und ein
  Blueprint-Boden bis zum Horizont. Man kann nie unter das Bodenniveau fliegen.

## 2. Menü

- Hauptmenü startet mit **Umgebung**, dann **Ansicht**, dann **Strecken** (Name der geladenen Strecke sichtbar;
  Strecke speichern · Strecke laden · Zurücksetzen), dann Steuerung / Fluggefühl / Einstellungen.
- **Statisches Layout:** Knöpfe bleiben an ihrem Platz, nicht verfügbare sind ausgegraut.
- Zurücksetzen-Popup: **Alles zurücksetzen** · **Startplattform zurücksetzen** · Abbrechen.
- Speichern: neue Strecke → Namenseingabe; bestehende → Überschreiben-Abfrage.
- Strecke laden: Liste, Zurück · Strecke laden · Strecke löschen (ausgegraut ohne Auswahl). Ungespeichertes →
  Warnung. Löschen entfernt nur den Eintrag, die offene Strecke bleibt (verliert nur den Namen).
- Umschalt-Optionen mit Pfeilen, Zahlenwerte mit Plus/Minus.
- Hände, Strahlen und Trefferpunkte immer vor dem Menü. Strahl links gelb, rechts cyan, endet auf der
  Menüfläche; der getroffene Knopf wird in der Handfarbe hinterlegt.

## 3. Steuerung

- **Kein Arm-Knopf:** live, sobald Gas einmal auf null war; bleibt an bis zum Crash.
- Eingabe wird **automatisch** erkannt; ein verbundener Bluetooth-Controller wird sofort genutzt.
- Steuerungsmenü: Quest-Controller · Quest-Neigung · Hand-Tracking · RC-Sender · Bluetooth-Gamepad.
- **Quest-Controller (fest):** A Neustart · B Ansicht · Menütaste Menü (2 s = Beenden) · Y/X halten Kamera ·
  rechter Trigger Rakete · linker Trigger Tor setzen/löschen · Grips greifen (rechts im Flug Turtle) ·
  rechter Stick drücken Zentrieren.
- **Tor an der Drohne (im Flug):** Quest linker Trigger bzw. zuweisbare Taste („Tor an Drohne setzen / löschen“,
  Flug-Gruppe, darf eine Bau-Taste teilen). Setzt ein Tor genau um die Drohne, ausgerichtet wie die Kamera; nahe
  einem Tor löscht dieselbe Taste es. Aus, solange die Strecke fertig ist (gespeichert oder nicht). Jede Änderung
  bricht den Lauf ab, gezählt wird erst wieder nach Reset.
- **Gamepad / RC-Sender:** keine Taste fest im Code. Vorbelegt nur Neustart + Tor löschen (gleiche Taste) und
  Menü. Eine Taste darf mehreren Funktionen verschiedener Zustände dienen.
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
  nicht, übernehmen Einzelstrahlen (alter, langsamer Weg).
- Eine Auflösung (10 cm), keine Blöcke mehr (Cluster ausprobiert, verworfen: überdeckten Details).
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
- Scan nur im Raum außerhalb von FPV, bis die Strecke geflogen ist; Tiefensensor sonst aus. Kopf 0,5 s still
  (2 cm / 2°, Drehen zählt) → Scan ruht.
- Körperzone: 50 cm um den Kopf, 15 cm um Hände/Controller → keine Voxel. Startbereich bleibt frei.
- Hände, Controller und Kopf sind Kollisionskörper (nur im Raum), im FPV als Hände sichtbar.

## 8. Veröffentlichung

- Kostenlos auf GitHub, README knapp auf Englisch, GPL-3.0. Diese Datei ist intern.

# Changelog

## 0.4.3 (2026-12-16)

- **Fixed: the game could stand still for good at the first speed above 90.** The extra picture buffers are added while the simulation
  reads the same list; an entry that was not written yet ended the simulation thread. / Behoben: Beim ersten Tempo über 90 konnte das
  Spiel endgültig stehen bleiben.
- **Fixed: almost no pictures (below 1 per second) at high speed next to mods that change the step loop**, for example BugfixesAndQoL.
  The short pauses for the display were skipped there. / Behoben: fast kein Bild mehr bei hohem Tempo neben Mods, die die
  Schrittschleife ändern, z. B. BugfixesAndQoL.
- If another mod leaves out a minimap redraw we asked for, the previous picture stays instead of an older one. / Lässt ein anderer Mod
  einen Minikarten-Aufbau aus, bleibt das vorige Bild stehen statt eines älteren.

## 0.4.2 (not released on its own)

- The minimap is redrawn at once after a map rotation. With the minimap decoupled, a click on it up to about 50 ms longer after the turn
  could still refer to the old picture. / Nach einer Kartendrehung wird die Minikarte sofort neu gezeichnet. Bei entkoppelter Minikarte
  konnte ein Klick darauf bis zu etwa 50 ms länger nach dem Drehen noch zum alten Bild gehören.
- The patch of the buffer loop in `Director.Update` only replaces the comparison it is meant for, not any other constant 3. / Der
  Eingriff in die Pufferschleife ersetzt nur noch genau den gemeinten Vergleich.

## 0.4.1 (not released on its own)

- **MinimapDecoupleUpTo90 (off by default):** the minimap is no longer redrawn on every step at speed 90 and below either. Helps on
  large maps with a zoomed-out minimap. Single player only. / Die Minikarte wird auch bei Tempo bis 90 nicht mehr bei jedem Schritt
  neu gezeichnet. Hilft auf großen Karten mit herausgezoomter Minikarte. Nur Einzelspieler, standardmäßig aus.
- The minimap is redrawn at once after a zoom change. / Nach einer Zoom-Änderung wird die Minikarte sofort neu gezeichnet.

## 0.4.0 (2026-12)

First public version (earlier versions were private experiments under other names).

- Steps are credited by the clock, more picture buffers, no dropped steps, HUD once per frame, 1 ms timer resolution. /
  Schritte nach der Uhr, mehr Bildpuffer, keine verworfenen Schritte, HUD einmal je Bild, 1-ms-Zeitauflösung.
- The minimap is no longer redrawn on every simulation step. / Die Minikarte wird nicht mehr bei jedem Schritt neu gezeichnet.
- **MergeSteps:** the display records of steps that are never shown are merged into one buffer. / Anzeige-Daten nicht gezeigter
  Schritte werden zusammengeführt.
- **ExportOnDemand:** the full display export runs once per frame instead of once per step (spectator games). / Der volle
  Anzeige-Export läuft einmal je Bild statt je Schritt (Zuschauerspiele).
- **LeanState:** the game state object is built only when it is shown or when it changed. / Das Zustandsobjekt wird nur gebaut, wenn
  es gezeigt wird oder sich geändert hat.
- **Saving works at high speed.** Without the mod the game silently skips saving when steps are queued, which is always the case at a
  saturated high speed. / Speichern funktioniert bei hohem Tempo; ohne den Mod fällt es dort stumm aus.
- Freeze guard shared with Responsive Input 0.4.0. / Einfrierschutz gemeinsam mit Responsive Input 0.4.0.

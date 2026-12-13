# Changelog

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

# Speed & Input

*Deutsch weiter unten.*

Speed & Input 0.6.0 helps Stronghold Crusader: Definitive Edition keep up at high singleplayer speeds and reduces the wait after mouse clicks. Actual speed depends on your PC, the map and the armies. Setting 1200 requests 1200 simulation steps per second.

## Installation

1. Use game 2.8.0.2 with BepInEx 5, Script Extender 2.14 or newer and **APIShared 0.102.6 or newer with its patcher** (`BepInEx\patchers\APIShared.DependencyBootstrap.dll`, included in the APIShared ZIP). When upgrading APIShared from 0.98 or older, remove the old standalone ExtendedData plugin; APIShared contains it now.
2. Remove True Game Speed and Responsive Input. Replace your old Speed & Input DLL and `info.json` in `BepInEx\plugins\xCara_SpeedAndInputDE\`. Keep just one copy.
3. Set `MaxGameSpeed` in `BepInEx\config\000shcdese.cfg` and choose your speed in game.

## Settings

Run the game once to create `BepInEx\config\xcara.speedandinputde.cfg`. Start with the defaults. See the [changelog](CHANGELOG.md) for retired options. Old entries can remain in the file.

### Speed

| Setting | Default | Effect |
|---|---|---|
| Enabled | true | Enables speed optimizations independently of input. |
| ClockCredit / BacklogMs | true / 100 | Above speed 20, schedule by elapsed time and bound catch-up after a stall. |
| DrainAllBuffers / MaxBuffersPerFrame | true / 0 | Above 20, read more than three pictures per frame. Zero allows the six original buffers. |
| NoDrop / MergeSteps | true / 128 | Above 20, wait for a free buffer. Above 90, combine display records. Set MergeSteps to 1 to disable merging. |
| MinimapDecouple / MinimapMaxFps | true / 60 | Above 90, limit draws to the screen refresh rate and this cap. The default yields to other mods' explicit intervals. Zero selects MinimapEveryMs (50). |
| MinimapDecoupleUpTo90 / MinimapEveryTicksUpTo90 | true / 16 | At normal speed request a minimap every 16 steps. A layout change refreshes immediately. |
| ExportOnDemand / ExportOnDemandOnlySpectator / MaxHiddenMs | true / true / 50 | Limit full display exports in spectator games. Keep the spectator restriction for accurate mouse targeting while playing. |
| LeanState / UiOncePerFrame | true / true | Reduce repeated state and HUD work. If messages or speech seem missing, try disabling LeanState. |
| SkipIdleTriggerScan / ThinSound | true / false | Skip empty trigger scans. Enable ThinSound to omit sounds from hidden steps. |
| GapEveryMs | 35 | Pause the worker briefly after sustained work. Upgrades keep your old value. Try 35 for throughput or 15 for more frequent pauses. Zero disables voluntary pauses. |
| TimerResolution1ms / NoPowerThrottling | true / true | Request finer Windows timing and disable process power throttling while above 90. |

At high speed some objects may appear and vanish between frames. APIShared coordinates the minimap with other mods and can wait for an outstanding picture before drawing again. During rotation or resizing, wait for the new minimap before clicking. Stale singleplayer clicks are ignored.

### Input

- `EarlyTick = true` advances the next normal singleplayer step after the game accepts a mouse action. There is no global mouse hook or keyboard shortcut acceleration.
- `SameFrameMs = 8` allows a short wait for a new picture. Set it to 0 to disable the late display pass.
- `MaxQueuedFrames = 1` limits the graphics queue on Direct3D 11/12. Zero releases the override. `NvidiaReflex = On` supports Off, On and Boost on compatible NVIDIA DX11 systems.

Multiplayer retains the game's simulation timing. Graphics queue and Reflex settings can still apply.

---

# Speed & Input auf Deutsch

Die Mod hilft dem Spiel, hohe Geschwindigkeiten im Einzelspieler zu erreichen, und verkürzt die Reaktionszeit nach Mausklicks. Tempo 1200 fordert 1200 Simulationsschritte pro Sekunde an. Wie viele davon dein PC schafft, hängt auch von der Karte und den Armeen ab.

## Installation

Du brauchst Spielversion 2.8.0.2, BepInEx 5, Script Extender ab 2.14 und **APIShared ab 0.102.6 mit Patcher** (`BepInEx\patchers\APIShared.DependencyBootstrap.dll`, liegt der APIShared-ZIP bei). Wenn du APIShared von 0.98 oder älter aktualisierst, entferne das alte einzelne ExtendedData-Plugin; APIShared enthält es jetzt.

Entferne True Game Speed und Responsive Input. Ersetze die bisherige DLL und `info.json` im Ordner `BepInEx\plugins\xCara_SpeedAndInputDE\`. Es darf nur eine Kopie geladen werden. Die Obergrenze legst du mit `MaxGameSpeed` in `BepInEx\config\000shcdese.cfg` fest.

## Einstellungen

Nach dem ersten Start findest du die Optionen in `BepInEx\config\xcara.speedandinputde.cfg`. Die Tabelle oben enthält alle Standardwerte. Alte Einträge bleiben wirkungslos. Die entfallenen Optionen stehen im [Änderungsprotokoll](CHANGELOG.md).

- **Tempo** – Ab Tempo 21 richtet sich die Simulation mit `ClockCredit` nach der verstrichenen Zeit. `DrainAllBuffers` erlaubt bei niedrigen Bildraten mehr als drei Bilder pro Frame. Mit `NoDrop` wartet die Simulation auf einen freien Puffer. Über Tempo 90 fasst die Mod Anzeigedaten zusammen. Neue Installationen verwenden `GapEveryMs = 35`. Bei einem Update bleibt dein Wert erhalten. Mit 15 bekommt die Anzeige häufiger Zeit, mit 35 schafft die Simulation unter Last oft mehr Schritte. Sehr kurz sichtbare Objekte können zwischen zwei Bildern verschwinden.
- **Minikarte** – Lass `MinimapDecouple` auch mit Bugfixes & QoL aktiv. Die Vorgabe von 60 Bildern pro Sekunde respektiert abweichende Vorgaben anderer Mods. Bis Tempo 90 fordert die Mod alle 16 Schritte eine Aktualisierung an. Warte nach einer Drehung oder Größenänderung auf das neue Bild. Klicks auf die veraltete Karte werden im Einzelspieler ignoriert.
- **Anzeige** – Lass `ExportOnDemandOnlySpectator` aktiv, damit die Daten unter dem Mauszeiger beim Spielen aktuell bleiben. Bei fehlenden Meldungen oder Sprachausgaben kannst du `LeanState` testweise ausschalten.
- **Eingabe** – `EarlyTick` zieht nach einer vom Spiel angenommenen Mausaktion den nächsten normalen Einzelschritt vor. `SameFrameMs` begrenzt die Wartezeit auf ein aktuelles Bild. Mit 0 entfällt dieser zusätzliche Anzeigedurchlauf. Es gibt keinen globalen Maushook und keine Beschleunigung von Tastatureingaben.
- **Mehrspieler** – Die Simulation behält den Spieltakt bei. `MaxQueuedFrames` und auf geeigneten NVIDIA-Karten unter Direct3D 11 auch `NvidiaReflex` können weiterhin wirken.

## License / Lizenz

MIT, see [LICENSE](../LICENSE). Author: xCara. / MIT, siehe [LICENSE](../LICENSE). Autor: xCara.

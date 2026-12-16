# Changelog

## 0.5.0

- Requires APIShared 0.93.0 and its matching BepInEx patcher. Use a development SDK containing `SinglePlayerTickScheduling.TryRegisterInputAdvance`.
- `EarlyTick` can advance a normal singleplayer step after the game has accepted mouse input. The regular frame presents the result. True Game Speed 0.5.0 or later can use the same scheduler for high-speed games.
- `MaxQueuedFrames` and `NvidiaReflex` are independent of input registration. Selecting zero releases the queue override without replacing a newer value set elsewhere.
- The game handles click routing, keys and minimap upload in their regular phases. The legacy `SameFrameMs`, `Keys`, `WaitAtFrameStart`, `ClickAtFrameStart`, `ClickFromWindows`, `FreezeGuard` and `Diagnostics` settings have no effect. APIShared recovers render buffers after an exception.

## 0.4.1 (2026-12)

- **Fix:** after quitting, the game process stayed alive in the background (window gone, files locked until the process was ended in
  the task manager). The mouse hook thread of `ClickFromWindows` was never told to stop. It now ends when the game quits. /
  Behoben: Nach dem Beenden blieb der Spielprozess im Hintergrund stehen; der Maus-Hook-Thread wird jetzt beim Beenden beendet.

## 0.4.0 (2026-12)

- **Diagnostics** (default off): a short summary in the log every five minutes (early steps, same-frame redraws, early clicks, freed
  buffers, fps). / Kurze Zusammenfassung im Log alle fünf Minuten.
- No public test hooks any more (the mouse source delegates of 0.3.0 are gone); measuring tools patch the input calls themselves.

## 0.3.0 (2026-12)

- **WaitAtFrameStart** (default on): the game uploads the minimap in the middle of each frame, and that upload waits about 13 ms for the
  previous picture to be shown. The upload now happens at the start of the frame, so the frame's own work runs right before the picture
  is shown. The minimap is one frame later. / Der Minikarten-Upload (wartet ~13 ms auf das Vorbild) liegt jetzt am Bildanfang statt in der
  Bildmitte; die Minikarte ist ein Bild später.
- **ClickAtFrameStart** (default on): a left click (select, place building) is given to the game at the start of the frame and its
  simulation step runs while the frame waits. / Linksklick schon am Bildanfang an das Spiel geben.
- **ClickFromWindows** (default on): the left click is taken already when Windows reports it (low level mouse hook, mouse only), so the
  result is often drawn before the game would even have read the click. / Linksklick schon übernehmen, wenn Windows ihn meldet.
- **FreezeGuard** (default on): an error while drawing a picture buffer left the buffer locked; after six such errors the picture froze.
  Such buffers are freed now. / Behebt ein Einfrieren nach sechs
  Fehlern beim Zeichnen.

## 0.2.0 (2026-12)

- Key presses (hotkeys, building shortcuts) now also start the next simulation step at once, not only mouse clicks. Setting `Keys` (default on).

## 0.1.0 (2026-12)

- First public release.

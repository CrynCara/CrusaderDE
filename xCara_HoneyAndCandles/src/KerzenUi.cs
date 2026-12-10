// Kerzenzieher (0.6.0) – Oberfläche (nur Unity-Thread, nur Darstellung; Spielzustand ändert nur Kerzen.cs per Chore/Tick).
//
// 1. Baumenü: zweiter Knopf "xCaraBuildCandleMaker" (XAML-Patch HUD_Main.xaml) auf der Seite Nahrungsverarbeitung
//    (Zeile 6, neben der Brauerei), Platzhalter-Symbol = Brauerei (UI-Buildings J007/J008). CommandParameter ist der
//    der Brauerei ("STRUCT_BREWERS_WORKSHOP"): Verfügbarkeit (CanPlaceMapper), Kosten-Tooltip und Platzieren laufen
//    nativ wie bei der Brauerei. Eingebunden als buildButtons[413] (vanilla unbenutzt) in BuildIconLists[6].
//    Kerzen-Modus: ein Druck auf UNSEREN Knopf schärft (PreviewMouseLeftButtonDown/Click), der folgende
//    MainViewModel.ButtonBuild("STRUCT_BREWERS_WORKSHOP") schaltet den Modus an; jeder andere ButtonBuild-Aufruf
//    (auch der Vanilla-Brauereiknopf) schaltet ihn aus. Zusätzlich: hält die Hand den Brauerei-Mapper (76) und wechselt
//    danach auf etwas anderes (Rechtsklick, anderes Gebäude), endet der Modus (gCurrentContextMapperValue, nur gelesen).
//    Alle Brauereien, die der lokale Spieler im Modus baut, werden markiert (mehrere hintereinander möglich).
// 2. Seite neu anordnen: sechs Knöpfe passen nur auf ein engeres Raster (Kerzen.NahrungNeuAnordnen), nur x ändert sich.
// 3. Panel: Titel "Kerzenzieher" (Harmony-Postfix auf MainViewModel.setUpInbuilding + bei jedem GUI-Check der Sektion),
//    Arbeiterzeilen und ZZZ-Knopf ausgeblendet, zwei Textzeilen über APIShared BuildingPanelSections (Brauerei-Panel,
//    ShowWhen = markiertes Gebäude) an der Stelle der Arbeiterzeilen.
using System;
using System.Collections.Generic;
using System.Threading;
using CrusaderDE;
using HarmonyLib;
using Noesis;
using APIShared.Presentation;
using SHCDESE.GameGlobals;
using SHCDESE.Interop;
using xCara.Core;

namespace xCara.HoneyAndCandles
{
    internal static class KerzenUi
    {
        internal const string ButtonName = "xCaraBuildCandleMaker";
        internal const int IconNumber = 413;          // vanilla unbenutzt (weder in buildButtons noch in BuildIconLists)
        internal const int ScreenRow = 6;             // Nahrungsverarbeitung
        internal const int BrewerIcon = 16;           // buildButtons[16] = ButtonBuildBrewer
        internal static string Title => Texts.Get("candles.maker.title");
        // 0.8.0: mit Kerzenkette (Kette.MissionActive) holt der Brauer Wachs aus dem Lager und bringt Kerzen zurück.
        internal static string Line1 => Kette.MissionActive ? Texts.Get("candles.maker.line1") : Texts.Get("candles.maker.line1.nochain");
        internal static string Line2 => Kette.MissionActive ? Texts.Format("candles.maker.line2", Kette.Current.CandlesPerWax) : Texts.Get("candles.maker.line2.nochain");
        // Panel-Koordinaten (800 × 170): Textblock x 160..490, der Hilfe-Knopf liegt bei x 508..544 / unten 4..39.
        internal const float TextLeft = 160f, TextWidth = 330f, TextBottom = 44f;

        internal static float KnopfX = 300f, KnopfY = 10f;
        internal static bool Relayout = true;
        // Raster der fünf Vanilla-Knöpfe (nativ ≈ 10/110/212/290/390), damit der Kerzenzieher (Standard x 300) passt.
        internal static readonly Dictionary<string, float> FoodSlots = new Dictionary<string, float>
        {
            { "ButtonBuildGranary", -14f }, { "ButtonBuildBaker", 62f }, { "ButtonBuildMill", 140f },
            { "ButtonBuildBrewer", 222f }, { "ButtonBuildInn", 372f },
        };

        // ---- Zustand (Unity schreibt; PlacementMode liest auch der Simulationsthread)
        private static volatile bool _mode;
        private static float _armedAt = -1000f;
        private static bool _sawBrewerInHand;
        private static HUD_Main _wiredInstance;
        private static Button _button;
        private static bool _reportedMissing;
        private static BuildingPanelSectionRegistration _section;

        // ---- Diagnose
        internal static volatile bool ButtonWired, SectionRegistered, SectionShown, PatchesInstalled;
        internal static long ModeEntered, TitleApplied, SketchHidden;
        internal static int LastSetupScreen = -1;
        internal static volatile bool LastBrewerEnabled;

        /// <summary>Unity-Thread: aktueller Zustand des Knopfs (für die Abnahme bei "nicht bedienbar").</summary>
        internal static string ButtonState()
        {
            Button b = _button;
            if (b == null) return "button=null wired=" + ButtonWired;
            Button brewer = null;
            try { Button[] all = _wiredInstance != null ? BuildButtons(_wiredInstance) : null; brewer = all != null ? all[BrewerIcon] : null; } catch { }
            return "enabled=" + b.IsEnabled + " visibility=" + b.Visibility + " hitTest=" + b.IsHitTestVisible +
                   " margin=" + b.Margin.Left + "," + b.Margin.Top + " brewerEnabled=" + (brewer?.IsEnabled.ToString() ?? "-") +
                   " brewerVisibility=" + (brewer?.Visibility.ToString() ?? "-") + " screen=" + (MainViewModel.Instance?.buildScreenID ?? -1) +
                   " lastSetupScreen=" + LastSetupScreen + " sameHud=" + ReferenceEquals(_wiredInstance, MainViewModel.Instance?.HUDmain) +
                   " mode=" + _mode;
        }
        internal static volatile bool MapperInHandSeen;

        /// <summary>True, solange der lokale Spieler Brauereien als Kerzenzieher platziert.</summary>
        internal static bool PlacementMode => _mode;
        internal static bool ButtonHovered => _button != null && _button.IsMouseOver;

        internal static void Install(Harmony harmony)
        {
            harmony.Patch(AccessTools.Method(typeof(HUD_Main), nameof(HUD_Main.SetupNewBuildScreen)),
                prefix: new HarmonyMethod(typeof(KerzenUi), nameof(SetupPrefix)),
                postfix: new HarmonyMethod(typeof(KerzenUi), nameof(SetupPostfix)));
            harmony.Patch(AccessTools.Method(typeof(MainViewModel), "ButtonBuild"),
                prefix: new HarmonyMethod(typeof(KerzenUi), nameof(ButtonBuildPrefix)));
            harmony.Patch(AccessTools.Method(typeof(EditorDirector), nameof(EditorDirector.placeBuilding)),
                prefix: new HarmonyMethod(typeof(KerzenUi), nameof(PlaceBuildingPrefix)));
            harmony.Patch(AccessTools.Method(typeof(MainControls), nameof(MainControls.StopAllPlacement)),
                postfix: new HarmonyMethod(typeof(KerzenUi), nameof(StopAllPlacementPostfix)));
            harmony.Patch(AccessTools.Method(typeof(MainViewModel), nameof(MainViewModel.setUpInbuilding)),
                postfix: new HarmonyMethod(typeof(KerzenUi), nameof(SetUpInbuildingPostfix)));
            PatchesInstalled = true;
        }

        internal static void MissionChanged() { _mode = false; _sawBrewerInHand = false; }   // beliebiger Thread

        // ================================================================ Baumenü

        private static void SetupPrefix(HUD_Main __instance, int newScreenID)
        {
            // Seitenwechsel beendet den Kerzen-Modus (nur echter Wechsel; -n/-1000 = Seite n bzw. 0 verbergen).
            if (_mode && MainViewModel.Instance != null)
            {
                int target = newScreenID == -1000 ? 0 : Math.Abs(newScreenID);
                if (target != MainViewModel.Instance.buildScreenID) EndMode("Seitenwechsel " + MainViewModel.Instance.buildScreenID + " -> " + target);
            }
            if (!Kerzen.IsActive || __instance == null || ReferenceEquals(_wiredInstance, __instance)) return;
            try { Wire(__instance); }
            catch (Exception e) { Plugin.Log.LogError("Kerzenzieher-Knopf konnte nicht eingebunden werden: " + e); }
            _wiredInstance = __instance;   // auch bei Fehlschlag: nicht bei jedem Menüwechsel neu versuchen
        }

        private static readonly AccessTools.FieldRef<HUD_Main, Button[]> BuildButtons =
            AccessTools.FieldRefAccess<HUD_Main, Button[]>("buildButtons");
        private static readonly AccessTools.FieldRef<HUD_Main, int[,]> BuildIconLists =
            AccessTools.FieldRefAccess<HUD_Main, int[,]>("BuildIconLists");

        private static void Wire(HUD_Main hud)
        {
            ButtonWired = false;
            _button = null;
            var button = hud.FindName(ButtonName) as Button;
            if (button == null)
            {
                if (!_reportedMissing)
                    Plugin.Log.LogWarning($"Knopf '{ButtonName}' nicht im HUD gefunden – XAML-Patch (Patches\\Assets\\GUI\\XAMLResources\\HUD_Main.xaml) angewendet?");
                _reportedMissing = true;
                return;
            }
            try { button.Tag = Texts.Get("candles.maker.title"); } catch { }   // hover tooltip title
            Button[] buttons = BuildButtons(hud);
            int[,] lists = BuildIconLists(hud);
            if (buttons == null || lists == null || IconNumber >= buttons.Length || ScreenRow >= lists.GetLength(0))
            {
                Plugin.Log.LogWarning("HUD_Main-Felder buildButtons/BuildIconLists nicht wie erwartet – Kerzenzieher-Knopf bleibt verborgen.");
                return;
            }
            if (buttons[IconNumber] != null && !ReferenceEquals(buttons[IconNumber], button))
            {
                Plugin.Log.LogWarning($"buildButtons[{IconNumber}] ist bereits belegt – Kerzenzieher-Knopf bleibt verborgen.");
                return;
            }
            int slot = -1;
            for (int j = 0; j < lists.GetLength(1); j++)
            {
                if (lists[ScreenRow, j] == IconNumber) { slot = j; break; }
                if (lists[ScreenRow, j] <= 0) { slot = j; break; }
            }
            if (slot < 0)
            {
                Plugin.Log.LogWarning($"Baumenü-Zeile {ScreenRow} ist voll – Kerzenzieher-Knopf bleibt verborgen.");
                return;
            }
            buttons[IconNumber] = button;
            lists[ScreenRow, slot] = IconNumber;
            button.PreviewMouseLeftButtonDown += (s, e) => Arm();
            button.Click += (s, e) => Arm();
            _button = button;
            ButtonWired = true;
            Plugin.Log.LogInfo($"Kerzenzieher-Knopf eingebunden: Baumenü-Zeile {ScreenRow}, Platz {slot}, Icon {IconNumber}, Position ({KnopfX}, {KnopfY}).");
        }

        // Nach Vanilla: unseren Knopf wie den Brauereiknopf freigeben (Lage: xCara Core BuildMenuLayout).
        private static void SetupPostfix(HUD_Main __instance)
        {
            if (!ButtonWired || _button == null || !ReferenceEquals(_wiredInstance, __instance)) return;
            try
            {
                if (MainViewModel.Instance == null) return;
                LastSetupScreen = MainViewModel.Instance.buildScreenID;
                if (LastSetupScreen != ScreenRow) return;
                Button[] buttons = BuildButtons(__instance);
                Button brewer = buttons != null && BrewerIcon < buttons.Length ? buttons[BrewerIcon] : null;
                // Gleiche Verfügbarkeit wie der Brauereiknopf (CanPlaceMapper, FreezeMainControls). Ist die Brauerei nicht
                // baubar (z. B. Holz fehlt), ist auch der Kerzenzieher gesperrt – gewollt.
                if (brewer != null) { _button.IsEnabled = brewer.IsEnabled; LastBrewerEnabled = brewer.IsEnabled; }
            }
            catch (Exception e) { Plugin.Log.LogError("Kerzenzieher: Baumenü-Anordnung fehlgeschlagen: " + e); }
        }

        private static void Arm() => _armedAt = UnityEngine.Time.realtimeSinceStartup;

        // MainViewModel.ButtonBuild(object parameter): jeder Aufruf entscheidet den Modus neu.
        private static void ButtonBuildPrefix(object parameter)
        {
            bool armed = UnityEngine.Time.realtimeSinceStartup - _armedAt < 2f;
            _armedAt = -1000f;
            bool on = armed && Kerzen.IsActive && string.Equals(parameter as string, Kerzen.BaseCommand, StringComparison.Ordinal);
            if (on && !_mode) ModeEntered++;
            if (on) _modeSince = UnityEngine.Time.realtimeSinceStartup;
            else if (_mode) { Interlocked.Increment(ref ModeEnded); LastModeEnd = "anderer Baubefehl"; }
            _mode = on;
            _sawBrewerInHand = false;
        }

        // 0.6.3 (Abnahme Lauf 3, K5): Abbruch per StopAllPlacement ließ den Modus an. Jetzt maßgeblich ist die
        // Platzier-Aktion des Spiels (MainControls.CurrentAction 5), je Bild
        // geprüft (KerzenLogic.ModeStep); dazu sofortiges Ende bei StopAllPlacement, Seitenwechsel und geöffnetem Panel.
        internal static void Poll()
        {
            if (!_mode) return;
            try
            {
                MainControls mc = MainControls.instance;
                if (mc == null) { EndMode("kein MainControls"); return; }
                bool before = _sawBrewerInHand;
                bool on = KerzenLogic.ModeStep(true, ref _sawBrewerInHand, mc.CurrentAction,
                    UnityEngine.Time.realtimeSinceStartup - _modeSince);
                if (_sawBrewerInHand && !before) MapperInHandSeen = true;
                if (!on) EndMode("Platzieren beendet (Aktion " + mc.CurrentAction + "/" + mc.CurrentSubAction + ")");
            }
            catch (Exception e) { EndMode("Ausnahme: " + e.Message); }
        }

        private static float _modeSince;
        internal static long ModeEnded;
        internal static volatile string LastModeEnd = "";

        internal static void EndMode(string why)
        {
            if (!_mode) return;
            _mode = false;
            _sawBrewerInHand = false;
            Interlocked.Increment(ref ModeEnded);
            LastModeEnd = why;
        }

        private static void StopAllPlacementPostfix() => EndMode("StopAllPlacement");

        // Jede Platzierung (Knopf, Tastenkürzel, Engine-Befehl) läuft über EditorDirector.placeBuilding: anderes Gebäude → aus.
        private static void PlaceBuildingPrefix(Enums.eMappers buildingType)
        {
            if (_mode && (int)buildingType != Kerzen.BaseMapper) EndMode("anderes Gebäude platziert (" + (int)buildingType + ")");
        }

        // ================================================================ Panel

        internal static void RegisterPanel()
        {
            var options = new BuildingPanelSectionOptions(Plugin.Guid, "candle-maker", new[] { Kerzen.BaseType }, CreateSection)
            {
                ShowWhen = c => Kerzen.IsActive && Kerzen.IsCandleMaker(c.BuildingId, c.GlobalId),
                Opened = a => { SectionShown = true; ApplyPanel(); },
                Updated = a => ApplyPanel(),
                Closed = a => SectionShown = false,
            };
            if (BuildingPanelSections.TryRegister(options, out _section, out string reason))
            {
                SectionRegistered = true;
                Plugin.Log.LogInfo("Kerzenzieher-Panel registriert (APIShared BuildingPanelSections, Brauerei-Panel).");
            }
            else Plugin.Log.LogWarning("Kerzenzieher-Panel nicht registriert: " + reason);
        }

        private static FrameworkElement CreateSection(BuildingPanelSectionFactoryContext context)
        {
            // Lauf 1 (K3): ohne Breite lief der Text über den rechten Rand und unter den Hilfe-Knopf. Jetzt feste
            // Breite 330 (x 160..490, links vom Hilfe-Knopf 508), Umbruch, Schrift 16, Unterkante 44 über dem Rand.
            var lines = new StackPanel
            {
                Orientation = Orientation.Vertical,
                HorizontalAlignment = HorizontalAlignment.Left,
                VerticalAlignment = VerticalAlignment.Bottom,
                Width = TextWidth,
                Margin = new Thickness(TextLeft, 0f, 0f, TextBottom),
                IsHitTestVisible = false,
            };
            lines.Children.Add(new TextBlock { FontSize = 16f, Text = Line1, TextWrapping = TextWrapping.Wrap, Width = TextWidth });
            lines.Children.Add(new TextBlock { FontSize = 16f, Text = Line2, TextWrapping = TextWrapping.Wrap, Width = TextWidth });
            return lines;
        }

        // Titel setzen, Arbeiterzeilen/ZZZ ausblenden. Vanilla schreibt diese Sichtbarkeiten nur in setUpInbuilding.
        private static void ApplyPanel()
        {
            MainViewModel vm = MainViewModel.Instance;
            if (vm == null) return;
            if (vm.BuildingTitle != Title) { vm.BuildingTitle = Title; TitleApplied++; }
            if (vm.SketchImage != null) { vm.SketchImage = null; SketchHidden++; }   // Brauerei-Fässer-Skizze links ausblenden
            HUD_Buildings hud = vm.HUDBuildingPanel;
            if (hud == null) return;
            if (hud.RefShowWorkersPanel != null && hud.RefShowWorkersPanel.Visibility != Visibility.Hidden) hud.RefShowWorkersPanel.Visibility = Visibility.Hidden;
            if (hud.RefWorkerPanel != null && hud.RefWorkerPanel.Visibility != Visibility.Hidden) hud.RefWorkerPanel.Visibility = Visibility.Hidden;
        }

        private static void SetUpInbuildingPostfix(int overridePanel, int overrideType)
        {
            if (!Kerzen.IsActive) return;
            try
            {
                bool panel = BuildingPanelSections.TryGetContext(out BuildingPanelContext c) && c != null;
                if (panel) EndMode("Gebäude-Panel geöffnet");   // ein offenes Gebäude-Panel beendet den Modus
                if (!panel || (overrideType > 0 && overrideType != (int)Kerzen.BaseType)) return;
                if (c.BuildingType != Kerzen.BaseType || !Kerzen.IsCandleMaker(c.BuildingId, c.GlobalId)) return;
                ApplyPanel();
            }
            catch (Exception e) { Plugin.Log.LogError("Kerzenzieher: Panel-Titel fehlgeschlagen: " + e); }
        }
    }
}

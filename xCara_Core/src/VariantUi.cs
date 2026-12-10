// Build-menu button and panel for a BuildingVariant (xCara Core). Same procedure as the candle maker button of Honey & Candles:
// own XAML button with the CommandParameter of the template building; pressing our button arms, the following
// MainViewModel.ButtonBuild(template) switches the mode on, everything else off. Buildings the local player builds in this mode
// request the marking (BuildingVariant.RequestTag). Panel: title + two lines via APIShared BuildingPanelSections.
// Position: BuildMenuLayout (all registered buttons of a page on one grid). One set of Harmony patches for all instances.
using System;
using System.Collections.Generic;
using CrusaderDE;
using HarmonyLib;
using Noesis;
using APIShared.Presentation;

namespace xCara.Core
{
    public sealed class VariantUi
    {
        public const float TextLeft = 160f, TextWidth = 330f, TextBottom = 44f;   // like the candle maker panel

        private static readonly List<VariantUi> _all = new List<VariantUi>();
        private static bool _installed;

        public readonly BuildingVariant V;
        private readonly string _buttonName, _baseButtonName, _baseCommand;
        private readonly Func<string> _title, _line1, _line2;
        private readonly int _icon, _baseMapper;
        private int _row;

        private volatile bool _mode;
        private float _armedAt = -1000f, _modeSince;
        private bool _seenPlacing;
        private HUD_Main _wired;
        private Button _button;
        public volatile bool ButtonWired, SectionShown;
        public long ModeEntered;

        public bool PlacementMode => _mode;
        /// <summary>Tooltip/rollover texts of this variant (title = the panel title); set Body and the goods symbols after construction.</summary>
        public readonly RolloverTexts.Entry Tooltip;

        /// <param name="row">build-menu row (3 farms, 6 food); -1 = row of the template button</param>
        /// <param name="afterButton">layout: our button follows this one (if it is on the page, else at the end)</param>
        /// <param name="imageFolder">folder with the button images (Grafik\UI\knoepfe of the mod)</param>
        /// <param name="image">button image name without .png, null = keep the XAML placeholder</param>
        public VariantUi(BuildingVariant v, string buttonName, int icon, int row, string baseButtonName, string baseCommand, int baseMapper,
                         Func<string> title, Func<string> line1, Func<string> line2, string afterButton, float y, string imageFolder, string image)
        {
            V = v; _buttonName = buttonName; _icon = icon; _row = row; _baseButtonName = baseButtonName; _baseCommand = baseCommand;
            _baseMapper = baseMapper; _title = title; _line1 = line1; _line2 = line2;
            v.PlacementMode = () => _mode;
            Tooltip = new RolloverTexts.Entry { Name = v.Name, Hovered = () => _button != null && _button.IsMouseOver, Placing = () => _mode, Title = title };
            RolloverTexts.Register(Tooltip);
            BuildMenuLayout.Register(buttonName, afterButton, y);
            if (image != null) UiImages.RegisterButton(buttonName, imageFolder, image);
            lock (_all) _all.Add(this);
            Install();
        }

        private static void Install()
        {
            if (_installed) return;
            _installed = true;
            var harmony = new Harmony(CorePlugin.Guid + ".variants");
            harmony.Patch(AccessTools.Method(typeof(HUD_Main), nameof(HUD_Main.SetupNewBuildScreen)),
                prefix: new HarmonyMethod(typeof(VariantUi), nameof(SetupPrefix)),
                postfix: new HarmonyMethod(typeof(VariantUi), nameof(SetupPostfix)) { priority = Priority.Low });
            harmony.Patch(AccessTools.Method(typeof(MainViewModel), "ButtonBuild"), prefix: new HarmonyMethod(typeof(VariantUi), nameof(ButtonBuildPrefix)));
            harmony.Patch(AccessTools.Method(typeof(EditorDirector), nameof(EditorDirector.placeBuilding)), prefix: new HarmonyMethod(typeof(VariantUi), nameof(PlaceBuildingPrefix)));
            harmony.Patch(AccessTools.Method(typeof(MainControls), nameof(MainControls.StopAllPlacement)), postfix: new HarmonyMethod(typeof(VariantUi), nameof(StopAllPostfix)));
            harmony.Patch(AccessTools.Method(typeof(MainViewModel), nameof(MainViewModel.setUpInbuilding)), postfix: new HarmonyMethod(typeof(VariantUi), nameof(SetUpInbuildingPostfix)));
        }

        private static VariantUi[] All() { lock (_all) return _all.ToArray(); }

        // ---- Build menu

        private static readonly AccessTools.FieldRef<HUD_Main, Button[]> BuildButtons = AccessTools.FieldRefAccess<HUD_Main, Button[]>("buildButtons");
        private static readonly AccessTools.FieldRef<HUD_Main, int[,]> BuildIconLists = AccessTools.FieldRefAccess<HUD_Main, int[,]>("BuildIconLists");

        private static void SetupPrefix(HUD_Main __instance, int newScreenID)
        {
            foreach (VariantUi u in All())
            {
                if (u._mode && MainViewModel.Instance != null)
                {
                    int target = newScreenID == -1000 ? 0 : Math.Abs(newScreenID);
                    if (target != MainViewModel.Instance.buildScreenID) u.EndMode();
                }
                if (!u.V.IsActive || __instance == null || ReferenceEquals(u._wired, __instance)) continue;
                try { u.Wire(__instance); }
                catch (Exception e) { CorePlugin.Log.LogError($"{u.V.Name}: button could not be wired: " + e); }
                u._wired = __instance;
            }
        }

        private void Wire(HUD_Main hud)
        {
            ButtonWired = false;
            _button = null;
            if (!(hud.FindName(_buttonName) is Button button)) { CorePlugin.Log.LogWarning($"{V.Name}: button '{_buttonName}' not in the HUD – XAML patch applied?"); return; }
            try { button.Tag = _title(); } catch { }   // hover tooltip title (the XAML Tag is only an English placeholder)
            Button[] buttons = BuildButtons(hud);
            int[,] lists = BuildIconLists(hud);
            if (buttons == null || lists == null || _icon >= buttons.Length) { CorePlugin.Log.LogWarning($"{V.Name}: unexpected HUD fields."); return; }
            if (_row < 0)
            {
                // Row of the template: index of the template button in buildButtons, then its row in BuildIconLists.
                int baseIdx = -1;
                Button vorlage = hud.FindName(_baseButtonName) as Button;
                for (int i = 0; i < buttons.Length && baseIdx < 0; i++) if (vorlage != null && ReferenceEquals(buttons[i], vorlage)) baseIdx = i;
                for (int r = 0; r < lists.GetLength(0) && _row < 0 && baseIdx > 0; r++)
                    for (int j = 0; j < lists.GetLength(1); j++) if (lists[r, j] == baseIdx) { _row = r; break; }
                if (_row < 0) { CorePlugin.Log.LogWarning($"{V.Name}: row of template '{_baseButtonName}' not found."); return; }
            }
            if (_row >= lists.GetLength(0)) { CorePlugin.Log.LogWarning($"{V.Name}: row {_row} invalid."); return; }
            if (buttons[_icon] != null && !ReferenceEquals(buttons[_icon], button)) { CorePlugin.Log.LogWarning($"{V.Name}: buildButtons[{_icon}] taken."); return; }
            int slot = -1;
            for (int j = 0; j < lists.GetLength(1); j++)
            {
                if (lists[_row, j] == _icon || lists[_row, j] <= 0) { slot = j; break; }
            }
            if (slot < 0) { CorePlugin.Log.LogWarning($"{V.Name}: build-menu row {_row} full."); return; }
            buttons[_icon] = button;
            lists[_row, slot] = _icon;
            button.PreviewMouseLeftButtonDown += (s, e) => _armedAt = UnityEngine.Time.realtimeSinceStartup;
            button.Click += (s, e) => _armedAt = UnityEngine.Time.realtimeSinceStartup;
            _button = button;
            ButtonWired = true;
            CorePlugin.Log.LogInfo($"{V.Name}: button wired (row {_row}, slot {slot}, icon {_icon}).");
        }

        private static void SetupPostfix(HUD_Main __instance)
        {
            foreach (VariantUi u in All())
            {
                if (!u.ButtonWired || u._button == null || !ReferenceEquals(u._wired, __instance)) continue;
                try
                {
                    if (MainViewModel.Instance == null || MainViewModel.Instance.buildScreenID != u._row) continue;
                    if (__instance.FindName(u._baseButtonName) is Button vorlage) u._button.IsEnabled = vorlage.IsEnabled;
                }
                catch (Exception e) { CorePlugin.Log.LogError($"{u.V.Name}: build-menu update failed: " + e); }
            }
        }

        private static void ButtonBuildPrefix(object parameter)
        {
            float now = UnityEngine.Time.realtimeSinceStartup;
            foreach (VariantUi u in All())
            {
                bool armed = now - u._armedAt < 2f;
                u._armedAt = -1000f;
                bool on = armed && u.V.IsActive && string.Equals(parameter as string, u._baseCommand, StringComparison.Ordinal);
                if (on && !u._mode) u.ModeEntered++;
                if (on) u._modeSince = now;
                u._mode = on;
                u._seenPlacing = false;
            }
        }

        /// <summary>Unity, every GUI check: the mode ends when the game no longer places.</summary>
        public static void PollAll()
        {
            foreach (VariantUi u in All())
            {
                if (!u._mode) continue;
                try
                {
                    MainControls mc = MainControls.instance;
                    if (mc == null) { u.EndMode(); continue; }
                    if (!VariantLogic.ModeStep(true, ref u._seenPlacing, mc.CurrentAction, UnityEngine.Time.realtimeSinceStartup - u._modeSince)) u.EndMode();
                }
                catch { u.EndMode(); }
            }
        }

        public void EndMode() { _mode = false; _seenPlacing = false; }

        /// <summary>Tests (build preview pictures): arms the variant of <paramref name="buttonName"/> as if its button had just
        /// been pressed; the next ButtonBuildCommand with the template's command enters its placement mode.</summary>
        public static bool ArmForTest(string buttonName)
        {
            foreach (VariantUi u in All())
                if (u._buttonName == buttonName) { u._armedAt = UnityEngine.Time.realtimeSinceStartup; return true; }
            return false;
        }
        public static void MissionChangedAll() { foreach (VariantUi u in All()) u.EndMode(); }

        private static void StopAllPostfix() { foreach (VariantUi u in All()) u.EndMode(); }

        private static void PlaceBuildingPrefix(Enums.eMappers buildingType)
        {
            foreach (VariantUi u in All()) if (u._mode && (int)buildingType != u._baseMapper) u.EndMode();
        }

        // ---- Panel

        private static bool _pollRegistered;

        /// <summary>Unity, after APIShared is ready: panel section of this variant; the first call also hooks the mode check.</summary>
        public void RegisterPanel()
        {
            var options = new BuildingPanelSectionOptions(V.Owner, "variant-" + _buttonName, new[] { V.BaseType }, CreateSection)
            {
                ShowWhen = c => V.IsActive && V.IsTagged(c.BuildingId, c.GlobalId),
                Opened = a => { SectionShown = true; ApplyPanel(); },
                Updated = a => ApplyPanel(),
                Closed = a => SectionShown = false,
            };
            if (BuildingPanelSections.TryRegister(options, out _, out string reason)) CorePlugin.Log.LogInfo($"{V.Name}: panel registered.");
            else CorePlugin.Log.LogWarning($"{V.Name}: panel not registered: " + reason);
            if (_pollRegistered) return;
            _pollRegistered = true;
            if (!PresentationEvents.TryRegister(PresentationOperation.GuiChecks, CorePlugin.Guid, "variant-mode", null, _ => PollAll(), out string r2))
                CorePlugin.Log.LogWarning("Variants: mode check not registered: " + r2);
        }

        private TextBlock _l1, _l2;

        private FrameworkElement CreateSection(BuildingPanelSectionFactoryContext context)
        {
            var lines = new StackPanel
            {
                Orientation = Orientation.Vertical, HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Bottom,
                Width = TextWidth, Margin = new Thickness(TextLeft, 0f, 0f, TextBottom), IsHitTestVisible = false,
            };
            _l1 = new TextBlock { FontSize = 16f, Text = _line1(), TextWrapping = TextWrapping.Wrap, Width = TextWidth };
            _l2 = new TextBlock { FontSize = 16f, Text = _line2(), TextWrapping = TextWrapping.Wrap, Width = TextWidth };
            lines.Children.Add(_l1);
            lines.Children.Add(_l2);
            return lines;
        }

        private void ApplyPanel()
        {
            MainViewModel vm = MainViewModel.Instance;
            if (vm == null) return;
            string title = _title();
            if (vm.BuildingTitle != title) vm.BuildingTitle = title;
            if (vm.SketchImage != null) vm.SketchImage = null;
            try { if (_l1 != null) _l1.Text = _line1(); if (_l2 != null) _l2.Text = _line2(); } catch { }
            HUD_Buildings hud = vm.HUDBuildingPanel;
            if (hud == null) return;
            // The inn's own block (ale, open taverns, population) would lie under the bazaar texts; setUpInbuilding of the game
            // makes it visible again for every ordinary inn.
            if (ReferenceEquals(V, Bazaar.V) && hud.RefInnPanel != null && hud.RefInnPanel.Visibility != Visibility.Hidden) hud.RefInnPanel.Visibility = Visibility.Hidden;
            if (V.WithWorkers) return;
            if (hud.RefShowWorkersPanel != null && hud.RefShowWorkersPanel.Visibility != Visibility.Hidden) hud.RefShowWorkersPanel.Visibility = Visibility.Hidden;
            if (hud.RefWorkerPanel != null && hud.RefWorkerPanel.Visibility != Visibility.Hidden) hud.RefWorkerPanel.Visibility = Visibility.Hidden;
        }

        private static void SetUpInbuildingPostfix(int overridePanel, int overrideType)
        {
            try
            {
                if (!BuildingPanelSections.TryGetContext(out BuildingPanelContext c) || c == null) return;
                foreach (VariantUi u in All())
                {
                    u.EndMode();
                    if (c.BuildingType == u.V.BaseType && u.V.IsTagged(c.BuildingId, c.GlobalId)) u.ApplyPanel();
                }
            }
            catch (Exception e) { CorePlugin.Log.LogError("Variant panel failed: " + e); }
        }
    }
}

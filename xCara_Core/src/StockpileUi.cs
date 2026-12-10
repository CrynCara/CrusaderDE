// Own goods in the stockpile panel (xCara Core).
//
// Stockpile panel = sub mode 11 (INSIDE_GOODS_YARD), inside the range 1..63 of APIShared BuildingPanelSections → no XAML patch.
// Layout (xCara 08.12.2026): while an own good is active the building title ("Vorratslager") is hidden, the eight Vanilla goods
// (icon + number, StockpilePanel children) move up by VanillaLift, their numbers by NumberPull more (closer to the icons), and a
// second row below shows each active own good like Vanilla: its symbol with the player total underneath. Only
// optical (Opacity / RenderTransform), restored when the panel closes. Values only from CoreSim's tables (published every game
// second in the tick); the UI never reads NativeStorage. Presentation only on the Unity thread, local.
using System;
using System.Collections.Generic;
using System.Text;
using APIShared.Presentation;
using CrusaderDE;
using Noesis;
using SHCDESE.Interop;

namespace xCara.Core
{
    public static class StockpileUi
    {
        public const float DefaultX = 30f, DefaultY = 98f, DefaultLift = 44f, DefaultPull = 14f;
        public static float X = DefaultX, Y = DefaultY, VanillaLift = DefaultLift, NumberPull = DefaultPull;
        private const float Icon = 40f, Step = 58f, Font = 20f;

        // ---- Diagnosis (Unity thread writes, every thread reads)
        public static volatile bool SectionRegistered, SectionShown;
        public static volatile string Text;

        private static BuildingPanelSectionRegistration _section;
        private static string _last;

        // Vanilla elements changed while our row is shown.
        private static FrameworkElement _title;
        private static float _titleOpacity = 1f;
        private static readonly List<UIElement> _lifted = new List<UIElement>();

        internal static void Register()
        {
            try
            {
                var options = new BuildingPanelSectionOptions(CorePlugin.Guid, "stockpile-own-goods", new[] { eStructs.STRUCT_GOODS_YARD }, Create)
                {
                    ShowWhen = c => CoreGoods.AnyActive && c.OwnerPlayerId >= 1 && c.OwnerPlayerId <= 8,
                    Opened = Refresh,
                    Updated = Refresh,
                    Closed = _ => { SectionShown = false; _last = null; Restore(); },
                };
                if (BuildingPanelSections.TryRegister(options, out _section, out string reason))
                {
                    SectionRegistered = true;
                    CorePlugin.Log.LogInfo($"Stockpile panel: own goods registered (APIShared BuildingPanelSections, second row at x {X}, y {Y}, Vanilla row up by {VanillaLift}, its numbers by {VanillaLift + NumberPull}).");
                }
                else CorePlugin.Log.LogWarning("Stockpile panel: own goods not registered: " + reason);
            }
            catch (Exception e) { CorePlugin.Log.LogError("Stockpile panel: own goods NOT registered (exception): " + e); }
        }

        // One cell per possible good: symbol, total below.
        private sealed class Cell { public StackPanel Root; public Image Symbol; public TextBlock Total; public string File; }

        private static FrameworkElement Create(BuildingPanelSectionFactoryContext context)
        {
            var row = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                HorizontalAlignment = HorizontalAlignment.Left,
                VerticalAlignment = VerticalAlignment.Top,
                Margin = new Thickness(X, Y, 0f, 0f),
                IsHitTestVisible = false,
            };
            for (int i = 0; i < CoreGoods.MaxGoods; i++)
            {
                var cell = new StackPanel { Orientation = Orientation.Vertical, MinWidth = Step, Visibility = Visibility.Collapsed };
                var symbol = new Image { Width = Icon, Height = Icon, Stretch = Stretch.Uniform, HorizontalAlignment = HorizontalAlignment.Center };
                var total = new TextBlock { FontSize = Font, HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0f, -3f, 0f, 0f) };
                cell.Children.Add(symbol); cell.Children.Add(total);
                cell.Tag = new Cell { Root = cell, Symbol = symbol, Total = total };
                row.Children.Add(cell);
            }
            return row;
        }

        private static void Refresh(BuildingPanelSectionEventArgs args)
        {
            SectionShown = true;
            if (!(args.Content is StackPanel row)) return;
            Lift();
            BuildingPanelContext c = args.Context;
            var all = new StringBuilder();
            int n = 0;
            foreach (CoreGood g in CoreGoods.All)
            {
                if (!g.IsActive || n >= CoreGoods.MaxGoods) continue;
                if (!(row.Children[n] is StackPanel root) || !(root.Tag is Cell cell)) break;
                n++;
                string total = Number(CoreSim.StockOf(g, c.OwnerPlayerId));
                if (cell.File != g.SymbolFile) { cell.File = g.SymbolFile; cell.Symbol.Source = UiImages.Load(g.SymbolFile); }
                if (cell.Total.Text != total) cell.Total.Text = total;
                if (root.Visibility != Visibility.Visible) root.Visibility = Visibility.Visible;
                if (all.Length > 0) all.Append(" / ");
                all.Append(g.Label()).Append(' ').Append(total);
            }
            for (int i = n; i < row.Children.Count; i++) if (row.Children[i] is UIElement e && e.Visibility != Visibility.Collapsed) e.Visibility = Visibility.Collapsed;
            string s = all.Append(" [sector ").Append(c.BuildingId).Append(']').ToString();
            if (s != _last) { _last = s; Text = s; }
        }

        // Title off, Vanilla goods row up (idempotent; the elements are found again if the HUD was rebuilt).
        private static void Lift()
        {
            try
            {
                MainViewModel vm = MainViewModel.viewModelLoaded ? MainViewModel.Instance : null;
                HUD_Buildings hud = vm?.HUDBuildingPanel;
                if (hud == null) return;
                if (hud.FindName("BuildingTitle") is FrameworkElement title && !ReferenceEquals(title, _title))
                {
                    Restore();
                    _title = title;
                    _titleOpacity = title.Opacity;
                    if (hud.FindName("StockpilePanel") is Panel panel)
                        foreach (UIElement e in panel.Children)
                            if (e is FrameworkElement f && f.VerticalAlignment == VerticalAlignment.Bottom && f.Margin.Bottom < 80f)   // icons (52) and numbers (16); not the market button (90)
                                _lifted.Add(e);
                }
                if (_title != null && _title.Opacity != 0f) _title.Opacity = 0f;
                foreach (UIElement e in _lifted)
                {
                    float dy = -(e is TextBlock ? VanillaLift + NumberPull : VanillaLift);   // numbers a bit closer to their icons
                    if (!(e.RenderTransform is TranslateTransform t) || t.Y != dy) e.RenderTransform = new TranslateTransform(0f, dy);
                }
            }
            catch (Exception e) { CorePlugin.Log.LogWarning("Stockpile panel: Vanilla row not moved: " + e.Message); }
        }

        private static void Restore()
        {
            try
            {
                if (_title != null) _title.Opacity = _titleOpacity;
                foreach (UIElement e in _lifted) e.RenderTransform = null;
            }
            catch { }
            _title = null;
            _lifted.Clear();
        }

        private static string Number(int v) => v < 0 ? "–" : v.ToString();
    }
}

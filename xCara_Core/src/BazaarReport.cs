// Bazaar row in the popularity report (xCara Core). Like religion/ale: own row with face and value.
// XAML: Patches/Assets/GUI/XAMLResources/HUD_Buildings.xaml adds "xCaraBazaarPopRow" collapsed to ReportsPopularityPanel
// (right column, below "Events"). After every GUI check (APIShared PresentationEvents GuiChecks, Post), only in the sub modes
// 72/69 (there FatControler fills the Vanilla rows), value = Bazaar.BonusPoints of the shown player.
// The game's total (upcoming_total_popularity) already contains the bonus (hook OnPlayerCalculatePopularity).
// Presentation only on the Unity thread; reads only values published by the bazaar tick.
using System;
using APIShared;
using APIShared.Presentation;
using CrusaderDE;
using Noesis;

namespace xCara.Core
{
    public static class BazaarReport
    {
        public const string RowName = "xCaraBazaarPopRow", PopName = "xCaraBazaarPop", TextName = "xCaraBazaarPopText";

        public static volatile bool Found, Visible;
        public static volatile string Shown = "";
        public static volatile int TotalShown = int.MinValue;

        private static HUD_Buildings _hud;
        private static FrameworkElement _row;
        private static WGT_Popularity _pop;
        private static TextBlock _text;
        private static int _shownValue = int.MinValue;
        private static bool _reportedMissing;

        internal static void Register()
        {
            if (PresentationEvents.TryRegister(PresentationOperation.GuiChecks, CorePlugin.Guid, "bazaar-popularity-report", null, OnGuiChecks, out string reason))
                CorePlugin.Log.LogInfo("Bazaar row in the popularity report: GUI check observer registered.");
            else
                CorePlugin.Log.LogWarning("Bazaar row in the popularity report not available (GUI checks): " + reason);
        }

        private static void OnGuiChecks(PresentationPostEventArgs args)
        {
            try
            {
                if (!args.OriginalCompleted) return;
                global::GameData data = global::GameData.Instance;
                int sub = data == null ? -1 : data.app_sub_mode;
                MainViewModel main = MainViewModel.viewModelLoaded ? MainViewModel.Instance : null;
                // Vorschau "Im kommenden Monat" und Pfeil am Buch: das Spiel rechnet sie ohne den Hook-Zuschlag
                // (upcoming_total_popularity, Lauf schafladen8: Bericht -7 statt -2). Zuschlag hier dazurechnen – wie APIShared
                // PopularityPresentation für seine eigenen Korrekturen (Vorzeichen-Pfeile immer, Gesamtzeile in 69/72).
                if (main != null && data?.lastGameState != null && Bazaar.V.IsActive && Bazaar.V.Admission.Active)
                {
                    int me = PlayerPerspectiveAPI.GetViewedPlayerId();
                    if (me < 1 || me > 8) me = PlayerPerspectiveAPI.GetControlledPlayerId();
                    int bonus = Bazaar.BonusPoints(me);
                    if (bonus != 0)
                    {
                        int total = data.lastGameState.upcoming_total_popularity + bonus * 25;
                        main.PopularityIncreasingVis = total > 0;
                        main.PopularityDecreasingVis = total < 0;
                        if (sub == 72 || sub == 69) main.PopReportTotalText = (total / 25).ToString();
                        TotalShown = total / 25;
                    }
                }
                if (sub != 72 && sub != 69) { Visible = false; return; }
                HUD_Buildings hud = main?.HUDBuildingPanel;
                if (!ReferenceEquals(hud, _hud)) Bind(hud);
                if (_row == null) return;

                bool active = Bazaar.V.IsActive && Bazaar.V.Admission.Active;
                if (_row.Visibility != (active ? Visibility.Visible : Visibility.Collapsed)) _row.Visibility = active ? Visibility.Visible : Visibility.Collapsed;
                Visible = active;
                if (!active) return;

                int controlled = PlayerPerspectiveAPI.GetControlledPlayerId();
                int viewed = PlayerPerspectiveAPI.GetViewedPlayerId();
                int player = viewed >= 1 && viewed <= 8 ? viewed : controlled;
                int value = Bazaar.BonusPoints(player);
                if (value != _shownValue)
                {
                    _shownValue = value;
                    _pop.PopValue = value > 0 ? "+" + value : value.ToString();
                    _pop.SetPopHead(value, visible: true);
                    Shown = _pop.PopValue;
                }
            }
            catch (Exception e)
            {
                if (!_reportedMissing) CorePlugin.Log.LogWarning("Bazaar row in the popularity report: " + e.Message);
                _reportedMissing = true;
            }
        }

        private static string Typ(object o) => o == null ? "null" : o.GetType().Name;

        private static void Bind(HUD_Buildings hud)
        {
            _hud = hud; _row = null; _pop = null; _text = null; _shownValue = int.MinValue; Found = false;
            if (hud == null) return;
            var row = hud.FindName(RowName) as FrameworkElement;
            var pop = hud.FindName(PopName) as WGT_Popularity;
            // Der Name einer UserControl-Instanz landet in Noesis nicht im HUD-Namensraum (Lauf schafladen6) → in der Zeile suchen.
            if (pop == null && row is Panel rp) foreach (UIElement c in rp.Children) if (c is WGT_Popularity w) { pop = w; break; }
            // Lauf schafladen7: auch in der Zeile nicht vorhanden (der XAML-Patcher legt das UserControl nicht an) → im Code erzeugen,
            // gleiche Lage wie die Vanilla-Zeilen (Ale: 332,56 → hier 332,112).
            if (pop == null && row is Panel rp2)
            {
                pop = new WGT_Popularity
                {
                    Width = 80f, Height = 40f, Margin = new Thickness(332f, 112f, 0f, 0f),
                    HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top, IsHitTestVisible = false,
                };
                rp2.Children.Add(pop);
                CorePlugin.Log.LogInfo("Bazaar row: popularity face created in code.");
            }
            var text = hud.FindName(TextName) as TextBlock;
            if (row == null || pop == null || text == null)
            {
                if (!_reportedMissing)
                    CorePlugin.Log.LogWarning("Bazaar row not found in the HUD (row " + Typ(hud.FindName(RowName)) + ", value " + Typ(hud.FindName(PopName)) +
                                          ", Text " + Typ(hud.FindName(TextName)) + ", panel " + Typ(hud.FindName("ReportsPopularityPanel")) + ") – XAML patch applied?");
                _reportedMissing = true;
                return;
            }
            _row = row; _pop = pop; _text = text; Found = true;
            try { _text.Text = Texts.Get("bazaar.title"); } catch { }
            CorePlugin.Log.LogInfo("Bazaar row in the popularity report wired.");
        }
    }
}

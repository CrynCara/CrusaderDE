// Honig in der Oberfläche: Nahrungsbericht.
//
// Das Kornspeicher-Panel zeigt Honig nicht gesondert (xCara 08.12.2026: die anderen Speisen stehen dort auch nicht;
// Honig ist im Kornspeicher selbst als Speiseplatz sichtbar, siehe HonigKornspeicher).
// Nahrungsbericht (ReportsFoodPanel, Untermodus 75): von BuildingPanelSections NICHT abgedeckt (75 > 63), daher
//    eigener SE-XAML-Patch Patches\Assets\GUI\XAMLResources\HUD_Buildings.xaml: fünfte Spalte rechts neben den Äpfeln
//    (Raster +80: Stopp-Bild 523, Knopf 515, Zahl 515). Der Knopf hat KEINEN Command (nie ButtonSetEdibleCommand mit
//    Index 4, siehe HonigSchalter); hier wird ein eigener Click-Handler angehängt, der die Honig-Chore sendet.
//    Aktualisiert wird nach jedem GUI-Check (APIShared PresentationEvents GuiChecks, Post) – nur im Untermodus 75.
// Symbol: eigenes honig.png (Grafik/UI/symbole), sonst der XAML-Platzhalter "UISprites I021/I022" (Ale-Fass).
// Alles hier ist Präsentation auf dem Unity-Thread; Spielzustand ändert nur die Chore.
using System;
using System.Collections.Generic;
using APIShared;
using APIShared.Presentation;
using CrusaderDE;
using Noesis;
using SHCDESE.Interop;
using xCara.Core;

namespace xCara.HoneyAndCandles
{
    internal static class HonigUi
    {
        internal const int FoodReportSubMode = 75;
        internal const string IconResource = "UISprites I021";
        internal const string ColumnName = "xCaraHoneyFoodColumn", ButtonName = "xCaraEatingHoney",
                              StopName = "xCaraStopHoneyConsumption", CountName = "xCaraHoneyCount";

        // ---- Diagnose (Unity-Thread schreibt, jeder Thread liest; nur Referenzen/Bools)
        internal static volatile bool GranarySectionRegistered, GranarySectionShown, FoodColumnFound, FoodColumnVisible, FoodStopVisible;
        internal static volatile string GranaryText, FoodCountText;   // Granary*: bleiben false/null (kein Kornspeicher-Abschnitt mehr)

        internal static void Register()
        {
            try { RegisterFoodReport(); }
            catch (Exception e) { Plugin.Log.LogError("Honig-Spalte im Nahrungsbericht NICHT registriert (Ausnahme): " + e); }
        }

        internal const string StopResource = "UISprites H003";

        private static string Zahl(int v) => v < 0 ? "–" : v.ToString();

        // ================================================================ Nahrungsbericht (Untermodus 75)

        private static HUD_Buildings _hud;
        private static FrameworkElement _column;
        private static Button _button;
        private static Image _stop;
        private static TextBlock _count;
        private static int _shownCount = int.MinValue;
        private static bool _reportedMissing;

        private static void RegisterFoodReport()
        {
            if (PresentationEvents.TryRegister(PresentationOperation.GuiChecks, Plugin.Guid, "honey-food-report", null, OnGuiChecks, out string reason))
                Plugin.Log.LogInfo("Honig-Spalte im Nahrungsbericht: GUI-Check-Beobachter registriert.");
            else
                Plugin.Log.LogWarning("Honig-Spalte im Nahrungsbericht nicht verfügbar (GUI-Checks): " + reason);
        }

        // Jeder GUI-Check (auch pausiert). Früher Ausstieg ohne Allokation, solange der Nahrungsbericht nicht offen ist.
        private static void OnGuiChecks(PresentationPostEventArgs args)
        {
            try
            {
                if (!args.OriginalCompleted) return;
                global::GameData data = global::GameData.Instance;
                if (data == null || data.app_sub_mode != FoodReportSubMode)
                {
                    if (FoodColumnVisible) FoodColumnVisible = false;
                    return;
                }
                MainViewModel main = MainViewModel.viewModelLoaded ? MainViewModel.Instance : null;
                HUD_Buildings hud = main?.HUDBuildingPanel;
                if (!ReferenceEquals(hud, _hud)) Bind(hud);
                if (_column == null) return;

                bool active = HonigEssen.IsActive;
                SetVisibility(_column, active ? Visibility.Visible : Visibility.Collapsed);
                FoodColumnVisible = active;
                Arrange(active);
                if (!active) return;

                int controlled = PlayerPerspectiveAPI.GetControlledPlayerId();
                int viewed = PlayerPerspectiveAPI.GetViewedPlayerId();
                int player = viewed >= 1 && viewed <= 8 ? viewed : controlled;
                HoneyDiagnostics.HoneySnapshot s = HoneyDiagnostics.Current;
                int count = s == null || player < 1 ? -1 : s.HoneyInGranaries(player);
                if (count != _shownCount)
                {
                    _shownCount = count;
                    string t = Zahl(count);
                    _count.Text = t;
                    FoodCountText = t;
                }
                bool forbidden = player >= 1 && HonigEssen.IsForbidden(player);
                SetVisibility(_stop, forbidden ? Visibility.Visible : Visibility.Hidden);
                FoodStopVisible = forbidden;
                // Umschalten nur für den eigenen, gesteuerten Spieler (Zuschauer-/Fremdansicht: nur anzeigen).
                bool canToggle = controlled >= 1 && player == controlled && HonigSchalter.IsRegistered;
                if (_button.IsEnabled != canToggle) _button.IsEnabled = canToggle;
            }
            catch (Exception e)
            {
                if (!_reportedMissing) Plugin.Log.LogWarning("Honig-Spalte im Nahrungsbericht: " + e.Message);
                _reportedMissing = true;
            }
        }

        // ---- Spalten gleichmäßig verteilen (xCara 08.12.2026): alle sichtbaren Speisen der Reihe nach zwischen dem
        // Schüsselbild (x 145) und dem rechten Rand der Schriftrolle (x 542), zentriert, Abstand höchstens 72 (Vanilla 80);
        // bei mehr Speisen rücken sie enger (Breite eines Knopfs 50). Nur optisch (RenderTransform), Vanilla-Raster:
        // Knopf links 195 + 80·i (Fleisch, Käse, Brot, Äpfel, dann eigene Spalten).
        private const float ReportLeft = 145f, ReportRight = 542f, ReportMaxStep = 72f, ReportButton = 50f, VanillaFirst = 195f, VanillaStep = 80f;
        private static readonly string[] VanillaFoods = { "Meat", "Cheese", "Bread", "Apples" };
        private static readonly List<List<UIElement>> _foodColumns = new List<List<UIElement>>();   // 4 Vanilla + eigene

        private static void CollectColumns(HUD_Buildings hud)
        {
            _foodColumns.Clear();
            if (!(hud.FindName("ReportsFoodPanel") is Panel panel)) return;
            var numbers = new List<TextBlock>();
            foreach (UIElement c in panel.Children)
                if (c is TextBlock t && t.VerticalAlignment == VerticalAlignment.Bottom && t.Margin.Bottom == 42f) numbers.Add(t);
            numbers.Sort((a, b) => b.Margin.Right.CompareTo(a.Margin.Right));   // Fleisch (356) … Äpfel (−121)
            for (int i = 0; i < VanillaFoods.Length; i++)
            {
                var col = new List<UIElement>();
                if (hud.FindName("Stop" + VanillaFoods[i] + "Consumption") is UIElement stop) col.Add(stop);
                if (hud.FindName("Eating" + VanillaFoods[i]) is UIElement button) col.Add(button);
                if (i < numbers.Count) col.Add(numbers[i]);
                _foodColumns.Add(col);
            }
            if (_column != null) _foodColumns.Add(new List<UIElement> { _column });   // ganze Honig-Spalte (Raster +80)
        }

        private static int _arranged = -1;

        private static void Arrange(bool honey)
        {
            int n = honey ? _foodColumns.Count : Math.Min(_foodColumns.Count, VanillaFoods.Length);
            if (n == _arranged) return;
            _arranged = n;
            float step = n > 1 ? Math.Min(ReportMaxStep, (ReportRight - ReportLeft - ReportButton) / (n - 1)) : 0f;
            float first = ReportLeft + (ReportRight - ReportLeft - (step * (n - 1) + ReportButton)) / 2f;
            for (int i = 0; i < _foodColumns.Count; i++)
            {
                float dx = i < n ? first + step * i - (VanillaFirst + VanillaStep * i) : 0f;
                foreach (UIElement e in _foodColumns[i])
                    e.RenderTransform = dx == 0f ? null : new TranslateTransform(dx, 0f);
            }
        }

        private static void Bind(HUD_Buildings hud)
        {
            if (_button != null) _button.Click -= OnHoneyClick;
            _hud = hud;
            _column = null; _button = null; _stop = null; _count = null;
            _shownCount = int.MinValue;
            FoodColumnFound = false;
            if (hud == null) return;
            var column = hud.FindName(ColumnName) as FrameworkElement;
            var button = hud.FindName(ButtonName) as Button;
            var stop = hud.FindName(StopName) as Image;
            var count = hud.FindName(CountName) as TextBlock;
            if (column == null || button == null || stop == null || count == null)
            {
                if (!_reportedMissing)
                    Plugin.Log.LogWarning("Honig-Spalte nicht im HUD gefunden – wurde der XAML-Patch (Patches\\Assets\\GUI\\XAMLResources\\HUD_Buildings.xaml) vom Script Extender angewendet?");
                _reportedMissing = true;
                return;
            }
            _column = column; _button = button; _stop = stop; _count = count;
            CollectColumns(hud);
            _arranged = -1;
            _button.Click += OnHoneyClick;
            try { UiImages.Apply(_button, Plugin.Symbol("honig")); } catch { /* XAML placeholder stays */ }
            FoodColumnFound = true;
            Plugin.Log.LogInfo("Honig-Spalte im Nahrungsbericht eingebunden.");
        }

        // Eigener Klick-Befehl: gewünschten Zustand (Gegenteil des aktuellen) als Chore anfordern.
        private static void OnHoneyClick(object sender, RoutedEventArgs e)
        {
            try
            {
                int me = PlayerPerspectiveAPI.GetControlledPlayerId();
                if (me < 1 || me > 8) return;
                bool forbid = !HonigEssen.IsForbidden(me);
                if (!HonigSchalter.TryRequest(forbid, out string reason))
                    Plugin.Log.LogWarning("Honig-Schalter: Anfrage nicht gesendet – " + reason);
            }
            catch (Exception ex) { Plugin.Log.LogError("Honig-Schalter: " + ex.Message); }
        }

        private static void SetVisibility(UIElement element, Visibility value)
        {
            if (element.Visibility != value) element.Visibility = value;
        }
    }
}

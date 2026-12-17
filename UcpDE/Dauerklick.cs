// o_shop_autoclick – Dauerklick im Laden: nach einem Umschalt-Klick auf Kaufen/Verkaufen oder einen Rekrutierungsknopf wird der Klick
// wiederholt, solange Umschalt gehalten wird und der Mauszeiger auf dem Knopf liegen bleibt.
// Idee wie das UCP-Modul „Auto Clicker“ (americanpotato), nur nach dessen Beschreibung; eigene Umsetzung: Harmony-Postfix auf
// MainViewModel.ButtonBuySell/ButtonCreateTroop merkt den Klick, Update() ruft dieselbe Funktion erneut auf (gleicher Weg wie ein
// Klick, also auch die Mengen-Kürzel des Spiels: Umschalt = größerer Schritt bzw. 5 Rekruten).
// Schluss: Umschalt los, Maus bewegt oder gedrückt, anderes Gebäude, Handel abgelehnt (kein Gold, Lager voll), 200 Wiederholungen.
using System;
using BepInEx.Configuration;
using CrusaderDE;
using HarmonyLib;
using UnityEngine;

namespace UcpDE
{
    internal static class Dauerklick
    {
        internal static int Wiederholt;
        private static ConfigEntry<int> _pause, _start;
        private static System.Reflection.MethodInfo _ziel;
        private static MainViewModel _vm;
        private static object _wert;
        private static Vector3 _maus;
        private static float _naechster;
        private static int _rest, _gebaeude;
        private static bool _an, _eigener, _fehler;

        internal static void Starten(ConfigFile cfg)
        {
            _start = cfg.Bind("AutoClick", "StartMs", 500, new ConfigDescription("How long (milliseconds) Shift must be held after the click until the repeat starts.", new AcceptableValueRange<int>(200, 3000)));
            _pause = cfg.Bind("AutoClick", "RepeatMs", 200, new ConfigDescription("Interval between repeats in milliseconds.", new AcceptableValueRange<int>(50, 2000)));
            var h = new Harmony("xcara.ucpde.dauerklick");
            var nach = new HarmonyMethod(typeof(Dauerklick), nameof(Geklickt));
            h.Patch(AccessTools.Method(typeof(MainViewModel), "ButtonBuySell"), postfix: nach);
            h.Patch(AccessTools.Method(typeof(MainViewModel), "ButtonCreateTroop"), postfix: nach);
            h.Patch(AccessTools.Method(typeof(EngineInterface), nameof(EngineInterface.GameAction), new[] { typeof(Enums.GameActionCommand), typeof(int), typeof(int), typeof(int) }),
                postfix: new HarmonyMethod(typeof(Dauerklick), nameof(Ergebnis)));
            h.Patch(AccessTools.Method(typeof(MainControls), "Update"), postfix: new HarmonyMethod(typeof(Dauerklick), nameof(Update)));
            _an = true;
            Plugin.Log.LogInfo("[o_shop_autoclick] active.");
        }

        private static bool Umschalt => KeyManager.instance != null && KeyManager.instance.isShiftDown();
        private static int Gebaeude => GameData.Instance?.lastGameState == null ? 0 : GameData.Instance.lastGameState.in_structure;

        private static void Geklickt(MainViewModel __instance, object parameter, System.Reflection.MethodBase __originalMethod)
        {
            if (_eigener) return;
            _ziel = null;
            // Autohandel-Knöpfe (100/101) und Sammelpunkt-Knöpfe (danach läuft eine Platzierung) nicht wiederholen
            string p = parameter as string;
            if (!Umschalt || p == "100" || p == "101" || MainControls.instance.CurrentAction != 0) return;
            _vm = __instance; _wert = parameter; _ziel = __originalMethod as System.Reflection.MethodInfo;
            _maus = Input.mousePosition; _gebaeude = Gebaeude; _rest = 200;
            _naechster = Time.unscaledTime + _start.Value / 1000f;
        }

        // Kauf/Verkauf liefert einen Meldungscode > 0, wenn er abgelehnt wurde
        private static void Ergebnis(Enums.GameActionCommand command, int __result)
        {
            if (__result > 0 && (command == Enums.GameActionCommand.BuyGoods || command == Enums.GameActionCommand.SellGoods)) _rest = 0;
        }

        // jedes Bild (Postfix auf MainControls.Update)
        internal static void Update()
        {
            if (!_an || _ziel == null) return;
            try
            {
                if (_rest <= 0 || !Umschalt || Input.GetMouseButtonDown(0) || Input.GetMouseButtonDown(1) ||
                    (Input.mousePosition - _maus).sqrMagnitude > 64f || Gebaeude != _gebaeude) { _ziel = null; return; }
                if (Time.unscaledTime < _naechster) return;
                _naechster = Time.unscaledTime + _pause.Value / 1000f;
                _rest--; Wiederholt++;
                _eigener = true;
                try { _ziel.Invoke(_vm, new[] { _wert }); }
                finally { _eigener = false; }
            }
            catch (Exception e) { _ziel = null; if (!_fehler) { _fehler = true; Plugin.Log.LogError("[o_shop_autoclick] " + e); } }
        }
    }
}

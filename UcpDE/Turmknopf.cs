// o_siege_tower_escort_order – der Spieler schickt Fußtruppen als Begleiter an einen eigenen Belagerungsturm.
// Idee wie UCP3 „Improved Siegeengines“ („Foot soldiers ride on siege towers“, Teil Befehl des Spielers), eigene Umsetzung auf Turmgeleit:
// Knopf „Turm begleiten“ in der Truppenleiste (APIShared TroopActionHud), sichtbar, wenn Fußtruppen gewählt sind und ein eigener Turm
// fährt. Klick: die gewählten Fußtruppen folgen dem nächsten eigenen Turm (höchstens [Turmgeleit] Hoechstens) und gehen nach dem
// Andocken auf die Mauer; sind welche davon schon gebunden, löst der Klick sie. Sichtbares Mitfahren gibt DE nicht her. Nur Einzelspieler.
using System;
using System.Windows.Input;
using APIShared.Presentation;
using CrusaderDE;
using HarmonyLib;
using SHCDESE.API;

namespace UcpDE
{
    internal static class Turmknopf
    {
        private static ITroopActionButtonRegistration _knopf;
        private static bool _fehler;

        internal static void Anmelden()
        {
            var def = new TroopActionButtonDefinition("siege-tower-escort", new Befehl(), Sprache.T("Escort siege tower (again: release)", "Belagerungsturm begleiten (nochmal: lösen)"), k => Truppenknopf.Wie(k.Hud, "UnitBuildTower", "T"), 20);
            if (!TroopActionHud.TryRegisterButton("xcara.ucpde", def, out _knopf, out string grund)) throw new InvalidOperationException(grund);
            new Harmony("xcara.ucpde.turmknopf").Patch(AccessTools.Method(typeof(HUD_Troops), nameof(HUD_Troops.SetuptroopActionsUI)), postfix: new HarmonyMethod(typeof(Turmknopf), nameof(Nachher)));
            Plugin.Log.LogInfo("[o_siege_tower_escort_order] button registered.");
        }

        private static void Nachher()
        {
            try
            {
                var z = GameData.Instance?.lastGameState;
                bool da = false;
                if (z?.selectedChimpTypes != null && !MainViewModel.Instance.IsMapEditorMode && !Director.instance.MultiplayerGame)
                {
                    for (int i = 0; i < z.numSelectedChimps && i < z.selectedChimpTypes.Length && !da; i++) da = Turmgeleit.Fusstruppe(z.selectedChimpTypes[i]);
                    da = da && Turmgeleit.HatTurm(GamePlayerManagerAPI.Instance.GetLocalPlayerId());
                }
                if (da) _knopf.SetTooltip(Sprache.T("Escort siege tower (again: release)", "Belagerungsturm begleiten (nochmal: lösen)"));   // language is known by now
                _knopf.SetVisible(da);
            }
            catch (Exception ex) { if (!_fehler) { _fehler = true; Plugin.Log.LogError("[o_siege_tower_escort_order] " + ex); } }
        }

        private sealed class Befehl : ICommand
        {
            public event System.EventHandler CanExecuteChanged { add { } remove { } }
            public bool CanExecute(object parameter) => true;
            public void Execute(object parameter) => Turmgeleit.SpielerBefehl = GamePlayerManagerAPI.Instance.GetLocalPlayerId();   // Turmgeleit.Takt führt aus
        }
    }
}

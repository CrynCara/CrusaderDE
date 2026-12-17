// o_tunneler_attack_button – Knopf „Angriff hier“ für eine reine Tunnelgräber-Auswahl.
// Idee wie UCP3 „Improved Tunnelers“ („Attack-here button“), eigene Umsetzung:
// Beide Knöpfe der Truppenleiste schicken GameAction Troops_AttackHere (1012). Das Spiel fragt in 0x90510 bei 0x906D3 „nur Tunnelgräber
// gewählt?“ (0x196CB0) und geht dann in den Tunnelbau statt in „Angriff hier“ – darum gibt es für sie nur „Tunnel hier“.
// Hook 0x906D3: steht im Datenblock ANGRHIER eine 1, gilt die Antwort „nein“ (einmalig). Der Knopf kommt über APIShared
// TroopActionHud in einen freien Platz der Truppenleiste und ist nur sichtbar, wenn das Spiel „Tunnel hier“ zeigt (Anzeigeart 2).
using System;
using System.Windows.Input;
using APIShared.Presentation;
using CrusaderDE;
using HarmonyLib;
using Noesis;

namespace UcpDE
{
    internal static unsafe class Tunnelknopf
    {
        internal static int Geklickt;
        private static long _zelle;
        private static ITroopActionButtonRegistration _knopf;
        private static bool _fehler;

        internal static void Starten(long zelle) => _zelle = zelle;

        // Unity-Thread (Awake)
        internal static void Anmelden()
        {
            var def = new TroopActionButtonDefinition("tunneler-attack-here", new Befehl(), Sprache.T("Attack here", "Angriff hier"), k => Truppenknopf.Wie(k.Hud, "UnitAttackHere", "A"), 10);
            if (!TroopActionHud.TryRegisterButton("xcara.ucpde", def, out _knopf, out string grund)) throw new InvalidOperationException(grund);
            new Harmony("xcara.ucpde.tunnelknopf").Patch(AccessTools.Method(typeof(HUD_Troops), nameof(HUD_Troops.SetuptroopActionsUI)), postfix: new HarmonyMethod(typeof(Tunnelknopf), nameof(Nachher)));
            Plugin.Log.LogInfo("[o_tunneler_attack_button] button registered.");
        }

        private static void Nachher()
        {
            try
            {
                var z = GameData.Instance?.lastGameState;
                bool da = _zelle != 0 && z != null && z.troops_show_attack_here_and_type == 2 && !MainViewModel.Instance.IsMapEditorMode;
                if (da)
                {
                    string text = Translate.Instance.lookUpText(Enums.eTextSections.TEXT_BUBBLE_HELP_TEXT, Enums.eTextValues.TEXT_SCN_EVENT_CONDITION32);
                    if (!string.IsNullOrEmpty(text)) _knopf.SetTooltip(text);
                }
                _knopf.SetVisible(da);
            }
            catch (Exception ex) { if (!_fehler) { _fehler = true; Plugin.Log.LogError("[o_tunneler_attack_button] " + ex); } }
        }

        private sealed class Befehl : ICommand
        {
            public event System.EventHandler CanExecuteChanged { add { } remove { } }
            public bool CanExecute(object parameter) => true;
            public void Execute(object parameter)
            {
                if (_zelle == 0) return;
                *(int*)_zelle = 1;
                try { EngineInterface.GameAction(Enums.GameActionCommand.Troops_AttackHere, 0, 0); Geklickt++; }
                finally { *(int*)_zelle = 0; }
            }
        }
    }

    // Knopf im Aussehen eines vorhandenen Knopfs der Truppenleiste
    internal static class Truppenknopf
    {
        internal static Button Wie(FrameworkElement leiste, string name, string ersatz)
        {
            var neu = new Button { Width = 36, Height = 37 };
            var vorlage = Finde(leiste.FindName(name));
            var stil = vorlage?.Style ?? leiste.TryFindResource("BTN_Image") as Style;
            object bild = vorlage != null ? PropEx.GetSprite1(vorlage) : null;
            if (bild == null || stil == null) { neu.Content = new TextBlock { Text = ersatz, FontSize = 22 }; return neu; }
            neu.Style = stil;
            PropEx.SetSprite1(neu, bild);
            PropEx.SetSprite2(neu, PropEx.GetSprite2(vorlage) ?? bild);
            PropEx.SetSprite3(neu, PropEx.GetSprite3(vorlage) ?? bild);
            PropEx.SetSprite4(neu, PropEx.GetSprite4(vorlage) ?? bild);
            return neu;
        }

        private static Button Finde(object o)
        {
            if (o is Button b) return b;
            if (o is Panel p)
                foreach (UIElement k in p.Children) { var r = Finde(k); if (r != null) return r; }
            return null;
        }
    }
}

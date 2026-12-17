// o_rally_buttons – Sammelpunkt-Knöpfe im Fenster der Rekrutierungsgebäude.
// Idee wie UCP3 „Smarter Recruits“ (Teil Sammelpunkt per Knopf; Monsterfish_), eigene Umsetzung nach
// daten\261208_RE_Rekruten_AttackMove.md (A3): Vanilla setzt einen Sammelpunkt über die Zifferntasten – KeyManager ruft
// EditorDirector.placeBuildingInteraction(eMappers 332 + Platz) auf, der nächste Kartenklick schickt Chore 0x66 (synchron, MP-sicher).
// Hier: eine Knopfreihe (APIShared BuildingPanelSections) mit einem Knopf je Einheitenbild; Klick ruft dieselbe Funktion auf.
// Platz = Bildposition: Kaserne 332–338, Söldnerposten 360–366, Beduinenlager 391–398, Ingenieursgilde 367/368,
// Tunnelgräbergilde 369, Kathedrale 370. Nur Oberfläche, kein Eingriff in die Simulation.
using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using APIShared.Presentation;
using Noesis;
using SHCDESE.Interop;
using Button = Noesis.Button;
using HorizontalAlignment = Noesis.HorizontalAlignment;
using Orientation = Noesis.Orientation;
using VerticalAlignment = Noesis.VerticalAlignment;

namespace UcpDE
{
    internal static class Sammelpunkt
    {
        internal static int Klicks, Angemeldet;

        internal static void Anmelden()
        {
            try { Kern(); } catch (Exception e) { Plugin.Log.LogError("[o_rally_buttons] not registered: " + e.Message); }
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static void Kern()
        {
            var merc = new List<eStructs> { eStructs.STRUCT_CAMPGROUND };   // Söldnerposten
            Gruppe("rally-barracks", new[] { eStructs.STRUCT_BARRACKS_WOOD, eStructs.STRUCT_BARRACKS_STONE }, 332, 7);
            if (merc.Count > 0) Gruppe("rally-mercenaries", merc.ToArray(), 360, 7);
            Gruppe("rally-bedouin", new[] { eStructs.STRUCT_BEDOUIN_STOCKADE }, 391, 8);
            Gruppe("rally-engineers", new[] { eStructs.STRUCT_ENGINEERS_GUILD }, 367, 2);
            Gruppe("rally-tunnellers", new[] { eStructs.STRUCT_TUNNELLERS_GUILD }, 369, 1);
            Gruppe("rally-cathedral", new[] { eStructs.STRUCT_CHURCH3 }, 370, 1);
            Plugin.Log.LogInfo($"[o_rally_buttons] {Angemeldet} button rows registered.");
        }

        private static void Gruppe(string id, eStructs[] typen, int basis, int anzahl)
        {
            var o = new BuildingPanelSectionOptions("xcara.ucpde", id, typen, c => Erzeugen(basis, anzahl))
            {
                ShowWhen = c => c.IsOwnedByLocalPlayer,
                Order = 10,
            };
            if (BuildingPanelSections.TryRegister(o, out _, out string grund)) Angemeldet++;
            else Plugin.Log.LogWarning($"[o_rally_buttons] {id}: {grund}");
        }

        // auch vom Abnahmetest aufgerufen (Unity-Thread)
        internal static void Setzen(int mapper)
        {
            EditorDirector.instance.placeBuildingInteraction((Enums.eMappers)mapper);
            Klicks++;
        }

        private static FrameworkElement Erzeugen(int basis, int anzahl)
        {
            var reihe = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right,
                                         VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(0f, 44f, 24f, 0f) };
            reihe.Children.Add(new TextBlock { Text = Sprache.T("Rally point:", "Sammelpunkt:"), FontSize = 12f, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0f, 0f, 4f, 0f) });
            for (int k = 0; k < anzahl; k++)
            {
                int mapper = basis + k;
                var b = new Button { Content = new TextBlock { Text = (k + 1).ToString(), FontSize = 12f }, Width = 24f, Height = 24f, Margin = new Thickness(1f, 0f, 1f, 0f) };
                b.ToolTip = Sprache.T($"Set rally point for unit icon {k + 1} (like the number key) – then click on the map; clicking the building clears it.", $"Sammelpunkt für Einheitenbild {k + 1} setzen (wie Zifferntaste) – danach auf die Karte klicken; Klick aufs Gebäude löscht ihn.");
                b.Click += (s, e) =>
                {
                    try { Setzen(mapper); }
                    catch (Exception ex) { Plugin.Log.LogError("[o_rally_buttons] " + ex.Message); }
                };
                reihe.Children.Add(b);
            }
            return reihe;
        }
    }
}

// o_recruit_stance – neu rekrutierte Truppen des Spielers bekommen eine Start-Haltung.
// Idee wie UCP3 „Smarter Recruits“ (Start-Haltung; Monsterfish_), eigene Umsetzung nur nach der Funktionsbeschreibung.
// SE-API: jede neu erscheinende Kampfeinheit des lokalen Spielers (GlobalId noch nicht gesehen; Einheiten, die beim ersten
// Durchlauf schon da sind, zählen nicht als neu) → ihr Trupp (+0x930) bekommt einmal die Haltung aus [Rekruten]
// HaltungFernkampf / HaltungNahkampf (Hold, Defensive, Aggressive; "Spiel" = unverändert). Danach bestimmt der Spieler.
// C# im Simulationstakt (APIShared), kein nativer Eingriff.
// Knopf „Start-Haltung: …“ im Fenster von Kaserne/Söldnerposten/Beduinenlager (APIShared BuildingPanelSections) wechselt
// die Haltung für alle neuen Rekruten reihum (Halten → Verteidigen → Angriff → wie eingestellt) – gilt bis zum Spielende.
// 11.12.2026: Knopf auch in der Kathedrale (gemeinsam mit der Kaserne; Mönche = Nahkämpfer) und – mit eigener Wahl – in Ingenieur- und
// Tunnelgräbergilde: Ingenieure, Leiterträger und Tunnelgräber bleiben unverändert, bis man dort eine Haltung wählt.
using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using APIShared.Presentation;
using BepInEx.Configuration;
using Noesis;
using SHCDESE.API;
using SHCDESE.Interop;
using SHCDESE.Interop.Enums;
using Button = Noesis.Button;
using HorizontalAlignment = Noesis.HorizontalAlignment;
using VerticalAlignment = Noesis.VerticalAlignment;

namespace UcpDE
{
    internal static unsafe class Rekruten
    {
        internal static int Gesetzt;

        private static readonly HashSet<int> Fernkampf = new HashSet<int> { 22, 23, 70, 72, 74, 76 };
        private static readonly HashSet<int> Nahkampf = new HashSet<int> { 24, 25, 26, 27, 28, 37, 71, 73, 75 };
        private static readonly HashSet<int> Gilde = new HashSet<int> { 5, 29, 30 };   // Tunnelgräber, Leiterträger, Ingenieur
        private static readonly HashSet<int> _gesehen = new HashSet<int>();
        private static ConfigEntry<string> _fern, _nah;
        private static ConfigEntry<bool> _loggen;
        private static byte* _b;
        private static bool _erster = true, _fehler;
        private static int _letzterTakt = int.MaxValue;

        // Knopf-Wahl: -1 = Einstellung, sonst feste Haltung für alle neuen Rekruten
        private static volatile int _knopf = -1, _knopfGilde = -1;
        internal static int Angemeldet;
        private static readonly string[] KnopfText = { "Start-Haltung: Halten", "Start-Haltung: Verteidigen", "Start-Haltung: Angriff" };
        private static readonly string[] KnopfTextEn = { "Start stance: Hold", "Start stance: Defend", "Start stance: Attack" };

        // Unity-Thread beim Plugin-Start
        internal static void KnopfAnmelden()
        {
            try { KnopfKern(); } catch (Exception e) { Plugin.Log.LogError("[o_recruit_stance] button not registered: " + e.Message); }
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static void KnopfKern()
        {
            // STRUCT_CAMPGROUND = Söldnerposten
            var typen = new List<eStructs> { eStructs.STRUCT_BARRACKS_WOOD, eStructs.STRUCT_BARRACKS_STONE, eStructs.STRUCT_CAMPGROUND, eStructs.STRUCT_BEDOUIN_STOCKADE, eStructs.STRUCT_CHURCH3 };
            Gruppe("recruit-stance", typen.ToArray(), false);
            Gruppe("recruit-stance-guild", new[] { eStructs.STRUCT_ENGINEERS_GUILD, eStructs.STRUCT_TUNNELLERS_GUILD }, true);
            Plugin.Log.LogInfo($"[o_recruit_stance] stance button registered for {typen.Count + 2} recruiting buildings.");
        }

        private static void Gruppe(string id, eStructs[] typen, bool gilde)
        {
            var o = new BuildingPanelSectionOptions("xcara.ucpde", id, typen, c => Erzeugen(gilde)) { ShowWhen = c => c.IsOwnedByLocalPlayer };
            if (!BuildingPanelSections.TryRegister(o, out _, out string grund)) throw new InvalidOperationException(grund);
            Angemeldet++;
        }

        private static string Text(int wahl, bool gilde) => wahl >= 0 ? (Sprache.Deutsch ? KnopfText[wahl] : KnopfTextEn[wahl]) : gilde ? Sprache.T("Start stance: as in the game", "Start-Haltung: wie im Spiel") : Sprache.T("Start stance: as configured", "Start-Haltung: wie eingestellt");

        private static FrameworkElement Erzeugen(bool gilde)
        {
            var text = new TextBlock { Text = Text(gilde ? _knopfGilde : _knopf, gilde), FontSize = 13f };
            var b = new Button { Content = text, HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Top,
                                 Margin = new Thickness(0f, 10f, 24f, 0f), MinWidth = 190f, Height = 30f };
            b.Click += (s, e) =>
            {
                int wahl = gilde ? _knopfGilde : _knopf;
                wahl = wahl >= 2 ? -1 : wahl + 1;
                if (gilde) _knopfGilde = wahl; else _knopf = wahl;
                text.Text = Text(wahl, gilde);
            };
            return b;
        }

        internal static void Starten(IntPtr basis, ConfigFile cfg)
        {
            _b = (byte*)basis;
            _fern = cfg.Bind("Recruits", "RangedStance", "Defensive", "Start stance of the player's new ranged units: Hold, Defensive, Aggressive or Game (unchanged).");
            _nah = cfg.Bind("Recruits", "MeleeStance", "Aggressive", "Start stance of the player's new melee units: Hold, Defensive, Aggressive or Game (unchanged).");
            _loggen = cfg.Bind("Recruits", "Log", false, "Write the stances that were set to the log (max 100 lines).");
            SimTakt.Anmelden("rekruten", Takt, "o_recruit_stance");
        }

        private static bool Haltung(string text, out TribeStance h)
        {
            h = TribeStance.Defensive;
            return !string.Equals(text?.Trim(), "Game", StringComparison.OrdinalIgnoreCase) && Enum.TryParse(text?.Trim(), true, out h);
        }

        private static void Takt(int takt)
        {
            if (takt % 10 != 5) return;
            try
            {
                if (takt < _letzterTakt) { _gesehen.Clear(); _erster = true; }   // neue Mission
                _letzterTakt = takt;
                int lokal = GamePlayerManagerAPI.Instance.GetLocalPlayerId();
                bool fernAn = Haltung(_fern.Value, out TribeStance fern), nahAn = Haltung(_nah.Value, out TribeStance nah);
                int knopf = _knopf, knopfGilde = _knopfGilde;
                if (knopf >= 0) { fernAn = nahAn = true; fern = nah = (TribeStance)knopf; }
                byte* ein = _b + 0x67E8400;
                int n = Math.Min(*(int*)ein, 0x4000);
                for (int i = 1; i < n; i++)
                {
                    byte* e = ein + (long)i * 0x490;
                    if (*(short*)(e + 0x6E4) != 2 || *(short*)(e + 0x6EE) != lokal) continue;
                    int typ = *(short*)(e + 0x6E6);
                    bool istFern = Fernkampf.Contains(typ);
                    bool istGilde = Gilde.Contains(typ);
                    if (!istFern && !istGilde && !Nahkampf.Contains(typ)) continue;
                    if ((istGilde || typ == 37) && !_erster && *(short*)(e + 0x930) <= 0) continue;   // noch ohne Trupp: später noch einmal
                    if (!_gesehen.Add(*(int*)(e + 0x6F0)) || _erster) continue;
                    if (istGilde ? knopfGilde < 0 : istFern ? !fernAn : !nahAn) continue;
                    TribeStance neu = istGilde ? (TribeStance)knopfGilde : istFern ? fern : nah;
                    int trupp = *(short*)(e + 0x930);
                    if (trupp <= 0) continue;
                    if (GameTribeManagerAPI.Instance.SetStance(trupp, neu))
                    {
                        Gesetzt++;
                        if (_loggen.Value && Gesetzt <= 100) Plugin.Log.LogInfo($"[o_recruit_stance] unit {i} (type {typ}) troop group {trupp} → {neu}");
                    }
                }
                _erster = false;
            }
            catch (Exception ex)
            {
                if (!_fehler) { _fehler = true; Plugin.Log.LogError("[o_recruit_stance] " + ex); }
            }
        }
    }
}

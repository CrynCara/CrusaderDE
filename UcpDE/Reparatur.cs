// o_repair_all_buildings – Reparatur-Knopf für alle beschädigten Gebäude des Spielers.
// Idee wie UCP3 „Smarter Buildings“ (Monsterfish_), eigene Umsetzung nur nach der Funktionsbeschreibung.
//
// Anzeige: APIShared BuildingPanelSections (keine eigene XAML-Änderung) für alle Gebäudetypen außer denen, die schon
//   Vanillas Reparatur haben (Tore 45–48, Türme 74–78, HUD_Buildings.GetBuildingShowRepair). Sichtbar, solange das Gebäude
//   dem lokalen Spieler gehört, beschädigt ist (+0x168 < +0x16A) und nicht brennt (+0x31A). Text: Kosten.
// Ausführung: Klick → Auftrag (Gebäude-Nr., GlobalId) → im Simulationstakt erneut prüfen (Besitzer = lokaler Spieler,
//   gleiche GlobalId, lebt, beschädigt), Kosten wie die Spielerreparatur 0xB6F70 (Schadensanteil der Baukosten 0x67E5B8C,
//   mindestens 1), Gold reicht → Spielfunktion 0xD5030 (Spieler, Gebäude, Holz, Stein, GlobalId) repariert und bucht Holz/Stein
//   ab (lehnt ab, wenn es fehlt), danach Gold über 0xB7D80. Nur Einzelspieler (der Auftrag geht nicht über Chores).
using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using APIShared.Presentation;
using BepInEx.Configuration;
using Noesis;
using SHCDESE.API;
using SHCDESE.Interop;
using Marshal = System.Runtime.InteropServices.Marshal;
using Button = Noesis.Button;
using HorizontalAlignment = Noesis.HorizontalAlignment;
using VerticalAlignment = Noesis.VerticalAlignment;
using TextAlignment = Noesis.TextAlignment;

namespace UcpDE
{
    internal static unsafe class Reparatur
    {
        internal static int Repariert, Abgelehnt;

        private const int GebaeudeRva = 0x64CCBB0, GebaeudeBytes = 0x32C;
        private const int BestandRva = 0x379B2A0, SpielerBytes = 0x583C, BaukostenRva = 0x67E5B8C;
        private const int Holz = 2, Stein = 4, Gold = 15;
        private static readonly HashSet<int> MitVanillaReparatur = new HashSet<int> { 45, 46, 47, 48, 74, 75, 76, 77, 78 };

        [UnmanagedFunctionPointer(CallingConvention.Cdecl)] private delegate void ReparierenFn(int spieler, int gebaeude, int holz, int stein, int uid);
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)] private delegate void AbbuchenFn(IntPtr gebaeudeBasis, int spieler, int ware, int menge, int null0);

        private static byte* _b;
        private static ReparierenFn _reparieren;
        private static AbbuchenFn _abbuchen;
        private static ConfigEntry<bool> _kostetGold, _loggen;
        private static readonly ConcurrentQueue<(int Nr, uint Gid)> _auftraege = new ConcurrentQueue<(int, uint)>();
        private static bool _fehler;

        // Unity-Thread beim Plugin-Start: Einstellungen und Knopf (APIShared verlangt den Unity-Thread)
        internal static void Anmelden(ConfigFile cfg)
        {
            _kostetGold = cfg.Bind("Repair", "CostsGold", true, "Also pay the gold share of the build cost in addition to wood and stone.");
            _loggen = cfg.Bind("Repair", "Log", false, "Write repairs to the log.");
            try { Anzeige(); } catch (Exception e) { Plugin.Log.LogError("[o_repair_all_buildings] button not registered: " + e.Message); }
        }

        // Hintergrund-Thread, sobald CrusaderDE.dll geladen ist
        internal static void Starten(IntPtr basis)
        {
            _reparieren = (ReparierenFn)Marshal.GetDelegateForFunctionPointer(new IntPtr((byte*)basis + 0xD5030), typeof(ReparierenFn));
            _abbuchen = (AbbuchenFn)Marshal.GetDelegateForFunctionPointer(new IntPtr((byte*)basis + 0xB7D80), typeof(AbbuchenFn));
            _b = (byte*)basis;
            SimTakt.Anmelden("reparatur", Takt, "o_repair_all_buildings");
        }

        // ---------------------------------------------------------------- Anzeige
        private static readonly Dictionary<int, Button> _knoepfe = new Dictionary<int, Button>();
        private static BuildingPanelContext _offen;

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static void Anzeige()
        {
            var typen = new List<eStructs>();
            foreach (eStructs t in Enum.GetValues(typeof(eStructs)))
                if ((int)t > 0 && (int)t < 200 && !MitVanillaReparatur.Contains((int)t)) typen.Add(t);
            var o = new BuildingPanelSectionOptions("xcara.ucpde", "repair-any-building", typen.ToArray(), Knopf)
            {
                ShowWhen = c => c.IsOwnedByLocalPlayer && Beschaedigt(c.BuildingId, c.GlobalId, out _, out _),
                Opened = a => Auffrischen(a),
                Updated = a => Auffrischen(a),
                Closed = a => _offen = null,
            };
            if (!BuildingPanelSections.TryRegister(o, out _, out string grund))
                throw new InvalidOperationException(grund);
            Plugin.Log.LogInfo($"[o_repair_all_buildings] repair button registered for {typen.Count} building types (APIShared BuildingPanelSections).");
        }

        // unten rechts im Panel, wie ein kleiner Vanilla-Knopf
        private static FrameworkElement Knopf(BuildingPanelSectionFactoryContext context)
        {
            var b = new Button
            {
                HorizontalAlignment = HorizontalAlignment.Right,
                VerticalAlignment = VerticalAlignment.Bottom,
                Margin = new Thickness(0f, 0f, 24f, 14f),
                MinWidth = 150f,
                Height = 34f,
                Content = new TextBlock { Text = Sprache.T("Repair", "Reparieren"), FontSize = 14f, TextAlignment = TextAlignment.Center },
            };
            b.Click += (s, e) =>
            {
                var c = _offen;
                if (c != null) _auftraege.Enqueue((c.BuildingId, c.GlobalId));
            };
            return b;
        }

        private static void Auffrischen(BuildingPanelSectionEventArgs a)
        {
            _offen = a.Context;
            if (!(a.Content is Button b) || !(b.Content is TextBlock t)) return;
            if (!Beschaedigt(a.Context.BuildingId, a.Context.GlobalId, out int typ, out int schaden)) return;
            Kosten(typ, schaden, Max(a.Context.BuildingId), out int holz, out int stein, out int gold);
            string text = Sprache.T("Repair: ", "Reparieren: ") + (holz > 0 ? holz + Sprache.T(" wood ", " Holz ") : "") + (stein > 0 ? stein + Sprache.T(" stone ", " Stein ") : "") + (gold > 0 ? gold + " Gold" : "");
            if (t.Text != text.Trim()) t.Text = text.Trim();
        }

        // ---------------------------------------------------------------- Simulation
        private static void Takt(int takt)
        {
            try
            {
                while (_auftraege.TryDequeue(out var a)) Ausfuehren(a.Nr, a.Gid);
            }
            catch (Exception e)
            {
                if (!_fehler) { _fehler = true; Plugin.Log.LogError("[o_repair_all_buildings] " + e); }
            }
        }

        /// <summary>Für Abnahme/Tests: Auftrag wie ein Klick einreihen.</summary>
        internal static void Einreihen(int nr, uint gid) => _auftraege.Enqueue((nr, gid));

        private static void Ausfuehren(int nr, uint gid)
        {
            if (!Beschaedigt(nr, gid, out int typ, out int schaden)) return;
            int spieler = *(short*)(Gebaeude(nr) + 0x132);
            int lokal = GamePlayerManagerAPI.Instance.GetLocalPlayerId();
            if (spieler != lokal || MitVanillaReparatur.Contains(typ)) return;
            int max = Max(nr);
            Kosten(typ, schaden, max, out int holz, out int stein, out int gold);
            int* bestand = (int*)(_b + BestandRva + (long)spieler * SpielerBytes);
            if (bestand[Gold] < gold || bestand[Holz] < holz || bestand[Stein] < stein)
            {
                Abgelehnt++;
                if (_loggen.Value) Plugin.Log.LogInfo($"[o_repair_all_buildings] building {nr}: not enough resources (needs wood {holz}, stone {stein}, gold {gold})");
                return;
            }
            _reparieren(spieler, nr, holz, stein, (int)gid);
            if (*(short*)(Gebaeude(nr) + 0x168) != max) { Abgelehnt++; return; }   // vom Spiel abgelehnt
            if (gold > 0) _abbuchen(new IntPtr(_b + GebaeudeRva), spieler, Gold, gold, 0);
            Repariert++;
            if (_loggen.Value) Plugin.Log.LogInfo($"[o_repair_all_buildings] building {nr} (type {typ}) repaired – wood {holz}, stone {stein}, gold {gold}");
        }

        // ---------------------------------------------------------------- Hilfen
        private static byte* Gebaeude(int nr) => _b + GebaeudeRva + (long)nr * GebaeudeBytes;
        private static int Max(int nr) => *(short*)(Gebaeude(nr) + 0x16A);

        private static bool Beschaedigt(int nr, uint gid, out int typ, out int schaden)
        {
            typ = schaden = 0;
            if (_b == null || nr <= 0 || nr >= *(int*)(_b + GebaeudeRva + 0x50)) return false;
            byte* g = Gebaeude(nr);
            if (*(short*)(g + 0x12C) != 2 || (uint)*(int*)(g + 0x134) != gid || *(short*)(g + 0x31A) != 0) return false;
            int hp = *(short*)(g + 0x168), max = *(short*)(g + 0x16A);
            typ = *(short*)(g + 0x12E);
            schaden = max - hp;
            return max > 0 && schaden > 0;
        }

        // wie die Spielerreparatur 0xB6F70: Schadensanteil der Baukosten (Holz, Stein, Gold), mindestens 1
        private static void Kosten(int typ, int schaden, int max, out int holz, out int stein, out int gold)
        {
            int* preis = (int*)(_b + BaukostenRva + typ * 20);
            holz = Anteil(preis[0], schaden, max);
            stein = Anteil(preis[1], schaden, max);
            gold = _kostetGold.Value ? Anteil(preis[4], schaden, max) : 0;
        }

        private static int Anteil(int baukosten, int schaden, int max) =>
            baukosten <= 0 || max <= 0 ? 0 : Math.Max(1, schaden * baukosten / max);
    }
}

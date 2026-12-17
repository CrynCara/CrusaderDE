// o_trail_missions – Startwerte und Missionsnamen für eigene Kreuzzüge (DE „Trail Maker“).
// Idee wie UCP3 „Custom Skirmish Trails“ (gynt, Monsterfish, Heroesflorian, Krarilotus; nur README/docs gelesen), eigene Umsetzung.
// Der Trail Maker kann Karte, Gegner, Burgen, Teams, Farben, Regeln und Verbote je Mission schon selbst. Es fehlen eigene
// Missionsnamen sowie Gold, Waren und Truppen je Spieler. Die stehen in <Kreuzzugordner>\ucpde_missionen.txt
// (…\CustomTrails\<Name>\), eine Zeile je Eintrag:
//   Mission=3; Titel=Der Pass
//   Mission=3; Spieler=1; Gold=4000; holz=50; brot=30; bogen=10
// Mission ab 1 (0 = alle), Spieler = 1–8 (fehlt = der Mensch; 0 = alle KI). Gold = gesamtes Startgold, Waren/Truppen = zusätzlich.
// Waren-/Truppennamen wie bei [Startressourcen].
// Harmony-Postfix auf FRONT_Multiplayer.StartCustomTrailMission (auch Neustart, nie beim Laden eines Spielstands) merkt die Mission
// vor, der erste Simulationstakt setzt die Werte: noch auszuzahlendes Startgold PB +0x4A8 (Auszahlung am Bergfried 0xA506B),
// Waren über 0xB58B0 (wie Startressourcen), Truppen über SE CreateUnitWorld.
using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.InteropServices;
using CrusaderDE;
using HarmonyLib;
using SHCDESE.API;

namespace UcpDE
{
    internal static unsafe class Kreuzzug
    {
        internal static int Gesetzt;
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)] private delegate long AddFn(IntPtr buildings, int player, int good, int amount);
        private static AddFn _add;
        private static byte* _b;
        private static bool _fehler;
        private static volatile string[] _offen;
        private static int _offenMission;
        private const int MaxTruppen = 200;

        // Awake (Unity-Thread)
        internal static void Vorbereiten()
        {
            var h = new Harmony("xcara.ucpde.kreuzzug");
            h.Patch(AccessTools.Method(typeof(FRONT_Multiplayer), "StartCustomTrailMission"), postfix: new HarmonyMethod(typeof(Kreuzzug), nameof(NachStart)));
            h.Patch(AccessTools.Method(typeof(FrontendMenus), "UpdateTrailCampaignSelectedButton"), postfix: new HarmonyMethod(typeof(Kreuzzug), nameof(NachAuswahl)));
        }

        internal static void Starten(IntPtr basis)
        {
            _b = (byte*)basis;
            _add = (AddFn)Marshal.GetDelegateForFunctionPointer(new IntPtr(_b + 0xB58B0), typeof(AddFn));
            KiBurgring.Starten(basis);
            SimTakt.Anmelden("kreuzzug", Takt, "o_trail_missions");
        }

        private static string[] Datei(string kreuzzug)
        {
            foreach (var t in MapFileManager.Instance.GetCustomTrails())
            {
                if (t.Name != kreuzzug) continue;
                string p = Namen.Datei(t.FullPath, "ucpde_missions.txt", "ucpde_missionen.txt");
                return File.Exists(p) ? File.ReadAllLines(p) : null;
            }
            return null;
        }

        // only the two field names; goods and troops have their own English names
        private static string Feld(string f) => f.Equals("Player", StringComparison.OrdinalIgnoreCase) ? "Spieler" : f.Equals("Title", StringComparison.OrdinalIgnoreCase) ? "Titel" : f;

        private static Dictionary<string, string> Zerlegen(string zeile)
        {
            var d = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            string z = (zeile ?? "").Trim();
            if (z.Length == 0 || z[0] == '#') return d;
            foreach (string teil in z.Split(';'))
            {
                int i = teil.IndexOf('=');
                if (i > 0) d[Feld(teil.Substring(0, i).Trim())] = teil.Substring(i + 1).Trim();
            }
            return d;
        }

        private static bool Fuer(Dictionary<string, string> d, int mission) =>
            d.TryGetValue("Mission", out string m) && int.TryParse(m, out int n) && (n == 0 || n == mission);

        private static void NachStart(HUD_IngameMenu.RestartSkirmishMapInfo restartInfo)
        {
            try
            {
                _offen = null;
                if (restartInfo == null || !restartInfo.customTrail) return;
                var zeilen = Datei(restartInfo.customTrailName);
                if (zeilen != null) Vormerken(zeilen, restartInfo.customTrailLevel);
            }
            catch (Exception e) { Fehler(e); }
        }

        private static void NachAuswahl(int buttonID)
        {
            try
            {
                if (FrontendMenus.CurrentSelectedTrail < 90 || FrontendMenus.CurrentSelectedTrail > 92) return;
                var zeilen = Datei(MainViewModel.Instance.FrontEndMenu.CustomTrailName);
                if (zeilen == null) return;
                foreach (string z in zeilen)
                {
                    var d = Zerlegen(z);
                    if (Fuer(d, buttonID) && d.TryGetValue("Titel", out string titel) && titel.Length > 0)
                        MainViewModel.Instance.TrailMissionTitle = buttonID + ". " + titel;
                }
            }
            catch (Exception e) { Fehler(e); }
        }

        // auch vom Abnahmetest aufgerufen
        internal static void Vormerken(string[] zeilen, int mission)
        {
            _offenMission = mission;
            _offen = zeilen;
        }

        private static void Takt(int takt)
        {
            var zeilen = _offen;
            if (zeilen == null) return;
            _offen = null;
            try
            {
                int lokal = GamePlayerManagerAPI.Instance.GetLocalPlayerId();
                foreach (string z in zeilen)
                {
                    var d = Zerlegen(z);
                    if (!Fuer(d, _offenMission)) continue;
                    int wer = lokal;
                    if (d.TryGetValue("Spieler", out string s) && !int.TryParse(s, out wer)) { Plugin.Log.LogWarning("[o_trail_missions] player not understood: " + z); continue; }
                    for (int p = 1; p <= 8; p++)
                        if (wer == 0 ? KiBurgring.IstKi(p) : p == wer) Setzen(p, d);
                }
            }
            catch (Exception e) { Fehler(e); }
        }

        private static void Setzen(int p, Dictionary<string, string> d)
        {
            foreach (var kv in d)
            {
                if (kv.Key.Equals("Mission", StringComparison.OrdinalIgnoreCase) || kv.Key.Equals("Spieler", StringComparison.OrdinalIgnoreCase) || kv.Key.Equals("Titel", StringComparison.OrdinalIgnoreCase)) continue;
                if (!int.TryParse(kv.Value, out int n) || n < 0) { Plugin.Log.LogWarning($"[o_trail_missions] \"{kv.Key}={kv.Value}\" not understood."); continue; }
                string was;
                if (kv.Key.Equals("Gold", StringComparison.OrdinalIgnoreCase)) was = Gold(p, Math.Min(n, 1000000));
                else if (Startressourcen.Waren.TryGetValue(kv.Key, out int ware)) { if (n > 0) _add(new IntPtr(_b + 0x64CCBB0), p, ware, n); was = "+" + n; }
                else if (Startressourcen.Einheiten.TryGetValue(kv.Key, out int typ)) was = Truppen(p, typ, Math.Min(n, MaxTruppen));
                else { Plugin.Log.LogWarning($"[o_trail_missions] unknown: {kv.Key}"); continue; }
                Gesetzt++;
                Plugin.Log.LogInfo($"[o_trail_missions] mission {_offenMission}, player {p}, {kv.Key}: {was}");
            }
        }

        // gesamtes Startgold = schon in der Kasse (+0x50C) + noch auszuzahlen (+0x4A8)
        private static string Gold(int p, int soll)
        {
            byte* pb = _b + 0x379ADD0 + (long)p * 0x583C;
            int kasse = *(int*)(pb + 0x50C), offen = *(int*)(pb + 0x4A8);
            if (kasse > soll) *(int*)(pb + 0x50C) = soll;
            *(int*)(pb + 0x4A8) = Math.Max(0, soll - kasse);
            return $"treasury {kasse} + pending {offen} -> total {soll}";
        }

        private static string Truppen(int p, int typ, int zahl)
        {
            byte* gb = _b + 0x64CCBB0;
            int n = Math.Min(*(int*)(gb + 0x50), 20000);
            for (int i = 1; i < n; i++)
            {
                byte* g = gb + (long)i * 0x32C;
                int t = *(short*)(g + 0x12E);
                if (*(short*)(g + 0x12C) != 2 || *(short*)(g + 0x132) != p || t < 40 || t > 44) continue;
                int kx = *(short*)(g + 0x15A), ky = *(short*)(g + 0x15C);
                for (int k = 0; k < zahl; k++)
                    GameUnitManagerAPI.Instance.CreateUnitWorld(p, p, (kx + k % 7 - 3) * 8 + 4, (ky + 2 + k / 7) * 8 + 4, 0, (SHCDESE.Interop.eChimps)typ);
                return "+" + zahl;
            }
            return "no keep, nothing created";
        }

        private static void Fehler(Exception e)
        {
            if (!_fehler) { _fehler = true; Plugin.Log.LogError("[o_trail_missions] " + e); }
        }
    }
}

// o_oil_amount / o_oil_building_damage – Ölmenge einstellbar, Öl beschädigt Gebäude.
// Idee wie UCP3 „Improved Siegeengines“ (Teile Ölmenge/Fläche, Ölschaden an Gebäuden; Monsterfish_), eigene Umsetzung nach
// daten\261209_RE_Oel_Turmtruppen.md:
// o_oil_amount: der Öltopf-Aufprall 0x99240 gießt das Öl über 0x9DCF0 mit fester Stärke 5 aus (0x993A3 mov [rsp+0x20],5);
//   brennendes Öl breitet sich mit Stärke −1 je Schritt aus (Raute: 5 → 41 Felder, 4 → 25, 3 → 13, 2 → 5). Hook 0x993A3 nimmt
//   die Stärke aus Datenblock OELST ([Oel] Staerke, 2–5; 0 = 5).
// o_oil_building_damage: das Spiel zündet getroffene Gebäude nur an (0xC4D30), zieht aber keine Lebenspunkte ab. Hooks an beiden
//   Aufrufen im Ölweg (0x9C2BC Ausbreitung, 0x9DDF6 Aufprall) rufen nach dem Anzünden C# Vormerken(Gebäude, Spieler, Kachel),
//   falls es brennt. Im nächsten Simulationstakt verliert das Gebäude je getroffener Kachel MaxHP·[Oel] SchadenProzent/100 ÷
//   Kachelzahl, je Gebäude höchstens SchadenProzent der MaxHP in [Oel] Fenster Takten, nie unter 1 HP (den Rest erledigt der
//   Brand). Mauern/Tore/Türme/Bergfried zündet das Spiel nicht an – die bleiben unberührt.
using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using BepInEx.Configuration;

namespace UcpDE
{
    internal static unsafe class OelSchaden
    {
        internal static int Treffer, Schaeden, SchadenSumme;
        private const long GEB = 0x64CCBB0, BIDS = 0x4B6AA50, ROWS = 0x402FF2C;
        private const int BS = 0x32C;
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)] private delegate void VormerkFn(int geb, int spieler, int kachel);
        private static VormerkFn _fn;
        private static byte* _b;
        private static ConfigEntry<int> _staerke, _prozent, _fenster;
        private static ConfigEntry<bool> _log;
        private static readonly List<int> _offen = new List<int>();                      // getroffene Gebäude (je Kachel ein Eintrag)
        private static readonly Dictionary<int, (int seit, int summe)> _konto = new Dictionary<int, (int, int)>();
        private static bool _fehler, _takt;
        private static int _zeilen, _letzterTakt = int.MaxValue;

        internal static void StartenMenge(IntPtr basis, long staerkeZelle, ConfigFile cfg)
        {
            _staerke = cfg.Bind("Oil", "Strength", 4, new ConfigDescription("o_oil_amount: strength of the poured oil (vanilla 5 = 41 tiles; 4 = 25, 3 = 13, 2 = 5).", new AcceptableValueRange<int>(2, 5)));
            *(int*)staerkeZelle = _staerke.Value;
            Plugin.Log.LogInfo($"[o_oil_amount] oil strength {_staerke.Value}.");
        }

        internal static void StartenSchaden(IntPtr basis, long fnZelle, ConfigFile cfg)
        {
            _b = (byte*)basis;
            _prozent = cfg.Bind("Oil", "DamagePercent", 33, new ConfigDescription("o_oil_building_damage: a building set on fire by oil loses at most this percent of its hit points per window.", new AcceptableValueRange<int>(1, 100)));
            _fenster = cfg.Bind("Oil", "Window", 300, new ConfigDescription("o_oil_building_damage: time window in simulation ticks for the per-building cap.", new AcceptableValueRange<int>(20, 5000)));
            _log = cfg.Bind("Oil", "Log", false, "o_oil_building_damage: log damage (max 200 lines).");
            _fn = Vormerken;
            *(long*)fnZelle = Marshal.GetFunctionPointerForDelegate(_fn).ToInt64();
            if (!_takt) { _takt = true; SimTakt.Anmelden("oelschaden", Takt, "o_oil_building_damage"); }
        }

        // Höhle (Geschosstakt): nur merken, Schaden erst im Simulationstakt
        private static void Vormerken(int geb, int spieler, int kachel)
        {
            if (geb <= 0 || geb >= 20000) return;
            lock (_offen) _offen.Add(geb);
            Treffer++;
        }

        private static void Takt(int takt)
        {
            try
            {
                if (takt < _letzterTakt) { lock (_offen) _offen.Clear(); _konto.Clear(); }
                _letzterTakt = takt;
                int[] liste;
                lock (_offen) { if (_offen.Count == 0) return; liste = _offen.ToArray(); _offen.Clear(); }
                foreach (int geb in liste)
                {
                    byte* g = _b + GEB + (long)geb * BS;
                    if (*(short*)(g + 0x12C) != 2) continue;
                    int max = *(short*)(g + 0x16A), hp = *(short*)(g + 0x168);
                    if (max <= 0 || hp <= 1) continue;
                    int grenze = Math.Max(1, max * _prozent.Value / 100);
                    if (!_konto.TryGetValue(geb, out var k) || takt - k.seit > _fenster.Value) k = (takt, 0);
                    if (k.summe >= grenze) { _konto[geb] = k; continue; }
                    int schaden = Math.Max(1, grenze / Math.Max(1, Kacheln(geb, g)));
                    schaden = Math.Min(schaden, Math.Min(grenze - k.summe, hp - 1));
                    if (schaden <= 0) continue;
                    *(short*)(g + 0x168) = (short)(hp - schaden);
                    _konto[geb] = (k.seit, k.summe + schaden);
                    Schaeden++; SchadenSumme += schaden;
                    if (_log.Value && _zeilen++ < 200) Plugin.Log.LogInfo($"[o_oil_building_damage] building {geb} type {*(short*)(g + 0x12E)}: {hp} -> {hp - schaden} (max {max})");
                }
            }
            catch (Exception ex) { if (!_fehler) { _fehler = true; Plugin.Log.LogError("[o_oil_building_damage] " + ex); } }
        }

        private static int Kacheln(int geb, byte* g)
        {
            int x0 = *(short*)(g + 0x14A), y0 = *(short*)(g + 0x14C), n = 0;
            for (int y = Math.Max(0, y0 - 4); y <= Math.Min(799, y0 + 8); y++)
            {
                int row = *(int*)(_b + ROWS + y * 12);
                for (int x = Math.Max(0, x0 - 4); x <= Math.Min(799, x0 + 8); x++)
                    if (*(short*)(_b + BIDS + (long)(row + x) * 2) == geb) n++;
            }
            return n;
        }
    }
}

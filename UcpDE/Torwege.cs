// Nachbau von UCP3 „Gatehouse Fixes“ (Monsterfish/Krarilotus), eigene Umsetzung nach Beschreibung und Optionsliste:
//   o_gatehouse_enemy_routes   – Wege führen nicht durch offene feindliche Tore. Das Wegnetz 0xE2610 zählt feindliche Tore schon als zu, die
//                                Kachelsuche in 0xF4930 (einziger Wegbauer, Aufrufe 0x18E455 und 0x196679) kennt aber keinen Besitzer. Nur für
//                                die Dauer dieses Aufrufs werden die Richtungsbits 0x51890D0 der Durchfahrt so gesetzt wie bei geschlossenem
//                                Tor (0xD8CE0) und danach wiederhergestellt. Eroberte Tore (+0x322) und Wege, die im Torhaus beginnen: Vanilla.
//   o_gatehouse_reachable_only – Tore schließen nur für Feinde, deren Weggebiet eine Tür oder das Dach des Torhauses erreicht
//                                (SE OnGatehouseQuery, ShouldClose = false). Tore mit Zugbrücke bleiben Vanilla, Assassinen zählen immer.
//   o_gatehouse_centred        – Schließabstand ab Tormitte (APIShared TryGetGatehouseDistanceOrigin, kein eigener Eingriff).
using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using APIShared;
using R3;
using SHCDESE.EventAPI;
using SHCDESE.EventAPI.Buildings;

namespace UcpDE
{
    internal static unsafe class Torwege
    {
        internal static int Gesperrt, OhneWeg, Offengelassen;          // Wege mit gesperrtem Feindtor, davon ohne Ergebnis; übergangene Feinde
        internal static bool WegeAn, ErreichbarAn, MitteAn;            // WegeAn/ErreichbarAn schaltet auch die Abnahme um

        // ---------------------------------------------------------------- Wege um feindliche Tore
        private const long PF = 0x60AD660, BITS = 0x51890D0;
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)] private delegate int WegFn(IntPtr pf, int spieler, int profil);
        private static WegFn _original, _rueckruf;
        private static bool _fehlerWeg, _fehlerTor;
        private static readonly int[] _kachel = new int[256];
        private static readonly byte[] _bit = new byte[256];

        internal static void WegeStarten(IntPtr basis, long fnZelle)
        {
            KiBurgring.B = (byte*)basis;
            _original = (WegFn)Marshal.GetDelegateForFunctionPointer(new IntPtr(KiBurgring.B + 0xF4930), typeof(WegFn));
            _rueckruf = Weg;
            WegeAn = true;
            *(long*)fnZelle = Marshal.GetFunctionPointerForDelegate(_rueckruf).ToInt64();
            Plugin.Log.LogInfo("[o_gatehouse_enemy_routes] active.");
        }

        private static int Weg(IntPtr pf, int spieler, int profil)
        {
            int n = 0;
            if (WegeAn && spieler >= 1 && spieler <= 8)
                try { n = Sperren(spieler); }
                catch (Exception e) { if (!_fehlerWeg) { _fehlerWeg = true; Plugin.Log.LogError("[o_gatehouse_enemy_routes] " + e); } }
            if (n == 0) return _original(pf, spieler, profil);
            int weg = _original(pf, spieler, profil);
            for (int i = 0; i < n; i++) KiBurgring.B[BITS + _kachel[i]] |= _bit[i];
            Gesperrt++;
            if (weg <= 0) OhneWeg++;
            return weg;
        }

        // Datensätze wie 0xE26D0: +0x2024 = 1 benutzt, +0x2028 ≠ 1, +0x203C offen, +0x2030 Gebäude
        private static int Sperren(int spieler)
        {
            byte* b = KiBurgring.B;
            int anzahl = Math.Min(*(int*)(b + PF), 512), n = 0;
            int sx = *(int*)(b + PF + 8), sy = *(int*)(b + PF + 0xC);
            for (int i = 1; i < anzahl; i++)
            {
                byte* r = b + PF + i * 0x204L;
                if (*(int*)(r + 0x2024) != 1 || *(int*)(r + 0x203C) == 0 || *(int*)(r + 0x2028) == 1) continue;
                int nr = *(int*)(r + 0x2030);
                if (nr <= 0 || nr >= *(int*)(b + KiBurgring.GEB + 0x50)) continue;
                byte* g = b + KiBurgring.GEB + nr * 0x32CL;
                int typ = *(short*)(g + 0x12E);
                if (typ < 45 || typ > 47 || *(short*)(g + 0x12C) != 2 || *(short*)(g + 0x322) != 0 || !KiBurgring.IstFeind(spieler, *(short*)(g + 0x132))) continue;
                int x = *(short*)(g + 0x14A), y = *(short*)(g + 0x14C), w = *(int*)(g + 0x154);
                if (w < 3 || w > 13 || x < 1 || y < 1 || x + w > 799 || y + w > 799) continue;
                if (sx >= x && sx < x + w && sy >= y && sy < y + w) continue;   // steht schon im Torhaus: hinaus lassen
                if (n + 4 > _kachel.Length) break;
                if (*(short*)(g + 0x15E) == 0x50)
                {
                    int my = y + w / 2;
                    Loeschen(x - 1, my, 0x04, ref n); Loeschen(x, my, 0x40, ref n);
                    Loeschen(x + w, my, 0x40, ref n); Loeschen(x + w - 1, my, 0x04, ref n);
                }
                else
                {
                    int mx = x + w / 2;
                    Loeschen(mx, y - 1, 0x10, ref n); Loeschen(mx, y, 0x01, ref n);
                    Loeschen(mx, y + w, 0x01, ref n); Loeschen(mx, y + w - 1, 0x10, ref n);
                }
            }
            return n;
        }

        private static void Loeschen(int x, int y, byte bit, ref int n)
        {
            int t = KiBurgring.Kachel(x, y);
            if (t <= 0 || (KiBurgring.B[BITS + t] & bit) == 0) return;
            KiBurgring.B[BITS + t] &= (byte)~bit;
            _kachel[n] = t; _bit[n++] = bit;
        }

        // ---------------------------------------------------------------- Schließen nur für Feinde, die das Tor erreichen
        private static NavFn _nav;
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)] private delegate int NavFn(IntPtr pf, int spieler, int von, int nach, int art);
        private static readonly Dictionary<long, bool> _merken = new Dictionary<long, bool>();   // nur innerhalb eines Spieltakts gültig
        private static int _merkTakt = -1;
        private static bool _angemeldet;

        internal static void ErreichbarStarten(IntPtr basis)
        {
            KiBurgring.B = (byte*)basis;
            _nav = (NavFn)Marshal.GetDelegateForFunctionPointer(new IntPtr(KiBurgring.B + 0xE2610), typeof(NavFn));
            ErreichbarAn = true;
            if (_angemeldet) return;
            _angemeldet = true;
            Abonnieren();
            Plugin.Log.LogInfo("[o_gatehouse_reachable_only] active.");
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static void Abonnieren() => BuildingR3EventHooks.OnGatehouseQuery.Observable.Subscribe(Torabfrage);

        private static void Torabfrage(GatehouseQueryEventArgs e)
        {
            try
            {
                if (!ErreichbarAn || e.Phase != EventHookPhase.Pre || e.ShouldClose == false) return;
                int u = e.UnitId, tor = e.BuildingId;
                if (u <= 0 || u >= KiBurgring.EinheitenZahl || tor <= 0 || tor >= *(int*)(KiBurgring.B + KiBurgring.GEB + 0x50)) return;
                byte* ein = KiBurgring.Einheit(u);
                if (*(short*)(ein + 0x6E4) != 2 || *(short*)(ein + 0x6E6) == 73) return;   // 73 = Assassine, klettert
                int x = *(short*)(ein + 0x71C), y = *(short*)(ein + 0x71E), k = KiBurgring.Kachel(x, y);
                int gebiet = k == 0 ? 0 : *(short*)(KiBurgring.B + 0x50EC690 + k * 2L);
                if (gebiet <= 0) return;                                                    // Lage unbekannt: wie Vanilla
                if (Unerreichbar(tor, *(short*)(ein + 0x6EE), gebiet, *(short*)(ein + 0x9B8))) { e.ShouldClose = false; Offengelassen++; }
            }
            catch (Exception ex) { if (!_fehlerTor) { _fehlerTor = true; Plugin.Log.LogError("[o_gatehouse_reachable_only] " + ex); } }
        }

        private static bool Unerreichbar(int tor, int spieler, int gebiet, int art)
        {
            int takt = *(int*)(KiBurgring.B + 0x3A0FA28);
            if (takt != _merkTakt) { _merken.Clear(); _merkTakt = takt; }
            long key = ((long)tor << 40) | ((long)(spieler & 0xFF) << 32) | ((long)(art & 0xFFFF) << 16) | (uint)(gebiet & 0xFFFF);
            if (_merken.TryGetValue(key, out bool weg)) return weg;
            weg = false;
            byte* g = KiBurgring.B + KiBurgring.GEB + tor * 0x32CL;
            int typ = *(short*)(g + 0x12E), id = *(short*)(g + 0x32E);
            if (typ >= 45 && typ <= 47 && id > 0)
            {
                byte* r = KiBurgring.B + PF + id * 0x204L;
                int a = *(int*)(r + 0x2058), c = *(int*)(r + 0x205C), dach = *(int*)(r + 0x220C);
                if (a > 0 || c > 0)
                    weg = !Verbunden(spieler, gebiet, a, art) && !Verbunden(spieler, gebiet, c, art) && !Verbunden(spieler, gebiet, dach, art) && !HatZugbruecke(g);
            }
            _merken[key] = weg;
            return weg;
        }

        private static bool Verbunden(int spieler, int von, int nach, int art) =>
            nach > 0 && (von == nach || _nav(new IntPtr(KiBurgring.B + PF), spieler, von, nach, art) != 0);

        // Mit Zugbrücke (Typ 49) hängt die Erreichbarkeit selbst vom Tor ab – das Tor würde ständig auf- und zugehen.
        private static bool HatZugbruecke(byte* tor)
        {
            byte* bs = KiBurgring.B + KiBurgring.GEB;
            int n = Math.Min(*(int*)(bs + 0x50), 20000), x = *(short*)(tor + 0x14A), y = *(short*)(tor + 0x14C);
            for (int i = 1; i < n; i++)
            {
                byte* g = bs + i * 0x32CL;
                if (*(short*)(g + 0x12E) == 49 && *(short*)(g + 0x12C) == 2 && *(short*)(g + 0x132) == *(short*)(tor + 0x132) &&
                    Math.Abs(*(short*)(g + 0x14A) - x) <= 12 && Math.Abs(*(short*)(g + 0x14C) - y) <= 12) return true;
            }
            return false;
        }

        // ---------------------------------------------------------------- Schließabstand ab Tormitte (Unity-Thread, Awake)
        internal static void MitteStarten()
        {
            try { MitteKern(); }
            catch (Exception e) { Plugin.Log.LogError("[o_gatehouse_centred] APIShared not usable: " + e.Message); }
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static void MitteKern()
        {
            var unity = System.Threading.SynchronizationContext.Current;
            ApiShared.ForMod("xcara.ucpde").WhenReady(api =>
            {
                if (unity == null) MitteSetzen(api); else unity.Post(_ => MitteSetzen(api), null);
            });
        }

        private static void MitteSetzen(ModApiClient api)
        {
            try
            {
                if (api.TryGetGatehouseDistanceOrigin(out var h, out var d) && h.TryApply(GatehouseDistanceOrigin.BuildingBoundsCenter, out d))
                { MitteAn = true; Plugin.Log.LogInfo("[o_gatehouse_centred] closing distance is measured from the gate centre."); }
                else Plugin.Log.LogWarning($"[o_gatehouse_centred] not set ({d?.State}): {d?.Reason}");
            }
            catch (Exception e) { Plugin.Log.LogError("[o_gatehouse_centred] " + e); }
        }
    }
}

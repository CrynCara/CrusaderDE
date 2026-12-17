// o_ally_deliveries – wiederkehrende Warenlieferungen an Verbündete.
// Idee wie UCP3 „Ally Deliveries“ (Krarilotus), eigene Umsetzung nur nach der Funktionsbeschreibung, ganz über APIShared:
//   - AllyGoodsPanelExtensions: Knopf „Wiederholen: nie / monatlich / vierteljährlich / jährlich“ unten im Senden-Dialog.
//   - AllyTransferEvents (Post): schickt der lokale Spieler eine Lieferung ab, während „Wiederholen“ gewählt ist, wird sie als
//     Regel (Empfänger, Ware, Menge, Abstand in Monaten) gemerkt; mit „nie“ endet eine bestehende Regel für Empfänger+Ware.
//   - Simulationstakt: fällige Regeln über AllyTransfers.TryExecute (gleiche Prüfungen wie das Spiel: Bündnis, Bestand, Platz).
//   - [Verbuendete] Liefersteuer (0–100 %): jede Wiederholung verliert diesen Anteil, aufgerundet; die erste Lieferung nie.
// Nur Einzelspieler. Die Regeln stehen im Spielstand (Spielstand.cs, Eintrag „regeln“); in einer neuen Mission ist die Liste leer.
using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using APIShared.Economy;
using APIShared.Presentation;
using BepInEx.Configuration;
using Noesis;
using SHCDESE.API;
using SHCDESE.Interop;
using Button = Noesis.Button;
using HorizontalAlignment = Noesis.HorizontalAlignment;

namespace UcpDE
{
    internal static class Verbuendete
    {
        internal static int Erfasst, Geliefert, Fehlgeschlagen;

        private sealed class Regel { public int Sender, Empfaenger, Monate, Faellig; public eGoods Ware; public int Menge; }
        private static readonly List<Regel> _regeln = new List<Regel>();
        private static readonly int[] Stufen = { 0, 1, 3, 12 };
        private static readonly string[] Namen = { "Wiederholen: nie", "Wiederholen: monatlich", "Wiederholen: vierteljährlich", "Wiederholen: jährlich" };
        private static readonly string[] NamenEn = { "Repeat: never", "Repeat: monthly", "Repeat: quarterly", "Repeat: yearly" };
        private static string Name(int s) => Sprache.Deutsch ? Namen[s] : NamenEn[s];
        private static volatile int _stufe;
        private static bool _eigene, _fehler;
        private static ConfigEntry<int> _steuer;
        private static ConfigEntry<bool> _loggen;
        private static int _letzterTakt = int.MaxValue;

        // Unity-Thread beim Plugin-Start
        internal static void Anmelden(ConfigFile cfg)
        {
            _steuer = cfg.Bind("AllyDeliveries", "DeliveryTax", 0, "Percentage that each repetition loses (rounded up). The first delivery is tax-free.");
            _loggen = cfg.Bind("AllyDeliveries", "Log", false, "Write recorded and executed deliveries to the log.");
            Spielstand.Anmelden("o_ally_deliveries", "xcara.ucpde.lieferungen", false, new[] { "regeln" }, Sichern, Laden);
            try { Knopf(); } catch (Exception e) { Plugin.Log.LogError("[o_ally_deliveries] button not registered: " + e.Message); }
        }

        // nach dem Laden von CrusaderDE.dll
        internal static void Starten()
        {
            try { Beobachter(); } catch (Exception e) { Plugin.Log.LogError("[o_ally_deliveries] observer not registered: " + e.Message); return; }
            SimTakt.Anmelden("verbuendete", Takt, "o_ally_deliveries");
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static void Knopf()
        {
            if (!AllyGoodsPanelExtensions.TryRegisterSection("xcara.ucpde", "ally-repeat", Erzeugen, AllyGoodsSectionPlacement.GoodsDialogBottom, out _, out string grund))
                throw new InvalidOperationException(grund);
            Plugin.Log.LogInfo("[o_ally_deliveries] repeat button registered in the send dialog (APIShared AllyGoodsPanelExtensions).");
        }

        private static FrameworkElement Erzeugen(AllyGoodsSectionContext context)
        {
            var text = new TextBlock { Text = Name(_stufe), FontSize = 14f };
            var b = new Button { Content = text, HorizontalAlignment = HorizontalAlignment.Center, MinWidth = 220f, Height = 30f, Margin = new Thickness(0f, 4f, 0f, 4f) };
            b.Click += (s, e) => { _stufe = (_stufe + 1) % Stufen.Length; text.Text = Name(_stufe); };
            return b;
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static void Beobachter()
        {
            if (!AllyTransferEvents.TryRegister("xcara.ucpde", "ally-repeat-capture", null, Nachher, out string grund))
                throw new InvalidOperationException(grund);
        }

        // Vanilla-Lieferung (oder unsere eigene) ist durch
        private static void Nachher(AllyTransferPostEventArgs a)
        {
            try
            {
                if (_eigene) return;
                var r = a.Result;
                int? menge = r.TransferredAmount;
                if (menge == null || menge <= 0) return;
                int lokal = GamePlayerManagerAPI.Instance.GetLocalPlayerId();
                if (r.SenderPlayerId != lokal) return;
                int stufe = _stufe;
                lock (_regeln)
                {
                    _regeln.RemoveAll(x => x.Sender == lokal && x.Empfaenger == r.RecipientPlayerId && x.Ware == r.Good);
                    if (Stufen[stufe] == 0) return;
                    _regeln.Add(new Regel { Sender = lokal, Empfaenger = r.RecipientPlayerId, Ware = r.Good, Menge = menge.Value,
                                            Monate = Stufen[stufe], Faellig = Monat() + Stufen[stufe] });
                }
                Erfasst++;
                if (_loggen.Value) Plugin.Log.LogInfo($"[o_ally_deliveries] rule: {menge} {r.Good} to player {r.RecipientPlayerId} every {Stufen[stufe]} month(s)");
            }
            catch (Exception e)
            {
                if (!_fehler) { _fehler = true; Plugin.Log.LogError("[o_ally_deliveries] " + e); }
            }
        }

        private static int Monat()
        {
            var t = GameTimeManagerAPI.Instance;
            return (int)t.GetCurrentYear() * 12 + (int)t.GetCurrentMonth();   // GetMonthsInYear liefert im Spiel keinen brauchbaren Wert
        }

        /// <summary>Für Abnahme/Tests: Regel direkt anlegen, sofort fällig, danach alle <paramref name="monate"/> Monate.</summary>
        internal static void RegelAnlegen(int sender, int empfaenger, int ware, int menge, int monate)
        {
            lock (_regeln) _regeln.Add(new Regel { Sender = sender, Empfaenger = empfaenger, Ware = (eGoods)ware, Menge = menge, Monate = Math.Max(1, monate), Faellig = Monat() });
        }
        // ---------------------------------------------------------------- Spielstand: je Zeile Sender;Empfänger;Ware;Menge;Monate;fälliger Monat
        private static volatile List<Regel> _geladen;   // beim Laden vorgemerkt, gilt ab dem ersten Takt

        private static Dictionary<string, string> Sichern(bool karte, string datei)
        {
            var sb = new System.Text.StringBuilder();
            lock (_regeln)
                foreach (var r in _geladen ?? _regeln)
                    sb.Append(r.Sender).Append(';').Append(r.Empfaenger).Append(';').Append((int)r.Ware).Append(';').Append(r.Menge).Append(';').Append(r.Monate).Append(';').Append(r.Faellig).Append('\n');
            return new Dictionary<string, string> { { "regeln", sb.ToString() } };
        }

        private static void Laden(Dictionary<string, string> d)
        {
            var neu = new List<Regel>();
            if (d.TryGetValue("regeln", out string text))
                foreach (string z in text.Split('\n'))
                {
                    var t = z.Split(';');
                    if (t.Length != 6) continue;
                    var n = new int[6];
                    bool ok = true;
                    for (int i = 0; i < 6; i++) ok &= int.TryParse(t[i], out n[i]);
                    if (!ok || n[0] < 1 || n[0] > 8 || n[1] < 1 || n[1] > 8 || n[3] <= 0) continue;
                    neu.Add(new Regel { Sender = n[0], Empfaenger = n[1], Ware = (eGoods)n[2], Menge = n[3], Monate = Math.Max(1, n[4]), Faellig = n[5] });
                }
            if (neu.Count > 0) Plugin.Log.LogInfo($"[o_ally_deliveries] {neu.Count} rules loaded from the save game.");
            _geladen = neu;
        }

        internal static int RegelnAnzahl() { lock (_regeln) return _regeln.Count; }

        private static void Takt(int takt)
        {
            if (takt % 40 != 11) return;
            try
            {
                if (_geladen is List<Regel> geladen)
                    lock (_regeln) { _regeln.Clear(); _regeln.AddRange(geladen); _geladen = null; }
                else if (takt < _letzterTakt) lock (_regeln) _regeln.Clear();   // neue Mission
                _letzterTakt = takt;
                int jetzt = Monat();
                Regel[] faellig;
                lock (_regeln) faellig = _regeln.FindAll(x => x.Faellig <= jetzt).ToArray();
                foreach (var g in faellig)
                {
                    g.Faellig = jetzt + g.Monate;
                    int steuer = Math.Max(0, Math.Min(100, _steuer.Value));
                    int menge = g.Menge - (g.Menge * steuer + 99) / 100;
                    if (menge <= 0) continue;
                    _eigene = true;
                    bool ok;
                    AllyTransferResult r; string grund;
                    try { ok = AllyTransfers.TryExecute(new AllyTransferRequest(g.Sender, g.Empfaenger, g.Ware, menge), out r, out grund); }
                    finally { _eigene = false; }
                    if (ok) Geliefert++; else Fehlgeschlagen++;
                    if (_loggen.Value)
                        Plugin.Log.LogInfo(ok ? $"[o_ally_deliveries] delivered: {r.TransferredAmount} {g.Ware} to player {g.Empfaenger}"
                                              : $"[o_ally_deliveries] delivery {menge} {g.Ware} to player {g.Empfaenger} not possible: {grund}");
                }
            }
            catch (Exception e)
            {
                if (!_fehler) { _fehler = true; Plugin.Log.LogError("[o_ally_deliveries] " + e); }
            }
        }
    }
}

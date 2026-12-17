// o_blacksmith_maces – eine neue Schmiede beginnt mit Streitkolben statt Schwertern.
// Idee wie UCP3 „Smarter Buildings“ (Monsterfish_), eigene Umsetzung nur nach der Funktionsbeschreibung:
// Über die SE-API (GameBuilding, kein nativer Eingriff) wird jede neu gesehene Schmiede (STRUCT_BLACKSMITHS_WORKSHOP),
// die auf Schwerter steht und noch nichts gefertigt hat (r_ProductionProgress = 0), einmal auf Streitkolben gestellt.
// Danach entscheidet der Spieler bzw. die KI wie gewohnt. Gilt für alle Spieler. C# im Simulationstakt (APIShared).
using System;
using System.Collections.Generic;
using BepInEx.Configuration;
using SHCDESE.API;
using SHCDESE.Interop;
using SHCDESE.Interop.Enums;

namespace UcpDE
{
    internal static class Schmiede
    {
        internal static int Umgestellt;
        private static readonly HashSet<uint> _gesehen = new HashSet<uint>();
        private static bool _fehler;
        private static ConfigEntry<bool> _loggen;
        private static int _letzterTakt = int.MaxValue;

        internal static void Starten(ConfigFile cfg)
        {
            _loggen = cfg.Bind("Blacksmith", "Log", false, "Write converted blacksmiths to the log.");
            SimTakt.Anmelden("schmiede", Takt, "o_blacksmith_maces");
        }

        private static void Takt(int takt)
        {
            if (takt % 20 != 3) return;
            try
            {
                if (takt < _letzterTakt) _gesehen.Clear();   // neue Mission
                _letzterTakt = takt;
                Span<GameBuilding> bs = GameBuildingManagerAPI.Instance.GetBuildingsAsSpan();
                for (int i = 0; i < bs.Length; i++)
                {
                    ref GameBuilding b = ref bs[i];
                    if (b.r_GlobalId == 0 || b.r_BuildingType != eStructs.STRUCT_BLACKSMITHS_WORKSHOP || b.r_AliveState != AliveState.IsAlive) continue;
                    if (!_gesehen.Add(b.r_GlobalId)) continue;
                    if (b.r_ProductionProgress != 0) continue;
                    bool geaendert = false;
                    if (b.r_NextProducedGoodId == eGoods.STORED_SWORDS) { b.r_NextProducedGoodId = eGoods.STORED_MACES; geaendert = true; }
                    if (b.r_ProducedGoodId == eGoods.STORED_SWORDS) { b.r_ProducedGoodId = eGoods.STORED_MACES; geaendert = true; }
                    if (!geaendert) continue;
                    Umgestellt++;
                    if (_loggen.Value) Plugin.Log.LogInfo($"[o_blacksmith_maces] blacksmith {i + 1} (player {b.r_PlayerIdOwner}) starts on maces");
                }
            }
            catch (Exception e)
            {
                if (!_fehler) { _fehler = true; Plugin.Log.LogError("[o_blacksmith_maces] " + e); }
            }
        }
    }
}

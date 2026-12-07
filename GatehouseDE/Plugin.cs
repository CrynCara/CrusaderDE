// GatehouseDE: sets the gatehouse timing through the APIShared capability TryGetGatehouseTiming.
//
// The game has two value pairs:
//   "human" branch: closes when an enemy is closer than 17.5 tiles, reopens after 2.5 s.
//   "AI" branch:    25 tiles, 30 s. In single player ALL gatehouses use this branch, including the player's.
// APIShared verifies the game DLL, owns the code site and restores the vanilla values when Enabled = false.
// Values are applied at start-up and on every config change.
using System;
using System.Threading;
using APIShared;
using BepInEx;
using BepInEx.Configuration;
using BepInEx.Logging;

namespace GatehouseDE
{
    [BepInPlugin(Guid, "GatehouseDE", "0.1.0")]
    [BepInDependency("000shcdese", "2.14.0")]
    [BepInDependency("APIShared_Serp", "0.27.0")]
    public sealed class Plugin : BaseUnityPlugin
    {
        public const string Guid = "xcara.gatehousede";
        private static readonly ModApiClient Api = ApiShared.ForMod(Guid);

        private static ManualLogSource _log;
        private static SynchronizationContext _unity;
        private static IGatehouseTimingCapability _gatehouse;

        private static ConfigEntry<bool> _enabled;
        private static ConfigEntry<float> _humanDistance, _humanDelay, _aiDistance, _aiDelay;

        private void Awake()
        {
            _log = Logger;
            _unity = SynchronizationContext.Current;

            const string s = "Gatehouse";
            _enabled = Config.Bind(s, "Enabled", true,
                "Apply the values below. Off = vanilla (human 17.5 tiles / 2.5 s, AI 25 tiles / 30 s).\n" +
                "Die Werte unten anwenden. Aus = Vanilla (Mensch 17,5 Kacheln / 2,5 s, KI 25 Kacheln / 30 s).");
            _aiDistance = Config.Bind(s, "AiCloseDistanceTiles", 17.5f, Range(
                "AI branch (single player: all gatehouses): the gate closes when an enemy is closer than this (tiles, vanilla 25).\n" +
                "KI-Zweig (Einzelspieler: alle Tore): Das Tor schließt, wenn ein Feind näher ist (Kacheln, Vanilla 25).",
                GatehouseTimingValues.MinimumDistanceTiles, GatehouseTimingValues.MaximumDistanceTiles));
            _aiDelay = Config.Bind(s, "AiReopenSeconds", 2.5f, Range(
                "AI branch (single player: all gatehouses): the gate reopens this long after the last enemy (seconds, vanilla 30).\n" +
                "KI-Zweig (Einzelspieler: alle Tore): Das Tor öffnet so lange nach dem letzten Feind (Sekunden, Vanilla 30).",
                GatehouseTimingValues.MinimumAiDelaySeconds, GatehouseTimingValues.MaximumAiDelaySeconds));
            _humanDistance = Config.Bind(s, "HumanCloseDistanceTiles", 17.5f, Range(
                "Human branch (some multiplayer modes only): closing distance (tiles, vanilla 17.5).\n" +
                "Mensch-Zweig (nur manche Mehrspieler-Modi): Schließ-Abstand (Kacheln, Vanilla 17,5).",
                GatehouseTimingValues.MinimumDistanceTiles, GatehouseTimingValues.MaximumDistanceTiles));
            _humanDelay = Config.Bind(s, "HumanReopenSeconds", 2.5f, Range(
                "Human branch (some multiplayer modes only): reopening delay (seconds, vanilla 2.5).\n" +
                "Mensch-Zweig (nur manche Mehrspieler-Modi): Öffnungs-Verzögerung (Sekunden, Vanilla 2,5).",
                GatehouseTimingValues.MinimumHumanDelaySeconds, GatehouseTimingValues.MaximumHumanDelaySeconds));

            Config.SettingChanged += (_, __) => Post(Apply);
            Api.WhenReady(_ => Post(Acquire));
        }

        private static ConfigDescription Range(string text, double min, double max) =>
            new ConfigDescription(text, new AcceptableValueRange<float>((float)min, (float)max));

        // WhenReady and SettingChanged do not necessarily run on the Unity thread.
        private static void Post(Action a)
        {
            if (_unity == null) { Safe(a); return; }
            _unity.Post(_ => Safe(a), null);
        }

        private static void Safe(Action a)
        {
            try { a(); } catch (Exception e) { _log.LogError("Error: " + e); }
        }

        private static void Acquire()
        {
            if (!Api.TryGetGatehouseTiming(out _gatehouse, out var diag))
            {
                _log.LogWarning($"Gatehouse capability not available ({diag?.State}): {diag?.Reason}. Gatehouses stay vanilla.");
                _gatehouse = null;
                return;
            }
            Apply();
        }

        private static void Apply()
        {
            if (_gatehouse == null) return;
            var values = new GatehouseTimingSettings(
                _enabled.Value,
                _humanDelay.Value, _aiDelay.Value,
                _humanDistance.Value, _aiDistance.Value);
            if (_gatehouse.TryApply(values, out var diag))
                _log.LogInfo(_enabled.Value
                    ? $"Gatehouse values set: AI {_aiDistance.Value} tiles / {_aiDelay.Value} s, human {_humanDistance.Value} tiles / {_humanDelay.Value} s."
                    : "Gatehouse: vanilla values restored.");
            else
                _log.LogWarning($"Gatehouse values not set ({diag?.State}): {diag?.Reason}");
        }
    }
}

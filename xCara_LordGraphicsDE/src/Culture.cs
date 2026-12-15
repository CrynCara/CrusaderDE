// Is a player's lord European? The same rule for AI and human players. AI: the graphics type of the lord file. Human: the look of the
// lord standing in the game (chosen in the options; also part of a save and known for every player in multiplayer). Arabic and
// Bedouin lords, male and female, keep the Crusader look. Same rule as APIShared (cultures European + includeHumans in the packages).
using System;
using APIShared;
using APIShared.Presentation;
using SHCDESE.API;
using UnityEngine;

namespace xCara.LordGraphicsDE
{
    internal static class Culture
    {
        internal static readonly int[] Types = { 0, 4 };            // lord_gfx_type: European male / female
        private static readonly bool?[] Known = new bool?[9];       // kept even if the lord dies later

        // Set by the mission observer. Session counts every start and end of a game.
        private static IMissionLifecycleCapability _lifecycle;
        private static IUiFrameWorkRegistration _tick;
        internal static volatile bool EventsOn, InGame;
        internal static volatile int Session;

        // The lord of a human player appears a little after his castle. What the game drew before that has the Crusader look and is not
        // drawn again by itself, so the view is rebuilt once when a European lord gets known and nobody else (Ground.cs) has done it.
        // APIShared remembers an unknown lord for up to 60 frames, hence the pause (SettledAfter) before a rebuild counts.
        private const float SettledAfter = 2.5f, RedrawAfter = 5f;
        private static readonly bool[] Drawn = new bool[9];
        private static readonly float[] KnownSince = new float[9];
        private static float _next;
        private static int _seen, _errors;

        internal static void Forget() => Array.Clear(Known, 0, Known.Length);

        internal static void Register()
        {
            ApiShared.ForMod(Plugin.Guid).WhenReady(api =>
            {
                if (api.TryGetMissionLifecycle(out _lifecycle, out NativeCapabilityDiagnostic diagnostic) &&
                    _lifecycle.TryRegisterObserver("lordgraphics-session", _ => { Forget(); InGame = true; Session++; },
                        _ => { Forget(); InGame = false; Session++; }, null, out diagnostic))
                    EventsOn = true;
                else Plugin.Log.LogWarning("No mission events (" + diagnostic?.Reason + "): a new game is only noticed through the menu.");
                if (!api.Ui.TryRegisterBeforeRender("lordgraphics-player-lord", Tick, out _tick, out string reason))
                    Plugin.Log.LogWarning("The castle of a human player may keep Crusader parts: " + reason);
                else _tick.SetContinuous(true);
            });
        }

        /// <summary>The view was just rebuilt: everybody known by now is drawn correctly.</summary>
        internal static void ViewRebuilt()
        {
            for (int p = 1; p <= 8; p++) if (IsSettled(p)) Drawn[p] = true;
        }

        /// <summary>The lord is known, for a human player long enough that APIShared knows him too.</summary>
        internal static bool IsSettled(int player) =>
            IsEuropean(player) != null && (GamePlayerManagerAPI.Instance.IsAIPlayer(player) || Time.unscaledTime - KnownSince[player] > SettledAfter);

        private static void Tick()
        {
            if (Time.unscaledTime < _next) return;
            _next = Time.unscaledTime + 1f;
            try
            {
                if (_seen != Session) { _seen = Session; Array.Clear(Drawn, 0, 9); }
                if (!EventsOn || !InGame || GameMap.instance == null) return;
                bool redraw = false;
                for (int p = 1; p <= 8; p++)
                {
                    if (Drawn[p] || GamePlayerManagerAPI.Instance.IsAIPlayer(p) || IsEuropean(p) != true) continue;
                    if (Time.unscaledTime - KnownSince[p] > RedrawAfter) redraw = true;
                }
                if (!redraw) return;
                GameMap.instance.setMapRotation(GameMap.instance.CurrentRotation(), -1, -1, true);
                ViewRebuilt();
                Plugin.Log.LogInfo("View rebuilt for the European lord of a human player.");
            }
            catch (Exception e)
            {
                if (_errors++ < 3) Plugin.Log.LogWarning("Player lord: " + e.Message);
            }
        }

        /// <summary>true = Stronghold look, false = Crusader look, null = not known yet (the lord is not there).</summary>
        internal static bool? IsEuropean(int player)
        {
            if (player < 1 || player > 8) return false;
            if (Known[player] != null) return Known[player];
            var players = GamePlayerManagerAPI.Instance;
            bool ai = players.IsAIPlayer(player);
            if (ai && Array.IndexOf(Types, GameAIManagerAPI.Instance.GetAICArray()[(int)players.GetAILord(player)].lord_gfx_type) >= 0)
                return Known[player] = true;
            if (LordSkins.TryGetForPlayer(player, out LordSkin skin))
            {
                KnownSince[player] = Time.unscaledTime;
                return Known[player] = skin == LordSkin.Crusader || skin == LordSkin.CrusaderFemale || skin == LordSkin.Scribe || skin == LordSkin.Bessy;
            }
            return ai ? false : (bool?)null;
        }
    }
}

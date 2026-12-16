using System.Threading;
using APIShared.Presentation;
using BepInEx;
using BepInEx.Configuration;
using BepInEx.Logging;
using UnityEngine;
using UnityEngine.Rendering;

namespace xCara.ResponsiveInputDE
{
    [BepInPlugin(Guid, "Responsive Input", "0.5.0")]
    [BepInDependency("000shcdese", "2.14.0")]
    [BepInDependency("APIShared_Serp", "0.93.0")]
    public sealed class Plugin : BaseUnityPlugin
    {
        public const string Guid = "xcara.responsiveinputde";
        internal static ManualLogSource Log;

        private static InputTickAdvanceRegistration _input;
        private static ConfigEntry<int> _queue;
        private static ConfigEntry<ReflexMode> _reflex;
        private static int _graphicsPending = 1;
        private static int? _previousQueue, _appliedQueue;
        private static bool _graphicsReady;

        private void Awake()
        {
            Log = Logger;
            const string section = "Responsive Input";
            var early = Config.Bind(section, "EarlyTick", true,
                "Advance a normal singleplayer simulation step after accepted mouse input.");
            _queue = Config.Bind(section, "MaxQueuedFrames", 1,
                new ConfigDescription("Maximum queued graphics frames. 0 releases the mod override.",
                    new AcceptableValueRange<int>(0, 3)));
            _reflex = Config.Bind(section, "NvidiaReflex", ReflexMode.On,
                "NVIDIA DX11 sleep mode for this process. Off, On or Boost.");

            _queue.SettingChanged += (sender, args) => Interlocked.Exchange(ref _graphicsPending, 1);
            _reflex.SettingChanged += (sender, args) => Interlocked.Exchange(ref _graphicsPending, 1);
            Application.onBeforeRender += ApplyGraphicsOnUnity;

            if (SinglePlayerTickScheduling.TryRegisterInputAdvance(Guid, out _input, out string reason))
            {
                _input.SetEnabled(early.Value);
                early.SettingChanged += (sender, args) => _input.SetEnabled(early.Value);
                Log.LogInfo("APIShared input tick scheduling registered.");
            }
            else Log.LogWarning("EarlyTick unavailable: " + reason);

            Log.LogInfo("EarlyTick now uses accepted game mouse input. Vanilla presents the result and uploads the minimap. " +
                "SameFrameMs, Keys, WaitAtFrameStart, ClickAtFrameStart, ClickFromWindows, FreezeGuard and Diagnostics are retired. " +
                "The shared scheduler returns claimed render buffers when drawing fails.");
        }

        // Static event subscription survives the game's startup cleanup of the BepInEx component.
        // SettingChanged can run off Unity; the event above only marks the settings dirty.
        private static void ApplyGraphicsOnUnity()
        {
            if (Time.frameCount < 60 || Interlocked.Exchange(ref _graphicsPending, 0) == 0) return;
            ApplyQueue(_queue.Value);
            Reflex.Set(_reflex.Value);
            if (_graphicsReady) return;
            _graphicsReady = true;
            Log.LogInfo("Graphics ready: maxQueuedFrames=" + QualitySettings.maxQueuedFrames + ", Reflex=" + Reflex.Status + ".");
        }

        private static void ApplyQueue(int requested)
        {
            var backend = SystemInfo.graphicsDeviceType;
            if (backend != GraphicsDeviceType.Direct3D11 && backend != GraphicsDeviceType.Direct3D12) return;

            int current = QualitySettings.maxQueuedFrames;
            if (requested == 0)
            {
                if (_appliedQueue == current && _previousQueue.HasValue)
                    QualitySettings.maxQueuedFrames = _previousQueue.Value;
                _previousQueue = _appliedQueue = null;
                return;
            }

            if (requested == current) return;
            if (_appliedQueue != current) _previousQueue = current;
            QualitySettings.maxQueuedFrames = requested;
            _appliedQueue = requested;
        }
    }
}

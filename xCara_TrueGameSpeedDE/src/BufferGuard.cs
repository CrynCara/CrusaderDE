using System;
using System.Collections.Generic;
using HarmonyLib;
using UnityEngine;

namespace xCara.TrueGameSpeedDE
{
    /// <summary>
    /// Freeze guard. Director.Update takes a finished picture buffer (getNextBufferToRender, buffer locked), draws it
    /// (GameMap.processTestMap) and gives it back (returnBuffer). If drawing throws, the buffer is never given back and stays locked.
    /// After as many exceptions as there are buffers, the simulation finds no free buffer, every step is dropped and the picture
    /// freezes. At the start of Director.Update the main thread holds no buffer, so a buffer that is locked but not being filled is
    /// an orphan. It is freed only if it was an orphan at the previous check as well (same frame id), which rules out the short
    /// moment in which the simulation thread has just taken it.
    /// The same code is in xCara_ResponsiveInputDE; the shared key makes sure only one of them checks per frame.
    /// </summary>
    internal static class BufferGuard
    {
        public const string SharedKey = "xcara.bufferguard.frame";
        private static AccessTools.FieldRef<MemoryBuffers, List<MemoryBuffers.MemBuffer>> _pool;
        private static readonly Dictionary<MemoryBuffers.MemBuffer, long> Suspects = new Dictionary<MemoryBuffers.MemBuffer, long>();
        public static long Freed;

        internal static void Install(Harmony h)
        {
            _pool = AccessTools.FieldRefAccess<MemoryBuffers, List<MemoryBuffers.MemBuffer>>("bufferPool");
            h.Patch(AccessTools.Method(typeof(Director), "Update"), prefix: new HarmonyMethod(typeof(BufferGuard), nameof(Check)) { priority = Priority.First });
        }

        private static void Check()
        {
            try
            {
                var mb = MemoryBuffers.instance;
                if (mb == null) return;
                int frame = Time.frameCount;
                var domain = AppDomain.CurrentDomain;
                if (domain.GetData(SharedKey) is int last && last == frame) return; // already checked this frame (xCara_ResponsiveInputDE or a 2nd Director.Update)
                domain.SetData(SharedKey, frame);
                var pool = _pool(mb);
                for (int i = 0; i < pool.Count; i++)
                {
                    var b = pool[i];
                    if (b == null) continue;
                    if (b.locked && !b.beingFilled && !b.gotData)
                    {
                        if (Suspects.TryGetValue(b, out long id) && id == b.frameID)
                        {
                            b.locked = false;
                            Suspects.Remove(b);
                            Freed++;
                            Plugin.Log.LogWarning("Picture buffer " + b.bufferID + " was left locked by an error while drawing; freed (" + Freed + " so far).");
                        }
                        else Suspects[b] = b.frameID;
                    }
                    else Suspects.Remove(b);
                }
            }
            catch (Exception e) { Plugin.Log.LogError("BufferGuard: " + e.Message); }
        }
    }
}

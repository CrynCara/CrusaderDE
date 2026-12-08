// Helpers: memory, code caves, APIShared NativeSiteRegistry, simulation tick and per-lord settings from the .lordjson.
using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.InteropServices;
using System.Text.RegularExpressions;

namespace xCara.RaidTentSpawningFixDE
{
    internal static class Native
    {
        [DllImport("kernel32", CharSet = CharSet.Unicode)] private static extern IntPtr GetModuleHandleW(string name);
        [DllImport("kernel32")] private static extern bool VirtualProtect(IntPtr adr, UIntPtr size, uint newProtect, out uint oldProtect);
        [DllImport("kernel32")] private static extern IntPtr VirtualAlloc(IntPtr adr, UIntPtr size, uint type, uint protect);
        [DllImport("kernel32")] private static extern bool FlushInstructionCache(IntPtr process, IntPtr adr, UIntPtr size);
        [DllImport("kernel32")] private static extern IntPtr GetCurrentProcess();

        internal static IntPtr FindModule()
        {
            IntPtr h = GetModuleHandleW("CrusaderDE.dll");
            if (h != IntPtr.Zero) return h;
            try
            {
                foreach (System.Diagnostics.ProcessModule m in System.Diagnostics.Process.GetCurrentProcess().Modules)
                    if (string.Equals(m.ModuleName, "CrusaderDE.dll", StringComparison.OrdinalIgnoreCase)) return m.BaseAddress;
            }
            catch { }
            return IntPtr.Zero;
        }

        // 4 KiB of executable memory within rel32 reach of the DLL
        internal static IntPtr AllocCave(long b)
        {
            for (long step = 1; step < 0x6000; step++)
                foreach (long target in new[] { b - step * 0x10000, b + 0x8000000 + step * 0x10000 })
                {
                    if (target <= 0x10000) continue;
                    IntPtr p = VirtualAlloc(new IntPtr(target), new UIntPtr(0x1000), 0x3000, 0x40);
                    if (p == IntPtr.Zero) continue;
                    if (Math.Abs(p.ToInt64() - b) < 0x70000000) return p;
                }
            return IntPtr.Zero;
        }

        internal static byte[] Read(long adr, int n) { var a = new byte[n]; Marshal.Copy(new IntPtr(adr), a, 0, n); return a; }

        internal static void Write(long adr, byte[] data)
        {
            var p = new IntPtr(adr);
            VirtualProtect(p, new UIntPtr((uint)data.Length), 0x40, out uint old);
            Marshal.Copy(data, 0, p, data.Length);
            VirtualProtect(p, new UIntPtr((uint)data.Length), old, out _);
            FlushInstructionCache(GetCurrentProcess(), p, new UIntPtr((uint)data.Length));
        }

        internal static byte[] Hex(string s)
        {
            var t = s.Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries);
            var a = new byte[t.Length];
            for (int i = 0; i < t.Length; i++) a[i] = Convert.ToByte(t[i], 16);
            return a;
        }

        internal static bool Same(byte[] a, byte[] b)
        {
            if (a.Length != b.Length) return false;
            for (int i = 0; i < a.Length; i++) if (a[i] != b[i]) return false;
            return true;
        }

        internal static string Text(byte[] a) => BitConverter.ToString(a).Replace('-', ' ');

        // jump (E9 rel32) from adr to target, padded with NOPs to length
        internal static byte[] Jump(long adr, long target, int length, byte op = 0xE9)
        {
            var s = new byte[length];
            s[0] = op;
            BitConverter.GetBytes((int)(target - (adr + 5))).CopyTo(s, 1);
            for (int i = 5; i < length; i++) s[i] = 0x90;
            return s;
        }
    }

    // Mini assembler for caves: raw bytes, rel32 to absolute targets, rel8 to labels.
    internal sealed class Asm
    {
        private readonly long _start;
        private readonly List<byte> _c = new List<byte>();
        private readonly Dictionary<string, int> _labels = new Dictionary<string, int>();
        private readonly List<(int Pos, string Label)> _open = new List<(int, string)>();
        internal Asm(long start) { _start = start; }
        internal Asm B(string hex) { _c.AddRange(Native.Hex(hex)); return this; }
        internal Asm Rel32(long target) { _c.AddRange(BitConverter.GetBytes((int)(target - (_start + _c.Count + 4)))); return this; }
        internal Asm Call(long target) { _c.Add(0xE8); return Rel32(target); }
        internal Asm Jmp(long target) { _c.Add(0xE9); return Rel32(target); }
        internal Asm Label(string m) { _labels[m] = _c.Count; return this; }
        internal Asm J8(string op, string m) { _c.Add(Convert.ToByte(op, 16)); _open.Add((_c.Count, m)); _c.Add(0); return this; }
        internal byte[] Done()
        {
            foreach (var (pos, m) in _open)
            {
                int d = _labels[m] - (pos + 1);
                if (d < -128 || d > 127) throw new InvalidOperationException("rel8 too far: " + m);
                _c[pos] = (byte)(sbyte)d;
            }
            return _c.ToArray();
        }
    }

    internal static class Registry
    {
        private static bool _checked;
        private static System.Reflection.MethodInfo _register;
        private static Type _spanType, _modeType;
        internal const int Exclusive = 0, CallOnly = 2, Observe = 3;   // APIShared NativeSiteMode

        internal static bool Register(string name, List<(long Rva, int Length, int Mode)> spans)
        {
            if (!_checked)
            {
                _checked = true;
                try
                {
                    Type reg = Type.GetType("APIShared.NativeSites.NativeSiteRegistry, APIShared");
                    _spanType = Type.GetType("APIShared.NativeSites.NativeSiteSpan, APIShared");
                    _modeType = Type.GetType("APIShared.NativeSites.NativeSiteMode, APIShared");
                    if (reg != null && _spanType != null && _modeType != null)
                        _register = reg.GetMethod("Register", new[] { typeof(string), typeof(string), typeof(IReadOnlyList<>).MakeGenericType(_spanType) });
                }
                catch (Exception e) { Plugin.Log.LogWarning("NativeSiteRegistry not usable: " + e.Message); _register = null; }
                Plugin.Log.LogInfo(_register != null ? "APIShared NativeSiteRegistry found." : "NativeSiteRegistry not available – sites patched without registration.");
            }
            if (_register == null) return true;
            try
            {
                Array arr = Array.CreateInstance(_spanType, spans.Count);
                for (int i = 0; i < spans.Count; i++)
                    arr.SetValue(Activator.CreateInstance(_spanType, (int)spans[i].Rva, spans[i].Length, Enum.ToObject(_modeType, spans[i].Mode), null), i);
                object res = _register.Invoke(null, new object[] { Plugin.Guid, name, arr });
                string Describe() => string.Join(", ", spans.ConvertAll(x => $"0x{x.Rva:X}+{x.Length}/{(x.Mode == Exclusive ? "Exclusive" : x.Mode == CallOnly ? "CallOnly" : "Observe")}"));
                if ((bool)res.GetType().GetProperty("Succeeded").GetValue(res))
                {
                    Plugin.Log.LogInfo($"[{name}] NativeSiteRegistry: {res.GetType().GetProperty("Status").GetValue(res)} ({Describe()})");
                    return true;
                }
                Plugin.Log.LogWarning($"[{name}] NativeSiteRegistry: {res.GetType().GetProperty("Status").GetValue(res)} – NOT applied. Conflict: {res.GetType().GetProperty("Conflict")?.GetValue(res)}");
                return false;
            }
            catch (Exception e)
            {
                Plugin.Log.LogWarning($"[{name}] registration failed ({e.InnerException?.Message ?? e.Message}) – applied without registration.");
                return true;
            }
        }
    }

    // APIShared simulation tick (by reflection, no hard dependency); the callback runs on the simulation thread.
    internal static class SimTick
    {
        internal static void Register(string name, Action<long, int> tick, long baseAdr)
        {
            Action<int> callback = t => tick(baseAdr, t);
            new System.Threading.Thread(() =>
            {
                string reason = "APIShared not found";
                for (int i = 0; i < 600; i++)
                {
                    try
                    {
                        var m = Type.GetType("APIShared.Simulation.SimulationTickEvents, APIShared")?.GetMethod("TryRegister");
                        if (m != null)
                        {
                            var args = new object[] { Plugin.Guid, name, callback, null, 0 };
                            if ((bool)m.Invoke(null, args)) { Plugin.Log.LogInfo("Simulation tick registered."); return; }
                            reason = args[3] as string;
                        }
                    }
                    catch (Exception e) { reason = e.InnerException?.Message ?? e.Message; }
                    System.Threading.Thread.Sleep(1000);
                }
                Plugin.Log.LogError($"Simulation tick not available ({reason}) – no effect in game.");
            }) { IsBackground = true, Name = Plugin.Guid + "-tick" }.Start();
        }
    }

    // Block "<name>": { "key": number, … } in the AI lord's .lordjson (CustomLords/ExtendedLords under persistentDataPath).
    // Which AI lord plays in which slot comes from the Script Extender: GameAIManagerAPI.GetCustomAILordNameByPlayerId(p).
    internal static class Lords
    {
        internal static string DataPath;
        private static Dictionary<string, Dictionary<string, string>> _blocks = new Dictionary<string, Dictionary<string, string>>(StringComparer.OrdinalIgnoreCase);
        private static readonly Regex PairRx = new Regex("\"(?<k>[A-Za-z_]+)\"\\s*:\\s*(\"(?<s>[^\"]*)\"|(?<z>-?[0-9]+))");

        internal static void Load(string block)
        {
            var rx = new Regex("\"" + block + "\"\\s*:\\s*\\{(?<b>[^{}]*)\\}", RegexOptions.Singleline);
            var found = new Dictionary<string, Dictionary<string, string>>(StringComparer.OrdinalIgnoreCase);
            int withBlock = 0;
            foreach (string top in new[] { "CustomLords", "ExtendedLords" })
            {
                string root = DataPath == null ? null : Path.Combine(DataPath, top);
                if (root == null || !Directory.Exists(root)) continue;
                foreach (string folder in Directory.GetDirectories(root))
                    foreach (string file in Directory.GetFiles(folder, "*.lordjson"))
                    {
                        try
                        {
                            var m = rx.Match(File.ReadAllText(file));
                            if (!m.Success) continue;
                            var values = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
                            foreach (Match p in PairRx.Matches(m.Groups["b"].Value))
                                values[p.Groups["k"].Value] = p.Groups["s"].Success ? p.Groups["s"].Value : p.Groups["z"].Value;
                            withBlock++;
                            found[Path.GetFileName(folder)] = values;
                            found[Path.GetFileNameWithoutExtension(file)] = values;
                            string info = Path.Combine(folder, "info.json");
                            if (File.Exists(info))
                            {
                                var n = Regex.Match(File.ReadAllText(info), "\"Name\"\\s*:\\s*\"(?<n>[^\"]+)\"");
                                if (n.Success) found[n.Groups["n"].Value] = values;
                            }
                        }
                        catch (Exception e) { Plugin.Log.LogWarning($"[lordjson] {file}: {e.Message}"); }
                    }
            }
            _blocks = found;
            Plugin.Log.LogInfo($"[lordjson] {withBlock} AI lords with block \"{block}\" in {DataPath}.");
        }

        internal static string AiName(int p)
        {
            try
            {
                var t = Type.GetType("SHCDESE.API.GameAIManagerAPI, SHCDESE");
                object inst = t?.GetProperty("Instance")?.GetValue(null);
                object n = t?.GetMethod("GetCustomAILordNameByPlayerId")?.Invoke(inst, new object[] { p });
                return n as string ?? "";
            }
            catch { return ""; }
        }

        internal static int Number(string name, string key, int fallback)
        {
            if (!string.IsNullOrEmpty(name) && _blocks.TryGetValue(name, out var b) && b.TryGetValue(key, out string s) && int.TryParse(s, out int v)) return v;
            return fallback;
        }

        internal static bool HasBlock(string name) => !string.IsNullOrEmpty(name) && _blocks.ContainsKey(name);
    }
}

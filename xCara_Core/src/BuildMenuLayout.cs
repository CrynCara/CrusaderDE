// Build-menu layout (xCara Core): every mod registers its extra build buttons with the button they follow. After Vanilla's
// SetupNewBuildScreen (and after the mods' own postfixes) Core puts all buttons of the shown page on one grid, but only if at
// least one registered button is wired into that page. Only the x of the buttons changes; extra buttons also get their y.
//
// Order: the page's Vanilla buttons in BuildIconLists order, each extra button directly after its anchor (if the anchor is on
// the page), otherwise at the end; several extras with the same anchor in registration order.
// Grid: start x per page (farms 4, food processing -20, others 4), step = min(78, (474 - 72 - start) / (n - 1)). The visible part
// of BuildMenuGrid is x -22..474 (parent clip), a button is ~72 wide. Results: 6 buttons → 78, farms with 7 → 66, food with 7 → 70.
using System;
using System.Collections.Generic;
using CrusaderDE;
using HarmonyLib;
using Noesis;

namespace xCara.Core
{
    public static class BuildMenuLayout
    {
        private sealed class Entry { public string Button, After; public float Y; }
        private static readonly List<Entry> Entries = new List<Entry>();
        private static bool _installed;
        public const float VisibleRight = 474f, ButtonWidth = 72f, MaxStep = 78f;

        /// <summary>Diagnosis: last layout "row: name@x ...".</summary>
        public static volatile string Last = "";

        /// <summary>Register an extra build button (XAML name). Call in Awake.</summary>
        public static void Register(string buttonName, string afterButton, float y)
        {
            lock (Entries)
            {
                Entries.RemoveAll(e => e.Button == buttonName);
                Entries.Add(new Entry { Button = buttonName, After = afterButton, Y = y });
            }
            Install();
        }

        private static void Install()
        {
            if (_installed) return;
            _installed = true;
            new Harmony(CorePlugin.Guid + ".layout").Patch(AccessTools.Method(typeof(HUD_Main), nameof(HUD_Main.SetupNewBuildScreen)),
                postfix: new HarmonyMethod(typeof(BuildMenuLayout), nameof(SetupPostfix)) { priority = Priority.Last });
        }

        private static readonly AccessTools.FieldRef<HUD_Main, Button[]> BuildButtons = AccessTools.FieldRefAccess<HUD_Main, Button[]>("buildButtons");
        private static readonly AccessTools.FieldRef<HUD_Main, int[,]> BuildIconLists = AccessTools.FieldRefAccess<HUD_Main, int[,]>("BuildIconLists");

        public static float StartX(int row) => row == 6 ? -20f : 4f;

        public static float Step(int row, int count)
        {
            if (count <= 1) return MaxStep;
            return Math.Min(MaxStep, (float)Math.Floor((VisibleRight - ButtonWidth - StartX(row)) / (count - 1)));
        }

        private static void SetupPostfix(HUD_Main __instance)
        {
            try
            {
                MainViewModel vm = MainViewModel.Instance;
                if (__instance == null || vm == null) return;
                int row = vm.buildScreenID;
                Button[] buttons = BuildButtons(__instance);
                int[,] lists = BuildIconLists(__instance);
                if (buttons == null || lists == null || row < 0 || row >= lists.GetLength(0)) return;
                Entry[] extras;
                lock (Entries) extras = Entries.ToArray();
                var names = new List<string>();
                var byName = new Dictionary<string, Button>(StringComparer.Ordinal);
                for (int j = 0; j < lists.GetLength(1); j++)
                {
                    int idx = lists[row, j];
                    if (idx <= 0) break;
                    if (idx >= buttons.Length || buttons[idx] == null || string.IsNullOrEmpty(buttons[idx].Name)) continue;
                    names.Add(buttons[idx].Name);
                    byName[buttons[idx].Name] = buttons[idx];
                }
                var mine = new List<Entry>();
                foreach (Entry e in extras) if (byName.ContainsKey(e.Button)) mine.Add(e);
                if (mine.Count == 0) return;
                var order = new List<string>();
                foreach (string n in names) if (!mine.Exists(e => e.Button == n)) order.Add(n);
                foreach (Entry e in mine)
                {
                    int at = e.After == null ? -1 : order.IndexOf(e.After);
                    // after the anchor and after extras that already follow it
                    if (at < 0) { order.Add(e.Button); continue; }
                    int pos = at + 1;
                    while (pos < order.Count && mine.Exists(x => x.Button == order[pos] && x.After == e.After)) pos++;
                    order.Insert(pos, e.Button);
                }
                float start = StartX(row), step = Step(row, order.Count);
                var sb = new System.Text.StringBuilder().Append(row).Append(':');
                for (int i = 0; i < order.Count; i++)
                {
                    Button b = byName[order[i]];
                    Thickness m = b.Margin;
                    Entry e = mine.Find(x => x.Button == order[i]);
                    float x = start + i * step, y = e != null ? e.Y : m.Top;
                    if (m.Left != x || m.Top != y) b.Margin = new Thickness(x, y, m.Right, m.Bottom);
                    sb.Append(' ').Append(order[i]).Append('@').Append(x);
                }
                Last = sb.ToString();
            }
            catch (Exception e) { CorePlugin.Log.LogError("Build-menu layout failed: " + e); }
        }
    }
}

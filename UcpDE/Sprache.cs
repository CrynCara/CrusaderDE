// Texts shown on screen: German when the game runs in German, otherwise English. Log and config texts are always English.
using System;
using SHCDESE.API;

namespace UcpDE
{
    internal static class Sprache
    {
        internal static bool Deutsch
        {
            get
            {
                string s = "";
                try { s = (GameAssetManagerAPI.Instance.CurrentLanguage ?? "").ToLowerInvariant(); } catch { }
                return s.StartsWith("de", StringComparison.Ordinal) || s.Contains("german") || s.Contains("deutsch");
            }
        }

        internal static string T(string en, string de) => Deutsch ? de : en;
    }
}

using System;
using System.Collections.Generic;
using System.Linq;

namespace CausaFix.Shortcuts.Input
{
    /// <summary>
    /// Keys as stored in profiles: layout-independent names of Windows virtual keys, so a profile reads the same on any
    /// keyboard. Top-row digits ("1") and keypad digits ("Num1", Num Lock on) are different keys. Modifier sides are not
    /// distinguished (left and right Ctrl are both "Ctrl"). Keys with no name here are not supported in combinations.
    /// </summary>
    public static class KeyNames
    {
        public const string Ctrl = "Ctrl", Shift = "Shift", Alt = "Alt";
        private static readonly Dictionary<int, string> ByVk = Build();
        private static readonly Dictionary<string, int> ByName = ByVk.GroupBy(p => p.Value).ToDictionary(g => g.Key, g => g.First().Key, StringComparer.OrdinalIgnoreCase);

        private static Dictionary<int, string> Build()
        {
            var d = new Dictionary<int, string>();
            for (int i = 0; i <= 9; i++) { d[0x30 + i] = i.ToString(); d[0x60 + i] = "Num" + i; }
            for (int i = 0; i < 26; i++) d[0x41 + i] = ((char)('A' + i)).ToString();
            for (int i = 1; i <= 12; i++) d[0x6F + i] = "F" + i;
            d[0x10] = Shift; d[0xA0] = Shift; d[0xA1] = Shift;
            d[0x11] = Ctrl; d[0xA2] = Ctrl; d[0xA3] = Ctrl;
            d[0x12] = Alt; d[0xA4] = Alt; d[0xA5] = Alt;
            return d;
        }

        /// <summary>Canonical name of a virtual key, or null when it cannot be used.</summary>
        public static string FromVirtualKey(int vk) => ByVk.TryGetValue(vk, out string n) ? n : null;
        public static int ToVirtualKey(string name) => name != null && ByName.TryGetValue(name, out int vk) ? vk : 0;
        public static bool IsModifier(string k) => k == Ctrl || k == Shift || k == Alt;
        public static bool IsKnown(string k) => k != null && ByName.ContainsKey(k);

        /// <summary>Normalizes user/profile text ("num 1", "ctrl", "D1") to the canonical name, or null.</summary>
        public static string Normalize(string text)
        {
            if (string.IsNullOrWhiteSpace(text)) return null;
            string t = text.Trim().Replace(" ", "");
            if (t.Length == 2 && (t[0] == 'D' || t[0] == 'd') && char.IsDigit(t[1])) t = t.Substring(1);
            if (t.StartsWith("NumPad", StringComparison.OrdinalIgnoreCase)) t = "Num" + t.Substring(6);
            if (t.Equals("Control", StringComparison.OrdinalIgnoreCase)) t = Ctrl;
            if (t.Equals("Menu", StringComparison.OrdinalIgnoreCase)) t = Alt;
            return ByName.TryGetValue(t, out int vk) ? ByVk[vk] : null;
        }

        public static string Display(string k) => k != null && k.StartsWith("Num") && k.Length == 4 ? "Num " + k.Substring(3) : k;

        /// <summary>Canonical order: modifiers first (Ctrl, Shift, Alt), then the rest by name.</summary>
        public static List<string> Sort(IEnumerable<string> keys)
            => keys.Distinct(StringComparer.Ordinal).OrderBy(k => k == Ctrl ? 0 : k == Shift ? 1 : k == Alt ? 2 : 3).ThenBy(k => k, StringComparer.Ordinal).ToList();

        public static string Format(IEnumerable<string> keys) => string.Join(" + ", Sort(keys).Select(Display));

        /// <summary>"1 + 2", "Ctrl + 1", "Num 1 + Num 3" → canonical keys; null when a part is unknown.</summary>
        public static List<string> Parse(string text)
        {
            if (string.IsNullOrWhiteSpace(text)) return null;
            var parts = text.Split('+').Select(p => Normalize(p)).ToList();
            return parts.Any(p => p == null) ? null : Sort(parts);
        }

        public static string Key(IEnumerable<string> keys) => string.Join("+", Sort(keys));
    }
}

using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows.Input;

namespace Locus.App
{
    /// <summary>A global shortcut such as Ctrl+Alt+Space.</summary>
    sealed class Shortcut
    {
        public static readonly Shortcut Default = new Shortcut(ModifierKeys.Control | ModifierKeys.Alt, Key.Space);

        private static readonly Dictionary<string, ModifierKeys> ModifierNames = new Dictionary<string, ModifierKeys>
        {
            { "Ctrl", ModifierKeys.Control }, { "Alt", ModifierKeys.Alt }, { "Shift", ModifierKeys.Shift }, { "Win", ModifierKeys.Windows }
        };

        private readonly ModifierKeys modifiers;
        private readonly Key key;

        private Shortcut(ModifierKeys modifiers, Key key)
        {
            this.modifiers = modifiers;
            this.key = key;
        }

        public uint VirtualKey { get { return (uint)KeyInterop.VirtualKeyFromKey(key); } }

        /// <summary>WPF and Windows use the same numbers for modifiers.</summary>
        public uint Modifiers { get { return (uint)modifiers; } }

        /// <summary>
        /// Returns null for combinations that can't work: only letters, digits, F keys and Space, and never
        /// without Ctrl, Alt or Win, because that would block normal typing everywhere.
        /// </summary>
        public static Shortcut From(ModifierKeys modifiers, Key key)
        {
            var isKey = (key >= Key.A && key <= Key.Z) || (key >= Key.D0 && key <= Key.D9)
                || (key >= Key.F1 && key <= Key.F12) || key == Key.Space;
            return isKey && (modifiers & ~ModifierKeys.Shift) != 0 ? new Shortcut(modifiers, key) : null;
        }

        public static Shortcut Parse(string text)
        {
            var parts = (text ?? "").Split('+');
            var modifiers = ModifierKeys.None;
            foreach (var name in parts.Take(parts.Length - 1))
            {
                ModifierKeys modifier;
                if (!ModifierNames.TryGetValue(name, out modifier)) return null;
                modifiers |= modifier;
            }
            var last = parts[parts.Length - 1];
            Key key;
            return Enum.TryParse(last.Length == 1 && char.IsDigit(last[0]) ? "D" + last : last, out key) ? From(modifiers, key) : null;
        }

        public override string ToString()
        {
            var names = ModifierNames.Where(m => (modifiers & m.Value) != 0).Select(m => m.Key);
            return string.Join("+", names.Concat(new[] { key >= Key.D0 && key <= Key.D9 ? key.ToString().Substring(1) : key.ToString() }));
        }
    }
}

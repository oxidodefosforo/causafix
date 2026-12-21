using System;
using System.Collections.Generic;
using System.Linq;

namespace CausaFix.Shortcuts.Input
{
    /// <summary>What a binding runs: a built-in action or a saved recipe.</summary>
    public sealed class BindingTarget : IEquatable<BindingTarget>
    {
        public BindingTarget(bool recipe, string id) { IsRecipe = recipe; Id = id ?? ""; }
        public bool IsRecipe { get; }
        public string Id { get; }
        public bool Equals(BindingTarget o) => o != null && o.IsRecipe == IsRecipe && o.Id == Id;
        public override bool Equals(object obj) => Equals(obj as BindingTarget);
        public override int GetHashCode() => (IsRecipe ? 1 : 0) ^ Id.GetHashCode();
        public override string ToString() => (IsRecipe ? "recipe:" : "action:") + Id;
    }

    /// <summary>The engine's answer to one key event. Computed in the keyboard callback: no Revit work happens here.</summary>
    public struct InputDecision
    {
        /// <summary>Swallow the event so Revit never sees it.</summary>
        public bool Suppress;
        /// <summary>Queue this target (dispatched later in a valid Revit context).</summary>
        public BindingTarget Fire;
        /// <summary>The binding that fired ("1 + 2"), for the status indication.</summary>
        public string FiredKeys;
        /// <summary>Non-modal notice (unrecognized combination…), or null.</summary>
        public string Indication;
        public static InputDecision Pass => new InputDecision();
    }

    public enum KeyGroupMode
    {
        /// <summary>Keys keep their native Revit single-key behaviour; only the key completing a combination is captured.</summary>
        PreserveNativeSingles = 0,
        /// <summary>The selected key group is captured; its singles run from CausaFixIt on release, combinations take precedence.</summary>
        ManagedKeyGroup
    }

    /// <summary>Compiled, validated bindings the engine works with.</summary>
    public sealed class EngineConfig
    {
        public KeyGroupMode Mode { get; set; }
        public HashSet<string> ManagedKeys { get; set; } = new HashSet<string>(StringComparer.Ordinal);
        /// <summary>Single-key bindings (managed keys only).</summary>
        public Dictionary<string, BindingTarget> Singles { get; set; } = new Dictionary<string, BindingTarget>(StringComparer.Ordinal);
        /// <summary>Two-key combinations by canonical key ("1+2", "Ctrl+1"); order-independent.</summary>
        public Dictionary<string, BindingTarget> Combos { get; set; } = new Dictionary<string, BindingTarget>(StringComparer.Ordinal);

        public bool IsManaged(string k) => Mode == KeyGroupMode.ManagedKeyGroup && ManagedKeys.Contains(k);
        public bool InAnyCombo(string k) => Combos.Keys.Any(c => c.Split('+').Contains(k));
    }

    /// <summary>
    /// Deterministic held-key state machine (pure; the Win32 hook only feeds it events).
    ///
    /// Managed key (in the managed group):
    ///   keydown with no other gesture key held → PENDING (suppressed);
    ///   keyup of the pending key with nothing recognized → its single action runs ONCE (on release);
    ///   a second key while one is held → if the pair is a binding it runs ONCE, both keys are consumed and the
    ///   pending single is cancelled; otherwise the gesture is ambiguous: nothing runs and a notice is shown;
    ///   after a combination or an ambiguous overlap the engine is LATCHED until every key of the gesture is up
    ///   (extra keys, re-presses and autorepeat are swallowed and run nothing).
    /// Autorepeat never runs anything. Modifiers are never swallowed and never run anything alone.
    /// Sequential taps (1 up before 2 down) are two singles.
    /// Preserve-native mode: the first key reaches Revit unchanged; only the key completing a binding is swallowed.
    /// Ineligible context (text field, dialog, other app…): pending gestures are cancelled; only the release/repeat
    /// of keys already swallowed keeps being swallowed, so Revit never receives an unbalanced key-up or stray digits.
    /// </summary>
    public sealed class HeldKeyEngine
    {
        private readonly HashSet<string> _held = new HashSet<string>(StringComparer.Ordinal);
        private readonly HashSet<string> _swallowed = new HashSet<string>(StringComparer.Ordinal);
        private readonly HashSet<string> _gesture = new HashSet<string>(StringComparer.Ordinal);
        private string _pending;
        private bool _latched;

        public EngineConfig Config { get; private set; } = new EngineConfig();

        public void Configure(EngineConfig config) { Config = config ?? new EngineConfig(); Reset(); }

        public string Pending => _pending;
        public bool Latched => _latched;
        public IReadOnlyCollection<string> Swallowed => _swallowed;
        public IReadOnlyCollection<string> Held => _held;

        /// <summary>Focus loss, document switch, pause, exception: cancel the gesture. Swallowed keys stay tracked so their key-ups stay balanced.</summary>
        public void Reset()
        {
            _held.Clear(); _gesture.Clear(); _pending = null; _latched = false;
        }

        /// <summary>Disable / shutdown: forget everything.</summary>
        public void Clear() { Reset(); _swallowed.Clear(); }

        private bool Relevant(string k) => Config.IsManaged(k) || Config.InAnyCombo(k) || Config.Singles.ContainsKey(k);

        public InputDecision KeyDown(string key, bool autoRepeat, bool eligible)
        {
            if (key == null) return InputDecision.Pass;
            bool repeat = autoRepeat || _held.Contains(key);
            if (repeat)
            {
                // a key we swallowed keeps being swallowed while it auto-repeats, whatever the context
                return new InputDecision { Suppress = _swallowed.Contains(key) };
            }
            // a fresh press of a key whose release we never saw (released in another application)
            _swallowed.Remove(key);
            _held.Add(key);
            if (KeyNames.IsModifier(key)) return InputDecision.Pass;
            if (!eligible)
            {
                if (_pending != null || _latched) { Reset(); _held.Add(key); }
                return InputDecision.Pass;
            }

            if (_latched)
            {
                if (Config.IsManaged(key) || _gesture.Count > 0 && Relevant(key)) { _gesture.Add(key); return Swallow(key); }
                return InputDecision.Pass;
            }

            var mods = _held.Where(KeyNames.IsModifier).ToList();
            var others = _held.Where(k => !KeyNames.IsModifier(k) && k != key && Relevant(k)).ToList();

            if (others.Count == 0)
            {
                // a modifier combination (Ctrl + 1) completes on this key
                if (mods.Count > 0)
                {
                    var t = Lookup(mods.Concat(new[] { key }));
                    if (t != null) return Fire(key, t, mods.Concat(new[] { key }));
                    if (Config.IsManaged(key)) return Swallow(key); // managed key under a modifier with no binding: swallowed, runs nothing
                    return InputDecision.Pass;
                }
                if (Config.IsManaged(key))
                {
                    _pending = key;
                    _gesture.Clear(); _gesture.Add(key);
                    return Swallow(key);
                }
                return InputDecision.Pass;   // first key of a preserve-native combination: Revit gets it
            }

            // overlap: one gesture key is already held
            var chord = others.Concat(new[] { key }).Concat(mods).ToList();
            var target = Lookup(chord);
            if (target != null) return Fire(key, target, chord);
            if (!Relevant(key) && others.Any(Config.IsManaged))
            {
                // an unrelated key during a managed gesture: it reaches Revit, the pending single is cancelled
                _pending = null; _latched = true;
                foreach (var k in others) _gesture.Add(k);
                return new InputDecision { Indication = KeyNames.Format(others) + " was cancelled by " + KeyNames.Display(key) + "." };
            }
            if (Config.IsManaged(key) || others.Any(Config.IsManaged))
            {
                // unrecognized managed overlap: cancel the pending single, run nothing, wait for full release
                _pending = null; _latched = true;
                foreach (var k in others) _gesture.Add(k);
                _gesture.Add(key);
                var d = Swallow(key);
                d.Indication = KeyNames.Format(others.Concat(new[] { key })) + " is not a combination: nothing was run.";
                return d;
            }
            return InputDecision.Pass;
        }

        public InputDecision KeyUp(string key, bool eligible)
        {
            if (key == null) return InputDecision.Pass;
            _held.Remove(key);
            bool wasSwallowed = _swallowed.Remove(key);
            var d = new InputDecision { Suppress = wasSwallowed };
            if (KeyNames.IsModifier(key)) { RearmIfReleased(); return d; }
            if (_pending == key && !_latched)
            {
                _pending = null;
                _gesture.Remove(key);
                if (eligible && Config.Singles.TryGetValue(key, out var t)) { d.Fire = t; d.FiredKeys = KeyNames.Display(key); }
                return d;
            }
            _gesture.Remove(key);
            RearmIfReleased();
            return d;
        }

        private void RearmIfReleased()
        {
            if (_latched && !_gesture.Any(k => _held.Contains(k))) { _latched = false; _gesture.Clear(); }
        }

        private BindingTarget Lookup(IEnumerable<string> keys)
            => Config.Combos.TryGetValue(KeyNames.Key(keys), out var t) ? t : null;

        private InputDecision Fire(string key, BindingTarget t, IEnumerable<string> chord)
        {
            _pending = null; _latched = true;
            foreach (var k in chord) if (!KeyNames.IsModifier(k)) _gesture.Add(k);
            var d = Swallow(key);
            d.Fire = t;
            d.FiredKeys = KeyNames.Format(chord);
            return d;
        }

        private InputDecision Swallow(string key)
        {
            _swallowed.Add(key);
            return new InputDecision { Suppress = true };
        }
    }
}

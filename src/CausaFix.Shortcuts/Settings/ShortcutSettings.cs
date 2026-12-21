using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.Serialization;
using System.Runtime.Serialization.Json;
using System.Text;
using CausaFix.Shortcuts.Actions;
using CausaFix.Shortcuts.Input;
using CausaFix.Shortcuts.Recipes;

namespace CausaFix.Shortcuts.Settings
{
    [DataContract]
    public sealed class ActionPreference
    {
        [DataMember(Order = 1)] public string Id { get; set; } = string.Empty;
        /// <summary>Display name in the manager (the KS name of the command never changes).</summary>
        [DataMember(Order = 2)] public string Label { get; set; } = string.Empty;
        [DataMember(Order = 3)] public bool Enabled { get; set; } = true;
        [DataMember(Order = 4)] public int Order { get; set; }
    }

    [DataContract]
    public sealed class SlotMapping
    {
        [DataMember(Order = 1)] public int Slot { get; set; }
        [DataMember(Order = 2)] public string RecipeId { get; set; } = string.Empty;
    }

    [DataContract]
    public sealed class KeyBinding
    {
        [DataMember(Order = 1)] public string Id { get; set; } = Guid.NewGuid().ToString("N");
        /// <summary>Canonical key names (see <see cref="KeyNames"/>), stored sorted.</summary>
        [DataMember(Order = 2)] public List<string> Keys { get; set; } = new List<string>();
        [DataMember(Order = 3)] public bool TargetIsRecipe { get; set; }
        [DataMember(Order = 4)] public string TargetId { get; set; } = string.Empty;
        [DataMember(Order = 5)] public bool Enabled { get; set; } = true;
        /// <summary>Reserved for an ordered "leader" mode; not supported in this version (rejected by validation).</summary>
        [DataMember(Order = 6)] public bool Ordered { get; set; }
        /// <summary>Why the binding is disabled (set by validation; never re-assigned silently).</summary>
        [DataMember(Order = 7)] public string DisabledReason { get; set; } = string.Empty;
        public KeyBinding Clone() => new KeyBinding { Id = Id, Keys = new List<string>(Keys ?? new List<string>()), TargetIsRecipe = TargetIsRecipe, TargetId = TargetId, Enabled = Enabled, Ordered = Ordered, DisabledReason = DisabledReason };
        public string KeysText => KeyNames.Format(Keys ?? new List<string>());
        public BindingTarget Target => new BindingTarget(TargetIsRecipe, TargetId);
    }

    [DataContract]
    public sealed class HeldKeyProfile
    {
        [DataMember(Order = 1)] public string Name { get; set; } = "Default";
        [DataMember(Order = 2)] public KeyGroupMode Mode { get; set; } = KeyGroupMode.PreserveNativeSingles;
        /// <summary>Keys owned by CausaFixIt in Managed mode (e.g. 1, 2, 3, 4).</summary>
        [DataMember(Order = 3)] public List<string> ManagedKeys { get; set; } = new List<string>();
        [DataMember(Order = 4)] public List<KeyBinding> Bindings { get; set; } = new List<KeyBinding>();
        /// <summary>Only "OnRelease" in this version: managed singles run when the key is released.</summary>
        [DataMember(Order = 5)] public string SingleDispatch { get; set; } = "OnRelease";
        public HeldKeyProfile Clone() => new HeldKeyProfile { Name = Name, Mode = Mode, ManagedKeys = new List<string>(ManagedKeys ?? new List<string>()), Bindings = (Bindings ?? new List<KeyBinding>()).Select(b => b.Clone()).ToList(), SingleDispatch = SingleDispatch };
    }

    /// <summary>Per-user Smart Shortcuts settings (%AppData%\CausaFix\Shortcuts\shortcuts.json). Nothing document-specific.</summary>
    [DataContract]
    public sealed class ShortcutSettings
    {
        public const int CurrentFormat = 1;
        [DataMember(Order = 1)] public int Format { get; set; } = CurrentFormat;
        [DataMember(Order = 2)] public string Kind { get; set; } = "SmartShortcuts";
        [DataMember(Order = 3)] public List<ActionPreference> Actions { get; set; } = new List<ActionPreference>();
        [DataMember(Order = 4)] public List<Recipe> Recipes { get; set; } = new List<Recipe>();
        [DataMember(Order = 5)] public List<SlotMapping> Slots { get; set; } = new List<SlotMapping>();
        /// <summary>The engine is off until the user enables it.</summary>
        [DataMember(Order = 6)] public bool HeldKeysEnabled { get; set; }
        [DataMember(Order = 7)] public List<HeldKeyProfile> HeldKeyProfiles { get; set; } = new List<HeldKeyProfile>();
        [DataMember(Order = 8)] public string ActiveHeldKeyProfile { get; set; } = "Default";

        public HeldKeyProfile ActiveProfile => HeldKeyProfiles.FirstOrDefault(p => p.Name == ActiveHeldKeyProfile) ?? HeldKeyProfiles.FirstOrDefault();

        public ShortcutSettings Normalized()
        {
            Actions = Actions ?? new List<ActionPreference>();
            Recipes = (Recipes ?? new List<Recipe>()).Where(r => r != null).ToList();
            foreach (var r in Recipes) r.Steps = r.Steps ?? new List<RecipeStep>();
            Slots = Slots ?? new List<SlotMapping>();
            HeldKeyProfiles = (HeldKeyProfiles ?? new List<HeldKeyProfile>()).Where(p => p != null).ToList();
            foreach (var p in HeldKeyProfiles)
            {
                p.ManagedKeys = (p.ManagedKeys ?? new List<string>()).Select(KeyNames.Normalize).Where(k => k != null).Distinct().ToList();
                p.Bindings = (p.Bindings ?? new List<KeyBinding>()).Where(b => b != null).ToList();
                foreach (var b in p.Bindings) b.Keys = KeyNames.Sort((b.Keys ?? new List<string>()).Select(k => KeyNames.Normalize(k) ?? ("?" + k)));
            }
            if (HeldKeyProfiles.Count == 0) HeldKeyProfiles.Add(Defaults.HeldKeys());
            // every built-in action has a preference, in catalog order
            int order = Actions.Count == 0 ? 0 : Actions.Max(a => a.Order) + 1;
            foreach (var a in ActionCatalog.All)
                if (!Actions.Any(p => p.Id == a.Id)) Actions.Add(new ActionPreference { Id = a.Id, Label = a.KsName.Replace("CausaFixIt - ", ""), Enabled = true, Order = order++ });
            Actions.RemoveAll(p => !ActionCatalog.Exists(p.Id));
            for (int i = 1; i <= ActionCatalog.SlotCount; i++) if (!Slots.Any(s => s.Slot == i)) Slots.Add(new SlotMapping { Slot = i });
            Slots = Slots.Where(s => s.Slot >= 1 && s.Slot <= ActionCatalog.SlotCount).GroupBy(s => s.Slot).Select(g => g.First()).OrderBy(s => s.Slot).ToList();
            return this;
        }

        public Recipe Recipe(string id) => Recipes.FirstOrDefault(r => r.Id == id);
    }

    public static class Defaults
    {
        /// <summary>Example profile: the combinations from the guide, DISABLED until the user reviews and enables them (they are never applied silently).</summary>
        public static HeldKeyProfile HeldKeys()
        {
            var p = new HeldKeyProfile { Name = "Default", Mode = KeyGroupMode.PreserveNativeSingles, ManagedKeys = new List<string> { "1", "2", "3", "4" } };
            void Add(string k, string action) => p.Bindings.Add(new KeyBinding { Keys = KeyNames.Parse(k), TargetId = action, Enabled = false });
            Add("1 + 2", ActionCatalog.TemplateModelCategories);
            Add("1 + 3", ActionCatalog.TemplateFilters);
            Add("1 + 4", ActionCatalog.TemplateAnnotationCategories);
            Add("2 + 3", ActionCatalog.EditCurrentTemplate);
            Add("2 + 4", ActionCatalog.CurrentViewRange);
            return p;
        }
    }

    public enum BindingState { Ok = 0, Warning, Invalid }

    public sealed class BindingCheck
    {
        public KeyBinding Binding { get; set; }
        public BindingState State { get; set; }
        public string Message { get; set; } = string.Empty;
        public string StateText => State == BindingState.Ok ? "✔ OK" : State == BindingState.Warning ? "⚠ " + Message : "✖ " + Message;
    }

    /// <summary>Validation of held-key bindings and compilation into the engine configuration.</summary>
    public static class BindingValidator
    {
        public static List<BindingCheck> Check(HeldKeyProfile p, ShortcutSettings s)
        {
            var result = new List<BindingCheck>();
            var seen = new Dictionary<string, KeyBinding>(StringComparer.Ordinal);
            var enabledSets = p.Bindings.Where(b => b.Enabled && b.Keys.All(KeyNames.IsKnown)).Select(b => KeyNames.Key(b.Keys)).ToList();
            foreach (var b in p.Bindings)
            {
                var c = new BindingCheck { Binding = b };
                result.Add(c);
                string Bad(string m) { c.State = BindingState.Invalid; c.Message = m; return m; }
                var keys = b.Keys ?? new List<string>();
                if (keys.Count == 0) { Bad("No keys recorded."); continue; }
                if (keys.Any(k => !KeyNames.IsKnown(k))) { Bad("Unsupported key " + string.Join(", ", keys.Where(k => !KeyNames.IsKnown(k)).Select(k => k.TrimStart('?'))) + " on this keyboard."); continue; }
                if (b.Ordered) { Bad("Ordered (leader) combinations are not supported in this version."); continue; }
                var plain = keys.Where(k => !KeyNames.IsModifier(k)).ToList();
                if (plain.Count == 0) { Bad("A combination needs a key that is not Ctrl, Shift or Alt."); continue; }
                if (keys.Count > 2) { Bad("Three or more keys are not enabled: there is no tested precedence over their two-key subsets."); continue; }
                if (!TargetOk(b, s, out string why)) { Bad(why); continue; }
                string set = KeyNames.Key(keys);
                if (b.Enabled && seen.TryGetValue(set, out var other)) { Bad("Same keys as another enabled binding (" + b.KeysText + ")."); continue; }
                if (b.Enabled) seen[set] = b;
                if (keys.Count == 1)
                {
                    if (p.Mode != KeyGroupMode.ManagedKeyGroup || !p.ManagedKeys.Contains(keys[0]))
                    { Bad("A single key belongs to Revit (Keyboard Shortcuts). Add it to the managed key group to run it from CausaFixIt."); continue; }
                    c.State = BindingState.Warning; c.Message = "Runs on release (managed single).";
                    continue;
                }
                if (p.Mode == KeyGroupMode.PreserveNativeSingles && plain.Count == 2)
                {
                    c.State = BindingState.Warning;
                    c.Message = "Preserve-native mode: the first key still reaches Revit. If " + KeyNames.Display(plain[0]) + " or " + KeyNames.Display(plain[1]) + " has a native single-key shortcut it runs too. Not inspected: check Revit's Keyboard Shortcuts.";
                }
                else if (plain.Count == 2 && plain.Any(k => !p.ManagedKeys.Contains(k)) && p.Mode == KeyGroupMode.ManagedKeyGroup)
                {
                    c.State = BindingState.Warning;
                    c.Message = "One key is outside the managed group: when it is pressed first it reaches Revit.";
                }
            }
            return result;
        }

        private static bool TargetOk(KeyBinding b, ShortcutSettings s, out string why)
        {
            why = "";
            if (string.IsNullOrEmpty(b.TargetId)) { why = "Assign an action or recipe."; return false; }
            if (b.TargetIsRecipe)
            {
                var r = s.Recipe(b.TargetId);
                if (r == null) { why = "The recipe no longer exists."; return false; }
                var e = RecipeValidator.Validate(r);
                if (e.Count > 0) { why = "Recipe '" + r.Name + "' is invalid: " + e[0]; return false; }
                return true;
            }
            var a = ActionCatalog.Get(b.TargetId);
            if (a == null) { why = "Unknown action '" + b.TargetId + "'."; return false; }
            var pref = s.Actions.FirstOrDefault(x => x.Id == a.Id);
            if (pref != null && !pref.Enabled) { why = "The action is disabled in the Actions list."; return false; }
            if (a.Status == SupportStatus.Unavailable) { why = "The action is unavailable."; return false; }
            return true;
        }

        /// <summary>Only enabled, valid bindings reach the engine.</summary>
        public static EngineConfig Compile(HeldKeyProfile p, ShortcutSettings s)
        {
            var cfg = new EngineConfig { Mode = p.Mode, ManagedKeys = new HashSet<string>(p.Mode == KeyGroupMode.ManagedKeyGroup ? p.ManagedKeys : new List<string>(), StringComparer.Ordinal) };
            foreach (var c in Check(p, s).Where(c => c.State != BindingState.Invalid && c.Binding.Enabled))
            {
                var keys = c.Binding.Keys;
                if (keys.Count == 1) cfg.Singles[keys[0]] = c.Binding.Target;
                else cfg.Combos[KeyNames.Key(keys)] = c.Binding.Target;
            }
            return cfg;
        }
    }

    public sealed class LoadResult
    {
        public ShortcutSettings Settings { get; set; }
        public List<string> Messages { get; } = new List<string>();
        /// <summary>The file is from a newer CausaFixIt: shown, but never overwritten.</summary>
        public bool ReadOnly { get; set; }
    }

    /// <summary>Versioned JSON store with backup before migration and recovery from malformed files.</summary>
    public sealed class ShortcutSettingsStore
    {
        public ShortcutSettingsStore(string folder) { Folder = folder; }
        public string Folder { get; }
        public string FilePath => Path.Combine(Folder, "shortcuts.json");

        private static DataContractJsonSerializer Serializer() => new DataContractJsonSerializer(typeof(ShortcutSettings), new DataContractJsonSerializerSettings { UseSimpleDictionaryFormat = true });

        public static string ToJson(ShortcutSettings s)
        {
            using (var ms = new MemoryStream())
            {
                using (var w = JsonReaderWriterFactory.CreateJsonWriter(ms, Encoding.UTF8, false, true, "  ")) Serializer().WriteObject(w, s);
                return Encoding.UTF8.GetString(ms.ToArray());
            }
        }

        public static ShortcutSettings FromJson(string json)
        {
            using (var ms = new MemoryStream(Encoding.UTF8.GetBytes(json ?? "")))
            {
                var s = (ShortcutSettings)Serializer().ReadObject(ms);
                if (s == null) throw new InvalidDataException("Empty settings.");
                if (!string.Equals(s.Kind, "SmartShortcuts", StringComparison.Ordinal)) throw new InvalidDataException("This is not a Smart Shortcuts file (kind '" + s.Kind + "').");
                return s;
            }
        }

        public LoadResult Load()
        {
            var res = new LoadResult();
            if (!File.Exists(FilePath)) { res.Settings = new ShortcutSettings().Normalized(); return res; }
            string json;
            try { json = File.ReadAllText(FilePath, Encoding.UTF8); }
            catch (Exception ex) { res.Settings = new ShortcutSettings().Normalized(); res.ReadOnly = true; res.Messages.Add("Settings could not be read (" + ex.Message + "); defaults are used and the file is left untouched."); return res; }
            ShortcutSettings s;
            try { s = FromJson(json); }
            catch (Exception ex)
            {
                string bad = Path.Combine(Folder, "shortcuts.corrupt-" + DateTime.Now.ToString("yyyyMMdd-HHmmss") + ".json");
                try { File.Copy(FilePath, bad, true); } catch (Exception) { }
                res.Settings = new ShortcutSettings().Normalized();
                res.Messages.Add("The settings file was damaged (" + ex.Message + "). A copy was kept as " + Path.GetFileName(bad) + "; defaults are used.");
                return res;
            }
            if (s.Format > ShortcutSettings.CurrentFormat)
            {
                res.ReadOnly = true;
                res.Messages.Add("The settings were saved by a newer CausaFixIt (format " + s.Format + "). They are used as far as possible and not overwritten.");
            }
            else if (s.Format < ShortcutSettings.CurrentFormat)
            {
                string bak = Path.Combine(Folder, "shortcuts.v" + s.Format + ".bak.json");
                try { File.Copy(FilePath, bak, true); } catch (Exception) { }
                s.Format = ShortcutSettings.CurrentFormat;   // format 0 (unversioned draft) → 1: same fields
                res.Messages.Add("Settings migrated to format " + ShortcutSettings.CurrentFormat + "; the previous file was kept as " + Path.GetFileName(bak) + ".");
            }
            res.Settings = s.Normalized();
            return res;
        }

        public void Save(ShortcutSettings s)
        {
            Directory.CreateDirectory(Folder);
            s.Format = ShortcutSettings.CurrentFormat;
            string tmp = FilePath + ".tmp";
            File.WriteAllText(tmp, ToJson(s), new UTF8Encoding(false));
            if (File.Exists(FilePath)) File.Replace(tmp, FilePath, null);
            else File.Move(tmp, FilePath);
        }

        /// <summary>
        /// Merges an exported file: recipes keep their ids (an id already used by a different recipe gets a new id and the
        /// name is suffixed), slot mappings are only taken for empty slots, held-key profiles with the same name are
        /// imported as "name (imported)". Nothing existing is replaced silently. Returns what happened.
        /// </summary>
        public static List<string> Merge(ShortcutSettings into, ShortcutSettings from)
        {
            var log = new List<string>();
            from = from.Normalized();
            var idMap = new Dictionary<string, string>();
            foreach (var r in from.Recipes)
            {
                var copy = r.Clone();
                var existing = into.Recipe(copy.Id);
                if (existing != null && ShortcutSettingsStore.ToJsonRecipe(existing) == ShortcutSettingsStore.ToJsonRecipe(copy)) { idMap[r.Id] = r.Id; continue; }
                if (existing != null) { copy.Id = Guid.NewGuid().ToString("N"); log.Add("Recipe '" + r.Name + "' has the id of a different local recipe: imported with a new id."); }
                if (into.Recipes.Any(x => string.Equals(x.Name, copy.Name, StringComparison.OrdinalIgnoreCase))) { copy.Name += " (imported)"; log.Add("Recipe name in use: imported as '" + copy.Name + "'."); }
                var errors = RecipeValidator.Validate(copy);
                if (errors.Count > 0) log.Add("Recipe '" + copy.Name + "' is invalid (" + errors[0] + "); imported for editing.");
                into.Recipes.Add(copy);
                idMap[r.Id] = copy.Id;
            }
            foreach (var m in from.Slots.Where(m => !string.IsNullOrEmpty(m.RecipeId)))
            {
                var mine = into.Slots.FirstOrDefault(x => x.Slot == m.Slot);
                if (mine == null || !idMap.TryGetValue(m.RecipeId, out string rid)) continue;
                if (string.IsNullOrEmpty(mine.RecipeId)) { mine.RecipeId = rid; log.Add("Slot " + m.Slot.ToString("00") + " → " + into.Recipe(rid)?.Name + "."); }
                else if (mine.RecipeId != rid) log.Add("Slot " + m.Slot.ToString("00") + " is already mapped here: kept (the imported mapping was not applied).");
            }
            foreach (var p in from.HeldKeyProfiles)
            {
                var copy = p.Clone();
                foreach (var b in copy.Bindings) if (b.TargetIsRecipe && idMap.TryGetValue(b.TargetId, out string rid)) b.TargetId = rid;
                if (into.HeldKeyProfiles.Any(x => x.Name == copy.Name))
                {
                    if (ToJsonProfile(into.HeldKeyProfiles.First(x => x.Name == copy.Name)) == ToJsonProfile(copy)) continue;
                    copy.Name += " (imported)"; log.Add("Held-key profile name in use: imported as '" + copy.Name + "'.");
                }
                foreach (var c in BindingValidator.Check(copy, into).Where(c => c.State == BindingState.Invalid && c.Binding.Enabled))
                { c.Binding.Enabled = false; c.Binding.DisabledReason = c.Message; log.Add("Binding " + c.Binding.KeysText + " disabled: " + c.Message); }
                into.HeldKeyProfiles.Add(copy);
            }
            return log;
        }

        private static string ToJsonRecipe(Recipe r) => ToJson(new ShortcutSettings { Recipes = new List<Recipe> { r } });
        private static string ToJsonProfile(HeldKeyProfile p) => ToJson(new ShortcutSettings { HeldKeyProfiles = new List<HeldKeyProfile> { p } });
    }
}

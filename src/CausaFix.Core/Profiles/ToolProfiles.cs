using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.Serialization;
using System.Runtime.Serialization.Json;
using System.Text;

namespace CausaFix.Core.Profiles
{
    /// <summary>A reusable tool profile: versioned JSON with an explicit kind ("ProjectSetup", "RoomZoneData" …).</summary>
    public interface IToolProfile
    {
        int Format { get; set; }
        string Kind { get; set; }
        string Name { get; set; }
        DateTime ModifiedUtc { get; set; }
    }

    /// <summary>
    /// Profiles of one kind in their own folder (one JSON file per profile). Shared by the tools; each tool keeps its own
    /// kind, folder and validation. Names are unique (case-insensitive); nothing is overwritten silently: Save of a new
    /// profile with an existing name, Rename onto an existing name and Import of a conflicting name all fail unless the
    /// caller asks to overwrite.
    /// </summary>
    public sealed class ToolProfileStore<T> where T : class, IToolProfile
    {
        private readonly string _kind;
        private readonly int _currentFormat;
        public string Folder { get; }

        public ToolProfileStore(string folder, string kind, int currentFormat)
        {
            Folder = folder; _kind = kind; _currentFormat = currentFormat;
        }

        private static DataContractJsonSerializer Serializer() => new DataContractJsonSerializer(typeof(T), new DataContractJsonSerializerSettings { UseSimpleDictionaryFormat = true });

        public static string ToJson(T p)
        {
            using (var ms = new MemoryStream())
            {
                using (var w = JsonReaderWriterFactory.CreateJsonWriter(ms, Encoding.UTF8, false, true, "  ")) Serializer().WriteObject(w, p);
                return Encoding.UTF8.GetString(ms.ToArray());
            }
        }

        /// <summary>Reads and validates a profile (kind, format, name).</summary>
        public T FromJson(string json)
        {
            T p;
            try
            {
                using (var ms = new MemoryStream(Encoding.UTF8.GetBytes(json ?? ""))) p = (T)Serializer().ReadObject(ms);
            }
            catch (Exception ex) { throw new InvalidDataException("Not a valid profile file: " + ex.Message, ex); }
            if (p == null) throw new InvalidDataException("Empty profile.");
            if (!string.Equals(p.Kind, _kind, StringComparison.Ordinal)) throw new InvalidDataException("This file is a '" + (p.Kind ?? "unknown") + "' profile, not a '" + _kind + "' profile.");
            if (p.Format > _currentFormat) throw new InvalidDataException("Profile format " + p.Format + " is newer than this version of CausaFixIt supports (" + _currentFormat + ").");
            if (p.Format < 1) throw new InvalidDataException("Profile format is missing.");
            if (string.IsNullOrWhiteSpace(p.Name)) throw new InvalidDataException("The profile has no name.");
            return p;
        }

        public static string SafeFileName(string name)
        {
            var bad = Path.GetInvalidFileNameChars();
            var s = new string((name ?? "").Trim().Select(c => bad.Contains(c) ? '_' : c).ToArray());
            return s.Length == 0 ? "profile" : s;
        }

        private string PathFor(string name) => Path.Combine(Folder, SafeFileName(name) + ".json");

        public List<string> Names(List<string> errors = null)
        {
            var list = new List<string>();
            if (!Directory.Exists(Folder)) return list;
            foreach (var f in Directory.GetFiles(Folder, "*.json"))
            {
                try { list.Add(FromJson(File.ReadAllText(f, Encoding.UTF8)).Name); }
                catch (Exception ex) { errors?.Add(Path.GetFileName(f) + ": " + ex.Message); }
            }
            return list.OrderBy(n => n, StringComparer.CurrentCultureIgnoreCase).ToList();
        }

        public bool Exists(string name) => File.Exists(PathFor(name));

        public T Load(string name) => FromJson(File.ReadAllText(PathFor(name), Encoding.UTF8));

        /// <summary>Saves; with <paramref name="allowOverwrite"/> false an existing profile of that name is an error.</summary>
        public void Save(T p, bool allowOverwrite)
        {
            if (string.IsNullOrWhiteSpace(p.Name)) throw new InvalidOperationException("Enter a profile name.");
            if (!allowOverwrite && Exists(p.Name)) throw new InvalidOperationException("A profile named '" + p.Name + "' already exists.");
            p.Kind = _kind;
            p.Format = _currentFormat;
            p.ModifiedUtc = DateTime.UtcNow;
            Directory.CreateDirectory(Folder);
            string path = PathFor(p.Name), tmp = path + ".tmp";
            File.WriteAllText(tmp, ToJson(p), new UTF8Encoding(false));
            if (File.Exists(path)) File.Replace(tmp, path, null); else File.Move(tmp, path);
        }

        public void Delete(string name) { if (Exists(name)) File.Delete(PathFor(name)); }

        public void Rename(string oldName, string newName)
        {
            if (string.Equals(SafeFileName(oldName), SafeFileName(newName), StringComparison.OrdinalIgnoreCase) && !string.Equals(oldName, newName, StringComparison.Ordinal))
            {
                var same = Load(oldName); same.Name = newName; Save(same, true); return;
            }
            if (Exists(newName)) throw new InvalidOperationException("A profile named '" + newName + "' already exists.");
            var p = Load(oldName);
            p.Name = newName;
            Save(p, false);
            Delete(oldName);
        }

        public T Duplicate(string name, string newName, Func<T, T> clone)
        {
            if (Exists(newName)) throw new InvalidOperationException("A profile named '" + newName + "' already exists.");
            var p = clone(Load(name));
            p.Name = newName;
            Save(p, false);
            return p;
        }

        /// <summary>Reads a file to import. Its name may collide: the caller decides (rename / overwrite / cancel).</summary>
        public T ReadFile(string file) => FromJson(File.ReadAllText(file, Encoding.UTF8));

        public void Export(T p, string file) => File.WriteAllText(file, ToJson(p), new UTF8Encoding(false));

        /// <summary>"Name (2)", "Name (3)" … the first free name.</summary>
        public string FreeName(string name)
        {
            if (!Exists(name)) return name;
            for (int i = 2; ; i++) { string n = name + " (" + i + ")"; if (!Exists(n)) return n; }
        }
    }
}

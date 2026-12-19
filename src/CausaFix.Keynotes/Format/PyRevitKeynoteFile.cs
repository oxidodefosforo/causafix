using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using CausaFix.Keynotes.Model;

namespace CausaFix.Keynotes.Format
{
    /// <summary>A lock row of a pyRevit keynote file (DeffrelDB table txn_db/locks_table).</summary>
    public sealed class PyRevitLock
    {
        public string Id { get; set; } = string.Empty;
        public string Source { get; set; } = string.Empty;
        public string Requester { get; set; } = string.Empty;
        public string ConnectionId { get; set; } = string.Empty;
        /// <summary>Locked database ("" = the whole data store).</summary>
        public string Db { get; set; } = string.Empty;
        /// <summary>Locked table ("" = the whole database).</summary>
        public string Table { get; set; } = string.Empty;
        /// <summary>Locked record key ("" = the whole table).</summary>
        public string RecordKey { get; set; } = string.Empty;

        public string Describe()
        {
            string what = Db.Length == 0 ? "the whole file" : Table.Length == 0 ? "database " + Db : RecordKey.Length == 0 ? "table " + Table : "'" + RecordKey + "'";
            return what + " locked by " + (Requester.Length > 0 ? Requester : "another user") + (Source.Length > 0 ? " (" + Source + ")" : "");
        }
    }

    /// <summary>One table section of the file: its header line and the indices of its record lines.</summary>
    public sealed class PyRevitTable
    {
        public string Db { get; set; } = string.Empty;
        public string Name { get; set; } = string.Empty;
        public int HeaderLine { get; set; }
        public string Separator { get; set; } = "\t";
        public bool Hidden { get; set; }
        public List<string> Fields { get; } = new List<string>();
        public string KeyField { get; set; } = string.Empty;
        public List<int> RecordLines { get; } = new List<int>();

        public int FieldIndex(string name, int fallback)
        {
            int i = Fields.IndexOf(name);
            return i >= 0 ? i : fallback;
        }
    }

    /// <summary>
    /// The structure of a pyRevit keynote file as written by pyRevit's Keynote Manager (DeffrelDB "txt" data store):
    /// metadata lines (# … @datastore / @db / @table), the categories and keynotes tables, the internal locks table and
    /// anything else, line by line. Written for CausaFixIt from the observed file layout; no pyRevit code is used.
    /// </summary>
    public sealed class PyRevitKeynoteFile
    {
        public const string KeynotesDb = "keynotesdb";
        public const string CategoriesTable = "categories";
        public const string KeynotesTable = "keynotes";
        public const string LocksDb = "txn_db";
        public const string LocksTable = "locks_table";

        public List<string> Lines { get; } = new List<string>();
        public string NewLine { get; set; } = "\r\n";
        public bool TrailingNewLine { get; set; }
        public List<PyRevitTable> Tables { get; } = new List<PyRevitTable>();
        public List<PyRevitLock> Locks { get; } = new List<PyRevitLock>();
        public KeynoteLibrary Library { get; } = new KeynoteLibrary();
        /// <summary>Why the file cannot be written by the adapter ("" = writable structure).</summary>
        public string Unsupported { get; set; } = string.Empty;

        public PyRevitTable Categories => Find(CategoriesTable);
        public PyRevitTable Keynotes => Find(KeynotesTable);

        /// <summary>The table in database keynotesdb (or, in files without @db lines, the only table with that name).</summary>
        private PyRevitTable Find(string name)
            => Tables.FirstOrDefault(t => t.Db == KeynotesDb && t.Name == name) ?? Tables.FirstOrDefault(t => t.Db.Length == 0 && t.Name == name);

        private static readonly Regex Token = new Regex(@"@(?<tag>[A-Za-z]+)\((?<val>[^)]*)\)", RegexOptions.Compiled);
        private const string Null = "NULL";

        /// <summary>A "# … @datastore(…) / @db(…) / @table(…)" metadata line.</summary>
        public static bool IsMetadata(string line)
            => line.StartsWith("#", StringComparison.Ordinal) && (line.Contains("@datastore(") || line.Contains("@db(") || line.Contains("@table("));

        public static bool LooksLikePyRevit(IEnumerable<string> lines) => lines.Any(IsMetadata);

        private static string Decode(string v)
            => v.Replace("\"", "").Replace("&quot;", "\"").Replace("\\t", "\t").Replace("&#64;", "@").Replace("&#40;", "(").Replace("&#41;", ")");

        private static string NameOf(string keyValue)
        {
            int c = keyValue.IndexOf(':');
            return Decode(c >= 0 ? keyValue.Substring(0, c) : keyValue).Trim();
        }

        public static PyRevitKeynoteFile Parse(string text)
        {
            var f = new PyRevitKeynoteFile();
            f.NewLine = text.IndexOf("\r\n", StringComparison.Ordinal) >= 0 || text.IndexOf('\n') < 0 ? "\r\n" : "\n";
            f.TrailingNewLine = text.EndsWith("\n", StringComparison.Ordinal);
            var body = f.TrailingNewLine ? text.Substring(0, text.Length - (text.EndsWith("\r\n", StringComparison.Ordinal) ? 2 : 1)) : text;
            f.Lines.AddRange(body.Replace("\r\n", "\n").Replace('\r', '\n').Split('\n'));

            string db = string.Empty;
            PyRevitTable current = null;
            for (int i = 0; i < f.Lines.Count; i++)
            {
                string line = f.Lines[i];
                if (IsMetadata(line))
                {
                    current = null;
                    var tokens = Token.Matches(line).Cast<Match>().Select(m => (Tag: m.Groups["tag"].Value, Val: m.Groups["val"].Value)).ToList();
                    var dbTok = tokens.FirstOrDefault(t => t.Tag == "db");
                    if (dbTok.Tag != null) { db = NameOf(dbTok.Val); continue; }
                    var tableTok = tokens.FirstOrDefault(t => t.Tag == "table");
                    if (tableTok.Tag == null) { db = string.Empty; continue; }   // @datastore
                    current = new PyRevitTable { Db = db, Name = NameOf(tableTok.Val), HeaderLine = i };
                    bool afterKey = false;
                    foreach (var (tag, val) in tokens)
                    {
                        switch (tag)
                        {
                            case "sep": { string s = Decode(val); current.Separator = s.Length > 0 ? s : "\t"; break; }
                            case "internal": current.Hidden = Decode(val).Trim() == "yes"; break;
                            case "key": current.KeyField = Decode(val).Trim(); afterKey = true; break;
                            case "table": case "tags": case "history": case "encap": case "headers": case "wire": break;
                            default: if (afterKey) current.Fields.Add(NameOf(val)); break;
                        }
                    }
                    if (current.KeyField == "none") current.KeyField = string.Empty;
                    f.Tables.Add(current);
                    continue;
                }
                if (current == null) continue;
                if (current.Hidden ? line.StartsWith("#", StringComparison.Ordinal) : line.Length > 0 && !line.StartsWith("#", StringComparison.Ordinal))
                    current.RecordLines.Add(i);
            }

            var cats = f.Categories;
            var notes = f.Keynotes;
            if (cats == null || notes == null) f.Unsupported = "The pyRevit file has no '" + (cats == null ? CategoriesTable : KeynotesTable) + "' table in database '" + KeynotesDb + "'.";
            if (cats != null)
            {
                int k = cats.FieldIndex("cat_key", 0), t = cats.FieldIndex("cat_title", 1);
                foreach (int li in cats.RecordLines)
                {
                    var v = Split(f.Lines[li], cats);
                    f.Library.Records.Add(new KeynoteRecord { Key = Val(v, k), Text = Val(v, t) });
                }
            }
            if (notes != null)
            {
                int k = notes.FieldIndex("keynote_key", 0), t = notes.FieldIndex("keynote_text", 1), p = notes.FieldIndex("parent_key", 2);
                foreach (int li in notes.RecordLines)
                {
                    var v = Split(f.Lines[li], notes);
                    f.Library.Records.Add(new KeynoteRecord { Key = Val(v, k), Text = Val(v, t), ParentKey = Val(v, p) });
                }
            }
            var locks = f.Tables.FirstOrDefault(t => t.Db == LocksDb && t.Name == LocksTable);
            if (locks != null)
            {
                int iId = locks.FieldIndex("lock_uuid", 0), iSrc = locks.FieldIndex("lock_source", 1), iReq = locks.FieldIndex("lock_requester", 2), iConn = locks.FieldIndex("lock_conn_uuid", 3),
                    iDb = locks.FieldIndex("lock_dbname", 4), iTab = locks.FieldIndex("lock_tablename", 5), iRec = locks.FieldIndex("lock_recordkey", 6);
                foreach (int li in locks.RecordLines)
                {
                    var v = Split(f.Lines[li], locks);
                    f.Locks.Add(new PyRevitLock { Id = Val(v, iId), Source = Val(v, iSrc), Requester = Val(v, iReq), ConnectionId = Val(v, iConn), Db = Val(v, iDb), Table = Val(v, iTab), RecordKey = Val(v, iRec) });
                }
            }
            return f;
        }

        private static string[] Split(string line, PyRevitTable t)
        {
            if (t.Hidden && line.StartsWith("# ", StringComparison.Ordinal)) line = line.Substring(2);
            else if (t.Hidden && line.StartsWith("#", StringComparison.Ordinal)) line = line.Substring(1);
            return line.Split(new[] { t.Separator }, StringSplitOptions.None);
        }

        private static string Val(string[] v, int i) => i >= 0 && i < v.Length && v[i] != Null ? v[i] : string.Empty;

        /// <summary>Locks that stop a change to <paramref name="key"/> in <paramref name="table"/> (every lock row belongs to another session: CausaFixIt holds none).</summary>
        public IEnumerable<PyRevitLock> Blocking(string table, string key)
            => Locks.Where(l => l.Db.Length == 0
                             || (l.Db == KeynotesDb && (l.Table.Length == 0 || (l.Table == table && (l.RecordKey.Length == 0 || l.RecordKey == key)))));

        /// <summary>
        /// The file with <paramref name="lib"/> as its keynote content. Only the record lines of the categories and keynotes
        /// tables change: metadata, the locks table and any other line stay byte for byte. Records are matched by key: an
        /// unchanged record keeps its exact line and position; a changed one is replaced in place; new ones are added at
        /// the end of their table; deleted ones are removed. Roots go to categories, children to keynotes.
        /// <paramref name="blocked"/> lists changes refused because pyRevit has them locked (then nothing should be written).
        /// </summary>
        public string Compose(KeynoteLibrary lib, out List<string> blocked)
        {
            blocked = new List<string>();
            if (Unsupported.Length > 0) throw new InvalidOperationException(Unsupported);
            var cats = Categories;
            var notes = Keynotes;
            var wantRoots = lib.Records.Where(r => r.IsRoot).ToList();
            var wantNotes = lib.Records.Where(r => !r.IsRoot).ToList();

            var replace = new Dictionary<int, List<string>>();   // header or record line index → lines that replace it (empty = drop)
            void Table(PyRevitTable t, List<KeynoteRecord> want, Func<KeynoteRecord, string[], string[]> build, int keyIdx, List<string> blockedOut)
            {
                var wantByKey = want.GroupBy(r => r.Key).ToDictionary(g => g.Key, g => g.First(), StringComparer.Ordinal);
                var done = new HashSet<string>(StringComparer.Ordinal);
                foreach (int li in t.RecordLines)
                {
                    var old = Split(Lines[li], t);
                    string key = Val(old, keyIdx);
                    if (wantByKey.TryGetValue(key, out var rec) && done.Add(key))
                    {
                        var values = build(rec, old);
                        string line = string.Join(t.Separator, values);
                        if (line != Lines[li])
                        {
                            replace[li] = new List<string> { line };
                            foreach (var l in Blocking(t.Name, key)) blockedOut.Add("Change to " + l.Describe());
                        }
                    }
                    else
                    {
                        replace[li] = new List<string>();
                        foreach (var l in Blocking(t.Name, key)) blockedOut.Add("Removal of " + l.Describe());
                    }
                }
                var added = want.Where(r => !done.Contains(r.Key)).Select(r => string.Join(t.Separator, build(r, null))).ToList();
                foreach (var r in want.Where(r => !done.Contains(r.Key)))
                    foreach (var l in Blocking(t.Name, r.Key)) blockedOut.Add("Addition of '" + r.Key + "': " + l.Describe());
                if (added.Count > 0)
                {
                    int anchor = t.RecordLines.Count > 0 ? t.RecordLines.Last() : t.HeaderLine;
                    if (!replace.TryGetValue(anchor, out var list)) { list = new List<string> { Lines[anchor] }; replace[anchor] = list; }
                    list.AddRange(added);
                }
            }

            int ck = cats.FieldIndex("cat_key", 0), ct = cats.FieldIndex("cat_title", 1);
            Table(cats, wantRoots, (r, old) =>
            {
                var v = Template(old, cats.Fields.Count, Math.Max(ck, ct) + 1);
                v[ck] = r.Key; v[ct] = r.Text;
                return v;
            }, ck, blocked);
            int nk = notes.FieldIndex("keynote_key", 0), nt = notes.FieldIndex("keynote_text", 1), np = notes.FieldIndex("parent_key", 2);
            Table(notes, wantNotes, (r, old) =>
            {
                var v = Template(old, notes.Fields.Count, Math.Max(nk, Math.Max(nt, np)) + 1);
                v[nk] = r.Key; v[nt] = r.Text; v[np] = string.IsNullOrEmpty(r.ParentKey) ? Null : r.ParentKey;
                return v;
            }, nk, blocked);

            var outLines = new List<string>(Lines.Count + 16);
            for (int i = 0; i < Lines.Count; i++)
            {
                if (replace.TryGetValue(i, out var rep)) outLines.AddRange(rep);
                else outLines.Add(Lines[i]);
            }
            var sb = new StringBuilder();
            for (int i = 0; i < outLines.Count; i++)
            {
                if (i > 0) sb.Append(NewLine);
                sb.Append(outLines[i]);
            }
            if (TrailingNewLine) sb.Append(NewLine);
            return sb.ToString();
        }

        /// <summary>Existing values (other fields kept) or NULLs for a new record.</summary>
        private static string[] Template(string[] old, int fieldCount, int min)
        {
            int n = Math.Max(Math.Max(fieldCount, min), old?.Length ?? 0);
            var v = new string[n];
            for (int i = 0; i < n; i++) v[i] = old != null && i < old.Length ? old[i] : Null;
            return v;
        }
    }
}

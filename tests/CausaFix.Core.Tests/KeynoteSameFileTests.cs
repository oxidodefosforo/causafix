using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using CausaFix.Keynotes.Editing;
using CausaFix.Keynotes.Execution;
using CausaFix.Keynotes.Files;
using CausaFix.Keynotes.Format;
using CausaFix.Keynotes.Model;

namespace CausaFix.Core.Tests
{
    /// <summary>
    /// The selected TXT is the library: open it, edit it, and Save writes to that same path (standard Revit TXT and
    /// pyRevit DeffrelDB files), never through a new file, Save As or an import.
    /// </summary>
    public static class KeynoteSameFileTests
    {
        private static void Run(System.Threading.Tasks.Task t) => t.GetAwaiter().GetResult();

        private static string Text(string path) => KeynoteFormat.Decode(File.ReadAllBytes(path), out _);

        // ------------------------------------------------------------------ standard Revit TXT

        [Test]
        public static void OpenedUnlinkedTxtIsEditedAndSavedAtTheSamePath()
        {
            using (var s = new KeynoteSandbox())
            {
                string other = s.Write("Model_Keynotes.txt", "X\tOTHER\r\n");
                s.Gw.TablePath = other;
                Run(s.Gw.Reload(new List<KeyRename>()));
                string company = s.Write("Company_Keynotes.txt", "A\tARCHITECTURAL\r\nA-01\tEXISTING TEXT\tA\r\n", KeynoteEncoding.Ansi1252);
                byte[] otherBefore = File.ReadAllBytes(other);

                var vm = s.Vm();
                Assert.Equal(other, vm.FilePath, "the model's file opens first");
                s.Dlg.Paths.Enqueue(company);
                Run(vm.OpenFileCommand.ExecuteAsync());
                Assert.Equal(company, vm.FilePath);
                Assert.True(vm.CanEdit, "editable right after Open: " + vm.ReadOnlyReason);
                Assert.False(vm.IsLinked);
                Assert.Equal(0, s.Gw.Calls.Count(c => c == "LinkFile"), "Open does not link or ask to link");
                Assert.True(vm.NewGroupCommand.CanExecute(null));

                s.Dlg.Forms.Enqueue(FakeKeynoteDialogs.Answer("E", "ELECTRICAL"));
                vm.NewGroupCommand.Execute(null);
                s.Dlg.Forms.Enqueue(FakeKeynoteDialogs.Answer("E-LTG", "LIGHTING"));
                vm.NewSubgroupCommand.Execute(null);
                s.Dlg.Forms.Enqueue(FakeKeynoteDialogs.Answer("E-LTG-001", "PROVIDE LUMINAIRE."));
                vm.NewKeynoteCommand.Execute(null);
                vm.Select("A-01");
                s.Dlg.Forms.Enqueue(FakeKeynoteDialogs.Answer(null, "UPDATED TEXT"));
                vm.EditCommand.Execute(null);

                int pathsBefore = s.Dlg.Paths.Count;
                Assert.True(vm.SaveAsync(false).GetAwaiter().GetResult(), string.Join(";", s.Dlg.Errors));
                Assert.Equal(company, vm.FilePath, "same path after Save");
                Assert.Equal(pathsBefore, s.Dlg.Paths.Count, "no file dialog (New file / Save as) was shown");
                Assert.Equal("Company_Keynotes.txt|Model_Keynotes.txt", string.Join("|", Directory.GetFiles(s.Root, "*.txt").Select(Path.GetFileName).OrderBy(x => x)), "no other library file created");
                Assert.True(otherBefore.SequenceEqual(File.ReadAllBytes(other)), "the model's file is untouched");

                var disk = KeynoteFormat.Read(File.ReadAllBytes(company));     // independent read
                Assert.Equal("UPDATED TEXT", disk.Library.Find("A-01").Text);
                Assert.Equal("E-LTG", disk.Library.Find("E-LTG-001").ParentKey);
                Assert.Equal(5, disk.Library.Records.Count);
                Assert.Equal(KeynoteEncoding.Ansi1252, disk.Encoding, "encoding kept");
                Assert.Contains("\r\n", Text(company));

                // Save again without edits: nothing duplicated, no dialog.
                Assert.True(vm.SaveAsync(false).GetAwaiter().GetResult());
                Assert.Equal(5, KeynoteFormat.Read(File.ReadAllBytes(company)).Library.Records.Count, "no duplicates");
                Assert.Equal(pathsBefore, s.Dlg.Paths.Count);

                // Save & Reload of an unlinked file offers to link that same file (no replacement file).
                vm.Select("E-LTG-001");
                s.Dlg.Forms.Enqueue(FakeKeynoteDialogs.Answer(null, "PROVIDE LED LUMINAIRE."));
                vm.EditCommand.Execute(null);
                s.Dlg.Confirms.Enqueue(true);
                Assert.True(vm.SaveAsync(true).GetAwaiter().GetResult(), string.Join(";", s.Dlg.Errors));
                Assert.Equal(company, s.Gw.TablePath, "the selected file itself is linked");
                Assert.True(vm.IsLinked);
                Assert.True(s.Gw.LoadedEntries.Any(e => e.Key == "E-LTG-001" && e.Text == "PROVIDE LED LUMINAIRE."), "Revit loaded the saved text");
                Assert.Equal(company, vm.FilePath);

                var reopened = s.Vm();
                Assert.Equal(company, reopened.FilePath, "the linked path persists");
                Assert.Equal("PROVIDE LED LUMINAIRE.", reopened.Draft.Current.Find("E-LTG-001").Text);
            }
        }

        [Test]
        public static void DecliningTheLinkStillSavesAndKeepsEditing()
        {
            using (var s = new KeynoteSandbox())
            {
                string p = s.Write("lib.txt", "A\tA\r\n");
                var vm = s.Vm();
                s.Dlg.Paths.Enqueue(p);
                Run(vm.OpenFileCommand.ExecuteAsync());
                s.Dlg.Forms.Enqueue(FakeKeynoteDialogs.Answer("B", "B"));
                vm.NewGroupCommand.Execute(null);
                s.Dlg.Confirms.Enqueue(false);                 // do not link
                Assert.True(vm.SaveAsync(true).GetAwaiter().GetResult());
                Assert.True(KeynoteFormat.Read(File.ReadAllBytes(p)).Library.Contains("B"), "saved to the file");
                Assert.False(vm.IsLinked);
                Assert.True(vm.CanEdit, "editing still available");
                Assert.Equal(0, s.Gw.Calls.Count(c => c == "LinkFile"));
            }
        }

        [Test]
        public static void ImportMergesIntoTheActiveFileWithoutSwitchingDestination()
        {
            using (var s = new KeynoteSandbox())
            {
                string p = s.Write("lib.txt", "A\tA\r\n");
                string src = s.Write("source.txt", "A\tA\r\nB\tB\r\n");
                byte[] srcBefore = File.ReadAllBytes(src);
                s.Gw.TablePath = p;
                var vm = s.Vm();
                s.Dlg.Paths.Enqueue(src);
                Run(vm.ImportCommand.ExecuteAsync());
                Assert.Equal(p, vm.FilePath, "destination unchanged");
                Assert.True(vm.SaveAsync(false).GetAwaiter().GetResult());
                Assert.True(KeynoteFormat.Read(File.ReadAllBytes(p)).Library.Contains("B"));
                Assert.True(srcBefore.SequenceEqual(File.ReadAllBytes(src)), "import source untouched");
            }
        }

        [Test]
        public static void DeniedWriteKeepsTheDraftAndTheOriginal()
        {
            using (var s = new KeynoteSandbox())
            {
                string p = s.Write("lib.txt", "A\tA\r\n");
                s.Gw.TablePath = p;
                var vm = s.Vm();
                s.Dlg.Forms.Enqueue(FakeKeynoteDialogs.Answer("B", "B"));
                vm.NewGroupCommand.Execute(null);
                byte[] before = File.ReadAllBytes(p);
                File.SetAttributes(p, FileAttributes.ReadOnly);
                try
                {
                    Assert.False(vm.SaveAsync(false).GetAwaiter().GetResult(), "no false success");
                    Assert.True(before.SequenceEqual(File.ReadAllBytes(p)), "original unchanged");
                    Assert.True(vm.IsDirty, "draft kept");
                    Assert.True(s.Dlg.Errors.Any(e => e.Contains("read-only")), "actual cause reported: " + string.Join(";", s.Dlg.Errors));
                    Assert.Equal(1, Directory.GetFiles(s.Root, "*.txt").Length, "no substitute library");
                }
                finally { File.SetAttributes(p, FileAttributes.Normal); }
            }
        }

        // ------------------------------------------------------------------ pyRevit (DeffrelDB) files

        /// <summary>A keynote file laid out as pyRevit's Keynote Manager writes it (UTF-16 with BOM, CRLF, no final newline).</summary>
        public static string PyRevitText(IEnumerable<string> lockRows = null, string extraNote = null)
        {
            var lines = new List<string>
            {
                "# @datastore(\"txt\") @source(\"C:\\Standards\\Company_Keynotes.txt\") @version(\"0.1\") @encoding(\"UTF-16\")",
                "# ===================== @db(txn_db:\"Transaction DB\")",
                "# --------------------- @table(locks_table:\"Connection Locks\") @sep(\"\\t\") @internal(yes) @tags(no) @history(no) @encap(no) @headers(no) @key(lock_uuid) @uuid(lock_uuid:\"\") @text(lock_source:\"\") @text(lock_requester:\"\") @uuid(lock_conn_uuid:\"\") @text(lock_dbname:\"\") @text(lock_tablename:\"\") @text(lock_recordkey:\"\")",
            };
            lines.AddRange(lockRows ?? Enumerable.Empty<string>());
            lines.AddRange(new[]
            {
                "# ===================== @db(keynotesdb:\"pyRevit Keynotes Manager DB\")",
                "# --------------------- @table(categories:\"Root Keynotes Table\") @sep(\"\\t\") @internal(no) @tags(no) @history(no) @encap(no) @headers(no) @key(cat_key) @text(cat_key:\"\") @text(cat_title:\"\")",
                "A\tARCHITECTURAL",
                "E\tELECTRICAL",
                "# --------------------- @table(keynotes:\"Keynotes Table\") @sep(\"\\t\") @internal(no) @tags(no) @history(no) @encap(no) @headers(no) @key(keynote_key) @text(keynote_key:\"\") @text(keynote_text:\"\") @text(parent_key:\"\") @wire(parent_key:cat_key) @wire(parent_key:keynote_key)",
                "A-01\tEXISTING WALL\tA",
                "E-1\tFIRST\tE",
                "E-2\tSECOND\tE",
            });
            if (extraNote != null) lines.Add(extraNote);
            return string.Join("\r\n", lines);
        }

        public static string LockRow(string requester, string table, string key)
            => "# " + Guid.NewGuid().ToString("N").Substring(0, 8) + "\tpyRevit\t" + requester + "\t" + Guid.NewGuid().ToString("N").Substring(0, 8) + "\tkeynotesdb\t" + table + "\t" + (key ?? "NULL");

        private static string WritePy(KeynoteSandbox s, string name, string text)
        {
            string p = s.P(name);
            File.WriteAllBytes(p, KeynoteFormat.Encode(text, KeynoteEncoding.Utf16LeBom, out _));
            return p;
        }

        [Test]
        public static void PyRevitFileIsParsedWithItsLocks()
        {
            var f = PyRevitKeynoteFile.Parse(PyRevitText(new[] { LockRow("maria", "keynotes", "E-1") }));
            Assert.Equal("", f.Unsupported);
            Assert.Equal("A|E|A-01|E-1|E-2", string.Join("|", f.Library.Records.Select(r => r.Key)));
            Assert.Equal("E", f.Library.Find("E-1").ParentKey);
            Assert.Equal(1, f.Locks.Count);
            Assert.Equal("maria", f.Locks[0].Requester);
            Assert.Equal("E-1", f.Locks[0].RecordKey);
            Assert.False(f.TrailingNewLine);
            Assert.Equal(1, f.Blocking("keynotes", "E-1").Count());
            Assert.Equal(0, f.Blocking("keynotes", "E-2").Count());
        }

        [Test]
        public static void PyRevitFileIsEditedInPlaceKeepingItsStructure()
        {
            using (var s = new KeynoteSandbox())
            {
                string lockRow = LockRow("maria", "keynotes", "A-01");
                string p = WritePy(s, "Company_Keynotes.txt", PyRevitText(new[] { lockRow }));
                s.Gw.TablePath = p;
                Run(s.Gw.Reload(new List<KeyRename>()));
                var vm = s.Vm();
                Assert.True(vm.IsPyRevitFile);
                Assert.True(vm.CanEdit, "pyRevit file editable: " + vm.ReadOnlyReason);

                s.Dlg.Forms.Enqueue(FakeKeynoteDialogs.Answer("M", "MECHANICAL"));
                vm.NewGroupCommand.Execute(null);
                s.Dlg.Forms.Enqueue(FakeKeynoteDialogs.Answer("M-1", "DUCT"));
                vm.NewKeynoteCommand.Execute(null);
                vm.Select("E-2");
                s.Dlg.Forms.Enqueue(FakeKeynoteDialogs.Answer(null, "SECOND, EDITED"));
                vm.EditCommand.Execute(null);
                Assert.True(vm.SaveAsync(true).GetAwaiter().GetResult(), string.Join(";", s.Dlg.Errors));
                Assert.Equal(p, vm.FilePath);

                byte[] bytes = File.ReadAllBytes(p);
                Assert.True(bytes[0] == 0xFF && bytes[1] == 0xFE, "UTF-16 LE BOM kept");
                string text = Text(p);
                Assert.False(text.EndsWith("\n", StringComparison.Ordinal), "no final newline, as pyRevit writes");
                var lines = text.Split(new[] { "\r\n" }, StringSplitOptions.None);
                var original = PyRevitText(new[] { lockRow }).Split(new[] { "\r\n" }, StringSplitOptions.None);
                foreach (var meta in original.Where(l => l.StartsWith("#", StringComparison.Ordinal)))
                    Assert.True(lines.Contains(meta), "metadata / lock row kept: " + meta);
                Assert.True(lines.Contains("A-01\tEXISTING WALL\tA"), "unchanged record kept as is");
                Assert.True(lines.Contains("E-2\tSECOND, EDITED\tE"), "record replaced by key");
                Assert.True(lines.Contains("M\tMECHANICAL"), "new root goes to the categories table");
                Assert.True(lines.Contains("M-1\tDUCT\tM"), "new keynote goes to the keynotes table");
                Assert.True(Array.IndexOf(lines, "M\tMECHANICAL") < Array.FindIndex(lines, l => l.Contains("@table(keynotes:")), "M inside categories");
                Assert.Equal(1, lines.Count(l => l.StartsWith("E-2\t", StringComparison.Ordinal)), "no duplicate");

                var back = KeynoteFormat.Read(bytes);
                Assert.True(back.IsDeffrelDb, "still a pyRevit file");
                Assert.Equal("SECOND, EDITED", back.Library.Find("E-2").Text);
                Assert.Equal(1, back.PyRevit.Locks.Count, "pyRevit's lock row survived");
                Assert.False(File.Exists(KeynoteFileStore.PyRevitLockPath(p)), "our write sidecar was removed");
                Assert.True(s.Gw.LoadedEntries.Any(e => e.Key == "M-1"), "Revit reloaded the same file");

                // Save again without edits: byte-identical.
                Assert.True(vm.SaveAsync(false).GetAwaiter().GetResult());
                Assert.True(bytes.SequenceEqual(File.ReadAllBytes(p)), "nothing rewritten, nothing duplicated");
            }
        }

        [Test]
        public static void PyRevitRecordLocksBlockOnlyTheLockedKeynotes()
        {
            using (var s = new KeynoteSandbox())
            {
                string p = WritePy(s, "kn.txt", PyRevitText(new[] { LockRow("maria", "keynotes", "E-1") }));
                s.Gw.TablePath = p;
                var vm = s.Vm();
                vm.Select("E-1");
                s.Dlg.Forms.Enqueue(FakeKeynoteDialogs.Answer(null, "MINE"));
                vm.EditCommand.Execute(null);
                byte[] before = File.ReadAllBytes(p);
                Assert.False(vm.SaveAsync(false).GetAwaiter().GetResult(), "locked keynote not saved");
                Assert.True(before.SequenceEqual(File.ReadAllBytes(p)), "file unchanged");
                Assert.True(s.Dlg.Reviews.Any(r => r.Contains("maria")), "the lock owner is named");
                Assert.True(vm.IsDirty, "draft kept");

                vm.Select("E-1");
                vm.RevertCommand.Execute(null);
                vm.Select("E-2");
                s.Dlg.Forms.Enqueue(FakeKeynoteDialogs.Answer(null, "SECOND, MINE"));
                vm.EditCommand.Execute(null);
                Assert.True(vm.SaveAsync(false).GetAwaiter().GetResult(), "an unlocked keynote saves: " + string.Join(";", s.Dlg.Errors));
                Assert.Equal("SECOND, MINE", KeynoteFormat.Read(File.ReadAllBytes(p)).Library.Find("E-2").Text);
            }
        }

        [Test]
        public static void PyRevitConcurrentEditIsMerged()
        {
            using (var s = new KeynoteSandbox())
            {
                string p = WritePy(s, "kn.txt", PyRevitText());
                s.Gw.TablePath = p;
                var vm = s.Vm();
                vm.Select("E-1");
                s.Dlg.Forms.Enqueue(FakeKeynoteDialogs.Answer(null, "FIRST, MINE"));
                vm.EditCommand.Execute(null);
                // Meanwhile pyRevit (another user) adds a keynote and takes a record lock.
                WritePy(s, "kn.txt", PyRevitText(new[] { LockRow("maria", "keynotes", "E-2") }, "E-3\tTHIRD, THEIRS\tE"));
                Assert.True(vm.SaveAsync(false).GetAwaiter().GetResult(), string.Join(";", s.Dlg.Errors));
                var back = KeynoteFormat.Read(File.ReadAllBytes(p));
                Assert.Equal("FIRST, MINE", back.Library.Find("E-1").Text);
                Assert.Equal("THIRD, THEIRS", back.Library.Find("E-3").Text, "their keynote kept");
                Assert.Equal(1, back.PyRevit.Locks.Count, "their lock kept");
            }
        }

        [Test]
        public static void PyRevitWriteSidecarIsWaitedForAndOnlyAStaleOneIsReleased()
        {
            using (var s = new KeynoteSandbox())
            {
                string p = WritePy(s, "kn.txt", PyRevitText());
                string side = KeynoteFileStore.PyRevitLockPath(p);
                File.WriteAllText(side, "");
                var bytes = KeynoteFormat.Encode(PyRevitText(null, "E-3\tTHIRD\tE"), KeynoteEncoding.Utf16LeBom, out _);
                var busy = s.Store.Save(p, bytes, s.Store.CurrentHash(p), new SaveOptions { PyRevitSidecar = true, LockWaitMs = 300 });
                Assert.Equal(SaveOutcome.Failed, busy.Outcome);
                Assert.True(File.Exists(side), "another writer's sidecar untouched");

                Assert.Contains("not released", s.Store.ReleaseStaleSidecar(p, File.GetLastWriteTimeUtc(side)), "a fresh sidecar is never released");
                DateTime old = DateTime.UtcNow.AddMinutes(-20);
                File.SetLastWriteTimeUtc(side, old);
                var stale = s.Store.Save(p, bytes, s.Store.CurrentHash(p), new SaveOptions { PyRevitSidecar = true, LockWaitMs = 200 });
                Assert.Contains("closed", stale.Message, "a stale sidecar is reported as such");
                Assert.Contains("changed", s.Store.ReleaseStaleSidecar(p, old.AddSeconds(-5)), "wrong stamp: not released");
                Assert.True(File.Exists(side));
                Assert.True(s.Store.ReleaseStaleSidecar(p, old) == null && !File.Exists(side), "the stale sidecar is released on request");
                Assert.Equal(SaveOutcome.Saved, s.Store.Save(p, bytes, s.Store.CurrentHash(p), new SaveOptions { PyRevitSidecar = true }).Outcome);
                Assert.False(File.Exists(side), "own sidecar removed after saving");
            }
        }

        [Test]
        public static void UnsupportedPyRevitStructureIsReadOnlyWithAnHonestReason()
        {
            using (var s = new KeynoteSandbox())
            {
                string p = WritePy(s, "kn.txt", "# @datastore(\"txt\")\r\n# ===================== @db(keynotesdb:\"x\")\r\n# --------------------- @table(categories:\"Root\") @sep(\"\\t\") @key(cat_key) @text(cat_key:\"\") @text(cat_title:\"\")\r\nA\tARCH");
                byte[] before = File.ReadAllBytes(p);
                s.Gw.TablePath = p;
                var vm = s.Vm();
                Assert.False(vm.CanEdit);
                Assert.Contains("keynotes", vm.ReadOnlyReason);
                Assert.Contains("not changed", vm.ReadOnlyReason);
                Assert.True(before.SequenceEqual(File.ReadAllBytes(p)));
                Assert.Equal(1, Directory.GetFiles(s.Root, "*.txt").Length, "no automatic new library");
            }
        }
    }
}

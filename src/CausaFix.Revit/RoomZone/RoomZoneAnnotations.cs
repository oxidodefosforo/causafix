using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Autodesk.Revit.ApplicationServices;
using Autodesk.Revit.DB;
using CausaFix.RoomZone.Model;

namespace CausaFix.Revit.RoomZone
{
    /// <summary>
    /// "Create shared parameter...": a text shared parameter in the current shared parameter file (or, when none is set,
    /// in %AppData%\CausaFix\SharedParameters\CausaFixIt_SharedParameters.txt; the user's setting is restored), bound as an
    /// instance parameter to the chosen categories. An existing binding with the same GUID is extended to the new
    /// categories; a different parameter with the same name is reported, never replaced.
    /// </summary>
    internal static class SharedParameters
    {
        public static string DefaultFile => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "CausaFix", "SharedParameters", "CausaFixIt_SharedParameters.txt");

        public static SharedParameterResult Create(Application app, Document doc, SharedParameterRequest r)
        {
            var res = new SharedParameterResult();
            string name = (r.Name ?? "").Trim();
            if (name.Length == 0) { res.Messages.Add("The parameter needs a name."); return res; }
            var cats = new List<Category>();
            foreach (var key in r.Categories)
            {
                var b = RoomZoneService.Bic(key);
                var c = b.HasValue ? Category.GetCategory(doc, b.Value) : null;
                if (c == null) { res.Messages.Add("Category " + key + " is not available."); continue; }
                if (!c.AllowsBoundParameters) { res.Messages.Add("Category " + c.Name + " does not accept project parameters."); continue; }
                cats.Add(c);
            }
            if (cats.Count == 0) { res.Messages.Add("No category can receive the parameter."); return res; }

            // an existing parameter with this name in the project?
            InternalDefinition existing = null; ElementBinding existingBinding = null;
            var it = doc.ParameterBindings.ForwardIterator();
            while (it.MoveNext())
                if (it.Key != null && string.Equals(it.Key.Name, name, StringComparison.OrdinalIgnoreCase)) { existing = it.Key as InternalDefinition; existingBinding = it.Current as ElementBinding; break; }

            string original = app.SharedParametersFilename;
            bool switched = false;
            try
            {
                string file = original;
                if (string.IsNullOrEmpty(file) || !File.Exists(file))
                {
                    file = DefaultFile;
                    Directory.CreateDirectory(Path.GetDirectoryName(file));
                    if (!File.Exists(file)) File.WriteAllText(file, "");
                    app.SharedParametersFilename = file;
                    switched = true;
                    res.Messages.Add("No shared parameter file was set: CausaFixIt's own file is used (your setting is restored).");
                }
                res.File = file;
                DefinitionFile df = app.OpenSharedParameterFile();
                if (df == null) { res.Messages.Add("The shared parameter file could not be opened: " + file); return res; }
                ExternalDefinition def = null;
                foreach (DefinitionGroup g in df.Groups)
                {
                    def = g.Definitions.get_Item(name) as ExternalDefinition;
                    if (def != null) break;
                }
                if (def == null)
                {
                    var group = df.Groups.get_Item(r.GroupName) ?? df.Groups.Create(r.GroupName);
                    var opt = new ExternalDefinitionCreationOptions(name, SpecTypeId.String.Text) { Visible = true, Description = "Written by CausaFixIt Room & Zone Data." };
                    def = group.Definitions.Create(opt) as ExternalDefinition;
                    res.Messages.Add("Shared parameter '" + name + "' created in group '" + r.GroupName + "'.");
                }
                else
                {
                    if (!SpecTypeId.String.Text.Equals(def.GetDataType())) { res.Messages.Add("'" + name + "' already exists in the shared parameter file and is not a text parameter."); return res; }
                    res.Messages.Add("Shared parameter '" + name + "' found in the file (GUID kept).");
                }
                res.Guid = def.GUID.ToString();

                if (existing != null)
                {
                    var spe = doc.GetElement(existing.Id) as SharedParameterElement;
                    if (spe == null || spe.GuidValue != def.GUID)
                    {
                        res.Messages.Add("The project already has a " + (spe == null ? "project" : "shared") + " parameter named '" + name + "'" + (spe != null ? " with another GUID (" + spe.GuidValue + ")" : "") +
                                         ". It was not changed: use it as the destination, or choose another name.");
                        return res;
                    }
                    if (!(existingBinding is InstanceBinding)) { res.Messages.Add("'" + name + "' is bound as a type parameter; an instance parameter is needed."); return res; }
                }

                using (var t = new Transaction(doc, "CausaFixIt: shared parameter " + name))
                {
                    t.Start();
                    var set = app.Create.NewCategorySet();
                    if (existingBinding != null) foreach (Category c in existingBinding.Categories) set.Insert(c);
                    int added = 0;
                    foreach (var c in cats) if (!set.Contains(c)) { set.Insert(c); added++; }
                    var binding = app.Create.NewInstanceBinding(set);
                    bool ok = existing != null ? doc.ParameterBindings.ReInsert(def, binding, Group(r.PropertiesGroup)) : doc.ParameterBindings.Insert(def, binding, Group(r.PropertiesGroup));
                    if (!ok) { t.RollBack(); res.Messages.Add("Revit refused the binding of '" + name + "'."); return res; }
                    t.Commit();
                    res.Messages.Add(existing != null ? (added > 0 ? "Binding extended to " + added + " more categor" + (added == 1 ? "y" : "ies") + "." : "Already bound to these categories.")
                                                      : "Bound as an instance parameter to: " + string.Join(", ", cats.Select(c => c.Name)) + ".");
                }
                res.Ok = true;
                return res;
            }
            finally
            {
                if (switched) { try { app.SharedParametersFilename = original ?? ""; } catch (Exception) { } }
            }
        }

        private static ForgeTypeId Group(string name)
        {
            switch ((name ?? "").ToLowerInvariant())
            {
                case "data": return GroupTypeId.Data;
                case "text": return GroupTypeId.Text;
                case "general": return GroupTypeId.General;
                default: return GroupTypeId.IdentityData;
            }
        }
    }

    internal static class RoomZoneAnnotations
    {
        // ------------------------------------------------------------------ tags

        public static TagResult PlaceTags(Document doc, View view, TagRequest req)
        {
            var res = new TagResult();
            if (!RoomZoneService.CanTag(view)) { res.Messages.Add("The active view cannot hold tags: open a plan, section or elevation."); return res; }
            var types = RoomZoneService.TagTypes(doc);
            var existing = new HashSet<string>();
            foreach (var tag in new FilteredElementCollector(doc, view.Id).OfClass(typeof(IndependentTag)).Cast<IndependentTag>())
            {
                try { foreach (var id in tag.GetTaggedLocalElementIds()) existing.Add(RevitCompat.Value(id) + "|" + RevitCompat.Value(tag.GetTypeId())); }
                catch (Exception) { }
            }
            double scale = Math.Max(1, view.Scale);
            XYZ offset = (view.RightDirection * req.Settings.OffsetXmm + view.UpDirection * req.Settings.OffsetYmm) * (scale / 304.8);
            var orientation = req.Settings.Orientation == TagOrientationKind.Vertical ? TagOrientation.Vertical : TagOrientation.Horizontal;
            var created = new List<IndependentTag>();
            var failures = new FailureCollector { DismissWarnings = true };
            using (var t = new Transaction(doc, "CausaFixIt: Room & Zone tags"))
            {
                var o = t.GetFailureHandlingOptions(); o.SetFailuresPreprocessor(failures); t.SetFailureHandlingOptions(o);
                t.Start();
                foreach (var cs in req.Settings.Categories)
                {
                    var bic = RoomZoneService.Bic(cs.Category);
                    var type = types.FirstOrDefault(s => string.Equals(s.FamilyName + " : " + s.Name, cs.TagType, StringComparison.OrdinalIgnoreCase));
                    if (!bic.HasValue || type == null) { res.Messages.Add("Tag type '" + cs.TagType + "' not found for " + cs.Category + "."); continue; }
                    if (!type.IsActive) type.Activate();
                    foreach (var e in new FilteredElementCollector(doc, view.Id).OfCategory(bic.Value).WhereElementIsNotElementType())
                    {
                        if (req.Settings.OnlyWithValue && !req.Parameters.Any(n => !string.IsNullOrEmpty(e.LookupParameter(n)?.AsString()))) continue;
                        if (req.Settings.SkipTagged && existing.Contains(RevitCompat.Value(e.Id) + "|" + RevitCompat.Value(type.Id))) { res.SkippedTagged++; continue; }
                        XYZ p = e.Location is LocationPoint lp ? lp.Point : e.Location is LocationCurve lc ? lc.Curve.Evaluate(0.5, true) : null;
                        if (p == null) { var bb = e.get_BoundingBox(view); if (bb != null) p = (bb.Min + bb.Max) * 0.5; }
                        if (p == null) { res.Failed++; continue; }
                        try
                        {
                            var tag = IndependentTag.Create(doc, type.Id, view.Id, new Reference(e), req.Settings.Leader, orientation, p + offset);
                            if (tag != null) { created.Add(tag); res.Created++; existing.Add(RevitCompat.Value(e.Id) + "|" + RevitCompat.Value(type.Id)); }
                            else res.Failed++;
                        }
                        catch (Exception ex) { res.Failed++; if (res.Messages.Count < 10) res.Messages.Add(e.Id + ": " + ex.Message); }
                    }
                }
                doc.Regenerate();
                foreach (var tag in created) { try { if (string.IsNullOrWhiteSpace(tag.TagText)) res.EmptyText++; } catch (Exception) { } }
                var status = t.Commit();
                if (status != TransactionStatus.Committed || failures.HadErrors)
                {
                    res.Messages.Insert(0, "Revit rolled the tags back: " + string.Join(" ", failures.Messages.Take(3)));
                    res.Failed += res.Created; res.Created = 0; res.EmptyText = 0;
                }
            }
            return res;
        }

        // ------------------------------------------------------------------ schedules

        public static ScheduleResult Schedule(Document doc, ScheduleSettings s)
        {
            var res = new ScheduleResult();
            var bics = s.Categories.Select(RoomZoneService.Bic).Where(b => b.HasValue).Select(b => b.Value).ToList();
            if (bics.Count == 0) { res.Messages.Add("Choose at least one category."); return res; }
            ElementId catId = bics.Count == 1 ? new ElementId(bics[0]) : ElementId.InvalidElementId;
            var existing = new FilteredElementCollector(doc).OfClass(typeof(ViewSchedule)).Cast<ViewSchedule>().FirstOrDefault(v => !v.IsTemplate && string.Equals(v.Name, s.Name, StringComparison.OrdinalIgnoreCase));
            if (existing != null)
            {
                if (!s.UpdateExisting) { res.Messages.Add("A schedule named '" + s.Name + "' exists."); return res; }
                if (existing.Definition.CategoryId != catId) { res.Messages.Add("The existing schedule '" + s.Name + "' is of another category; choose another name."); return res; }
            }
            var failures = new FailureCollector { DismissWarnings = true };
            using (var t = new Transaction(doc, "CausaFixIt: schedule " + s.Name))
            {
                var o = t.GetFailureHandlingOptions(); o.SetFailuresPreprocessor(failures); t.SetFailureHandlingOptions(o);
                t.Start();
                var vs = existing ?? ViewSchedule.CreateSchedule(doc, catId);
                if (existing == null) { vs.Name = s.Name; res.Created = true; }
                var def = vs.Definition;
                if (existing != null)
                {
                    def.ClearSortGroupFields();
                    foreach (var id in def.GetFieldOrder().ToList()) def.RemoveField(id);
                }
                var schedulable = def.GetSchedulableFields();
                var added = new Dictionary<string, ScheduleFieldId>(StringComparer.OrdinalIgnoreCase);
                foreach (var name in s.Fields)
                {
                    SchedulableField sf = name == ScheduleSettings.CountField
                        ? schedulable.FirstOrDefault(f => f.FieldType == ScheduleFieldType.Count)
                        : schedulable.FirstOrDefault(f => f.FieldType == ScheduleFieldType.Instance && string.Equals(f.GetName(doc), name, StringComparison.OrdinalIgnoreCase))
                          ?? schedulable.FirstOrDefault(f => string.Equals(f.GetName(doc), name, StringComparison.OrdinalIgnoreCase));
                    if (sf == null) { res.Messages.Add("Field '" + name + "' is not available for " + (bics.Count == 1 ? "this category" : "a multi-category schedule") + "; skipped."); continue; }
                    added[name] = def.AddField(sf).FieldId;
                }
                if (added.Count == 0) { t.RollBack(); res.Messages.Add("None of the fields is available."); return res; }
                foreach (var g in s.GroupBy)
                {
                    if (!added.TryGetValue(g, out var id)) { res.Messages.Add("Group field '" + g + "' is not in the schedule; skipped."); continue; }
                    def.AddSortGroupField(new ScheduleSortGroupField(id) { ShowHeader = true, ShowFooter = !s.Itemize });
                }
                def.IsItemized = s.Itemize;
                def.ShowGrandTotal = s.GrandTotals;
                if (s.GrandTotals) { try { def.ShowGrandTotalTitle = true; def.ShowGrandTotalCount = true; } catch (Exception) { } }
                if (bics.Count > 1)
                {
                    // A multi-category schedule lists every category: keep only the elements that received room data.
                    var first = s.GroupBy.Select(g => added.TryGetValue(g, out var id) ? id : null).FirstOrDefault(x => x != null);
                    if (first != null)
                    {
                        def.AddFilter(new ScheduleFilter(first, ScheduleFilterType.HasValue));
                        res.Messages.Add("Multi-category schedule: filtered to elements where '" + s.GroupBy.First(g => added.ContainsKey(g)) + "' has a value (Revit cannot filter a multi-category schedule by category).");
                    }
                    else res.Messages.Add("Multi-category schedule: it lists every category; group by a room/zone field to keep only the elements with room data.");
                }
                var status = t.Commit();
                if (status != TransactionStatus.Committed || failures.HadErrors) { res.Messages.Insert(0, "Revit rolled the schedule back: " + string.Join(" ", failures.Messages.Take(3))); return res; }
                res.Uid = vs.UniqueId;
            }
            res.Ok = true;
            return res;
        }
    }
}

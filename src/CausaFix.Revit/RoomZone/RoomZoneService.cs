using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Autodesk.Revit.DB;
using Autodesk.Revit.DB.Architecture;
using Autodesk.Revit.DB.Mechanical;
using Autodesk.Revit.UI;
using CausaFix.RoomZone.Execution;
using CausaFix.RoomZone.Model;

namespace CausaFix.Revit.RoomZone
{
    /// <summary>Room &amp; Zone Data gateway: every Revit access through the ExternalEvent dispatcher, DTOs only.</summary>
    public sealed class RoomZoneService : IRoomZoneGateway, IDisposable
    {
        private readonly RevitDispatcher _dispatcher;
        private readonly RevitSession _session = new RevitSession();

        public RoomZoneService(RevitDispatcher dispatcher) { _dispatcher = dispatcher; }

        private Task<T> Run<T>(Func<UIApplication, Document, T> f) => _dispatcher.InvokeAsync(app => f(app, _session.Require(app)));

        public Task<string> BindActiveDocument() => _dispatcher.InvokeAsync(app =>
        {
            Document doc = app.ActiveUIDocument?.Document;
            if (doc == null) throw new InvalidOperationException("No document is open in Revit.");
            if (doc.IsFamilyDocument) throw new InvalidOperationException("Room & Zone Data works on project documents, not families.");
            _session.Bind(doc);
            return doc.Title;
        });

        /// <summary>Categories offered as targets (those of this Revit version that exist; names resolved at run time).</summary>
        private static readonly string[] TargetCategoryKeys =
        {
            "OST_LightingFixtures", "OST_LightingDevices", "OST_ElectricalFixtures", "OST_ElectricalEquipment", "OST_CommunicationDevices", "OST_DataDevices",
            "OST_FireAlarmDevices", "OST_NurseCallDevices", "OST_SecurityDevices", "OST_TelephoneDevices", "OST_AudioVisualDevices", "OST_FireProtection",
            "OST_MechanicalEquipment", "OST_MechanicalControlDevices", "OST_DuctTerminal", "OST_PlumbingFixtures", "OST_PlumbingEquipment", "OST_Sprinklers",
            "OST_Furniture", "OST_FurnitureSystems", "OST_Casework", "OST_SpecialityEquipment", "OST_MedicalEquipment", "OST_FoodServiceEquipment",
            "OST_Signage", "OST_GenericModel", "OST_Doors", "OST_Windows", "OST_Conduit", "OST_CableTray", "OST_ConduitFitting", "OST_CableTrayFitting"
        };

        internal static BuiltInCategory? Bic(string key) => Enum.TryParse(key, out BuiltInCategory b) ? b : (BuiltInCategory?)null;

        // ------------------------------------------------------------------ context

        public Task<RoomZoneContext> ReadContext() => Run((app, doc) =>
        {
            var c = new RoomZoneContext { DocumentTitle = doc.Title };
            foreach (var key in TargetCategoryKeys)
            {
                var b = Bic(key);
                if (!b.HasValue) continue;
                Category cat;
                try { cat = Category.GetCategory(doc, b.Value); } catch (Exception) { continue; }
                if (cat == null) continue;
                int n = new FilteredElementCollector(doc).OfCategory(b.Value).WhereElementIsNotElementType().GetElementCount();
                c.Categories.Add(new CategoryInfo { Key = key, Name = cat.Name, ElementCount = n });
            }
            c.Categories = c.Categories.OrderByDescending(x => x.ElementCount > 0).ThenBy(x => x.Name).ToList();
            c.TargetParameters = TargetParameters(doc, c.Categories);

            var roomNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var spaceNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            void Sample(Document d)
            {
                foreach (var r in new FilteredElementCollector(d).OfCategory(BuiltInCategory.OST_Rooms).WhereElementIsNotElementType().Take(20)) Names(r, roomNames);
                foreach (var s in new FilteredElementCollector(d).OfCategory(BuiltInCategory.OST_MEPSpaces).WhereElementIsNotElementType().Take(20)) Names(s, spaceNames);
            }
            Sample(doc);
            foreach (var g in new FilteredElementCollector(doc).OfClass(typeof(RevitLinkInstance)).Cast<RevitLinkInstance>().GroupBy(LinkName))
            {
                var insts = g.ToList();
                var ld = insts.Select(i => i.GetLinkDocument()).FirstOrDefault(d => d != null);
                var info = new LinkInfo { Name = g.Key, Instances = insts.Count, Loaded = ld != null };
                foreach (var i in insts) info.InstanceNotes.Add(Describe(i.GetTotalTransform()));
                c.Links.Add(info);
                if (ld != null) Sample(ld);
            }
            c.RoomParameters = roomNames.OrderBy(x => x).ToList();
            c.SpaceParameters = spaceNames.OrderBy(x => x).ToList();
            foreach (Phase p in doc.Phases) c.Phases.Add(p.Name);
            var uidoc = app.ActiveUIDocument;
            c.SelectedCount = uidoc?.Selection.GetElementIds().Count ?? 0;
            var view = uidoc?.ActiveView;
            c.ActiveViewName = view?.Name ?? "";
            c.ActiveViewCanTag = CanTag(view);
            c.TagTypes = TagTypes(doc).Select(t => new TagTypeInfo { Name = t.FamilyName + " : " + t.Name, CategoryName = t.Category?.Name ?? "", MultiCategory = RevitCompat.Value(t.Category?.Id) == (long)BuiltInCategory.OST_MultiCategoryTags }).OrderBy(t => t.Name).ToList();
            c.Schedules = new FilteredElementCollector(doc).OfClass(typeof(ViewSchedule)).Cast<ViewSchedule>().Where(v => !v.IsTemplate && !v.IsTitleblockRevisionSchedule).Select(v => v.Name).OrderBy(n => n).ToList();
            c.ZoneCount = new FilteredElementCollector(doc).OfClass(typeof(Zone)).GetElementCount();
            return c;
        });

        private static void Names(Element e, HashSet<string> into)
        {
            foreach (Parameter p in e.Parameters)
            {
                try
                {
                    if (p.Definition == null || p.StorageType == StorageType.None || p.StorageType == StorageType.ElementId) continue;
                    string n = p.Definition.Name;
                    if (n == "Number" || n == "Name" || n == "Level") continue;
                    into.Add(n);
                }
                catch (Exception) { }
            }
        }

        private static List<TargetParameterInfo> TargetParameters(Document doc, List<CategoryInfo> cats)
        {
            var byName = new Dictionary<string, TargetParameterInfo>(StringComparer.OrdinalIgnoreCase);
            void Add(string name, string guid, bool text, string cat)
            {
                if (!byName.TryGetValue(name, out var p)) byName[name] = p = new TargetParameterInfo { Name = name, Guid = guid ?? "", IsText = text };
                if (!p.Categories.Contains(cat)) p.Categories.Add(cat);
            }
            foreach (var c in cats.Where(x => x.ElementCount > 0))
            {
                var b = Bic(c.Key).Value;
                foreach (var e in new FilteredElementCollector(doc).OfCategory(b).WhereElementIsNotElementType().Take(15))
                    foreach (Parameter p in e.Parameters)
                    {
                        try
                        {
                            if (p.IsReadOnly || p.Definition == null || p.StorageType != StorageType.String) continue;
                            Add(p.Definition.Name, p.IsShared ? p.GUID.ToString() : "", true, c.Key);
                        }
                        catch (Exception) { }
                    }
            }
            // parameters bound to categories that have no element yet
            var it = doc.ParameterBindings.ForwardIterator();
            while (it.MoveNext())
            {
                try
                {
                    if (!(it.Current is InstanceBinding ib) || it.Key == null) continue;
                    string guid = "";
                    if (it.Key is InternalDefinition idf) { var sp = doc.GetElement(idf.Id) as SharedParameterElement; if (sp != null) guid = sp.GuidValue.ToString(); }
                    foreach (var c in cats)
                    {
                        var cat = Category.GetCategory(doc, Bic(c.Key).Value);
                        if (cat != null && ib.Categories.Contains(cat)) Add(it.Key.Name, guid, true, c.Key);
                    }
                }
                catch (Exception) { }
            }
            return byName.Values.OrderBy(p => p.Name).ToList();
        }

        internal static string LinkName(RevitLinkInstance i)
        {
            var t = i.Document.GetElement(i.GetTypeId());
            return t?.Name ?? i.Name;
        }

        private static string Describe(Transform t)
        {
            double move = Math.Sqrt(t.Origin.X * t.Origin.X + t.Origin.Y * t.Origin.Y + t.Origin.Z * t.Origin.Z) * 0.3048;
            double rot = Math.Atan2(t.BasisX.Y, t.BasisX.X) * 180 / Math.PI;
            return (move < 0.001 && Math.Abs(rot) < 0.01) ? "at origin" : "moved " + move.ToString("0.###") + " m, rotated " + rot.ToString("0.##") + "°";
        }

        internal static bool CanTag(View v) => v != null && !v.IsTemplate && (v is ViewPlan || v is ViewSection) && !(v is ViewSheet);

        internal static List<FamilySymbol> TagTypes(Document doc)
            => new FilteredElementCollector(doc).OfClass(typeof(FamilySymbol)).Cast<FamilySymbol>()
                .Where(s => s.Category != null && s.Category.CategoryType == CategoryType.Annotation && IsTagCategory(s.Category)).ToList();

        private static bool IsTagCategory(Category c)
        {
            long id = RevitCompat.Value(c.Id);
            if (id >= 0) return false;
            string n = Enum.GetName(typeof(BuiltInCategory), (BuiltInCategory)(int)id) ?? "";
            return n.EndsWith("Tags", StringComparison.Ordinal) && n != "OST_RoomTags" && n != "OST_MEPSpaceTags";
        }

        // ------------------------------------------------------------------ collect

        public Task<CollectResult> Collect(MatchSettings settings, IReadOnlyCollection<string> categories, IReadOnlyCollection<string> destinations, IReadOnlyCollection<string> sourceParameters) => Run((app, doc) =>
            new SpatialFinder(app, doc, settings, sourceParameters).Collect(categories, destinations));

        // ------------------------------------------------------------------ apply

        public Task<WriteResult> Apply(IReadOnlyList<ParameterWrite> writes) => Run((app, doc) =>
        {
            var res = new WriteResult();
            if (doc.IsReadOnly) throw new InvalidOperationException("The document is read-only.");
            var failures = new FailureCollector { DismissWarnings = true };
            using (var t = new Transaction(doc, "CausaFixIt: Room & Zone Data (" + writes.Count + " values)"))
            {
                var o = t.GetFailureHandlingOptions();
                o.SetFailuresPreprocessor(failures);
                t.SetFailureHandlingOptions(o);
                t.Start();
                foreach (var w in writes)
                {
                    var e = doc.GetElement(w.Uid);
                    if (e == null) { res.Skipped++; res.Messages.Add("Element " + w.Uid + " no longer exists."); continue; }
                    var p = Find(e, w.Parameter, w.Guid);
                    if (p == null || p.IsReadOnly || p.StorageType != StorageType.String) { res.Skipped++; res.Messages.Add(e.Id + ": '" + w.Parameter + "' is missing or read-only."); continue; }
                    string now = p.AsString() ?? "";
                    if (w.Expected != null && now != w.Expected) { res.Skipped++; res.Messages.Add(e.Id + ": '" + w.Parameter + "' changed since the preview ('" + w.Expected + "' → '" + now + "'); not written."); continue; }
                    try { p.Set(w.Value ?? string.Empty); res.Written++; }
                    catch (Exception ex) { res.Skipped++; res.Messages.Add(e.Id + ": " + ex.Message); }
                }
                var status = t.Commit();
                if (status != TransactionStatus.Committed || failures.HadErrors)
                {
                    res.Messages.Insert(0, "Revit rolled the change back: " + string.Join(" ", failures.Messages.Take(3)));
                    res.Skipped += res.Written; res.Written = 0;
                }
            }
            return res;
        });

        internal static Parameter Find(Element e, string name, string guid)
        {
            if (!string.IsNullOrEmpty(guid) && Guid.TryParse(guid, out Guid g))
            {
                try { var p = e.get_Parameter(g); if (p != null) return p; } catch (Exception) { }
            }
            return e.LookupParameter(name);
        }

        public Task Select(IReadOnlyCollection<string> uids) => Run((app, doc) =>
        {
            var ids = uids.Select(u => doc.GetElement(u)?.Id).Where(id => id != null).ToList();
            app.ActiveUIDocument.Selection.SetElementIds(ids);
            return true;
        });

        public Task Show(string uid) => Run((app, doc) =>
        {
            var e = doc.GetElement(uid);
            if (e != null) app.ActiveUIDocument.ShowElements(e.Id);
            return true;
        });

        // ------------------------------------------------------------------ shared parameter

        public Task<SharedParameterResult> CreateSharedParameter(SharedParameterRequest r) => Run((app, doc) => SharedParameters.Create(app.Application, doc, r));

        public Task<string> LoadFamily(string path) => Run((app, doc) =>
        {
            Family family = null;
            bool loaded;
            using (var t = new Transaction(doc, "CausaFixIt: load tag family"))
            {
                t.Start();
                loaded = doc.LoadFamily(path, new OverwriteParameters(), out family);
                t.Commit();
            }
            if (!loaded && family == null)
            {
                string n = Path.GetFileNameWithoutExtension(path);
                return n + " (already loaded; unchanged)";
            }
            return family?.Name ?? Path.GetFileNameWithoutExtension(path);
        });

        private sealed class OverwriteParameters : IFamilyLoadOptions
        {
            public bool OnFamilyFound(bool familyInUse, out bool overwriteParameterValues) { overwriteParameterValues = true; return true; }
            public bool OnSharedFamilyFound(Family sharedFamily, bool familyInUse, out FamilySource source, out bool overwriteParameterValues)
            { source = FamilySource.Family; overwriteParameterValues = true; return true; }
        }

        // ------------------------------------------------------------------ tags and schedules

        public Task<TagResult> PlaceTags(TagRequest request) => Run((app, doc) => RoomZoneAnnotations.PlaceTags(doc, app.ActiveUIDocument.ActiveView, request));

        public Task<ScheduleResult> CreateSchedule(ScheduleSettings settings) => Run((app, doc) => RoomZoneAnnotations.Schedule(doc, settings));

        public void Dispose() => _dispatcher.Dispose();
    }

    /// <summary>
    /// Finds the room or space of each element. The element's point (location point, curve middle or box centre) is
    /// tested in the host and in every instance of the selected links (point mapped through the instance's inverse total
    /// transform, so moved, rotated and repeated link instances work). Order: inside → below (vertical offset, for
    /// ceiling-mounted elements above a room's upper limit) → above → a ring at the horizontal tolerance. The first stage
    /// that finds something wins; several different rooms in that stage make the element ambiguous.
    /// </summary>
    internal sealed class SpatialFinder
    {
        private readonly Document _doc;
        private readonly UIApplication _app;
        private readonly MatchSettings _s;
        private readonly List<string> _params;
        private readonly List<Searcher> _searchers = new List<Searcher>();
        private readonly Dictionary<string, SpatialHit> _cache = new Dictionary<string, SpatialHit>();
        private readonly List<string> _warnings = new List<string>();

        private sealed class Searcher
        {
            public Document Doc;
            public Transform ToLocal;
            public Phase Phase;
            public string Source;
            public bool Host;
        }

        public SpatialFinder(UIApplication app, Document doc, MatchSettings s, IReadOnlyCollection<string> sourceParameters)
        {
            _app = app; _doc = doc; _s = s; _params = sourceParameters.ToList();
            if (s.SearchHost) _searchers.Add(new Searcher { Doc = doc, ToLocal = Transform.Identity, Phase = PhaseOf(doc, s.Phase), Source = "", Host = true });
            foreach (var g in new FilteredElementCollector(doc).OfClass(typeof(RevitLinkInstance)).Cast<RevitLinkInstance>().GroupBy(RoomZoneService.LinkName))
            {
                if (!s.Links.Contains(g.Key, StringComparer.OrdinalIgnoreCase)) continue;
                int n = 0;
                foreach (var inst in g)
                {
                    n++;
                    var ld = inst.GetLinkDocument();
                    if (ld == null) { _warnings.Add("Link '" + g.Key + "' (instance " + n + ") is not loaded: skipped."); continue; }
                    var ph = PhaseOf(ld, s.Phase);
                    if (!string.IsNullOrEmpty(s.Phase) && ph != null && ph.Name != s.Phase) _warnings.Add("Link '" + g.Key + "' has no phase '" + s.Phase + "': its last phase '" + ph.Name + "' is used.");
                    _searchers.Add(new Searcher { Doc = ld, ToLocal = inst.GetTotalTransform().Inverse, Phase = ph, Source = g.Count() > 1 ? g.Key + " #" + n : g.Key });
                }
            }
            foreach (var missing in s.Links.Where(l => !new FilteredElementCollector(doc).OfClass(typeof(RevitLinkInstance)).Cast<RevitLinkInstance>().Any(i => string.Equals(RoomZoneService.LinkName(i), l, StringComparison.OrdinalIgnoreCase))))
                _warnings.Add("Link '" + missing + "' is not in this model.");
        }

        private static Phase PhaseOf(Document d, string name)
        {
            Phase last = null;
            foreach (Phase p in d.Phases) { last = p; if (!string.IsNullOrEmpty(name) && p.Name == name) return p; }
            return last;
        }

        public CollectResult Collect(IReadOnlyCollection<string> categories, IReadOnlyCollection<string> destinations)
        {
            var res = new CollectResult();
            var bics = categories.Select(RoomZoneService.Bic).Where(b => b.HasValue).Select(b => b.Value).ToList();
            if (bics.Count == 0) { res.Warnings.Add("No valid category."); return res; }
            var filter = new ElementMulticategoryFilter(bics);
            IEnumerable<Element> elements;
            var uidoc = _app.ActiveUIDocument;
            switch (_s.Scope)
            {
                case TargetScope.Selection:
                    var ids = uidoc.Selection.GetElementIds();
                    elements = ids.Count == 0 ? Enumerable.Empty<Element>() : new FilteredElementCollector(_doc, ids).WherePasses(filter).WhereElementIsNotElementType().ToElements();
                    if (ids.Count == 0) res.Warnings.Add("Nothing is selected.");
                    break;
                case TargetScope.ActiveView:
                    elements = new FilteredElementCollector(_doc, uidoc.ActiveView.Id).WherePasses(filter).WhereElementIsNotElementType().ToElements();
                    break;
                default:
                    elements = new FilteredElementCollector(_doc).WherePasses(filter).WhereElementIsNotElementType().ToElements();
                    break;
            }
            foreach (var e in elements)
            {
                if (e.Category == null || e is ElementType) continue;
                var key = Enum.GetName(typeof(BuiltInCategory), (BuiltInCategory)(int)RevitCompat.Value(e.Category.Id)) ?? "";
                var t = new TargetElement { Uid = e.UniqueId, Id = RevitCompat.Value(e.Id), Category = key, CategoryName = e.Category.Name, Description = Describe(e) };
                var lvl = RevitCompat.IsValid(e.LevelId) ? _doc.GetElement(e.LevelId) as Level : null;
                t.Level = lvl?.Name ?? "";
                foreach (var d in destinations)
                {
                    var p = e.LookupParameter(d);
                    if (p == null) continue;
                    t.Current[d] = p.StorageType == StorageType.String ? p.AsString() ?? "" : p.AsValueString() ?? "";
                    if (p.IsReadOnly) t.Locked[d] = "'" + d + "' is read-only on this element (formula, type or system parameter).";
                    else if (p.StorageType != StorageType.String) t.Locked[d] = "'" + d + "' is not a text parameter (" + p.StorageType + ").";
                    else if (_doc.IsWorkshared)
                    {
                        try
                        {
                            if (WorksharingUtils.GetCheckoutStatus(_doc, e.Id) == CheckoutStatus.OwnedByOtherUser)
                                t.Locked[d] = "Owned by " + (WorksharingUtils.GetWorksharingTooltipInfo(_doc, e.Id)?.Owner ?? "another user") + ".";
                        }
                        catch (Exception) { }
                    }
                }
                XYZ pt = Point(e);
                if (pt == null) { t.Note = "the element has no location"; res.Targets.Add(t); continue; }
                Find(e, pt, t);
                if (_s.SameLevelOnly && t.Level.Length > 0)
                {
                    int before = t.Hits.Count;
                    t.Hits.RemoveAll(h => h.Level.Length > 0 && !string.Equals(h.Level, t.Level, StringComparison.OrdinalIgnoreCase));
                    if (before > 0 && t.Hits.Count == 0) t.Note = "rooms/spaces found on another level only";
                }
                res.Targets.Add(t);
            }
            res.Warnings.AddRange(_warnings.Distinct());
            return res;
        }

        private static string Describe(Element e)
        {
            if (e is FamilyInstance fi && fi.Symbol != null) return fi.Symbol.FamilyName + " : " + fi.Symbol.Name;
            var t = e.Document.GetElement(e.GetTypeId());
            return t != null ? t.Name : e.Name;
        }

        private static XYZ Point(Element e)
        {
            if (e.Location is LocationPoint lp) return lp.Point;
            if (e.Location is LocationCurve lc) return lc.Curve.Evaluate(0.5, true);
            var bb = e.get_BoundingBox(null);
            return bb == null ? null : (bb.Min + bb.Max) * 0.5;
        }

        private bool Rooms(bool first) => _s.Source == SpatialSource.Rooms || (first ? _s.Source == SpatialSource.RoomsThenSpaces : _s.Source == SpatialSource.SpacesThenRooms);
        private bool Spaces(bool first) => _s.Source == SpatialSource.Spaces || (first ? _s.Source == SpatialSource.SpacesThenRooms : _s.Source == SpatialSource.RoomsThenSpaces);

        private void Find(Element e, XYZ p, TargetElement t)
        {
            foreach (bool first in new[] { true, false })
            {
                bool rooms = Rooms(first), spaces = Spaces(first);
                if (!rooms && !spaces) continue;
                var hits = Search(e, p, rooms, spaces);
                if (hits.Count > 0) { t.Hits.AddRange(hits); return; }
                if (_s.Source == SpatialSource.Rooms || _s.Source == SpatialSource.Spaces) return;
            }
        }

        private List<SpatialHit> Search(Element e, XYZ p, bool rooms, bool spaces)
        {
            double dz = _s.VerticalOffsetMm / 304.8, r = _s.ToleranceMm / 304.8;
            var stages = new List<(string how, XYZ[] pts)> { ("inside", new[] { p }) };
            if (dz > 0) { stages.Add(("below the element", new[] { p - XYZ.BasisZ * dz })); stages.Add(("above the element", new[] { p + XYZ.BasisZ * dz })); }
            if (r > 0)
            {
                var ring = Enumerable.Range(0, 8).Select(i => p + new XYZ(Math.Cos(i * Math.PI / 4) * r, Math.Sin(i * Math.PI / 4) * r, 0)).ToList();
                if (dz > 0) ring.AddRange(ring.Select(x => x - XYZ.BasisZ * dz).ToList());
                stages.Add(("within " + _s.ToleranceMm.ToString("0") + " mm", ring.ToArray()));
            }
            foreach (var (how, pts) in stages)
            {
                var found = new List<SpatialHit>();
                foreach (var s in _searchers)
                {
                    // host family instances: Revit's own room/space of the instance first (room calculation point aware)
                    if (s.Host && how == "inside" && e is FamilyInstance fi && s.Phase != null)
                    {
                        try
                        {
                            if (rooms) { var rm = fi.get_Room(s.Phase); if (rm != null) found.Add(Hit(s, rm, how)); }
                            if (spaces) { var sp = fi.get_Space(s.Phase); if (sp != null) found.Add(Hit(s, sp, how)); }
                        }
                        catch (Exception) { }
                        if (found.Count > 0) continue;
                    }
                    foreach (var q in pts)
                    {
                        var local = s.ToLocal.OfPoint(q);
                        try
                        {
                            if (rooms) { var rm = s.Phase != null ? s.Doc.GetRoomAtPoint(local, s.Phase) : s.Doc.GetRoomAtPoint(local); if (rm != null) found.Add(Hit(s, rm, how)); }
                            if (spaces) { var sp = s.Phase != null ? s.Doc.GetSpaceAtPoint(local, s.Phase) : s.Doc.GetSpaceAtPoint(local); if (sp != null) found.Add(Hit(s, sp, how)); }
                        }
                        catch (Exception) { }
                    }
                }
                var distinct = found.GroupBy(h => h.Key).Select(g => g.First()).ToList();
                if (distinct.Count > 0) return distinct;
            }
            return new List<SpatialHit>();
        }

        private SpatialHit Hit(Searcher s, SpatialElement se, string how)
        {
            string key = s.Source + "|" + se.UniqueId;
            if (!_cache.TryGetValue(key, out var proto))
            {
                proto = new SpatialHit
                {
                    Uid = se.UniqueId, Kind = se is Space ? SpatialKind.Space : SpatialKind.Room, Source = s.Source,
                    Number = se.Number ?? "",
                    Name = se.get_Parameter(BuiltInParameter.ROOM_NAME)?.AsString() ?? "",
                    Level = se.Level?.Name ?? ""
                };
                if (se is Space sp)
                {
                    try { var z = sp.Zone; if (z != null && !string.Equals(z.Name, "Default", StringComparison.OrdinalIgnoreCase)) proto.Zone = z.Name; } catch (Exception) { }
                }
                foreach (var name in _params)
                {
                    if (name == SourceNames.Number || name == SourceNames.Name || name == SourceNames.Level || name == SourceNames.ZoneName || name == SourceNames.LinkName) continue;
                    var p = se.LookupParameter(name);
                    if (p == null) continue;
                    proto.Values[name] = p.StorageType == StorageType.String ? p.AsString() ?? "" : p.AsValueString() ?? "";
                }
                _cache[key] = proto;
            }
            return new SpatialHit { Uid = proto.Uid, Kind = proto.Kind, Source = proto.Source, Number = proto.Number, Name = proto.Name, Level = proto.Level, Zone = proto.Zone, Values = proto.Values, How = how };
        }
    }
}

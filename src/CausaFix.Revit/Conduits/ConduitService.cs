using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Autodesk.Revit.DB;
using Autodesk.Revit.DB.Electrical;
using Autodesk.Revit.DB.Events;
using Autodesk.Revit.UI;
using Autodesk.Revit.UI.Selection;
using CausaFix.Conduits.Execution;
using CausaFix.Conduits.Geometry;
using CausaFix.Conduits.Model;

namespace CausaFix.Revit.Conduits
{
    /// <summary>
    /// Revit side of Conduit Modeling. Every call runs through the window's ExternalEvent dispatcher (valid API
    /// context) and is bound to the document the window was opened for. Elements are always re-acquired by id before
    /// use; nothing is kept between calls except ids and coordinates. Model changes happen only in Apply / Revert, in one
    /// transaction each (one Undo step), rolled back entirely on failure unless "valid routes only" was chosen.
    /// </summary>
    public sealed class ConduitService : IConnectGateway, IDisposable
    {
        private readonly RevitDispatcher _dispatcher;
        private readonly RevitSession _session = new RevitSession();
        private Document _doc;
        private UIApplication _app;
        private bool _subscribed, _selfChange;
        private HashSet<long> _watched = new HashSet<long>();

        public ConduitService(RevitDispatcher dispatcher, Document doc)
        {
            _dispatcher = dispatcher;
            _doc = doc;
            _session.Bind(doc);
        }

        public Action<string> Trace { get; set; }
        private void Log(string m) { try { Trace?.Invoke("Conduits: " + m); } catch { } }

        public event EventHandler<ModelChangedEventArgs> ModelChanged;

        public void Watch(IEnumerable<long> ids) => _watched = new HashSet<long>(ids ?? Enumerable.Empty<long>());

        // ------------------------------------------------------------------ context / selection

        public Task<ConduitContext> GetContext() => _dispatcher.InvokeAsync(app =>
        {
            Subscribe(app);
            var ctx = new ConduitContext();
            var uidoc = app.ActiveUIDocument;
            var doc = uidoc?.Document;
            if (doc == null || !Same(doc)) { ctx.Unavailable = "The window's model is not the active document. Activate '" + _session.DocumentTitle + "'."; return ctx; }
            ctx.HasDocument = true;
            ctx.DocumentTitle = doc.Title;
            ctx.DocumentKey = _session.DocumentKey;
            ctx.DocumentReadOnly = doc.IsReadOnly;
            ctx.LengthUnit = LengthUnit(doc);
            var v = uidoc.ActiveView;
            ctx.ActiveViewName = v?.Name ?? "";
            ctx.ViewProblem = ViewProblem(v);
            try { ctx.PreselectedConduits = uidoc.Selection.GetElementIds().Count(id => doc.GetElement(id) is Conduit); } catch (Exception) { }
            return ctx;
        });

        /// <summary>Plans, sections/elevations and orthographic 3D views. Perspective 3D, sheets, schedules … are not.</summary>
        public static string ViewProblem(View v)
        {
            if (v == null) return "No active view.";
            switch (v.ViewType)
            {
                case ViewType.FloorPlan: case ViewType.CeilingPlan: case ViewType.EngineeringPlan: case ViewType.Section: case ViewType.Elevation: case ViewType.Detail:
                    return "";
                case ViewType.ThreeD:
                    return v is View3D v3 && v3.IsPerspective ? "The active 3D view is a perspective view: picking is supported in plans, sections, elevations and orthographic 3D views." : "";
                default:
                    return "Picking conduits is supported in plans, sections, elevations and orthographic 3D views, not in '" + v.Name + "'.";
            }
        }

        private static ProjectLengthUnit LengthUnit(Document doc)
        {
            try
            {
                string id = doc.GetUnits().GetFormatOptions(SpecTypeId.Length).GetUnitTypeId().TypeId ?? "";
                // Revit unit ids, e.g. "autodesk.unit.unit:millimeters-1.0.1" (language-independent).
                if (id.Contains(":millimeters")) return ProjectLengthUnit.Millimeters;
                if (id.Contains(":centimeters")) return ProjectLengthUnit.Centimeters;
                if (id.Contains(":meters")) return ProjectLengthUnit.Meters;
                if (id.Contains(":feetFractionalInches") || id.Contains(":feet")) return id.Contains("Inches") ? ProjectLengthUnit.FeetInches : ProjectLengthUnit.Feet;
                if (id.Contains(":fractionalInches") || id.Contains(":inches")) return ProjectLengthUnit.Inches;
            }
            catch (Exception) { }
            return ProjectLengthUnit.Millimeters;
        }

        private sealed class ConduitFilter : ISelectionFilter
        {
            public bool AllowElement(Element elem) => elem is Conduit;
            public bool AllowReference(Reference reference, XYZ position) => false;
        }

        public Task<PickResult> Pick(bool source, bool useSelection) => _dispatcher.InvokeAsync(app =>
        {
            var res = new PickResult();
            var uidoc = _session.RequireUi(app);
            var doc = uidoc.Document;
            var ids = new List<ElementId>();
            if (useSelection)
                ids.AddRange(uidoc.Selection.GetElementIds().Where(id => doc.GetElement(id) is Conduit));
            if (ids.Count == 0)
            {
                string vp = ViewProblem(uidoc.ActiveView);
                if (vp.Length > 0) throw new InvalidOperationException(vp);
                try
                {
                    var refs = uidoc.Selection.PickObjects(ObjectType.Element, new ConduitFilter(), "CausaFixIt: select the " + (source ? "SOURCE" : "TARGET") + " conduits, then Finish");
                    ids.AddRange(refs.Select(r => r.ElementId));
                }
                catch (Autodesk.Revit.Exceptions.OperationCanceledException) { res.Cancelled = true; return res; }
            }
            foreach (var id in ids.Distinct()) res.Conduits.Add(Read(doc, doc.GetElement(id) as Conduit));
            Log("picked " + res.Conduits.Count + (source ? " source" : " target") + " conduit(s)");
            return res;
        });

        public Task<PickedEnd> PickOne(string prompt) => _dispatcher.InvokeAsync(app =>
        {
            var uidoc = _session.RequireUi(app);
            var doc = uidoc.Document;
            string vp = ViewProblem(uidoc.ActiveView);
            if (vp.Length > 0) throw new InvalidOperationException(vp);
            Reference r;
            try { r = uidoc.Selection.PickObject(ObjectType.Element, new ConduitFilter(), prompt); }
            catch (Autodesk.Revit.Exceptions.OperationCanceledException) { return new PickedEnd { Cancelled = true }; }
            var cand = Read(doc, doc.GetElement(r.ElementId) as Conduit);
            var res = new PickedEnd { Conduit = cand, Message = cand.Problem };
            if (cand.OpenEnds.Count == 0) return res;
            // The open end nearest the click (in plan the click has no meaningful Z: compare in the view plane when possible).
            XYZ click = r.GlobalPoint;
            res.End = click == null ? cand.OpenEnds[0] : cand.OpenEnds.OrderBy(e => Dist(e.Origin, click, uidoc.ActiveView)).First();
            Log("picked end " + res.End);
            return res;
        });

        private static double Dist(Vec3 a, XYZ click, View v)
        {
            var d = new Vec3(a.X - click.X, a.Y - click.Y, a.Z - click.Z);
            try
            {
                var n = v.ViewDirection;
                if (n != null) { var dir = new Vec3(n.X, n.Y, n.Z).Normalized(); d = d.Reject(dir); }
            }
            catch (Exception) { }
            return d.Length;
        }

        public Task<List<PickedEnd>> FromSelection() => _dispatcher.InvokeAsync(app =>
        {
            var uidoc = _session.RequireUi(app);
            var doc = uidoc.Document;
            var list = new List<PickedEnd>();
            foreach (var id in uidoc.Selection.GetElementIds())
            {
                if (!(doc.GetElement(id) is Conduit c)) continue;
                var cand = Read(doc, c);
                if (cand.OpenEnds.Count == 0) continue;
                // Only unambiguous ends are taken: a conduit with both ends open needs the click (or Switch).
                list.Add(new PickedEnd { Conduit = cand, End = cand.OpenEnds[0] });
            }
            return list.Count > 2 ? new List<PickedEnd>() : list;
        });

        public Task SetPreview(RoutePreview preview) => _dispatcher.InvokeAsync(app =>
        {
            var uidoc = app.ActiveUIDocument;
            ConduitPreviewServer.Set(_doc, preview);
            try { if (uidoc != null && Same(uidoc.Document)) uidoc.RefreshActiveView(); } catch (Exception) { }
        });

        public Task<PickResult> Reread(IList<long> ids) => _dispatcher.InvokeAsync(app =>
        {
            var doc = _session.Require(app);
            var res = new PickResult();
            foreach (var id in ids)
                if (doc.GetElement(new ElementId(id)) is Conduit c && c.IsValidObject) res.Conduits.Add(Read(doc, c));
            return res;
        });

        public Task Highlight(IList<long> ids) => _dispatcher.InvokeAsync(app =>
        {
            var uidoc = _session.RequireUi(app);
            uidoc.Selection.SetElementIds(ids.Select(i => new ElementId(i)).ToList());
        });

        /// <summary>Open (unconnected) physical ends of a host-model conduit, with everything the planner needs.</summary>
        public static ConduitCandidate Read(Document doc, Conduit c)
        {
            var cand = new ConduitCandidate { ElementId = c == null ? -1 : c.Id.Value };
            if (c == null) { cand.Problem = "Not a conduit."; return cand; }
            var lc = c.Location as LocationCurve;
            if (lc?.Curve == null || !(lc.Curve is Line)) { cand.Problem = "Only straight conduits are supported."; return cand; }
            XYZ p0 = lc.Curve.GetEndPoint(0), p1 = lc.Curve.GetEndPoint(1);
            var type = doc.GetElement(c.GetTypeId()) as ConduitType;
            double dia = Param(c, BuiltInParameter.RBS_CONDUIT_DIAMETER_PARAM, c.Diameter);
            double od = Param(c, BuiltInParameter.RBS_CONDUIT_OUTER_DIAM_PARAM, dia);
            string blocker = Blocker(doc, c);
            foreach (Connector k in c.ConnectorManager.Connectors)
            {
                if (k.ConnectorType != ConnectorType.End || k.IsConnected) continue;
                int idx = k.Origin.DistanceTo(p0) <= k.Origin.DistanceTo(p1) ? 0 : 1;
                XYZ far = idx == 0 ? p1 : p0;
                cand.OpenEnds.Add(new ConduitEnd
                {
                    ElementId = c.Id.Value, EndIndex = idx, Origin = V(k.Origin), Direction = V(k.CoordinateSystem.BasisZ).Normalized(), FarEnd = V(far),
                    Diameter = dia, OuterDiameter = od, TypeId = c.GetTypeId().Value, TypeName = type?.Name ?? "", TypeWithFittings = type?.IsWithFitting ?? true,
                    HasElbow = type?.Elbow != null, LevelId = c.ReferenceLevel?.Id.Value ?? -1, Blocker = blocker
                });
            }
            if (cand.OpenEnds.Count == 0) cand.Problem = "Both ends are already connected.";
            return cand;
        }

        private static double Param(Element e, BuiltInParameter p, double fallback)
        {
            try { var x = e.get_Parameter(p); return x != null && x.HasValue ? x.AsDouble() : fallback; } catch (Exception) { return fallback; }
        }

        /// <summary>Why CausaFixIt will not modify this conduit ("" when it can).</summary>
        public static string Blocker(Document doc, Element e)
        {
            if (doc.IsReadOnly) return "the document is read-only.";
            if (e.Pinned) return "the conduit is pinned.";
            if (RevitCompat.IsValid(e.GroupId)) return "the conduit is in a group.";
            if (e.DesignOption != null) return "the conduit is in a design option.";
            if (doc.IsWorkshared)
            {
                try { if (WorksharingUtils.GetCheckoutStatus(doc, e.Id) == CheckoutStatus.OwnedByOtherUser) return "the conduit is borrowed by another user."; } catch (Exception) { }
            }
            return string.Empty;
        }

        private static Vec3 V(XYZ p) => new Vec3(p.X, p.Y, p.Z);
        private static XYZ X(Vec3 p) => new XYZ(p.X, p.Y, p.Z);

        // ------------------------------------------------------------------ apply

        public Task<ApplyResult> Apply(ApplyRequest request) => _dispatcher.InvokeAsync(app =>
        {
            var doc = _session.Require(app);
            var res = new ApplyResult();
            if (doc.IsReadOnly) { res.Messages.Add("The document is read-only."); return res; }
            var collector = new FailureCollector { DismissWarnings = true };
            var record = new ApplyRecord { DocumentKey = _session.DocumentKey, AppliedUtc = DateTime.UtcNow };
            _selfChange = true;
            try
            {
                using (var t = new Transaction(doc, "CausaFixIt – " + request.Description + " (" + request.Routes.Count + " route(s))"))
                {
                    var o = t.GetFailureHandlingOptions();
                    o.SetFailuresPreprocessor(collector);
                    o.SetClearAfterRollback(true);
                    t.SetFailureHandlingOptions(o);
                    if (t.Start() != TransactionStatus.Started) { res.Messages.Add("Revit did not start the transaction."); return res; }
                    try
                    {
                        if (request.Replace != null)
                        {
                            string err = RevertCore(doc, request.Replace);
                            if (err.Length > 0) { t.RollBack(); res.Messages.Add("Revise: the previous attempt was not replaced: " + err); return res; }
                            doc.Regenerate();
                        }
                        foreach (var route in request.Routes)
                        {
                            var outcome = new RouteOutcome { Number = route.Number };
                            res.Routes.Add(outcome);
                            if (request.ValidPairsOnly)
                            {
                                using (var st = new SubTransaction(doc))
                                {
                                    st.Start();
                                    try { Build(doc, route, outcome, record); st.Commit(); outcome.Created = true; }
                                    catch (Exception ex) { st.RollBack(); outcome.Error = ex.Message; Forget(outcome, record); }
                                }
                            }
                            else
                            {
                                Build(doc, route, outcome, record);
                                outcome.Created = true;
                            }
                        }
                    }
                    catch (Exception ex)
                    {
                        t.RollBack();
                        foreach (var r in res.Routes) { if (r.Error.Length == 0) r.Error = r.Created ? "rolled back with the batch" : ex.Message; r.Created = false; r.CreatedIds.Clear(); }
                        res.Messages.Add("Rolled back: " + ex.Message + " No route was created (all-or-nothing).");
                        Log("apply rolled back: " + ex.Message);
                        return res;
                    }
                    if (!res.Routes.Any(r => r.Created)) { t.RollBack(); res.Messages.Add("No route could be created; nothing was changed."); return res; }
                    var status = t.Commit();
                    res.Messages.AddRange(collector.Messages.Distinct().Take(20));
                    if (status != TransactionStatus.Committed || collector.HadErrors)
                    {
                        foreach (var r in res.Routes) { r.Created = false; r.CreatedIds.Clear(); }
                        res.Messages.Add("Revit rolled the operation back (" + status + "). Nothing was changed.");
                        return res;
                    }
                }
            }
            finally { _selfChange = false; }
            // Ends after Revit placed the fittings: Revise compares with these, so later user edits are never undone.
            foreach (var m in record.Moved)
                if (doc.GetElement(new ElementId(m.ElementId)) is Conduit c && c.Location is LocationCurve lc) m.Written = V(lc.Curve.GetEndPoint(m.EndIndex));
            res.Committed = true;
            res.Record = record;
            Log("applied " + res.Routes.Count(r => r.Created) + " route(s), " + record.CreatedIds.Count + " new element(s)");
            return res;
        });

        private static void Forget(RouteOutcome o, ApplyRecord rec)
        {
            rec.CreatedIds.RemoveAll(o.CreatedIds.Contains);
            rec.Moved.RemoveAll(m => o.ModifiedIds.Contains(m.ElementId));
            o.CreatedIds.Clear(); o.ModifiedIds.Clear();
        }

        /// <summary>
        /// Creates one route: re-acquires both conduits and their open ends, checks they did not move since the preview,
        /// moves the source end to the first PI and the target end to the last PI (only along their own axes), creates
        /// a conduit between consecutive PIs (same type, diameter, level, workset and phase as the source), places an
        /// elbow at every PI from the actual connectors, regenerates and verifies the connections.
        /// </summary>
        private static void Build(Document doc, RouteRequest r, RouteOutcome outcome, ApplyRecord rec)
        {
            var src = doc.GetElement(new ElementId(r.SourceId)) as Conduit ?? throw new InvalidOperationException("source conduit " + r.SourceId + " no longer exists.");
            var tgt = doc.GetElement(new ElementId(r.TargetId)) as Conduit ?? throw new InvalidOperationException("target conduit " + r.TargetId + " no longer exists.");
            foreach (var c in new[] { src, tgt }) { string b = Blocker(doc, c); if (b.Length > 0) throw new InvalidOperationException(c.Id.Value + ": " + b); }
            var sc = OpenEnd(src, r.SourceEnd, r.SourceOrigin, "source");
            var tc = OpenEnd(tgt, r.TargetEnd, r.TargetOrigin, "target");
            ElementId level = src.ReferenceLevel?.Id ?? ElementId.InvalidElementId;
            if (!RevitCompat.IsValid(level)) throw new InvalidOperationException("the source conduit has no reference level.");

            if (r.Pis.Count == 0)
            {
                // Straight join: a conduit between the ends (if there is a gap) and a union at each joint.
                if (sc.Origin.DistanceTo(tc.Origin) < 1e-3) { Track(outcome, rec, doc.Create.NewUnionFitting(sc, tc)); }
                else
                {
                    var mid = NewSegment(doc, src, V(sc.Origin), V(tc.Origin), level, outcome, rec);
                    Track(outcome, rec, doc.Create.NewUnionFitting(sc, Nearest(mid, sc.Origin)));
                    Track(outcome, rec, doc.Create.NewUnionFitting(Nearest(mid, tc.Origin), tc));
                }
            }
            else
            {
                MoveEnd(src, r.SourceEnd, r.Pis[0], outcome, rec);
                MoveEnd(tgt, r.TargetEnd, r.Pis[r.Pis.Count - 1], outcome, rec);
                var chain = new List<Conduit> { src };
                for (int i = 0; i + 1 < r.Pis.Count; i++) chain.Add(NewSegment(doc, src, r.Pis[i], r.Pis[i + 1], level, outcome, rec));
                chain.Add(tgt);
                doc.Regenerate();
                for (int i = 0; i < r.Pis.Count; i++)
                {
                    XYZ pi = X(r.Pis[i]);
                    var a = Nearest(chain[i], pi);
                    var b = Nearest(chain[i + 1], pi);
                    if (a.Origin.DistanceTo(pi) > 1e-4 || b.Origin.DistanceTo(pi) > 1e-4) throw new InvalidOperationException("bend " + (i + 1) + ": the conduit ends do not meet at the bend point.");
                    FamilyInstance elbow;
                    try { elbow = doc.Create.NewElbowFitting(a, b); }
                    catch (Exception ex) { throw new InvalidOperationException("bend " + (i + 1) + ": Revit could not place the elbow (" + ex.Message + "). Check the type's elbow family, its angle range and the room for its radius."); }
                    if (elbow == null) throw new InvalidOperationException("bend " + (i + 1) + ": Revit returned no elbow.");
                    Track(outcome, rec, elbow);
                    outcome.Elbows++;
                }
            }
            doc.Regenerate();
            Verify(doc, outcome, src, r.SourceEnd, tgt, r.TargetEnd);
            outcome.ModifiedIds.AddRange(new[] { src.Id.Value, tgt.Id.Value });
        }

        private static Connector OpenEnd(Conduit c, int endIndex, Vec3 expected, string what)
        {
            var lc = (LocationCurve)c.Location;
            XYZ p = lc.Curve.GetEndPoint(endIndex);
            var k = Nearest(c, p);
            if (k.IsConnected) throw new InvalidOperationException("the " + what + " end of " + c.Id.Value + " is now connected (the model changed since the preview: re-read).");
            if (V(k.Origin).DistanceTo(expected) > 1e-3) throw new InvalidOperationException("the " + what + " end of " + c.Id.Value + " moved since the preview (re-read).");
            return k;
        }

        private static Connector Nearest(MEPCurve c, XYZ p)
        {
            Connector best = null; double bd = double.MaxValue;
            foreach (Connector k in c.ConnectorManager.Connectors)
            {
                if (k.ConnectorType != ConnectorType.End) continue;
                double d = k.Origin.DistanceTo(p);
                if (d < bd) { bd = d; best = k; }
            }
            return best ?? throw new InvalidOperationException("conduit " + c.Id.Value + " has no end connector.");
        }

        private static void MoveEnd(Conduit c, int endIndex, Vec3 to, RouteOutcome o, ApplyRecord rec)
        {
            var lc = (LocationCurve)c.Location;
            XYZ a = lc.Curve.GetEndPoint(0), b = lc.Curve.GetEndPoint(1);
            rec.Moved.Add(new MovedEnd { ElementId = c.Id.Value, EndIndex = endIndex, Original = V(endIndex == 0 ? a : b) });
            XYZ n = X(to);
            if ((endIndex == 0 ? b : a).DistanceTo(n) < 1e-3) throw new InvalidOperationException("conduit " + c.Id.Value + " would have no length left.");
            lc.Curve = endIndex == 0 ? Line.CreateBound(n, b) : Line.CreateBound(a, n);
        }

        private static Conduit NewSegment(Document doc, Conduit like, Vec3 a, Vec3 b, ElementId level, RouteOutcome o, ApplyRecord rec)
        {
            var c = Conduit.Create(doc, like.GetTypeId(), X(a), X(b), level);
            Copy(like, c, BuiltInParameter.RBS_CONDUIT_DIAMETER_PARAM);
            try
            {
                var ws = c.get_Parameter(BuiltInParameter.ELEM_PARTITION_PARAM);
                if (doc.IsWorkshared && ws != null && !ws.IsReadOnly) ws.Set(like.WorksetId.IntegerValue);
            }
            catch (Exception) { }
            try
            {
                var ph = like.get_Parameter(BuiltInParameter.PHASE_CREATED);
                var mine = c.get_Parameter(BuiltInParameter.PHASE_CREATED);
                if (ph != null && mine != null && !mine.IsReadOnly) mine.Set(ph.AsElementId());
            }
            catch (Exception) { }
            o.CreatedIds.Add(c.Id.Value); rec.CreatedIds.Add(c.Id.Value);
            o.Conduits++;
            return c;
        }

        private static void Copy(Element from, Element to, BuiltInParameter p)
        {
            var s = from.get_Parameter(p); var d = to.get_Parameter(p);
            if (s == null || d == null || d.IsReadOnly) return;
            if (!d.Set(s.AsDouble())) throw new InvalidOperationException("the diameter could not be set on the new conduit.");
        }

        private static void Track(RouteOutcome o, ApplyRecord rec, Element e)
        {
            if (e == null) throw new InvalidOperationException("Revit returned no fitting.");
            o.CreatedIds.Add(e.Id.Value); rec.CreatedIds.Add(e.Id.Value);
        }

        /// <summary>Every created element is connected at both ends; the source and target ends are now connected; no new open end.</summary>
        private static void Verify(Document doc, RouteOutcome o, Conduit src, int se, Conduit tgt, int te)
        {
            foreach (long id in o.CreatedIds)
            {
                var e = doc.GetElement(new ElementId(id));
                if (e == null || !e.IsValidObject) throw new InvalidOperationException("element " + id + " was removed by Revit while regenerating.");
                ConnectorManager cm = (e as MEPCurve)?.ConnectorManager ?? (e as FamilyInstance)?.MEPModel?.ConnectorManager;
                if (cm == null) continue;
                foreach (Connector k in cm.Connectors)
                    if (k.ConnectorType == ConnectorType.End && !k.IsConnected) throw new InvalidOperationException("element " + id + " has an unconnected end after regeneration (dangling).");
            }
            foreach (var (c, i, what) in new[] { (src, se, "source"), (tgt, te, "target") })
            {
                var lc = (LocationCurve)c.Location;
                var k = Nearest(c, lc.Curve.GetEndPoint(i));
                if (!k.IsConnected) throw new InvalidOperationException("the " + what + " conduit " + c.Id.Value + " is not connected to the route.");
                var len = lc.Curve.GetEndPoint(0).DistanceTo(lc.Curve.GetEndPoint(1));
                if (len < 1e-3) throw new InvalidOperationException("the " + what + " conduit " + c.Id.Value + " was trimmed to nothing.");
            }
        }

        // ------------------------------------------------------------------ revert / revise

        public Task<ApplyResult> Revert(ApplyRecord record) => _dispatcher.InvokeAsync(app =>
        {
            var doc = _session.Require(app);
            var res = new ApplyResult();
            _selfChange = true;
            try
            {
                using (var t = new Transaction(doc, "CausaFixIt – Remove last conduit attempt"))
                {
                    var collector = new FailureCollector { DismissWarnings = true };
                    var o = t.GetFailureHandlingOptions(); o.SetFailuresPreprocessor(collector); t.SetFailureHandlingOptions(o);
                    t.Start();
                    string err = RevertCore(doc, record);
                    if (err.Length > 0) { t.RollBack(); res.Messages.Add(err); return res; }
                    if (t.Commit() != TransactionStatus.Committed || collector.HadErrors) { res.Messages.Add("Revit rolled it back: " + string.Join(" ", collector.Messages)); return res; }
                }
            }
            finally { _selfChange = false; }
            res.Committed = true;
            Log("reverted " + record.CreatedIds.Count + " element(s)");
            return res;
        });

        /// <summary>
        /// Removes exactly what an attempt created and puts back the ends it moved, but only if all of that is still as the
        /// attempt left it; otherwise nothing is touched (later work by the user is never undone).
        /// </summary>
        private static string RevertCore(Document doc, ApplyRecord rec)
        {
            if (rec.DocumentKey.Length > 0 && rec.Moved.Count + rec.CreatedIds.Count == 0) return string.Empty;
            foreach (long id in rec.CreatedIds)
                if (!(doc.GetElement(new ElementId(id)) is Element e) || !e.IsValidObject) return "element " + id + " of that attempt no longer exists (it was changed or deleted since): use Revit's Undo instead.";
            foreach (var m in rec.Moved)
            {
                if (!(doc.GetElement(new ElementId(m.ElementId)) is Conduit c) || !(c.Location is LocationCurve lc)) return "conduit " + m.ElementId + " no longer exists.";
                if (V(lc.Curve.GetEndPoint(m.EndIndex)).DistanceTo(m.Written) > 1e-4) return "conduit " + m.ElementId + " was changed after the attempt: it is not reverted automatically.";
            }
            doc.Delete(rec.CreatedIds.Select(i => new ElementId(i)).ToList());
            foreach (var m in rec.Moved)
            {
                var c = (Conduit)doc.GetElement(new ElementId(m.ElementId));
                var lc = (LocationCurve)c.Location;
                XYZ a = lc.Curve.GetEndPoint(0), b = lc.Curve.GetEndPoint(1);
                lc.Curve = m.EndIndex == 0 ? Line.CreateBound(X(m.Original), b) : Line.CreateBound(a, X(m.Original));
            }
            return string.Empty;
        }

        // ------------------------------------------------------------------ events

        private bool Same(Document d) => d != null && (ReferenceEquals(d, _doc) || d.Equals(_doc));

        private void Subscribe(UIApplication app)
        {
            if (_subscribed) return;
            _app = app;
            app.Application.DocumentChanged += OnDocumentChanged;
            app.Application.DocumentClosing += OnDocumentClosing;
            _subscribed = true;
        }

        private void OnDocumentChanged(object sender, DocumentChangedEventArgs e)
        {
            try
            {
                if (_selfChange || !Same(e.GetDocument()) || _watched.Count == 0) return;
                var args = new ModelChangedEventArgs();
                args.Changed.AddRange(e.GetModifiedElementIds().Select(i => i.Value).Where(_watched.Contains));
                args.Deleted.AddRange(e.GetDeletedElementIds().Select(i => i.Value).Where(_watched.Contains));
                if (args.Changed.Count + args.Deleted.Count > 0) ModelChanged?.Invoke(this, args);
            }
            catch (Exception ex) { Log("DocumentChanged: " + ex.Message); }
        }

        private void OnDocumentClosing(object sender, DocumentClosingEventArgs e)
        {
            try { if (Same(e.Document)) ModelChanged?.Invoke(this, new ModelChangedEventArgs { DocumentClosing = true }); }
            catch (Exception ex) { Log("DocumentClosing: " + ex.Message); }
        }

        public void Dispose()
        {
            if (!_subscribed) return;
            var app = _app;
            _ = _dispatcher.InvokeAsync(a =>
            {
                try { a.Application.DocumentChanged -= OnDocumentChanged; } catch { }
                try { a.Application.DocumentClosing -= OnDocumentClosing; } catch { }
            });
            _subscribed = false;
        }
    }
}

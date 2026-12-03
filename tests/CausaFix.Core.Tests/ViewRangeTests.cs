using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using CausaFix.ViewRange.Execution;
using CausaFix.ViewRange.Geometry;
using CausaFix.ViewRange.Model;
using CausaFix.ViewRange.ViewModels;

namespace CausaFix.Core.Tests
{
    /// <summary>
    /// Simulated Revit for the View Range Visualizer: several documents, each with plans, 3D views and levels; an active
    /// document and view; and the same session rules as ViewRangeController (state per document, independent of the
    /// window; view activation never resets; Reset only the active document). Graphics are the mesh that would be drawn.
    /// </summary>
    public sealed class FakeViewRangeGateway : IViewRangeGateway
    {
        public sealed class FakeDoc
        {
            public string Key;
            public string Title;
            public List<LevelInfo> Levels = new List<LevelInfo>();
            public Dictionary<long, (string Name, long LevelId, List<RawPlane> Range)> Plans = new Dictionary<long, (string, long, List<RawPlane>)>();
            public Dictionary<long, string> Views3D = new Dictionary<long, string>();
            public long ActiveViewId;
            public bool Closed;
        }

        public readonly List<FakeDoc> Docs = new List<FakeDoc>();
        public readonly VisualizerSessionStore Store = new VisualizerSessionStore();
        public FakeDoc Active;
        public List<string> Calls = new List<string>();
        public int CreatedWorkingViews;
        private long _nextId = 900;

        public event EventHandler Changed;

        public FakeDoc AddDoc(string key, string title)
        {
            var d = new FakeDoc { Key = key, Title = title };
            d.Levels.Add(new LevelInfo { Id = 1, Name = "Level 1", ElevationFt = 0 });
            d.Levels.Add(new LevelInfo { Id = 2, Name = "Level 2", ElevationFt = 4000 / 304.8 });
            d.Plans[10] = ("L1 Floor Plan", 1, Range(PlaneReferenceKind.LevelAbove, 0, 1200, 0, 0));
            d.Plans[11] = ("L2 Floor Plan", 2, Range(PlaneReferenceKind.Unlimited, 0, 1200, 0, -500));
            d.Views3D[20] = "{3D}";
            d.Views3D[21] = "Coordination 3D";
            d.ActiveViewId = 10;
            Docs.Add(d);
            Active = Active ?? d;
            return d;
        }

        /// <summary>Top (kind, mm), Cut mm, Bottom mm, Depth mm — Cut/Bottom/Depth on the associated level.</summary>
        public static List<RawPlane> Range(PlaneReferenceKind top, double topMm, double cutMm, double bottomMm, double depthMm)
            => new List<RawPlane>
            {
                new RawPlane { Plane = ViewRangePlane.Top, Kind = top, OffsetFt = topMm / 304.8 },
                new RawPlane { Plane = ViewRangePlane.Cut, Kind = PlaneReferenceKind.AssociatedLevel, OffsetFt = cutMm / 304.8 },
                new RawPlane { Plane = ViewRangePlane.Bottom, Kind = PlaneReferenceKind.AssociatedLevel, OffsetFt = bottomMm / 304.8 },
                new RawPlane { Plane = ViewRangePlane.ViewDepth, Kind = PlaneReferenceKind.AssociatedLevel, OffsetFt = depthMm / 304.8 },
            };

        private PlanReading Read(FakeDoc d, long planId)
        {
            var p = d.Plans[planId];
            var r = new PlanReading { PlanId = planId, PlanName = p.Name, PlanTypeLabel = "Floor plan", AssociatedLevelName = d.Levels.First(l => l.Id == p.LevelId).Name };
            r.Planes.AddRange(ViewRangeResolver.Resolve(p.Range, d.Levels, p.LevelId));
            r.Extent.AddRange(ViewRangeExtents.FromCrop(Frame2D.World, 0, 0, 50, 30));
            r.ExtentSource = "crop region of the plan";
            return r;
        }

        private VisualizerSnapshot Snap()
        {
            var s = new VisualizerSnapshot();
            var d = Active;
            if (d == null) { s.Unavailable = "Open a project to use the View Range Visualizer."; return s; }
            s.HasDocument = true; s.DocumentKey = d.Key; s.DocumentTitle = d.Title;
            s.ActiveViewId = d.ActiveViewId;
            s.ActiveIs3D = d.Views3D.ContainsKey(d.ActiveViewId);
            s.ActiveViewName = s.ActiveIs3D ? d.Views3D[d.ActiveViewId] : d.Plans.TryGetValue(d.ActiveViewId, out var ap) ? ap.Name : "Sheet A101";
            s.ActivePlanId = d.Plans.ContainsKey(d.ActiveViewId) ? d.ActiveViewId : -1;
            s.Plans = d.Plans.Select(kv => new PlanItem { Id = kv.Key, Name = kv.Value.Name, TypeLabel = "Floor plan", LevelName = d.Levels.First(l => l.Id == kv.Value.LevelId).Name }).ToList();
            s.Views3D = d.Views3D.Select(kv => new View3DItem { Id = kv.Key, Name = kv.Value }).ToList();
            var session = Store.Find(d.Key);
            if (session != null)
            {
                if (session.Stale) Refresh(d, session);
                if (s.ActiveIs3D && session.HasPlan) session.Target3DName = s.ActiveViewName;
                s.Settings = session.Settings.Clone();
                s.Reading = session.HasPlan ? session.Reading : null;
                s.Target3DName = session.Target3DName;
                s.Message = session.Message;
                s.Revision = session.Revision;
                if (s.Reading != null && !s.ActiveIs3D) s.DisplayIssue = "The active view is not a 3D view. The View Range stays loaded and appears in any 3D view of this model.";
            }
            return s;
        }

        private void Refresh(FakeDoc d, VisualizerSession session)
        {
            session.Stale = false;
            if (!d.Plans.ContainsKey(session.PlanId)) { session.Clear("The source plan '" + session.Reading.PlanName + "' was deleted. Its View Range graphics were removed; pick another plan."); return; }
            session.Reading = Read(d, session.PlanId);
            session.Message = "Updated after a model change.";
            session.Touch();
        }

        /// <summary>What the 3D view of the active document would draw now (empty when not 3D or nothing loaded).</summary>
        public PlaneMesh Drawn(FakeDoc d = null)
        {
            d = d ?? Active;
            var s = Store.Find(d.Key);
            if (s == null || !s.HasPlan || !d.Views3D.ContainsKey(d.ActiveViewId)) return new PlaneMesh();
            return PlaneMeshBuilder.Build(s.Reading, s.Settings);
        }

        public Task<VisualizerSnapshot> GetSnapshot() { Calls.Add("GetSnapshot"); return Task.FromResult(Snap()); }

        public Task<VisualizerSnapshot> Show(long planId, TargetChoice target, DisplaySettings settings)
        {
            Calls.Add("Show " + planId + " " + target.Kind);
            var d = Active;
            var session = Store.GetOrCreate(d.Key);
            session.PlanId = planId; session.Reading = Read(d, planId); session.Stale = false;
            session.Settings = settings.Clone(); session.Message = string.Empty; session.Touch();
            switch (target.Kind)
            {
                case TargetKind.Existing: d.ActiveViewId = target.ViewId; break;
                case TargetKind.WorkingView:
                    long wid = d.Views3D.FirstOrDefault(v => v.Value == "View Range Visualizer 3D").Key;
                    if (wid == 0) { wid = _nextId++; d.Views3D[wid] = "View Range Visualizer 3D"; CreatedWorkingViews++; }
                    d.ActiveViewId = wid; break;
                case TargetKind.StayHere: session.Message = "The View Range is loaded. It appears when a 3D view of this model is active."; break;
            }
            return Task.FromResult(Snap());
        }

        public Task<VisualizerSnapshot> ApplySettings(DisplaySettings settings)
        {
            Calls.Add("Apply " + settings.Transparency + " " + string.Join(",", settings.Colors) + " " + string.Join(",", settings.Visible));
            var session = Store.GetOrCreate(Active.Key);
            var s = settings.Clone(); s.Normalize();
            if (!s.SameAs(session.Settings)) { session.Settings = s; session.Touch(); }
            return Task.FromResult(Snap());
        }

        public Task<VisualizerSnapshot> Reset()
        {
            Calls.Add("Reset");
            var session = Store.Find(Active.Key);
            if (session != null && session.PlanId > 0) session.Clear("Reset: the View Range graphics were removed from this model and the source plan was cleared.");
            else if (session != null) session.Message = "Nothing to reset: the View Range Visualizer shows nothing in this model.";
            var snap = Snap();
            if (snap.Message.Length == 0) snap.Message = "Nothing to reset: the View Range Visualizer shows nothing in this model.";
            return Task.FromResult(snap);
        }

        // ---- simulated Revit events
        public void ActivateView(long id) { Active.ActiveViewId = id; Changed?.Invoke(this, EventArgs.Empty); }
        public void ActivateDoc(FakeDoc d) { Active = d; Changed?.Invoke(this, EventArgs.Empty); }
        public void ModelChanged(FakeDoc d) { var s = Store.Find(d.Key); if (s != null && s.HasPlan) { s.Stale = true; Changed?.Invoke(this, EventArgs.Empty); } }
        public void CloseDoc(FakeDoc d) { d.Closed = true; Store.Remove(d.Key); Docs.Remove(d); Active = Docs.FirstOrDefault(); Changed?.Invoke(this, EventArgs.Empty); }
        public int Subscribers => Changed?.GetInvocationList().Length ?? 0;
    }

    public sealed class FakeViewRangeDialogs : IViewRangeDialogs
    {
        public Queue<TargetChoice> Targets = new Queue<TargetChoice>();
        public Queue<string> Colors = new Queue<string>();
        public List<string> Asked = new List<string>(), Errors = new List<string>();

        public TargetChoice ChooseTarget(string activeViewName, IList<View3DItem> views3D)
        {
            Asked.Add("target from " + activeViewName + " (" + views3D.Count + " 3D views)");
            return Targets.Count > 0 ? Targets.Dequeue() : null;
        }

        public string PickColor(string title, string currentHex) { Asked.Add("color " + title + " " + currentHex); return Colors.Count > 0 ? Colors.Dequeue() : null; }
        public void Error(string title, string message) => Errors.Add(message);
    }

    public static class ViewRangeTests
    {
        private const double Mm = 1 / 304.8;

        private static List<LevelInfo> Levels() => new List<LevelInfo>
        {
            new LevelInfo { Id = 1, Name = "Level 1", ElevationFt = 0 },
            new LevelInfo { Id = 2, Name = "Level 2", ElevationFt = 4000 * Mm },
            new LevelInfo { Id = 3, Name = "T.O. Slab", ElevationFt = 4300 * Mm, IsBuildingStory = false },
            new LevelInfo { Id = 4, Name = "Level 3", ElevationFt = 8000 * Mm },
            new LevelInfo { Id = 5, Name = "Basement", ElevationFt = -3500 * Mm },
        };

        private static RawPlane P(ViewRangePlane p, PlaneReferenceKind k, double mm, long level = -1) => new RawPlane { Plane = p, Kind = k, OffsetFt = mm * Mm, LevelId = level };

        // ------------------------------------------------------------ resolution

        [Test]
        public static void ResolvesLevelsOffsetsAndSpecialIds()
        {
            var raw = new[]
            {
                P(ViewRangePlane.Top, PlaneReferenceKind.LevelAbove, -100),
                P(ViewRangePlane.Cut, PlaneReferenceKind.AssociatedLevel, 1200),
                P(ViewRangePlane.Bottom, PlaneReferenceKind.Level, 50, 1),
                P(ViewRangePlane.ViewDepth, PlaneReferenceKind.LevelBelow, 0),
            };
            var r = ViewRangeResolver.Resolve(raw, Levels(), 2);
            var top = r.Single(p => p.Plane == ViewRangePlane.Top);
            Assert.Equal("Level 3", top.LevelName, "Level Above skips the non-story level T.O. Slab");
            Assert.Near(7900, top.ElevationFt.Value / Mm, 1e-6);
            Assert.Equal("Level Above", top.ReferenceNote);
            var cut = r.Single(p => p.Plane == ViewRangePlane.Cut);
            Assert.Equal("Level 2", cut.LevelName, "Associated Level is the plan's level, not assumed elsewhere");
            Assert.Near(5200, cut.ElevationFt.Value / Mm, 1e-6);
            Assert.Near(50, r.Single(p => p.Plane == ViewRangePlane.Bottom).ElevationFt.Value / Mm, 1e-6, "explicit level reference");
            var depth = r.Single(p => p.Plane == ViewRangePlane.ViewDepth);
            Assert.Equal("Level 1", depth.LevelName, "Level Below");
            Assert.Near(0, depth.ElevationFt.Value, 1e-9);
        }

        [Test]
        public static void UnlimitedAndMissingNeverInventAnElevation()
        {
            var raw = new[]
            {
                P(ViewRangePlane.Top, PlaneReferenceKind.Unlimited, 99999),
                P(ViewRangePlane.Cut, PlaneReferenceKind.Level, 1200, 77),
                P(ViewRangePlane.Bottom, PlaneReferenceKind.LevelBelow, 0),
                new RawPlane { Plane = ViewRangePlane.ViewDepth, Kind = PlaneReferenceKind.Unlimited, OffsetFt = double.NaN },
            };
            var r = ViewRangeResolver.Resolve(raw, Levels(), 5);   // Basement: nothing below
            Assert.True(r.All(p => !p.ElevationFt.HasValue), "no plane resolves");
            Assert.Equal("Unlimited", r[0].Condition);
            Assert.Contains("not found", r[1].Condition);
            Assert.Contains("No level below 'Basement'", r[2].Condition);
            Assert.Equal("Unlimited", r[3].Condition);
            var noAssoc = ViewRangeResolver.Resolve(new[] { P(ViewRangePlane.Cut, PlaneReferenceKind.AssociatedLevel, 0) }, Levels(), -1);
            Assert.False(noAssoc[0].IsResolved, "no associated level → no elevation");
            var nonFinite = ViewRangeResolver.Resolve(new[] { new RawPlane { Plane = ViewRangePlane.Cut, Kind = PlaneReferenceKind.Level, LevelId = 1, OffsetFt = double.PositiveInfinity } }, Levels(), 1);
            Assert.False(nonFinite[0].IsResolved, "infinite offset → no elevation");
            var err = ViewRangeResolver.Resolve(new[] { new RawPlane { Plane = ViewRangePlane.Cut, Error = "boom" } }, Levels(), 1);
            Assert.Contains("Not readable", err[0].Condition);
        }

        [Test]
        public static void LevelAboveUsesAllLevelsWhenNoneIsAStory()
        {
            var levels = Levels().Select(l => { l.IsBuildingStory = false; return l; }).ToList();
            var r = ViewRangeResolver.Resolve(new[] { P(ViewRangePlane.Top, PlaneReferenceKind.LevelAbove, 0) }, levels, 2);
            Assert.Equal("T.O. Slab", r[0].LevelName);
        }

        [Test]
        public static void CoincidentPlanesAreReportedWithRealValues()
        {
            var raw = new[]
            {
                P(ViewRangePlane.Top, PlaneReferenceKind.AssociatedLevel, 2300),
                P(ViewRangePlane.Cut, PlaneReferenceKind.AssociatedLevel, 1200),
                P(ViewRangePlane.Bottom, PlaneReferenceKind.AssociatedLevel, 0),
                P(ViewRangePlane.ViewDepth, PlaneReferenceKind.Level, 0.2, 1),   // 0.2 mm apart: coincident
            };
            var r = ViewRangeResolver.Resolve(raw, Levels(), 1);
            Assert.True(r[2].CoincidentWith.SequenceEqual(new[] { ViewRangePlane.ViewDepth }), "Bottom = View Depth");
            Assert.True(r[3].CoincidentWith.SequenceEqual(new[] { ViewRangePlane.Bottom }), "View Depth = Bottom");
            Assert.Near(0.2, r[3].ElevationFt.Value / Mm, 1e-9, "real value kept");
            Assert.Equal(0, r[1].CoincidentWith.Count);
        }

        [Test]
        public static void MillimetreFormatting()
        {
            Assert.Equal("1,200", ViewRangeMath.Mm(1200 * Mm));
            Assert.Equal("-3,500", ViewRangeMath.Mm(-3500 * Mm));
            Assert.Equal("0", ViewRangeMath.Mm(-0.01 * Mm));
            Assert.Equal("12.5", ViewRangeMath.Mm(12.5 * Mm));
            Assert.Equal("+1,200", ViewRangeMath.SignedMm(1200 * Mm));
            Assert.Equal("0", ViewRangeMath.SignedMm(0));
            Assert.Equal("-500", ViewRangeMath.SignedMm(-500 * Mm));
        }

        // ------------------------------------------------------------ extents

        [Test]
        public static void CropExtentFollowsTheRotatedFrame()
        {
            double a = 30 * Math.PI / 180;
            var f = new Frame2D { Ox = 100, Oy = 50, Xx = Math.Cos(a), Xy = Math.Sin(a), Yx = -Math.Sin(a), Yy = Math.Cos(a) };
            var e = ViewRangeExtents.FromCrop(f, -10, -5, 10, 5);
            Assert.Equal(4, e.Count);
            Assert.Near(100 + 10 * Math.Cos(a) - 5 * -Math.Sin(a), e[1].X, 1e-9, "corner 1 X");
            Assert.Near(50 + 10 * Math.Sin(a) - 5 * Math.Cos(a), e[1].Y, 1e-9, "corner 1 Y");
            double side = Math.Sqrt(Math.Pow(e[1].X - e[0].X, 2) + Math.Pow(e[1].Y - e[0].Y, 2));
            Assert.Near(20, side, 1e-9, "width kept");
            Assert.True(ViewRangeExtents.FromCrop(f, 0, 0, 0.01, 5) == null, "degenerate crop rejected");
            Assert.True(ViewRangeExtents.FromCrop(f, 0, 0, 1e9, 5) == null, "huge crop rejected");
            Assert.True(ViewRangeExtents.FromCrop(new Frame2D { Xx = 2 }, 0, 0, 10, 10) == null, "non-orthonormal frame rejected");
        }

        [Test]
        public static void ModelExtentIsBoundedAndIgnoresStrays()
        {
            var boxes = new List<Box2D>();
            for (int i = 0; i < 100; i++) boxes.Add(new Box2D(i, 0, i + 1, 40));       // building 0..100 x 0..40 ft
            boxes.Add(new Box2D(30000, 30000, 30001, 30001));                              // stray element 9 km away
            boxes.Add(new Box2D(0, 0, 1e12, 1));                                           // absurd box ignored
            boxes.Add(new Box2D(double.NaN, 0, 1, 1));                                     // not finite ignored
            var e = ViewRangeExtents.FromBoxes(null, boxes);
            Assert.True(e != null, "extent found");
            double maxX = e.Max(p => p.X), minX = e.Min(p => p.X);
            Assert.True(maxX < 200 && minX > -20, "stray trimmed (" + minX + ".." + maxX + ")");
            Assert.True(maxX >= 100 && minX <= 0, "building covered with margin");
            Assert.True(ViewRangeExtents.FromBoxes(null, new List<Box2D>()) == null, "nothing → null (caller falls back)");
            var d = ViewRangeExtents.Default(null, 0, 0);
            Assert.Near(ViewRangeExtents.DefaultSideFt, d[1].X - d[0].X, 1e-9, "default square is finite");
        }

        // ------------------------------------------------------------ mesh

        private static PlanReading Reading(params (ViewRangePlane P, double? Mm)[] planes)
        {
            var r = new PlanReading { PlanId = 10, PlanName = "L1" };
            foreach (var (p, mm) in planes)
                r.Planes.Add(new PlaneReading { Plane = p, ElevationFt = mm.HasValue ? mm * Mm : null, Condition = mm.HasValue ? "" : "Unlimited", Kind = mm.HasValue ? PlaneReferenceKind.Level : PlaneReferenceKind.Unlimited });
            ViewRangeResolver.MarkCoincident(r.Planes);
            r.Extent.AddRange(ViewRangeExtents.FromCrop(Frame2D.World, 0, 0, 60, 30));
            return r;
        }

        [Test]
        public static void MeshDrawsVisibleResolvedPlanesAtTheirElevations()
        {
            var r = Reading((ViewRangePlane.Top, null), (ViewRangePlane.Cut, 1200), (ViewRangePlane.Bottom, 0), (ViewRangePlane.ViewDepth, -300));
            var s = new DisplaySettings();
            var m = PlaneMeshBuilder.Build(r, s);
            Assert.True(m.Drawn.SequenceEqual(new[] { ViewRangePlane.Cut, ViewRangePlane.Bottom, ViewRangePlane.ViewDepth }), "Unlimited Top not drawn");
            Assert.Equal(3 * 4, m.TriangleCount, "2 triangles per plane, both windings");
            Assert.Equal(3 * 4, m.LineCount, "4 edges per plane");
            Assert.True(m.FacesTransparent);
            Assert.Near(1200, m.MaxZ / Mm, 1e-6); Assert.Near(-300, m.MinZ / Mm, 1e-6);
            var cutColour = m.FaceVertices.First(v => Math.Abs(v.Z - 1200 * Mm) < 1e-9);
            Assert.True(cutColour.R == 0xFF && cutColour.G == 0x1A && cutColour.B == 0x1A, "Cut is vivid red");
            Assert.Equal((byte)Math.Round(55 * 255.0 / 100), cutColour.Transparency, "default transparency");
            Assert.True(m.EdgeVertices.All(v => v.Transparency == 0), "edges opaque");

            s.Visible[(int)ViewRangePlane.Cut] = false;
            s.Transparency = 0;
            var m2 = PlaneMeshBuilder.Build(r, s);
            Assert.False(m2.Drawn.Contains(ViewRangePlane.Cut), "hidden plane not drawn");
            Assert.False(m2.FacesTransparent, "0 % = opaque pass");
            Assert.True(PlaneMeshBuilder.Build(Reading((ViewRangePlane.Top, null)), s).IsEmpty, "nothing finite → empty");
        }

        [Test]
        public static void CoincidentPlanesBecomeNonOverlappingBandsAtRealElevations()
        {
            var r = Reading((ViewRangePlane.Top, 2300), (ViewRangePlane.Cut, 1200), (ViewRangePlane.Bottom, 0), (ViewRangePlane.ViewDepth, 0));
            var m = PlaneMeshBuilder.Build(r, new DisplaySettings());
            Assert.Equal(1, m.BandGroups.Count);
            Assert.True(m.BandGroups[0].SequenceEqual(new[] { ViewRangePlane.Bottom, ViewRangePlane.ViewDepth }), "Bottom/View Depth banded");
            // Every strip at z = 0 covers a different slice of the extent: no two surfaces share pixels (no z-fighting).
            var strips = new List<(double x0, double x1, byte r)>();
            for (int i = 0; i < m.FaceVertices.Count; i += 4)
            {
                var v = m.FaceVertices.Skip(i).Take(4).ToList();
                if (Math.Abs(v[0].Z) > 1e-9) continue;
                strips.Add((v.Min(p => p.X), v.Max(p => p.X), v[0].R));
            }
            Assert.Equal(2 * PlaneMeshBuilder.BandsPerPlane, strips.Count);
            strips.Sort((a, b) => a.x0.CompareTo(b.x0));
            for (int i = 1; i < strips.Count; i++) Assert.True(strips[i].x0 >= strips[i - 1].x1 - 1e-9, "strips do not overlap");
            Assert.Near(60, strips.Sum(s => s.x1 - s.x0), 1e-9, "strips cover the whole extent");
            Assert.True(strips.Select(s => s.r).Distinct().Count() == 2, "both colours present");

            // Near-coincident (10 mm): still banded, each at its own real elevation.
            var near = Reading((ViewRangePlane.Cut, 1200), (ViewRangePlane.Bottom, 1210));
            var mn = PlaneMeshBuilder.Build(near, new DisplaySettings());
            Assert.Equal(1, mn.BandGroups.Count);
            Assert.True(mn.FaceVertices.Any(v => Math.Abs(v.Z - 1210 * Mm) < 1e-9) && mn.FaceVertices.Any(v => Math.Abs(v.Z - 1200 * Mm) < 1e-9), "real elevations kept");
            Assert.False(near.Planes[0].CoincidentWith.Any(), "10 mm apart is not reported as coincident");
        }

        // ------------------------------------------------------------ session store

        [Test]
        public static void SessionsArePerDocumentAndResetKeepsColours()
        {
            var store = new VisualizerSessionStore();
            var a = store.GetOrCreate("A"); var b = store.GetOrCreate("B");
            a.PlanId = 10; a.Reading = new PlanReading(); a.Settings.Colors[0] = "#123456";
            b.PlanId = 11; b.Reading = new PlanReading();
            int rev = a.Revision;
            a.Clear("reset");
            Assert.False(a.HasPlan); Assert.True(b.HasPlan, "other document untouched");
            Assert.Equal("#123456", a.Settings.Colors[0], "colours kept");
            Assert.True(a.Revision > rev, "graphics invalidated");
            a.Clear("again");
            Assert.False(a.HasPlan, "idempotent");
            Assert.True(store.Remove("A") && store.Find("A") == null && store.Count == 1);
            store.Rename("B", "B2");
            Assert.True(store.Find("B2") == b && store.Find("B") == null);
        }

        [Test]
        public static void SettingsNormalizeAndCompare()
        {
            var s = new DisplaySettings { Transparency = 150 };
            s.Colors[1] = "not a colour"; s.Colors[2] = "#abc";
            s.Normalize();
            Assert.Equal(DisplaySettings.MaxTransparency, s.Transparency);
            Assert.Equal("#FF1A1A", s.Colors[1]);
            Assert.Equal("#AABBCC", s.Colors[2]);
            Assert.True(s.SameAs(s.Clone()));
            Assert.Equal("#00E640", DisplaySettings.DefaultColor(ViewRangePlane.Top));
            Assert.Equal("#0A6CFF", DisplaySettings.DefaultColor(ViewRangePlane.Bottom));
            Assert.Equal("#FF8C00", DisplaySettings.DefaultColor(ViewRangePlane.ViewDepth));
        }

        // ------------------------------------------------------------ window flow (view model + simulated session)

        private static ViewRangeVisualizerViewModel Vm(FakeViewRangeGateway gw, FakeViewRangeDialogs dlg)
        {
            var vm = new ViewRangeVisualizerViewModel(gw, dlg);
            vm.InitializeAsync().GetAwaiter().GetResult();
            return vm;
        }

        [Test]
        public static void ShowFromPlanAsksWhereAndCancelChangesNothing()
        {
            var gw = new FakeViewRangeGateway(); var doc = gw.AddDoc("A", "Hospital");
            var dlg = new FakeViewRangeDialogs();
            var vm = Vm(gw, dlg);
            Assert.Equal(10L, vm.SelectedPlan?.Id, "active plan preselected on first open");
            vm.ShowCommand.ExecuteAsync().GetAwaiter().GetResult();
            Assert.Equal(1, dlg.Asked.Count, "asked for a 3D view");
            Assert.False(gw.Calls.Any(c => c.StartsWith("Show", StringComparison.Ordinal)), "cancel → nothing shown");
            Assert.Equal(10L, doc.ActiveViewId, "views not changed");

            dlg.Targets.Enqueue(new TargetChoice { Kind = TargetKind.Existing, ViewId = 21 });
            vm.ShowCommand.ExecuteAsync().GetAwaiter().GetResult();
            Assert.Equal(21L, doc.ActiveViewId, "existing 3D view opened");
            Assert.Equal(0, gw.CreatedWorkingViews, "no view created");
            Assert.Equal("Coordination 3D", vm.View3D);
            Assert.Contains("L1 Floor Plan", vm.SourcePlan);
            Assert.Equal("4,000", vm.Rows[0].Elevation, "Top at Level Above");
            Assert.Equal("1,200", vm.Rows[1].Elevation);
            Assert.False(gw.Drawn().IsEmpty, "planes drawn in the 3D view");
        }

        [Test]
        public static void WorkingViewIsCreatedOnceAndShowIn3DDoesNotAsk()
        {
            var gw = new FakeViewRangeGateway(); var doc = gw.AddDoc("A", "Hospital");
            var dlg = new FakeViewRangeDialogs();
            var vm = Vm(gw, dlg);
            dlg.Targets.Enqueue(new TargetChoice { Kind = TargetKind.WorkingView });
            vm.ShowCommand.ExecuteAsync().GetAwaiter().GetResult();
            Assert.Equal(1, gw.CreatedWorkingViews);
            gw.ActivateView(10);
            dlg.Targets.Enqueue(new TargetChoice { Kind = TargetKind.WorkingView });
            vm.ShowCommand.ExecuteAsync().GetAwaiter().GetResult();
            Assert.Equal(1, gw.CreatedWorkingViews, "working view reused");
            int asked = dlg.Asked.Count;
            vm.ShowCommand.ExecuteAsync().GetAwaiter().GetResult();   // active view is now 3D
            Assert.Equal(asked, dlg.Asked.Count, "no question when the active view is 3D");
            Assert.True(gw.Calls.Last().EndsWith("ActiveView", StringComparison.Ordinal));
        }

        [Test]
        public static void StatePersistsAcrossViewsWindowsAndSelection()
        {
            var gw = new FakeViewRangeGateway(); var doc = gw.AddDoc("A", "Hospital");
            var dlg = new FakeViewRangeDialogs();
            var vm = Vm(gw, dlg);
            gw.ActivateView(20);                                   // to 3D
            vm.ShowCommand.ExecuteAsync().GetAwaiter().GetResult();
            vm.Rows[1].Color = "#00FFFF";                          // user colour
            Assert.Equal("#00FFFF", gw.Store.Find("A").Settings.ColorOf(ViewRangePlane.Cut), "colour applied to the session");
            int revision = gw.Store.Find("A").Revision;

            gw.ActivateView(10);                                   // 3D → plan
            Assert.True(gw.Store.Find("A").HasPlan, "plan view activation does not reset");
            Assert.True(gw.Drawn().IsEmpty, "nothing drawn in a plan");
            Assert.Contains("not a 3D view", vm.Notes);
            gw.ActivateView(21);                                   // another 3D view
            Assert.False(gw.Drawn().IsEmpty, "graphics back automatically in another 3D view");
            Assert.Equal("Coordination 3D", vm.View3D);
            gw.ActivateView(20);

            vm.SelectedPlan = vm.FilteredPlans.First(p => p.Id == 11);   // selection change only
            Assert.Equal(10L, gw.Store.Find("A").PlanId, "selecting another plan does not switch the source");
            Assert.Contains("differs", vm.SelectionHint);

            vm.Detach();                                            // window closed
            Assert.Equal(0, gw.Subscribers, "no handler left after closing");
            Assert.True(gw.Store.Find("A").HasPlan, "closing the window does not reset");
            var vm2 = Vm(gw, dlg);                                  // reopened
            Assert.Equal(1, gw.Subscribers, "one handler per open window");
            Assert.Equal(10L, vm2.SelectedPlan?.Id, "source plan selected again");
            Assert.Equal("#00FFFF", vm2.Rows[1].Color, "colour restored");
            Assert.Contains("L1 Floor Plan", vm2.SourcePlan);
            Assert.Equal(revision, gw.Store.Find("A").Revision, "reopening does not rebuild or reset");
        }

        [Test]
        public static void ResetOnlyAffectsTheActiveDocumentAndIsIdempotent()
        {
            var gw = new FakeViewRangeGateway(); var a = gw.AddDoc("A", "Hospital"); var b = gw.AddDoc("B", "School");
            var dlg = new FakeViewRangeDialogs();
            var vm = Vm(gw, dlg);
            gw.ActivateView(20); vm.ShowCommand.ExecuteAsync().GetAwaiter().GetResult();
            gw.ActivateDoc(b); gw.ActivateView(21);
            Assert.Equal("School", vm.DocumentTitle, "window follows the active document");
            Assert.False(vm.HasSource, "School has its own (empty) session");
            vm.SelectedPlan = vm.FilteredPlans.First(p => p.Id == 11);
            vm.ShowCommand.ExecuteAsync().GetAwaiter().GetResult();
            Assert.Equal("Unlimited", vm.Rows[0].Elevation, "Top unlimited shown as a condition");

            gw.ActivateView(10);                                    // Reset from a non-3D view
            vm.ResetCommand.ExecuteAsync().GetAwaiter().GetResult();
            Assert.False(gw.Store.Find("B").HasPlan, "School reset");
            Assert.True(gw.Store.Find("A").HasPlan, "Hospital untouched");
            Assert.False(vm.HasSource);
            Assert.Equal("—", vm.Rows[1].Elevation, "values cleared");
            vm.ResetCommand.ExecuteAsync().GetAwaiter().GetResult();
            Assert.Contains("Nothing to reset", vm.Status, "second Reset is harmless");

            gw.ActivateDoc(a);
            Assert.True(vm.HasSource && vm.SourcePlan.Contains("L1 Floor Plan"), "Hospital's state shown again");
        }

        [Test]
        public static void ModelChangesRefreshAndDeletedPlanClears()
        {
            var gw = new FakeViewRangeGateway(); var doc = gw.AddDoc("A", "Hospital");
            var vm = Vm(gw, new FakeViewRangeDialogs());
            gw.ActivateView(20); vm.ShowCommand.ExecuteAsync().GetAwaiter().GetResult();
            doc.Levels[0].ElevationFt = 100 * Mm;                   // Level 1 moved up 100 mm
            gw.ModelChanged(doc);
            Assert.Equal("1,300", vm.Rows[1].Elevation, "cut follows the level");
            Assert.Contains("Updated", vm.Status);

            doc.Plans.Remove(10);
            gw.ModelChanged(doc);
            Assert.False(gw.Store.Find("A").HasPlan, "deleted source plan clears the session");
            Assert.True(gw.Drawn().IsEmpty, "graphics removed");
            Assert.Contains("deleted", vm.Status);

            gw.CloseDoc(doc);
            Assert.Equal(0, gw.Store.Count, "closing the document discards its session");
            Assert.Equal("No project open", vm.DocumentTitle);
        }

        [Test]
        public static void ColourPickerAndTransparencyApplyLiveAndCoalesce()
        {
            var gw = new FakeViewRangeGateway(); gw.AddDoc("A", "Hospital");
            var dlg = new FakeViewRangeDialogs();
            var vm = Vm(gw, dlg);
            gw.ActivateView(20); vm.ShowCommand.ExecuteAsync().GetAwaiter().GetResult();
            dlg.Colors.Enqueue("#abcdef");
            vm.PickColorCommand.Execute(vm.Rows[3]);
            Assert.Equal("#ABCDEF", gw.Store.Find("A").Settings.ColorOf(ViewRangePlane.ViewDepth));
            dlg.Colors.Enqueue(null);
            vm.PickColorCommand.Execute(vm.Rows[3]);
            Assert.Equal("#ABCDEF", vm.Rows[3].Color, "cancel keeps the colour");
            vm.Transparency = 200;
            Assert.Equal(DisplaySettings.MaxTransparency, gw.Store.Find("A").Settings.Transparency, "clamped");
            vm.Rows[2].Visible = false;
            Assert.False(gw.Drawn().Drawn.Contains(ViewRangePlane.Bottom), "hidden plane gone from the 3D view");
            Assert.True(gw.Store.Find("A").HasPlan, "visibility never resets");
        }
    }
}

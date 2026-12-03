using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Autodesk.Revit.DB;
using Autodesk.Revit.DB.Events;
using Autodesk.Revit.DB.ExternalService;
using Autodesk.Revit.UI;
using Autodesk.Revit.UI.Events;
using CausaFix.ViewRange.Execution;
using CausaFix.ViewRange.Geometry;
using CausaFix.ViewRange.Model;

namespace CausaFix.Revit.ViewRange
{
    /// <summary>
    /// The View Range Visualizer for the whole Revit session (one instance):
    ///  - per-document session state (<see cref="VisualizerSessionStore"/>), kept in memory only;
    ///  - one DirectContext3D server that draws each document's state in its 3D views;
    ///  - Revit events (view activated, document changed, document closing), subscribed once;
    ///  - one ExternalEvent dispatcher for requests from the window and deferred refreshes.
    /// Windows come and go; this stays. Closing the window, activating views or changing the selection never resets.
    /// </summary>
    public sealed class ViewRangeController : IViewRangeGateway
    {
        public const string WorkingViewName = "View Range Visualizer 3D";

        private static ViewRangeController _instance;

        /// <summary>Gets the session controller, creating it on first use. Must be called in a valid API context (command).</summary>
        public static ViewRangeController GetOrCreate(Action<string> trace)
        {
            if (_instance == null) _instance = new ViewRangeController(new RevitDispatcher(), trace);
            return _instance;
        }

        private sealed class DocEntry
        {
            public Document Doc;
            public string Key;
            public HashSet<long> WatchIds = new HashSet<long>();
            public bool RefreshQueued;
        }

        private readonly RevitDispatcher _dispatcher;
        private readonly Action<string> _trace;
        private readonly VisualizerSessionStore _store = new VisualizerSessionStore();
        private readonly List<DocEntry> _docs = new List<DocEntry>();
        private readonly Dictionary<string, PlaneBuffers> _buffers = new Dictionary<string, PlaneBuffers>(StringComparer.Ordinal);
        private readonly object _lock = new object();
        private ViewRangeDrawServer _server;
        private bool _serverRegistered, _eventsSubscribed;
        private string _serverError = string.Empty;

        private ViewRangeController(RevitDispatcher dispatcher, Action<string> trace)
        {
            _dispatcher = dispatcher;
            _trace = trace ?? (_ => { });
        }

        public event EventHandler Changed;

        internal void Trace(string message) => _trace(message);

        // ------------------------------------------------------------------ gateway (window requests, via ExternalEvent)

        public Task<VisualizerSnapshot> GetSnapshot() => _dispatcher.InvokeAsync(app =>
        {
            EnsureInfrastructure(app);
            return Snapshot(app);
        });

        public Task<VisualizerSnapshot> Show(long planId, TargetChoice target, DisplaySettings settings) => _dispatcher.InvokeAsync(app =>
        {
            EnsureInfrastructure(app);
            var uidoc = app.ActiveUIDocument;
            var doc = RequireProject(uidoc);
            var entry = Entry(doc, true);
            var session = _store.GetOrCreate(entry.Key);

            var plan = doc.GetElement(new ElementId(planId)) as ViewPlan;
            if (plan == null || !ViewRangeReader.IsSupportedPlan(plan))
                throw new InvalidOperationException("The selected view is not (or no longer) a plan with a View Range. Press Refresh and pick a plan again.");

            var reading = ViewRangeReader.Read(doc, plan, out var watch);
            entry.WatchIds = watch;
            session.PlanId = planId;
            session.Reading = reading;
            session.Stale = false;
            if (settings != null) { var s = settings.Clone(); s.Normalize(); session.Settings = s; }
            session.Message = string.Empty;
            session.Touch();
            _trace("View Range Visualizer: showing '" + plan.Name + "' (" + plan.Id.Value + ") in '" + doc.Title + "'");

            var view = uidoc.ActiveView;
            switch (target?.Kind ?? TargetKind.StayHere)
            {
                case TargetKind.ActiveView:
                    if (view is View3D v3) session.Target3DName = v3.Name;
                    break;
                case TargetKind.Existing:
                    var chosen = doc.GetElement(new ElementId(target.ViewId)) as View3D;
                    if (chosen == null || chosen.IsTemplate) throw new InvalidOperationException("The chosen 3D view no longer exists. Pick another one.");
                    session.Target3DName = chosen.Name;
                    if (view == null || view.Id != chosen.Id) { uidoc.RequestViewChange(chosen); session.Message = "Opening the 3D view '" + chosen.Name + "'."; }
                    break;
                case TargetKind.WorkingView:
                    var working = WorkingView(doc, session);
                    session.Target3DName = working.Name;
                    if (view == null || view.Id != working.Id) { uidoc.RequestViewChange(working); session.Message = "Opening the working 3D view '" + working.Name + "'."; }
                    break;
                default:
                    session.Message = "The View Range is loaded. It appears when a 3D view of this model is active.";
                    break;
            }
            Redraw(uidoc);
            return Snapshot(app);
        });

        public Task<VisualizerSnapshot> ApplySettings(DisplaySettings settings) => _dispatcher.InvokeAsync(app =>
        {
            var uidoc = app.ActiveUIDocument;
            var doc = RequireProject(uidoc);
            var session = _store.GetOrCreate(Entry(doc, true).Key);
            var s = (settings ?? new DisplaySettings()).Clone();
            s.Normalize();
            if (!s.SameAs(session.Settings))
            {
                session.Settings = s;
                session.Touch();
                if (session.HasPlan) Redraw(uidoc);
            }
            return Snapshot(app);
        });

        public Task<VisualizerSnapshot> Reset() => _dispatcher.InvokeAsync(app =>
        {
            var uidoc = app.ActiveUIDocument;
            var doc = uidoc?.Document;
            if (doc != null && !doc.IsFamilyDocument)
            {
                var entry = Entry(doc, false);
                var session = entry != null ? _store.Find(entry.Key) : null;
                if (session != null && (session.HasPlan || session.PlanId > 0))
                {
                    session.Clear("Reset: the View Range graphics were removed from this model and the source plan was cleared.");
                    entry.WatchIds.Clear();
                    DropBuffers(entry.Key);
                    Redraw(uidoc);
                    _trace("View Range Visualizer: reset in '" + doc.Title + "'");
                }
                else if (session != null) session.Message = "Nothing to reset: the View Range Visualizer shows nothing in this model.";
            }
            var snap = Snapshot(app);
            if (snap.Message.Length == 0) snap.Message = "Nothing to reset: the View Range Visualizer shows nothing in this model.";
            return snap;
        });

        // ------------------------------------------------------------------ snapshot

        private VisualizerSnapshot Snapshot(UIApplication app)
        {
            var snap = new VisualizerSnapshot();
            var uidoc = app.ActiveUIDocument;
            var doc = uidoc?.Document;
            if (doc == null) { snap.Unavailable = "Open a project to use the View Range Visualizer."; return snap; }
            snap.DocumentTitle = doc.Title;
            if (doc.IsFamilyDocument) { snap.Unavailable = "The active document is a family: the View Range Visualizer works on projects."; return snap; }
            snap.HasDocument = true;

            var entry = Entry(doc, true);
            snap.DocumentKey = entry.Key;
            var session = _store.Find(entry.Key);
            if (session != null && session.Stale) RefreshSession(doc, entry, session);

            var view = uidoc.ActiveView;
            if (view != null)
            {
                snap.ActiveViewId = view.Id.Value;
                snap.ActiveViewName = view.Name;
                snap.ActiveIs3D = view is View3D && !view.IsTemplate;
                if (ViewRangeReader.IsSupportedPlan(view)) snap.ActivePlanId = view.Id.Value;
            }
            snap.Plans = ViewRangeReader.ListPlans(doc);
            snap.Views3D = ViewRangeReader.List3DViews(doc);

            if (session != null)
            {
                if (snap.ActiveIs3D && session.HasPlan) session.Target3DName = view.Name;
                snap.Settings = session.Settings.Clone();
                snap.Reading = session.HasPlan ? session.Reading : null;
                snap.Target3DName = session.Target3DName;
                snap.Message = session.Message;
                snap.Revision = session.Revision;
            }

            if (snap.Reading != null)
            {
                var mesh = PlaneMeshBuilder.Build(snap.Reading, snap.Settings);
                if (_serverError.Length > 0) snap.DisplayIssue = "Revit did not accept the display server, so the planes cannot be drawn: " + _serverError;
                else if (!snap.ActiveIs3D) snap.DisplayIssue = "The active view is not a 3D view. The View Range stays loaded and appears in any 3D view of this model.";
                else if (mesh.IsEmpty) snap.DisplayIssue = snap.Reading.Planes.Any(p => p.IsResolved) ? "All planes with an elevation are hidden." : "No plane has a finite elevation, so there is nothing to draw.";
            }
            return snap;
        }

        // ------------------------------------------------------------------ infrastructure

        private void EnsureInfrastructure(UIApplication app)
        {
            if (!_eventsSubscribed)
            {
                app.ViewActivated += OnViewActivated;
                app.Application.DocumentChanged += OnDocumentChanged;
                app.Application.DocumentClosing += OnDocumentClosing;
                _eventsSubscribed = true;
                _trace("View Range Visualizer: events subscribed");
            }
            if (!_serverRegistered)
            {
                try
                {
                    _server = _server ?? new ViewRangeDrawServer(this);
                    var service = ExternalServiceRegistry.GetService(ExternalServices.BuiltInExternalServices.DirectContext3DService) as MultiServerService;
                    if (service == null) throw new InvalidOperationException("the DirectContext3D service is not available");
                    if (!service.IsRegisteredServerId(ViewRangeDrawServer.ServerGuid)) service.AddServer(_server);
                    var active = service.GetActiveServerIds();
                    if (!active.Contains(ViewRangeDrawServer.ServerGuid))
                    {
                        active.Add(ViewRangeDrawServer.ServerGuid);
                        service.SetActiveServers(active);
                    }
                    _serverRegistered = true;
                    _serverError = string.Empty;
                    _trace("View Range Visualizer: DirectContext3D server registered");
                }
                catch (Exception ex)
                {
                    _serverError = ex.Message;
                    _trace("View Range Visualizer: DirectContext3D registration failed: " + ex);
                }
            }
        }

        private static Document RequireProject(UIDocument uidoc)
        {
            var doc = uidoc?.Document;
            if (doc == null) throw new InvalidOperationException("No project is open in Revit.");
            if (doc.IsFamilyDocument) throw new InvalidOperationException("The active document is a family: the View Range Visualizer works on projects.");
            return doc;
        }

        /// <summary>The runtime identity of an open document (a GUID of this session; survives Save As).</summary>
        private DocEntry Entry(Document doc, bool create)
        {
            if (doc == null) return null;
            lock (_lock)
            {
                _docs.RemoveAll(d => !IsAlive(d.Doc));
                foreach (var d in _docs)
                    if (ReferenceEquals(d.Doc, doc) || d.Doc.Equals(doc)) return d;
                if (!create) return null;
                var e = new DocEntry { Doc = doc, Key = Guid.NewGuid().ToString("N") };
                _docs.Add(e);
                return e;
            }
        }

        private static bool IsAlive(Document d)
        {
            try { return d != null && d.IsValidObject; }
            catch (Exception) { return false; }
        }

        /// <summary>Buffers to draw for <paramref name="doc"/> (null when nothing to draw). Called by the draw server.</summary>
        internal PlaneBuffers BuffersFor(Document doc)
        {
            lock (_lock)
            {
                DocEntry entry = null;
                foreach (var d in _docs)
                    if (ReferenceEquals(d.Doc, doc) || (IsAlive(d.Doc) && d.Doc.Equals(doc))) { entry = d; break; }
                if (entry == null) return null;
                var session = _store.Find(entry.Key);
                if (session == null || !session.HasPlan) return null;
                if (_buffers.TryGetValue(entry.Key, out var b) && b.Revision == session.Revision) return b.Mesh.IsEmpty ? null : b;
                b?.Dispose();
                var fresh = new PlaneBuffers(session.Revision, PlaneMeshBuilder.Build(session.Reading, session.Settings));
                _buffers[entry.Key] = fresh;
                return fresh.Mesh.IsEmpty ? null : fresh;
            }
        }

        private void DropBuffers(string key)
        {
            lock (_lock)
            {
                if (_buffers.TryGetValue(key, out var b)) { b.Dispose(); _buffers.Remove(key); }
            }
        }

        private static void Redraw(UIDocument uidoc)
        {
            try { if (uidoc?.ActiveView is View3D) uidoc.RefreshActiveView(); }
            catch (Exception) { /* a redraw is best effort; Revit redraws on the next view change anyway */ }
        }

        /// <summary>Re-reads the source plan after a model change (or clears the session if the plan was deleted).</summary>
        private void RefreshSession(Document doc, DocEntry entry, VisualizerSession session)
        {
            session.Stale = false;
            if (session.PlanId <= 0) return;
            ViewPlan plan = null;
            try { plan = doc.GetElement(new ElementId(session.PlanId)) as ViewPlan; } catch (Exception) { }
            if (plan == null || !plan.IsValidObject)
            {
                string name = session.Reading?.PlanName ?? "the source plan";
                session.Clear("The source plan '" + name + "' was deleted. Its View Range graphics were removed; pick another plan.");
                entry.WatchIds.Clear();
                DropBuffers(entry.Key);
                _trace("View Range Visualizer: source plan deleted in '" + doc.Title + "'");
                return;
            }
            try
            {
                session.Reading = ViewRangeReader.Read(doc, plan, out var watch);
                entry.WatchIds = watch;
                session.Message = "Updated after a model change (" + DateTime.Now.ToString("HH:mm:ss") + ").";
            }
            catch (Exception ex)
            {
                session.Message = "The View Range could not be re-read after a model change: " + ex.Message + ". The previous values are shown.";
                _trace("View Range Visualizer: refresh failed: " + ex);
            }
            session.Touch();
        }

        private void RaiseChanged()
        {
            try { Changed?.Invoke(this, EventArgs.Empty); }
            catch (Exception ex) { _trace("View Range Visualizer: Changed handler: " + ex.Message); }
        }

        // ------------------------------------------------------------------ Revit events (never reset anything)

        private void OnViewActivated(object sender, ViewActivatedEventArgs e)
        {
            try
            {
                var doc = e.Document;
                var entry = Entry(doc, false);
                var session = entry != null ? _store.Find(entry.Key) : null;
                if (session != null && session.HasPlan)
                {
                    if (session.Stale) RefreshSession(doc, entry, session);
                    if (e.CurrentActiveView is View3D v && !v.IsTemplate) session.Target3DName = v.Name;
                }
                RaiseChanged();
            }
            catch (Exception ex) { _trace("View Range Visualizer: ViewActivated: " + ex.Message); }
        }

        private void OnDocumentChanged(object sender, DocumentChangedEventArgs e)
        {
            try
            {
                var doc = e.GetDocument();
                var entry = Entry(doc, false);
                var session = entry != null ? _store.Find(entry.Key) : null;
                if (session == null || !session.HasPlan || entry.RefreshQueued) return;
                if (!Affects(doc, entry, session, e)) return;
                session.Stale = true;
                entry.RefreshQueued = true;
                // Re-read at the next valid API context (ExternalEvent), not inside the change notification.
                _ = _dispatcher.InvokeAsync(app =>
                {
                    entry.RefreshQueued = false;
                    if (!IsAlive(entry.Doc) || !session.Stale) return;
                    RefreshSession(entry.Doc, entry, session);
                    var uidoc = app.ActiveUIDocument;
                    if (uidoc?.Document != null && uidoc.Document.Equals(entry.Doc)) Redraw(uidoc);
                    RaiseChanged();
                }).ContinueWith(t => { entry.RefreshQueued = false; }, TaskContinuationOptions.NotOnRanToCompletion);
            }
            catch (Exception ex) { _trace("View Range Visualizer: DocumentChanged: " + ex.Message); }
        }

        private static bool Affects(Document doc, DocEntry entry, VisualizerSession session, DocumentChangedEventArgs e)
        {
            var watch = entry.WatchIds;
            foreach (var id in e.GetDeletedElementIds()) if (watch.Contains(id.Value)) return true;
            foreach (var id in e.GetModifiedElementIds()) if (watch.Contains(id.Value)) return true;
            var regionCat = new ElementId(BuiltInCategory.OST_PlanRegion);
            foreach (var id in e.GetAddedElementIds())
            {
                Element el = null;
                try { el = doc.GetElement(id); } catch (Exception) { }
                if (el is Level) return true;
                try { if (el?.Category != null && el.Category.Id == regionCat && el.OwnerViewId.Value == session.PlanId) return true; }
                catch (Exception) { }
            }
            return false;
        }

        private void OnDocumentClosing(object sender, DocumentClosingEventArgs e)
        {
            try
            {
                var entry = Entry(e.Document, false);
                if (entry == null) return;
                _store.Remove(entry.Key);
                DropBuffers(entry.Key);
                lock (_lock) _docs.Remove(entry);
                _trace("View Range Visualizer: session of '" + e.Document.Title + "' discarded (document closing)");
                RaiseChanged();
            }
            catch (Exception ex) { _trace("View Range Visualizer: DocumentClosing: " + ex.Message); }
        }

        // ------------------------------------------------------------------ working 3D view

        /// <summary>
        /// The tool's own 3D view: reused when it exists, otherwise created in one transaction (one Undo step). Existing
        /// views are never modified. Only called when the user explicitly chooses it.
        /// </summary>
        private View3D WorkingView(Document doc, VisualizerSession session)
        {
            if (session.WorkingViewId > 0 && doc.GetElement(new ElementId(session.WorkingViewId)) is View3D known && !known.IsTemplate) return known;
            var existing = new FilteredElementCollector(doc).OfClass(typeof(View3D)).Cast<View3D>()
                .FirstOrDefault(v => !v.IsTemplate && string.Equals(v.Name, WorkingViewName, StringComparison.Ordinal));
            if (existing != null) { session.WorkingViewId = existing.Id.Value; return existing; }

            if (doc.IsReadOnly) throw new InvalidOperationException("The model is read-only, so a working 3D view cannot be created. Pick an existing 3D view.");
            var type = new FilteredElementCollector(doc).OfClass(typeof(ViewFamilyType)).Cast<ViewFamilyType>()
                .FirstOrDefault(t => t.ViewFamily == ViewFamily.ThreeDimensional);
            if (type == null) throw new InvalidOperationException("The model has no 3D view type. Pick an existing 3D view.");

            var names = new HashSet<string>(new FilteredElementCollector(doc).OfClass(typeof(View)).Cast<View>().Select(v => v.Name), StringComparer.OrdinalIgnoreCase);
            string name = WorkingViewName;
            for (int i = 2; names.Contains(name); i++) name = WorkingViewName + " (" + i + ")";

            View3D created;
            using (var t = new Transaction(doc, "Create View Range Visualizer 3D view"))
            {
                if (t.Start() != TransactionStatus.Started) throw new InvalidOperationException("Revit did not allow a transaction to create the working 3D view.");
                created = View3D.CreateIsometric(doc, type.Id);
                created.Name = name;
                if (t.Commit() != TransactionStatus.Committed) throw new InvalidOperationException("The working 3D view could not be created.");
            }
            session.WorkingViewId = created.Id.Value;
            _trace("View Range Visualizer: created working 3D view '" + name + "'");
            return created;
        }
    }
}

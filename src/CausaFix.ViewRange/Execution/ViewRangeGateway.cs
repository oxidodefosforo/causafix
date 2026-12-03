using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using CausaFix.ViewRange.Model;

namespace CausaFix.ViewRange.Execution
{
    /// <summary>A plan view that has a View Range (floor, ceiling, structural and area plans; templates excluded).</summary>
    public sealed class PlanItem
    {
        public long Id { get; set; }
        public string Name { get; set; } = string.Empty;
        /// <summary>English label from the API's ViewType (never a localized name).</summary>
        public string TypeLabel { get; set; } = string.Empty;
        public string LevelName { get; set; } = string.Empty;
        public string Display => Name + "  (" + TypeLabel + (LevelName.Length > 0 ? " · " + LevelName : "") + ")";
        public override string ToString() => Display;
    }

    public sealed class View3DItem
    {
        public long Id { get; set; }
        public string Name { get; set; } = string.Empty;
        public bool IsPerspective { get; set; }
        public string Display => Name + (IsPerspective ? "  (perspective)" : "");
        public override string ToString() => Display;
    }

    /// <summary>Where the planes are shown when Show is pressed from a view that is not 3D.</summary>
    public enum TargetKind
    {
        /// <summary>The active view is a 3D view: nothing to change.</summary>
        ActiveView = 0,
        /// <summary>Activate an existing 3D view chosen by the user (the view itself is not modified).</summary>
        Existing,
        /// <summary>Create (once) and activate the tool's own working 3D view; existing views are not modified.</summary>
        WorkingView,
        /// <summary>Keep the current view: the state is stored and the planes appear when a 3D view is activated.</summary>
        StayHere
    }

    public sealed class TargetChoice
    {
        public TargetKind Kind { get; set; }
        public long ViewId { get; set; } = -1;
    }

    /// <summary>What the window shows for the active document (DTO; no Revit types).</summary>
    public sealed class VisualizerSnapshot
    {
        public bool HasDocument { get; set; }
        /// <summary>Why the tool cannot work with the active document ("" when it can).</summary>
        public string Unavailable { get; set; } = string.Empty;
        public string DocumentTitle { get; set; } = string.Empty;
        public string DocumentKey { get; set; } = string.Empty;

        public long ActiveViewId { get; set; } = -1;
        public string ActiveViewName { get; set; } = string.Empty;
        public bool ActiveIs3D { get; set; }
        /// <summary>The active view's id when it is a supported plan, otherwise -1.</summary>
        public long ActivePlanId { get; set; } = -1;

        public List<PlanItem> Plans { get; set; } = new List<PlanItem>();
        public List<View3DItem> Views3D { get; set; } = new List<View3DItem>();

        public DisplaySettings Settings { get; set; } = new DisplaySettings();
        /// <summary>Source plan reading kept by the session (null when nothing is shown in this document).</summary>
        public PlanReading Reading { get; set; }
        /// <summary>3D view where the planes were last shown or seen ("" when none yet).</summary>
        public string Target3DName { get; set; } = string.Empty;
        /// <summary>Why the planes are not visible right now although the state is kept ("" when they are).</summary>
        public string DisplayIssue { get; set; } = string.Empty;
        /// <summary>Last event worth telling the user (plan deleted, refreshed after a model change …).</summary>
        public string Message { get; set; } = string.Empty;
        /// <summary>Increments each time the session's reading or settings change.</summary>
        public int Revision { get; set; }
    }

    /// <summary>
    /// Everything the View Range Visualizer asks of Revit. Implemented in CausaFix.Revit through ExternalEvent (valid API
    /// context). Always works on the active document; each document keeps its own session state. Nothing here modifies
    /// the View Range or any user element. The only model change ever made is the optional working 3D view, created
    /// when the user chooses it.
    /// </summary>
    public interface IViewRangeGateway
    {
        Task<VisualizerSnapshot> GetSnapshot();
        /// <summary>Reads <paramref name="planId"/>, stores it as the source plan of the active document and draws it.</summary>
        Task<VisualizerSnapshot> Show(long planId, TargetChoice target, DisplaySettings settings);
        /// <summary>Colours, visibility and transparency only (no re-read).</summary>
        Task<VisualizerSnapshot> ApplySettings(DisplaySettings settings);
        /// <summary>Removes this tool's graphics in the active document and clears its source plan and values. Idempotent.</summary>
        Task<VisualizerSnapshot> Reset();
        /// <summary>The session changed by itself (view activated, document switched/closed, model change). Raised on the UI thread.</summary>
        event EventHandler Changed;
    }

    public interface IViewRangeDialogs
    {
        /// <summary>Asks where to show the planes when the active view is not 3D. Null = cancel.</summary>
        TargetChoice ChooseTarget(string activeViewName, IList<View3DItem> views3D);
        /// <summary>Colour picker; returns "#RRGGBB" or null when cancelled.</summary>
        string PickColor(string title, string currentHex);
        void Error(string title, string message);
    }

    /// <summary>
    /// Per-document session state, independent of any window or graphics: the source plan, its last reading, the display
    /// settings and the target 3D view name. Lives only in memory for the Revit session (never written to the RVT).
    /// Graphics are rebuilt from it whenever needed.
    /// </summary>
    public sealed class VisualizerSession
    {
        public string DocumentKey { get; set; } = string.Empty;
        public long PlanId { get; set; } = -1;
        public PlanReading Reading { get; set; }
        public DisplaySettings Settings { get; set; } = new DisplaySettings();
        public string Target3DName { get; set; } = string.Empty;
        public long WorkingViewId { get; set; } = -1;
        public string Message { get; set; } = string.Empty;
        /// <summary>The model changed in a way that may affect the reading; it is re-read at the next API context.</summary>
        public bool Stale { get; set; }
        public int Revision { get; private set; }

        public bool HasPlan => PlanId > 0 && Reading != null;

        public void Touch() => Revision++;

        /// <summary>Reset: forgets the plan and its values (colours and transparency are kept as preferences).</summary>
        public void Clear(string message)
        {
            PlanId = -1;
            Reading = null;
            Stale = false;
            Target3DName = string.Empty;
            Message = message ?? string.Empty;
            Touch();
        }
    }

    /// <summary>Sessions by document; one per open document. Reset or close of one never touches another.</summary>
    public sealed class VisualizerSessionStore
    {
        private readonly Dictionary<string, VisualizerSession> _byKey = new Dictionary<string, VisualizerSession>(StringComparer.Ordinal);

        public VisualizerSession Find(string key) => key != null && _byKey.TryGetValue(key, out var s) ? s : null;

        public VisualizerSession GetOrCreate(string key)
        {
            if (key == null) throw new ArgumentNullException(nameof(key));
            if (!_byKey.TryGetValue(key, out var s)) _byKey[key] = s = new VisualizerSession { DocumentKey = key };
            return s;
        }

        public bool Remove(string key) => key != null && _byKey.Remove(key);

        /// <summary>A document's key changed (Save As): its session follows it.</summary>
        public void Rename(string oldKey, string newKey)
        {
            if (oldKey == null || newKey == null || oldKey == newKey || !_byKey.TryGetValue(oldKey, out var s)) return;
            _byKey.Remove(oldKey);
            s.DocumentKey = newKey;
            _byKey[newKey] = s;
        }

        public IReadOnlyCollection<VisualizerSession> All => _byKey.Values.ToList();
        public int Count => _byKey.Count;
    }
}

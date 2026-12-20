using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using CausaFix.Conduits.Geometry;
using CausaFix.Conduits.Model;

namespace CausaFix.Conduits.Execution
{
    /// <summary>The document and view the window works with.</summary>
    public sealed class ConduitContext
    {
        public bool HasDocument { get; set; }
        public string Unavailable { get; set; } = string.Empty;
        public string DocumentTitle { get; set; } = string.Empty;
        public string DocumentKey { get; set; } = string.Empty;
        public ProjectLengthUnit LengthUnit { get; set; } = ProjectLengthUnit.Millimeters;
        public string ActiveViewName { get; set; } = string.Empty;
        /// <summary>Why ends cannot be picked in the active view ("" when they can).</summary>
        public string ViewProblem { get; set; } = string.Empty;
        public bool DocumentReadOnly { get; set; }
        /// <summary>Conduits selected in Revit right now (used by "Use selection").</summary>
        public int PreselectedConduits { get; set; }
    }

    /// <summary>A selected conduit and its open ends (one or two).</summary>
    public sealed class ConduitCandidate
    {
        public long ElementId { get; set; }
        public List<ConduitEnd> OpenEnds { get; } = new List<ConduitEnd>();
        /// <summary>Why the conduit cannot be used ("" when it can).</summary>
        public string Problem { get; set; } = string.Empty;
    }

    public sealed class PickResult
    {
        public bool Cancelled { get; set; }
        public List<ConduitCandidate> Conduits { get; } = new List<ConduitCandidate>();
        public List<string> Messages { get; } = new List<string>();
    }

    /// <summary>One route to create: element ids and ends (re-acquired in Revit), PIs and planned bends.</summary>
    public sealed class RouteRequest
    {
        public int Number { get; set; }
        public long SourceId { get; set; }
        public int SourceEnd { get; set; }
        public long TargetId { get; set; }
        public int TargetEnd { get; set; }
        /// <summary>End positions the plan was made from (stale check).</summary>
        public Vec3 SourceOrigin { get; set; }
        public Vec3 TargetOrigin { get; set; }
        public List<Vec3> Pis { get; } = new List<Vec3>();
        public double Diameter { get; set; }
        public double PlannedRadius { get; set; }
    }

    public sealed class ApplyRequest
    {
        public List<RouteRequest> Routes { get; } = new List<RouteRequest>();
        /// <summary>Create only the routes that succeed; otherwise any failure rolls back the whole batch.</summary>
        public bool ValidPairsOnly { get; set; }
        /// <summary>A previous CausaFixIt attempt to revert first, in the same Undo step (Revise).</summary>
        public ApplyRecord Replace { get; set; }
        public string Description { get; set; } = "Batch Connect";
    }

    /// <summary>A conduit end moved by an attempt: where it was and where the attempt put it.</summary>
    public sealed class MovedEnd
    {
        public long ElementId { get; set; }
        public int EndIndex { get; set; }
        public Vec3 Original { get; set; }
        public Vec3 Written { get; set; }
    }

    /// <summary>What an applied attempt created and changed, so Revise can revert exactly that and nothing else.</summary>
    public sealed class ApplyRecord
    {
        public string DocumentKey { get; set; } = string.Empty;
        public List<long> CreatedIds { get; } = new List<long>();
        public List<MovedEnd> Moved { get; } = new List<MovedEnd>();
        public DateTime AppliedUtc { get; set; }
    }

    public sealed class RouteOutcome
    {
        public int Number { get; set; }
        public bool Created { get; set; }
        public string Error { get; set; } = string.Empty;
        public List<long> CreatedIds { get; } = new List<long>();
        public List<long> ModifiedIds { get; } = new List<long>();
        public int Elbows { get; set; }
        public int Conduits { get; set; }
    }

    public sealed class ApplyResult
    {
        /// <summary>The transaction committed (at least one route exists in the model).</summary>
        public bool Committed { get; set; }
        public List<RouteOutcome> Routes { get; } = new List<RouteOutcome>();
        public List<string> Messages { get; } = new List<string>();
        public ApplyRecord Record { get; set; }
    }

    /// <summary>
    /// Everything Conduit Modeling asks of Revit. Implemented in CausaFix.Revit through the ExternalEvent dispatcher;
    /// bound to the document the window was opened for. Matching and planning never call it.
    /// </summary>
    public interface IConduitGateway
    {
        Task<ConduitContext> GetContext();
        /// <summary>Uses the current Revit selection when it holds conduits, otherwise starts an interactive pick.</summary>
        Task<PickResult> Pick(bool source, bool useSelection);
        /// <summary>Reads the given conduits again (after a model change).</summary>
        Task<PickResult> Reread(IList<long> ids);
        Task Highlight(IList<long> ids);
        Task<ApplyResult> Apply(ApplyRequest request);
        /// <summary>Reverts an earlier attempt (only if its elements are still exactly as it left them).</summary>
        Task<ApplyResult> Revert(ApplyRecord record);
        /// <summary>Elements of interest were modified or deleted in the model (raised on the UI thread).</summary>
        event EventHandler<ModelChangedEventArgs> ModelChanged;
        /// <summary>Tell the gateway which elements the window depends on.</summary>
        void Watch(IEnumerable<long> ids);
    }

    /// <summary>One picked conduit and the open end nearest to the click.</summary>
    public sealed class PickedEnd
    {
        public bool Cancelled { get; set; }
        public ConduitCandidate Conduit { get; set; }
        public ConduitEnd End { get; set; }
        public string Message { get; set; } = string.Empty;
    }

    /// <summary>Planned route drawn temporarily in the Revit views of the document (no model element).</summary>
    public sealed class RoutePreview
    {
        public List<Vec3> Centerline { get; } = new List<Vec3>();
        public double Radius { get; set; }
        /// <summary>Drawn in the "blocked" colour (the plan is not valid).</summary>
        public bool Blocked { get; set; }
    }

    /// <summary>The Connect Conduits panel's extra needs: single picks at the click point and a preview in the Revit view.</summary>
    public interface IConnectGateway : IConduitGateway
    {
        /// <summary>Asks the user to click a conduit; the open end nearest the click is chosen.</summary>
        Task<PickedEnd> PickOne(string prompt);
        /// <summary>The conduits selected in Revit now, when they are usable (one or two with open ends).</summary>
        Task<List<PickedEnd>> FromSelection();
        /// <summary>Shows (or with null clears) the planned route in the document's views.</summary>
        Task SetPreview(RoutePreview preview);
    }

    public sealed class ModelChangedEventArgs : EventArgs
    {
        public List<long> Changed { get; } = new List<long>();
        public List<long> Deleted { get; } = new List<long>();
        public bool DocumentClosing { get; set; }
    }

    public interface IConduitDialogs
    {
        bool Confirm(string title, string message);
        void Info(string title, string message);
        void Error(string title, string message);
        /// <summary>A list of lines with an OK (true) / Cancel choice.</summary>
        bool Review(string title, string intro, IList<string> lines, string okText);
    }
}

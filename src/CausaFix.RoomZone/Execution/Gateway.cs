using System.Collections.Generic;
using System.Threading.Tasks;
using CausaFix.RoomZone.Model;

namespace CausaFix.RoomZone.Execution
{
    /// <summary>Revit side of Room &amp; Zone Data (CausaFix.Revit/RoomZone/RoomZoneService). DTOs only.</summary>
    public interface IRoomZoneGateway
    {
        Task<RoomZoneContext> ReadContext();
        /// <summary>
        /// Elements of the categories in scope with the current destination values and the rooms/spaces found for each
        /// (host and the selected links, every link instance with its own transform).
        /// </summary>
        Task<CollectResult> Collect(MatchSettings settings, IReadOnlyCollection<string> categories, IReadOnlyCollection<string> destinations, IReadOnlyCollection<string> sourceParameters);
        /// <summary>Writes in one transaction (one Undo). A value that changed since the preview is skipped and reported.</summary>
        Task<WriteResult> Apply(IReadOnlyList<ParameterWrite> writes);
        Task Select(IReadOnlyCollection<string> uids);
        Task Show(string uid);
        /// <summary>Creates (or reuses) a text shared parameter and binds it as an instance parameter to the categories.</summary>
        Task<SharedParameterResult> CreateSharedParameter(SharedParameterRequest request);
        /// <summary>Loads a tag family (.rfa); returns its name.</summary>
        Task<string> LoadFamily(string path);
        /// <summary>Native tags in the active view.</summary>
        Task<TagResult> PlaceTags(TagRequest request);
        /// <summary>Creates or updates a native schedule.</summary>
        Task<ScheduleResult> CreateSchedule(ScheduleSettings settings);
    }

    public interface IRoomZoneDialogs
    {
        bool Confirm(string title, string message);
        void Info(string title, string message);
        void Error(string title, string message);
        string Prompt(string title, string label, string defaultValue);
        string PickOpen(string title, string filter);
        string PickSave(string title, string filter, string suggestedName);
    }
}

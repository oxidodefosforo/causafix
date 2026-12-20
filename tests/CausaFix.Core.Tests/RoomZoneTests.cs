using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using CausaFix.Core.Profiles;
using CausaFix.RoomZone.Execution;
using CausaFix.RoomZone.Model;
using CausaFix.RoomZone.Planning;
using CausaFix.RoomZone.ViewModels;

namespace CausaFix.Core.Tests
{
    internal static class RzData
    {
        public const string Ltg = "OST_LightingFixtures";
        public const string Elec = "OST_ElectricalFixtures";

        public static SpatialHit Room(string no, string name, string zone = "", string source = "", string how = "inside")
        {
            var h = new SpatialHit { Uid = "r-" + no, Kind = SpatialKind.Room, Number = no, Name = name, Zone = zone, Source = source, How = how, Level = "Ground Floor" };
            h.Values["Department"] = no.StartsWith("1") ? "Surgery" : "Imaging";
            return h;
        }

        public static TargetElement El(string uid, string cat, string current = "", params SpatialHit[] hits)
        {
            var t = new TargetElement { Uid = uid, Id = uid.GetHashCode() & 0xFFFF, Category = cat, CategoryName = cat == Ltg ? "Lighting Fixtures" : "Electrical Fixtures", Description = "Fam : Type" };
            t.Current["Room Number"] = current;
            t.Current["Room Name"] = "";
            t.Current["Department"] = "";
            t.Hits.AddRange(hits);
            return t;
        }

        public static RoomZoneProfile Profile(WritePolicy policy = WritePolicy.Overwrite, UnmatchedPolicy un = UnmatchedPolicy.Keep)
        {
            var p = new RoomZoneProfile { Name = "t" };
            p.Settings.Unmatched = un; p.Settings.FallbackValue = "OUTSIDE";
            p.Mappings.Add(new MappingRule { Source = SourceNames.Number, Destination = "Room Number", Categories = { Ltg, Elec }, Policy = policy });
            p.Mappings.Add(new MappingRule { Source = "Department", Destination = "Department", Categories = { Ltg }, Policy = policy });
            return p;
        }
    }

    public static class RoomZoneTests
    {
        [Test]
        public static void RoomZone_StatusesPerElementAndParameter()
        {
            var c = new CollectResult();
            c.Targets.Add(RzData.El("a", RzData.Ltg, "", RzData.Room("101", "OR 1")));
            c.Targets.Add(RzData.El("b", RzData.Ltg, "101", RzData.Room("101", "OR 1")));
            c.Targets.Add(RzData.El("c", RzData.Elec, "999", RzData.Room("102", "OR 2")));
            c.Targets.Add(RzData.El("d", RzData.Elec, "5"));
            var locked = RzData.El("e", RzData.Elec, "", RzData.Room("103", "Store")); locked.Locked["Room Number"] = "Owned by Ana";
            c.Targets.Add(locked);
            var noParam = RzData.El("f", RzData.Elec, "", RzData.Room("103", "Store")); noParam.Current.Remove("Room Number");
            c.Targets.Add(noParam);

            var rows = RoomZonePlanner.Plan(RzData.Profile(WritePolicy.FillEmptyOnly), c);
            PreviewStatus S(string uid, string dest) => rows.Single(r => r.Target.Uid == uid && r.Parameter == dest).Status;
            Assert.Equal(PreviewStatus.Write, S("a", "Room Number"));
            Assert.Equal(PreviewStatus.Write, S("a", "Department"));
            Assert.Equal("Surgery", rows.Single(r => r.Target.Uid == "a" && r.Parameter == "Department").Proposed);
            Assert.Equal(PreviewStatus.Unchanged, S("b", "Room Number"));
            Assert.Equal(PreviewStatus.KeptNotEmpty, S("c", "Room Number"));
            Assert.False(rows.Any(r => r.Target.Uid == "c" && r.Parameter == "Department"), "Department is mapped for lighting only");
            Assert.Equal(PreviewStatus.Unmatched, S("d", "Room Number"));
            Assert.Equal(PreviewStatus.Locked, S("e", "Room Number"));
            Assert.Equal(PreviewStatus.MissingParameter, S("f", "Room Number"));

            rows = RoomZonePlanner.Plan(RzData.Profile(WritePolicy.Overwrite), c);
            Assert.Equal(PreviewStatus.Write, rows.Single(r => r.Target.Uid == "c").Status);
            var writes = RoomZonePlanner.Writes(rows);
            Assert.True(writes.Any(w => w.Uid == "c" && w.Value == "102" && w.Expected == "999"), "the write carries the value seen in the preview");
        }

        [Test]
        public static void RoomZone_UnmatchedKeepClearFallback()
        {
            var c = new CollectResult();
            c.Targets.Add(RzData.El("d", RzData.Elec, "5"));
            c.Targets.Add(RzData.El("e", RzData.Elec, ""));
            var keep = RoomZonePlanner.Plan(RzData.Profile(un: UnmatchedPolicy.Keep), c);
            Assert.True(keep.All(r => r.Status == PreviewStatus.Unmatched && !r.Writes));
            var clear = RoomZonePlanner.Plan(RzData.Profile(un: UnmatchedPolicy.Clear), c);
            Assert.Equal(PreviewStatus.Clear, clear[0].Status);
            Assert.True(clear[0].Proposed == null);
            Assert.Equal(PreviewStatus.Unchanged, clear[1].Status);
            var fb = RoomZonePlanner.Plan(RzData.Profile(un: UnmatchedPolicy.Fallback), c);
            Assert.Equal(PreviewStatus.Fallback, fb[0].Status);
            Assert.Equal("OUTSIDE", fb[1].Proposed);
            var fbFill = RoomZonePlanner.Plan(RzData.Profile(WritePolicy.FillEmptyOnly, UnmatchedPolicy.Fallback), c);
            Assert.Equal(PreviewStatus.KeptNotEmpty, fbFill[0].Status);
        }

        [Test]
        public static void RoomZone_AmbiguityIsPerValueAndCanBeResolved()
        {
            var c = new CollectResult();
            // on the wall between 101 and 102: same Department "Surgery"? 101 → Surgery, 102 → Surgery (both start with 1)
            c.Targets.Add(RzData.El("w", RzData.Ltg, "", RzData.Room("101", "OR 1", how: "within 300 mm"), RzData.Room("102", "OR 2", how: "within 300 mm")));
            var rows = RoomZonePlanner.Plan(RzData.Profile(), c);
            Assert.Equal(PreviewStatus.Ambiguous, rows.Single(r => r.Parameter == "Room Number").Status);
            Assert.Equal(PreviewStatus.Write, rows.Single(r => r.Parameter == "Department").Status);
            var chosen = new Dictionary<string, string> { ["w"] = c.Targets[0].Hits[1].Key };
            rows = RoomZonePlanner.Plan(RzData.Profile(), c, chosen);
            Assert.Equal("102", rows.Single(r => r.Parameter == "Room Number").Proposed);
        }

        [Test]
        public static void RoomZone_LinkInstancesAreDistinctHitsAndZoneSource()
        {
            var c = new CollectResult();
            // the same room of the same link, seen through two instances: two different hits
            c.Targets.Add(RzData.El("x", RzData.Ltg, "", RzData.Room("101", "OR 1", "ZONE A", "Arch.rvt #1"), RzData.Room("101", "OR 1", "ZONE A", "Arch.rvt #2")));
            var p = RzData.Profile();
            p.Settings.Source = SpatialSource.Spaces;
            p.Mappings.Add(new MappingRule { Kind = SourceKind.MepZone, Destination = "Room Name", Categories = { RzData.Ltg } });
            var rows = RoomZonePlanner.Plan(p, c);
            Assert.Equal(PreviewStatus.Write, rows.Single(r => r.Parameter == "Room Number").Status);   // same value through both instances
            Assert.Equal("ZONE A", rows.Single(r => r.Parameter == "Room Name").Proposed);
            Assert.Contains("Arch.rvt", rows[0].RoomOrSpace);
        }

        [Test]
        public static void RoomZone_ValidateMappingTable()
        {
            var p = new RoomZoneProfile { Name = "x" };
            p.Mappings.Add(new MappingRule { Source = "Number", Destination = "" });
            p.Mappings.Add(new MappingRule { Kind = SourceKind.MepZone, Destination = "Z", Categories = { "A" } });
            p.Mappings.Add(new MappingRule { Source = "Name", Destination = "Z", Categories = { "A" } });
            var e = RoomZonePlanner.Validate(p);
            Assert.True(e.Any(x => x.Contains("destination")));
            Assert.True(e.Any(x => x.Contains("at least one target category")));
            Assert.True(e.Any(x => x.Contains("MEP Zones come from Spaces")));
            Assert.True(e.Any(x => x.Contains("Two mappings write 'Z'")));
        }

        [Test]
        public static void RoomZone_ProfileRoundTripAndKind()
        {
            string dir = Path.Combine(Path.GetTempPath(), "cfx-rz-" + Guid.NewGuid().ToString("N"));
            try
            {
                var store = new ToolProfileStore<RoomZoneProfile>(dir, RoomZoneProfile.ProfileKind, RoomZoneProfile.CurrentFormat);
                var p = RzData.Profile(); p.Name = "Hospital"; p.Settings.Links.Add("Arch.rvt"); p.Tags.Categories.Add(new TagCategorySetting { Category = RzData.Ltg, TagType = "Room Tag : Std" });
                p.Schedule.GroupBy.Add("Room Number");
                store.Save(p, false);
                var b = store.Load("Hospital");
                Assert.Equal(2, b.Mappings.Count);
                Assert.Equal("Arch.rvt", b.Settings.Links.Single());
                Assert.Equal("Room Tag : Std", b.Tags.Categories.Single().TagType);
                Assert.Equal("Room Number", b.Schedule.GroupBy.Single());
                var other = new ToolProfileStore<RoomZoneProfile>(dir, "ProjectSetup", 1);
                bool threw = false;
                try { other.Load("Hospital"); } catch (Exception) { threw = true; }
                Assert.True(threw, "a RoomZoneData profile is not read as another kind");
            }
            finally { try { Directory.Delete(dir, true); } catch { } }
        }

        [Test]
        public static void RoomZoneVm_PreviewChooseApplyTagsScheduleAndProfile()
        {
            string dir = Path.Combine(Path.GetTempPath(), "cfx-rzv-" + Guid.NewGuid().ToString("N"));
            try
            {
                var gw = new FakeRoomZoneGateway();
                var dlg = new FakeRoomZoneDialogs { PromptAnswer = "CFX_Room Number" };
                var vm = new RoomZoneViewModel(gw, dlg, dir);
                vm.InitializeAsync().GetAwaiter().GetResult();
                Assert.False(vm.PreviewCommand.CanExecute(null) && vm.Mappings.Count > 0, "starts with no mappings");
                vm.AddMappingCommand.Execute(null);
                var m = vm.Mappings.Single();
                vm.MappingCategories.First(c => c.Item.Key == RzData.Ltg).IsChecked = true;
                Assert.Contains("Lighting Fixtures", m.CategoriesText);
                // create the destination as a shared parameter
                vm.CreateParameterCommand.ExecuteAsync(null).GetAwaiter().GetResult();
                Assert.Equal("CFX_Room Number", m.Destination);
                Assert.Equal("11111111-2222-3333-4444-555555555555", m.Rule.DestinationGuid);
                Assert.True(gw.CreatedParameters.Single().Categories.Contains(RzData.Ltg));
                vm.PreviewCommand.ExecuteAsync(null).GetAwaiter().GetResult();
                Assert.Equal(3, vm.AllRows.Count);
                Assert.True(vm.ApplyCommand.CanExecute(null));
                var amb = vm.AllRows.Single(r => r.Status == PreviewStatus.Ambiguous);
                vm.SelectedRow = amb;
                Assert.Equal(2, vm.Candidates.Count);
                vm.ChooseCandidateCommand.Execute(vm.Candidates[1]);
                Assert.Equal(PreviewStatus.Write, vm.AllRows.Single(r => r.Target.Uid == amb.Target.Uid).Status);
                vm.Filter = "Changes";
                Assert.Equal(vm.AllRows.Count(r => r.Writes), vm.VisibleRows.Count);
                vm.ApplyCommand.ExecuteAsync(null).GetAwaiter().GetResult();
                Assert.Equal(3, gw.Written.Count);
                Assert.Equal("102", gw.Written.Single(w => w.Uid == amb.Target.Uid).Value);
                // a setting change makes the preview stale: Apply is disabled until Preview
                vm.ToleranceMm = 100;
                Assert.False(vm.ApplyCommand.CanExecute(null));
                // tags
                Assert.Equal(1, vm.TagRows.Count);
                vm.TagRows[0].TagType = "LF Tag : Room";
                Assert.True(vm.PlaceTagsCommand.CanExecute(null));
                vm.PlaceTagsCommand.ExecuteAsync(null).GetAwaiter().GetResult();
                Assert.Equal("LF Tag : Room", gw.TagRequests.Single().Settings.Categories.Single().TagType);
                Assert.Contains("CFX_Room Number", string.Join(",", gw.TagRequests.Single().Parameters));
                // schedule grouped by the written parameter
                vm.ScheduleCategories.First(c => c.Item.Key == RzData.Ltg).IsChecked = true;
                vm.AddGroupCommand.Execute("CFX_Room Number");
                Assert.Equal("CFX_Room Number", vm.ScheduleFields[0]);
                vm.CreateScheduleCommand.ExecuteAsync(null).GetAwaiter().GetResult();
                var s = gw.Schedules.Single();
                Assert.Equal("CFX_Room Number", s.GroupBy.Single());
                Assert.True(s.Fields.Contains(ScheduleSettings.CountField));
                // profile
                dlg.PromptAnswer = "Hospital";
                vm.SaveProfileCommand.Execute(null);
                Assert.True(vm.Profiles.Contains("Hospital"));
                var saved = new ToolProfileStore<RoomZoneProfile>(dir, RoomZoneProfile.ProfileKind, 1).Load("Hospital");
                Assert.Equal("CFX_Room Number", saved.Mappings.Single().Destination);
                Assert.Equal(100, saved.Settings.ToleranceMm);
                Assert.Equal("LF Tag : Room", saved.Tags.Categories.Single().TagType);
            }
            finally { try { Directory.Delete(dir, true); } catch { } }
        }
    }

    internal sealed class FakeRoomZoneGateway : IRoomZoneGateway
    {
        public List<ParameterWrite> Written = new List<ParameterWrite>();
        public List<SharedParameterRequest> CreatedParameters = new List<SharedParameterRequest>();
        public List<TagRequest> TagRequests = new List<TagRequest>();
        public List<ScheduleSettings> Schedules = new List<ScheduleSettings>();
        private bool _created;

        public Task<RoomZoneContext> ReadContext()
        {
            var c = new RoomZoneContext { DocumentTitle = "Hospital", ActiveViewName = "E-GF-LIGHTING", ActiveViewCanTag = true, SelectedCount = 2 };
            c.Categories.Add(new CategoryInfo { Key = RzData.Ltg, Name = "Lighting Fixtures", ElementCount = 3 });
            c.Categories.Add(new CategoryInfo { Key = RzData.Elec, Name = "Electrical Fixtures", ElementCount = 1 });
            c.RoomParameters.AddRange(new[] { "Department", "Occupancy" });
            c.Phases.AddRange(new[] { "Existing", "New Construction" });
            c.Links.Add(new LinkInfo { Name = "Arch.rvt", Instances = 2, Loaded = true });
            c.TagTypes.Add(new TagTypeInfo { Name = "LF Tag : Room", CategoryName = "Lighting Fixture Tags" });
            if (_created) c.TargetParameters.Add(new TargetParameterInfo { Name = "CFX_Room Number", Guid = "11111111-2222-3333-4444-555555555555", Categories = { RzData.Ltg } });
            return Task.FromResult(c);
        }

        public Task<CollectResult> Collect(MatchSettings settings, IReadOnlyCollection<string> categories, IReadOnlyCollection<string> destinations, IReadOnlyCollection<string> sourceParameters)
        {
            var r = new CollectResult();
            TargetElement E(string uid, params SpatialHit[] h) { var t = RzData.El(uid, RzData.Ltg, "", h); t.Current.Clear(); foreach (var d in destinations) t.Current[d] = ""; return t; }
            r.Targets.Add(E("1", RzData.Room("101", "OR 1")));
            r.Targets.Add(E("2", RzData.Room("102", "OR 2")));
            r.Targets.Add(E("3", RzData.Room("101", "OR 1"), RzData.Room("102", "OR 2")));
            return Task.FromResult(r);
        }

        public Task<WriteResult> Apply(IReadOnlyList<ParameterWrite> writes) { Written.AddRange(writes); return Task.FromResult(new WriteResult { Written = writes.Count }); }
        public Task Select(IReadOnlyCollection<string> uids) => Task.CompletedTask;
        public Task Show(string uid) => Task.CompletedTask;
        public Task<SharedParameterResult> CreateSharedParameter(SharedParameterRequest request)
        {
            CreatedParameters.Add(request); _created = true;
            return Task.FromResult(new SharedParameterResult { Ok = true, Guid = "11111111-2222-3333-4444-555555555555", File = "x.txt", Messages = { "Created and bound." } });
        }
        public Task<string> LoadFamily(string path) => Task.FromResult(Path.GetFileNameWithoutExtension(path));
        public Task<TagResult> PlaceTags(TagRequest request) { TagRequests.Add(request); return Task.FromResult(new TagResult { Created = 3 }); }
        public Task<ScheduleResult> CreateSchedule(ScheduleSettings settings) { Schedules.Add(settings); return Task.FromResult(new ScheduleResult { Ok = true, Created = true }); }
    }

    internal sealed class FakeRoomZoneDialogs : IRoomZoneDialogs
    {
        public string PromptAnswer;
        public List<string> Messages = new List<string>();
        public bool Confirm(string title, string message) => true;
        public void Info(string title, string message) => Messages.Add(message);
        public void Error(string title, string message) => Messages.Add("ERROR " + message);
        public string Prompt(string title, string label, string defaultValue) => PromptAnswer ?? defaultValue;
        public string PickOpen(string title, string filter) => null;
        public string PickSave(string title, string filter, string suggestedName) => null;
    }
}

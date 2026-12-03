using System;
using System.Collections.Generic;
using System.IO;
using CausaFix.Core.Profiles;
using CausaFix.Core.Settings;
using CausaFix.ExcelLink;

namespace CausaFix.Core.Tests
{
    /// <summary>First run on a clean PC: no settings, no profiles, folders that cannot be created. Excel Link must still open.</summary>
    public static class FirstRunTests
    {
        private static string Temp() { string d = Path.Combine(Path.GetTempPath(), "cf-first-" + Guid.NewGuid().ToString("N").Substring(0, 8)); Directory.CreateDirectory(d); return d; }

        [Test]
        public static void ExcelLinkOpensWithoutSettingsOrProfiles()
        {
            string root = Temp();
            var paths = new ModulePaths { ProfilesFolder = Path.Combine(root, "a", "Profiles"), ReportsFolder = Path.Combine(root, "r"), SettingsFile = Path.Combine(root, "none", "settings.json"), LogsFolder = Path.Combine(root, "l") };
            var vm = new ExcelLinkViewModel(new FakeGateway(), new FakeDialogs(), paths);
            vm.InitializeAsync().GetAwaiter().GetResult();
            Assert.Equal(0, vm.Profiles.Count);
            Assert.True(Directory.Exists(paths.ProfilesFolder), "profiles folder created");
            Assert.False(File.Exists(paths.SettingsFile), "reading settings never writes them");
        }

        [Test]
        public static void UnavailableProfilesFolderDoesNotBlockTheTool()
        {
            string root = Temp();
            string file = Path.Combine(root, "not-a-folder");
            File.WriteAllText(file, "x");
            var store = new ProfileStore(Path.Combine(file, "Profiles"));    // a folder cannot be created under a file
            Assert.True(store.FolderError.Length > 0, "the problem is reported");
            var errors = new List<string>();
            Assert.Equal(0, store.List(errors).Count);
            Assert.Equal(1, errors.Count);
            var paths = new ModulePaths { ProfilesFolder = Path.Combine(file, "Profiles"), ReportsFolder = Path.Combine(root, "r"), SettingsFile = Path.Combine(root, "s.json"), LogsFolder = Path.Combine(root, "l") };
            var vm = new ExcelLinkViewModel(new FakeGateway(), new FakeDialogs(), paths);   // opens anyway
            Assert.Contains("profiles folder", vm.Status);
        }

        [Test]
        public static void DamagedSettingsFallBackToDefaults()
        {
            string root = Temp();
            string s = Path.Combine(root, "settings.json");
            File.WriteAllText(s, "{ this is not json");
            var settings = new SettingsStore(s).Load();
            Assert.True(settings != null);
        }
    }
}

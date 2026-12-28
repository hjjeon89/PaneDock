using Microsoft.VisualStudio.TestTools.UnitTesting;
using PaneDock.Core.Models;
using PaneDock.Core.Services;

[TestClass]
public sealed class WorkspaceProfileTests
{
    [TestMethod]
    public void SaveOrUpdateDeduplicatesCapsAndDeletesProfiles()
    {
        IReadOnlyList<WorkspaceProfile> profiles = [];
        for (var i = 1; i <= WorkspaceProfileService.MaxProfiles; i++)
        {
            profiles = WorkspaceProfileService.SaveOrUpdate(
                profiles,
                new WorkspaceProfile { Name = $"Profile  {i}", Layout = PaneLayout.TwoColumns },
                out var added);
            Assert.IsTrue(added);
        }

        Assert.AreEqual(WorkspaceProfileService.MaxProfiles, profiles.Count);
        Assert.AreEqual("Profile 1", profiles[0].Name);

        // Adding a 13th distinct profile is rejected.
        profiles = WorkspaceProfileService.SaveOrUpdate(
            profiles,
            new WorkspaceProfile { Name = "Overflow", Layout = PaneLayout.Single },
            out var addedOverflow);
        Assert.IsFalse(addedOverflow);
        Assert.AreEqual(WorkspaceProfileService.MaxProfiles, profiles.Count);

        // Updating an existing profile case-insensitively succeeds even at cap.
        profiles = WorkspaceProfileService.SaveOrUpdate(
            profiles,
            new WorkspaceProfile { Name = "profile 1", Layout = PaneLayout.FourGrid, ActivePaneNumber = 3 },
            out var updated);
        Assert.IsTrue(updated);
        Assert.AreEqual(PaneLayout.FourGrid, profiles[0].Layout);
        Assert.AreEqual(3, profiles[0].ActivePaneNumber);

        profiles = WorkspaceProfileService.Delete(profiles, "PROFILE 1");
        Assert.AreEqual(WorkspaceProfileService.MaxProfiles - 1, profiles.Count);
    }

    [TestMethod]
    public void SessionStorePersistsProfilesAndTabLockState()
    {
        var tempDir = Path.Combine(Path.GetTempPath(), "PaneDock-ProfileTests-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(tempDir);
        try
        {
            var store = new WorkspaceSessionStore(Path.Combine(tempDir, "workspace.json"));
            store.Save(new WorkspaceSession
            {
                Layout = PaneLayout.TwoColumns,
                Panes =
                [
                    new PaneSession
                    {
                        TabPaths = [@"C:\"],
                        TabStates = [new TabViewState { IsLocked = true, SortColumn = "Name" }]
                    }
                ],
                Profiles =
                [
                    new WorkspaceProfile
                    {
                        Name = "Dev",
                        Layout = PaneLayout.ThreeLeft,
                        ActivePaneNumber = 2,
                        Panes =
                        [
                            new PaneSession
                            {
                                TabPaths = [@"C:\"],
                                TabStates = [new TabViewState { IsLocked = true }]
                            }
                        ]
                    }
                ]
            });

            var loaded = store.Load();
            Assert.IsNotNull(loaded);
            Assert.IsTrue(loaded.Panes[0].TabStates[0].IsLocked);
            Assert.AreEqual(1, loaded.Profiles.Count);
            Assert.AreEqual("Dev", loaded.Profiles[0].Name);
            Assert.AreEqual(PaneLayout.ThreeLeft, loaded.Profiles[0].Layout);
            Assert.AreEqual(2, loaded.Profiles[0].ActivePaneNumber);
            Assert.IsTrue(loaded.Profiles[0].Panes[0].TabStates[0].IsLocked);
        }
        finally
        {
            Directory.Delete(tempDir, recursive: true);
        }
    }
}

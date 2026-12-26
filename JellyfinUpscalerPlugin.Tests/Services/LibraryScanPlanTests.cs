using System;
using System.IO;
using System.Xml.Serialization;
using JellyfinUpscalerPlugin.Services;
using Xunit;

namespace JellyfinUpscalerPlugin.Tests.Services;

public class LibraryScanPlanTests
{
    private static readonly string Root = Path.GetFullPath("media");
    private static readonly string Anime = Path.Combine(Root, "anime");
    private const string Parent = "11111111-1111-1111-1111-111111111111";
    private const string Child = "22222222-2222-2222-2222-222222222222";
    private static readonly (string, string[])[] Libraries =
        { (Parent, new[] { Root }), (Child, new[] { Anime, Path.GetFullPath("series") }) };

    [Fact]
    public void MostSpecificLibraryWinsAcrossMultipleLocationsAndGuidFormats()
    {
        var config = new PluginConfiguration
        {
            EnableAutoModelSelection = false,
            Model = "fsrcnn-x2",
            QualityLevel = "low",
            LibraryScanProfiles = new[]
            {
                new LibraryScanProfile { LibraryId = Parent, QualityLevel = "medium" },
                new LibraryScanProfile { LibraryId = Guid.Parse(Child).ToString("N"), Model = "anime-compact-x4" }
            }
        };
        var plan = new LibraryScanPlan(config, Libraries);
        foreach (var file in new[] { Path.Combine(Anime, "movie.mkv"), Path.GetFullPath("series/episode.mkv") })
        {
            Assert.True(plan.TryResolve(file, out var profile));
            Assert.Equal(("anime-compact-x4", "low"), LibraryScanPlan.SettingsFor(config, profile));
        }
        Assert.True(plan.TryResolve(Path.Combine(Root, "anime-other", "movie.mkv"), out var other));
        Assert.Equal(("fsrcnn-x2", "medium"), LibraryScanPlan.SettingsFor(config, other));
        Assert.True(plan.TryResolve(Path.GetFullPath("outside.mkv"), out var unassigned));
        Assert.Null(unassigned);
    }

    [Theory]
    [InlineData(Parent, false, true)]
    [InlineData(Child, true, false)]
    [InlineData(Parent + "," + Child, true, true)]
    [InlineData("33333333-3333-3333-3333-333333333333", false, false)]
    [InlineData("invalid", false, false)]
    public void SelectedLibrariesNeverExpandToSiblingsOrUnrelatedPaths(string ids, bool child, bool parent)
    {
        var plan = new LibraryScanPlan(new PluginConfiguration { EnabledLibraryIds = ids }, Libraries);
        Assert.Equal(child, plan.TryResolve(Path.Combine(Anime, "movie.mkv"), out _));
        Assert.Equal(parent, plan.TryResolve(Path.Combine(Root, "anime-other", "movie.mkv"), out _));
        Assert.False(plan.TryResolve(Path.Combine(Root, "..", "outside.mkv"), out _));
        Assert.False(plan.TryResolve(Path.Combine(Root + "-archive", "movie.mkv"), out _));
    }

    // The settings page always saves the model shown in its list. That used to switch automatic mode
    // off for every scan, while the dashboard still said "Auto".
    [Fact]
    public void AutomaticModeWinsOverTheSavedModelAndAProfileOverBoth()
    {
        var config = new PluginConfiguration { Model = "fsrcnn-x2" };
        Assert.Equal(("auto", "medium"), LibraryScanPlan.SettingsFor(config, null));
        Assert.Equal(("span-x2", "medium"), LibraryScanPlan.SettingsFor(config, new() { Model = "span-x2", QualityLevel = "invalid" }));
        config.EnableAutoModelSelection = false;
        Assert.Equal(("fsrcnn-x2", "medium"), LibraryScanPlan.SettingsFor(config, null));
        Assert.Equal(("auto", "high"), LibraryScanPlan.SettingsFor(config, new() { Model = "auto", QualityLevel = "high" }));
        config.Model = "";
        Assert.Equal(("auto", "medium"), LibraryScanPlan.SettingsFor(config, null));
    }

    [Fact]
    public void JellyfinXmlPreservesLibraryProfilesAndMidnight()
    {
        var serializer = new XmlSerializer(typeof(PluginConfiguration));
        using var buffer = new MemoryStream();
        serializer.Serialize(buffer, new PluginConfiguration
        {
            EnableSmartNightMode = true, NightStartHour = 0,
            LibraryScanProfiles = new[] { new LibraryScanProfile { LibraryId = Child, Model = "auto", QualityLevel = "high" } }
        });
        buffer.Position = 0;
        var saved = Assert.IsType<PluginConfiguration>(serializer.Deserialize(buffer));
        Assert.True(saved.EnableSmartNightMode);
        Assert.Equal(0, saved.NightStartHour);
        var profile = Assert.Single(saved.LibraryScanProfiles);
        Assert.Equal((Child, "auto", "high"), (profile.LibraryId, profile.Model, profile.QualityLevel));
    }
}

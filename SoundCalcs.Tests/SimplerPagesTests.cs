using System;
using System.Collections.Generic;
using System.Linq;
using SoundCalcs.Domain;
using SoundCalcs.IO;
using SoundCalcs.UI.ViewModels;
using Xunit;

namespace SoundCalcs.Tests
{
    /// <summary>What the Speakers and Room pages say and start with, so that nothing has to be opened to know it.</summary>
    public class SimplerPagesTests
    {
        static RoomPolygon Room(CeilingHeightSource source, double height = 0) => new RoomPolygon { CeilingSource = source, CeilingHeightM = height };

        [Fact]
        public void CeilingHeights_SayHowManyAreKnownAndWhatIsAssumed()
        {
            RoomPolygon known = Room(CeilingHeightSource.ModelCeiling, 2.7), typed = Room(CeilingHeightSource.Entered, 4.35), guess = Room(CeilingHeightSource.Assumed);

            PageSummaries.Ceilings some = PageSummaries.CeilingHeights(new[] { known, guess, guess, typed }, 3);
            Assert.True(some.IsGuess);
            Assert.Equal("Known for 2 of 4 rooms", some.Title);
            Assert.Equal("The other 2 are counted as 3 m high", some.Detail);
            Assert.Equal("The other one is counted as 3 m high", PageSummaries.CeilingHeights(new[] { known, guess }, 3).Detail);

            PageSummaries.Ceilings none = PageSummaries.CeilingHeights(new[] { guess, guess }, 3);
            Assert.True(none.IsGuess);
            Assert.Equal("Not known for any of the 2 rooms", none.Title);

            PageSummaries.Ceilings all = PageSummaries.CeilingHeights(new[] { known, typed }, 3);
            Assert.False(all.IsGuess);
            Assert.Equal("Known for all 2 rooms", all.Title);

            Assert.Equal("The ceiling is at 4.35 m", PageSummaries.CeilingHeights(new[] { typed }, 3).Title);
            Assert.Equal("The height is not known", PageSummaries.CeilingHeights(new[] { guess }, 3).Title);
            Assert.False(PageSummaries.CeilingHeights(null, 3).IsGuess);
        }

        [Fact]
        public void FoldedRows_ShowTheirPresentValues()
        {
            Assert.Equal("Every 0.5 m, 1.2 m above the floor", PageSummaries.ListeningPoints(0.5, 1.2));
            Assert.Equal("Reverberation 0.5 s, noise 34 dB at 1 kHz", PageSummaries.Bands(0.5, 34, false));
            Assert.Equal("Noise 34 dB at 1 kHz", PageSummaries.Bands(0.5, 34, true));
        }

        [Fact]
        public void NewAreas_EstimateTheReverberationPerRoom_ExistingOnesKeepTheirChoice()
        {
            var typed = new AnalysisSettings { Occupants = 7 };
            Assert.False(typed.AutoRt60PerRoom);
            AnalysisSettings next = typed.ForNewArea();
            Assert.True(next.AutoRt60PerRoom);
            Assert.Equal(7, next.Occupants);
            Assert.NotSame(typed.RT60ByBand, next.RT60ByBand);
            Assert.False(typed.AutoRt60PerRoom);

            // A new project: its first area, also with the values of the last one as the starting point
            Assert.True(ProjectStore.Create("a", "A", null, out _).ActiveArea.Settings.AutoRt60PerRoom);
            AnalysisSettings first = ProjectStore.Create("a", "A", new PluginSettings { AnalysisSettings = typed }, out _).ActiveArea.Settings;
            Assert.True(first.AutoRt60PerRoom);
            Assert.Equal(7, first.Occupants);

            // A layout an earlier version made comes over as it was
            var legacy = new PluginSettings { AnalysisSettings = typed, LayoutProjectKey = "a", BoundaryRooms = new List<RoomPolygon> { new RoomPolygon { Name = "Room 1" } } };
            Assert.False(ProjectStore.Create("a", "A", legacy, out bool used).ActiveArea.Settings.AutoRt60PerRoom);
            Assert.True(used);

            // A stored area that says nothing about it, and a copy
            var stored = new SoundCalcsProject { Areas = { new AnalysisArea { Name = "Area 1", Settings = typed } } };
            SoundCalcsProject read = ProjectStore.Deserialize(ProjectStore.Serialize(stored));
            read.Normalise();
            Assert.False(read.Areas[0].Settings.AutoRt60PerRoom);
            Assert.False(read.Areas[0].CloneAsNew("copy").Settings.AutoRt60PerRoom);
        }

        static SpeakerGroupViewModel Type(SpeakerProfileMapping m = null) => new SpeakerGroupViewModel(new SpeakerTypeGroup
        {
            TypeKey = "F : A", FamilyName = "F", TypeName = "A", Mapping = m ?? new SpeakerProfileMapping()
        });

        [Fact]
        public void ChoosingTheMounting_IsNotData()
        {
            SpeakerGroupViewModel type = Type();
            Assert.True(type.IsAllDirections);
            type.TapPowerText = "6";
            type.IsCeilingMounted = true;
            Assert.Equal(ProfileSourceType.SimpleConical, type.ProfileSource);
            type.IsCeilingMounted = false;          // what WPF writes when another button goes on
            type.IsWallMounted = true;
            Assert.True(type.IsWallMounted && !type.IsCeilingMounted && !type.IsAllDirections);

            Assert.False(type.HasData);
            Assert.Equal("Not chosen yet", type.DataText);
            Assert.Equal("Which speaker is it?", type.DataTitle);
            Assert.Contains("general 90 dB speaker", type.DataHint);

            type.OnAxisText = "96";
            Assert.True(type.HasData);
            Assert.Equal("Own values", type.DataText);
            Assert.Equal("96 dB", type.LevelAt1mText);
        }

        [Fact]
        public void PowerSaysWhatItDoes()
        {
            SpeakerGroupViewModel type = Type();
            Assert.Contains("once a speaker is chosen", type.PowerHint);
            var seen = new List<string>();
            type.PropertyChanged += (s, e) => seen.Add(e.PropertyName);
            type.SensitivityText = "90.2";
            Assert.Contains("Until it is known, the speaker counts as 90 dB", type.PowerHint);
            type.TapPowerText = "6";
            Assert.Equal("The tap on the transformer. Gives 98 dB at 1 m", type.PowerHint);
            Assert.Equal("98", type.OnAxisText);
            foreach (string name in new[] { nameof(type.PowerHint), nameof(type.LevelAt1mText), nameof(type.OnAxisText), nameof(type.DataText), nameof(type.ChooseText) })
                Assert.Contains(name, seen);

            Assert.Throws<ArgumentException>(() => type.OnAxisText = "");
            Assert.Throws<ArgumentException>(() => type.ConeText = "400");
            Assert.Equal("98", type.OnAxisText);
        }

        [Fact]
        public void LibrarySpeaker_IsNamedUntilAndAfterItsValuesAreChanged()
        {
            SpeakerLibraryEntry entry = SpeakerCatalogue.All.First();
            SpeakerGroupViewModel type = Type();
            type.ApplyMapping(SpeakerLibrary.Apply(entry, type.GetMapping()));
            Assert.Equal(entry.Name, type.DataText);
            Assert.Equal(entry.Sheet.Source, type.DataHint);
            type.SensitivityText = "70";
            Assert.Equal(entry.Name, type.DataText);
            Assert.Contains("values changed below", type.DataHint);
        }
    }
}

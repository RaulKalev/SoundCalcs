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
            Assert.Equal("Height known for 2 of 4 rooms", some.Title);
            Assert.Equal("The other 2 are counted as 3 m high", some.Detail);
            Assert.Equal("The other one is counted as 3 m high", PageSummaries.CeilingHeights(new[] { known, guess }, 3).Detail);

            PageSummaries.Ceilings none = PageSummaries.CeilingHeights(new[] { guess, guess }, 3);
            Assert.True(none.IsGuess);
            Assert.Equal("Height not known for any of the 2 rooms", none.Title);

            PageSummaries.Ceilings all = PageSummaries.CeilingHeights(new[] { known, typed }, 3);
            Assert.False(all.IsGuess);
            Assert.Equal("Height known for all 2 rooms", all.Title);

            Assert.Equal("The ceiling is at 4.35 m", PageSummaries.CeilingHeights(new[] { typed }, 3).Title);
            Assert.Equal("The height is not known", PageSummaries.CeilingHeights(new[] { guess }, 3).Title);
            Assert.False(PageSummaries.CeilingHeights(null, 3).IsGuess);
        }

        static WallLineGroup Wall(string name, double length = 10, bool? guessed = null, bool? edited = false) => new WallLineGroup
        {
            LineStyleName = name, SegmentCount = 2, TotalLengthM = length, TypeGuessed = guessed, UserEdited = edited
        };

        [Fact]
        public void WallsToCheck_InOlderAreas_ComeFromTheirNames()
        {
            foreach (string name in new[] { "SS-01 150 (IFC)", "GENEERILINE - KONSTRUKTSIOON 350 (IFC)", "VS-03 530" }) Assert.True(Wall(name).NeedsCheck, name);
            foreach (string name in new[] { "Betoon ol.ol 250 (IFC)", "Kergplokk 200", "Door SU (IFC)", "Window KFA (IFC)", "Column M1", "SS-15_kahekordne kipssein 25" })
                Assert.False(Wall(name).NeedsCheck, name);
            Assert.False(Wall("SS-01 150", edited: true).NeedsCheck);
            Assert.False(Wall("SS-01 150", edited: null).NeedsCheck);   // stored before guesses were told apart: the user's
        }

        [Fact]
        public void WallType_IsCheckedByChoosingOrConfirmingIt_NotByItsHeight()
        {
            var row = new WallLineGroupViewModel(Wall("SS-01 150"));
            row.HeightM = 1.2;
            Assert.True(row.NeedsCheck);
            Assert.Equal("1.2 m high, STC 55", row.Summary);
            row.WallType = WallTypeCatalog.FindByKey("metal_stud");
            Assert.False(row.NeedsCheck);

            row = new WallLineGroupViewModel(Wall("Lines", guessed: true));
            row.Confirm(true);
            Assert.False(row.NeedsCheck);
            Assert.True(row.GetGroup().UserEdited);   // detecting the walls again keeps the type
            row.Confirm(false);
            Assert.True(row.NeedsCheck);
        }

        [Fact]
        public void DetectingAgain_KeepsWhatWasChecked_AndWhatWasNot()
        {
            WallLineGroup chosen = Wall("A", guessed: false, edited: true), onlyHeight = Wall("B", guessed: true, edited: true);
            var fresh = new[] { Wall("A", guessed: true), Wall("B", guessed: true), Wall("C", guessed: true) };
            ModelSync.KeepWallSettings(new[] { chosen, onlyHeight }, fresh);
            Assert.Equal(new[] { false, true, true }, fresh.Select(g => g.NeedsCheck));
        }

        [Fact]
        public void LinesDrawnElsewhere_HaveNoneOfTheWalls()
        {
            RoomPolygon Outline(double x) => new RoomPolygon { Vertices = new List<Vec2> { new Vec2(x, 0), new Vec2(x + 5, 0), new Vec2(x + 5, 5), new Vec2(x, 5) } };
            WallLineGroup At(double x) => new WallLineGroup { Segments = { new WallSegment2D { Start = new Vec2(x, 0), End = new Vec2(x, 5) } } };
            Assert.True(JobInputBuilder.HasWalls(Outline(0), new[] { At(2) }));
            Assert.True(JobInputBuilder.HasWalls(Outline(0), new[] { At(40), At(5.3) }));    // drawn along the wall's inner face
            Assert.False(JobInputBuilder.HasWalls(Outline(0), new[] { At(40), At(-3) }));
        }

        [Fact]
        public void Walls_SayWhereTheyCameFromAndWhichToCheck()
        {
            var walls = new[] { Wall("SS-01 150"), Wall("Betoon 200"), Wall("Kergplokk 200") };
            PageSummaries.Row row = PageSummaries.Walls(walls, 1253.4, 14, true, "2.korrus");
            Assert.Equal("Walls read from 2.korrus", row.Title);
            Assert.Equal("6 pieces of wall, 14 rooms, 1253 m²", row.Detail);
            Assert.Equal("Walls read from the model", PageSummaries.Walls(walls, 1253, 14, true, "").Title);
            Assert.Equal("Walls from the lines you drew", PageSummaries.Walls(walls, 1253, 14, false, "2.korrus").Title);
            Assert.Equal("Only the outline of the floor", PageSummaries.Walls(new WallLineGroup[0], 80, 1, false, "").Title);
            Assert.Equal("No walls yet", PageSummaries.Walls(null, 0, 0, false, "").Title);
            Assert.EndsWith("80 m². Only the part inside the lines you drew counts: Clear and detect again for the whole floor.",
                PageSummaries.Walls(walls, 80, 2, true, "2.korrus", insideLines: true).Detail);

            Assert.Equal("308 walls found on 2.korrus. 14 of the 53 types need a look.", PageSummaries.WallsFound(308, 53, 14, "2.korrus"));
            Assert.Equal("7 walls found. 1 of the 2 types needs a look.", PageSummaries.WallsFound(7, 2, 1, ""));
            Assert.Equal("1 wall found on Level 1. Its type needs a look.", PageSummaries.WallsFound(1, 1, 1, "Level 1"));
            Assert.Equal("7 walls found on Level 1. Their type needs a look.", PageSummaries.WallsFound(7, 1, 1, "Level 1"));
            Assert.Equal("9 walls found on Level 1. Both types need a look.", PageSummaries.WallsFound(9, 2, 2, "Level 1"));
            Assert.Equal("9 walls found on Level 1.", PageSummaries.WallsFound(9, 3, 0, "Level 1"));

            Assert.StartsWith("Its name does not say", PageSummaries.WallTypesToCheck(walls, true));
            Assert.EndsWith("The other 2 are known.", PageSummaries.WallTypesToCheck(walls, true));
            Assert.StartsWith("A line does not say", PageSummaries.WallTypesToCheck(walls, false));
            Assert.Equal("", PageSummaries.WallTypesToCheck(walls.Skip(1), true));
        }

        [Fact]
        public void Models_AreCounted_AndAMissingFileIsSaid()
        {
            Assert.Equal("This model", PageSummaries.Models(1, 1, 0));
            Assert.Equal("2 of 3 ticked", PageSummaries.Models(2, 3, 0));
            Assert.Equal("3 of 3 ticked, an .ifc file is missing", PageSummaries.Models(3, 3, 1));
            Assert.Equal("None is ticked", PageSummaries.Models(0, 3, 0));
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

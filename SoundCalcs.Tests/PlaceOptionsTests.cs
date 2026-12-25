using System.Collections.Generic;
using System.Linq;
using SoundCalcs.Domain;
using SoundCalcs.UI.ViewModels;
using Xunit;

namespace SoundCalcs.Tests
{
    /// <summary>The Results page's "Place in Revit" for suggested speakers.</summary>
    public class PlaceOptionsTests
    {
        readonly PlaceOptionsViewModel _options = new PlaceOptionsViewModel(readsTiles: true);

        static SpeakerTypeGroup Group(string family, string type, string? product, params int[] ids) => new SpeakerTypeGroup
        {
            TypeKey = family + " : " + type, FamilyName = family, TypeName = type,
            Mapping = new SpeakerProfileMapping { TypeKey = family + " : " + type, ProfileSource = ProfileSourceType.SimpleConical, SensitivityDb = 90, Product = product },
            Instances = ids.Select(i => new SpeakerInstance { ElementId = i, Position = new Vec3(2, 2, 3) }).ToList()
        };

        static PlaceableType Type(int id, string family, string type, string? problem = null, string? model = null) => new PlaceableType
        {
            TypeId = id, FamilyName = family, TypeName = type, Problem = problem, FamilyData = model == null ? null : new SpeakerFamilyData { Model = model }
        };

        static readonly RoomPolygon Hall = new RoomPolygon { Vertices = new List<Vec2> { new Vec2(0, 0), new Vec2(9, 0), new Vec2(9, 6), new Vec2(0, 6) } };
        static readonly SpeakerLibraryEntry[] Library = { new SpeakerLibraryEntry { Name = "Bosch LC1", Model = "LC1-WM06E8", Data = new SpeakerProfileMapping { SensitivityDb = 90 } } };

        void Update(params SpeakerTypeGroup[] groups) => _options.Update(groups, new[] { Hall }, Library, "Data Devices");

        [Fact]
        public void Without_suggested_speakers_there_is_nothing_to_place()
        {
            Update(Group("Kõlar", "lagi", null, 5, 6));
            Assert.False(_options.HasSuggested);
            Assert.Empty(_options.Types);
            Assert.NotNull(_options.BlockedReason);
        }

        [Fact]
        public void The_layouts_own_type_is_ready_at_once()
        {
            Update(Group("Kõlar", "lagi", null, -1, -2, 7), Group("Kõlar", "sein", null, 8));
            _options.SetModel(new List<PlaceableType> { Type(1, "Kõlar", "lagi"), Type(2, "Kõlar", "sein") }, new List<int>());

            Assert.Equal("2 speakers are suggested and are not in the Revit model.", _options.Line);
            PlaceTypeRow row = Assert.Single(_options.Types);
            Assert.Equal("Place as", row.Label);
            Assert.Equal("lagi", row.Choice.Name);
            Assert.Equal("Kõlar", row.Detail);
            Assert.False(row.NeedsCare);
            Assert.Null(_options.BlockedReason);
            Assert.Equal("As lagi", _options.Summary);
            Assert.Equal(1, _options.TypeIds()["Kõlar : lagi"]);
        }

        [Fact]
        public void A_library_product_needs_a_family_and_the_choice_stays()
        {
            Update(Group("Speaker library", "Bosch LC1", "Bosch LC1", -1));
            Assert.StartsWith("No speaker family of the category Data Devices", _options.BlockedReason);

            var types = new List<PlaceableType> { Type(1, "Kõlar", "lagi", model: "XYZ"), Type(2, "Kõlar", "sein"), Type(3, "Vana", "sein") };
            _options.SetModel(types, new List<int>());
            Assert.Equal("Choose the family type the speakers are placed as.", _options.BlockedReason);
            Assert.Equal("Choose the family type first", _options.Summary);
            Assert.Equal(new[] { "lagi", "sein (Kõlar)", "sein (Vana)" }, _options.Types[0].Choices.Select(c => c.Name));

            _options.Types[0].Choice = _options.Types[0].Choices[2];
            Assert.Null(_options.BlockedReason);
            // Read again with another family loaded, and with another suggestion in between: the choice is remembered
            Update(Group("Kõlar", "lagi", null, -5));
            Update(Group("Speaker library", "Bosch LC1", "Bosch LC1", -1));
            _options.SetModel(types.Prepend(Type(9, "Uus", "ruupor")).ToList(), new List<int>());
            Assert.Equal(3, _options.TypeIds()["Speaker library : Bosch LC1"]);
        }

        [Fact]
        public void The_family_that_names_the_product_is_found()
        {
            Update(Group("Speaker library", "Bosch LC1", "Bosch LC1", -1));
            _options.SetModel(new List<PlaceableType> { Type(1, "Kõlar", "sein"), Type(2, "Kõlar", "lagi", model: "LC1-WM06E8") }, new List<int>());
            Assert.Equal("lagi", _options.Types[0].Choice.Name);
        }

        [Fact]
        public void A_family_that_cannot_be_placed_says_why()
        {
            Update(Group("Speaker library", "Bosch LC1", "Bosch LC1", -1));
            _options.SetModel(new List<PlaceableType> { Type(1, "Kõlar", "joon", problem: "Use another one.") }, new List<int>());
            _options.Types[0].Choice = _options.Types[0].Choices[0];
            Assert.Equal("Use another one.", _options.BlockedReason);
            Assert.Equal("Choose another family type", _options.Summary);
            Assert.True(_options.Types[0].NeedsCare);
            Assert.Equal("Use another one.", _options.Types[0].Detail);
        }

        [Fact]
        public void Tiles_shown_stay_for_the_next_layout_of_the_same_floor()
        {
            Update(Group("Kõlar", "lagi", null, -1));
            Assert.True(_options.HasCeilingSpeakers);
            Assert.DoesNotContain("Shown in", _options.TilesHint);

            _options.Show(new TileGrid(new Vec2(0, 0), new Vec2(1, 0), 0.6, 0.6), Hall, new Vec2(1, 1));
            Assert.True(_options.InTiles);
            Assert.EndsWith("Shown in 1 room: 0.6 × 0.6 m.", _options.TilesHint);
            _options.Show(new TileGrid(new Vec2(0, 0), new Vec2(1, 0), 1.2, 0.6), Hall, new Vec2(4, 4));
            Assert.EndsWith("Shown in 1 room: 1.2 × 0.6 m.", _options.TilesHint);       // the same room: the new ones count

            _options.ForgetModel(anotherProject: false);
            Assert.Single(_options.ShownTiles);
            RoomPolygon above = Hall.Clone();
            above.FloorElevationM = 4;
            _options.Update(new[] { Group("Kõlar", "lagi", null, -1) }, new[] { above }, Library, "Data Devices");
            Assert.DoesNotContain("Shown in", _options.TilesHint);
            _options.ForgetModel(anotherProject: true);
            Assert.Empty(_options.ShownTiles);
        }

        [Fact]
        public void Old_speakers_are_deleted_only_when_ticked()
        {
            Update(Group("Kõlar", "lagi", null, -1));
            _options.SetModel(new List<PlaceableType> { Type(1, "Kõlar", "lagi") }, new List<int> { 11, 12 });
            Assert.True(_options.HasOld);
            Assert.False(_options.ReplacesOld);
            Assert.Empty(_options.ToDelete);

            _options.ReplacesOld = true;
            _options.InTiles = true;
            Assert.Equal(new[] { 11, 12 }, _options.ToDelete);
            Assert.Equal("As lagi, in ceiling tiles, 2 old ones deleted", _options.Summary);

            // Another area: never by itself
            _options.ForgetModel(anotherProject: false);
            _options.SetModel(new List<PlaceableType> { Type(1, "Kõlar", "lagi") }, new List<int> { 13 });
            Assert.Empty(_options.ToDelete);
        }
    }
}

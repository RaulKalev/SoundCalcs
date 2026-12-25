using System;
using System.Collections.Generic;
using System.Linq;
using SoundCalcs.Domain;
using SoundCalcs.Report;
using SoundCalcs.UI.ViewModels;
using Xunit;

namespace SoundCalcs.Tests
{
    /// <summary>The Run page's "Suggest a speaker layout" card.</summary>
    public class LayoutOptionsTests
    {
        readonly ReportCriteria _criteria = new ReportCriteria();
        int _edited;
        readonly LayoutOptionsViewModel _options;

        public LayoutOptionsTests() { _options = new LayoutOptionsViewModel(() => _edited++); }

        /// <summary>Three rooms side by side: 4×4 m, 6×4 m and a 0.8×4 m cupboard.</summary>
        static readonly List<RoomRowViewModel> Rooms = new[] { (0.0, 4.0, "Office"), (4.0, 10.0, "Hall"), (10.0, 10.8, "Cupboard") }.Select(r => new RoomRowViewModel(
            new RoomSettings { AnchorX = (r.Item1 + r.Item2) / 2, AnchorY = 2, Name = r.Item3 },
            new RoomPolygon { Name = r.Item3, Vertices = new List<Vec2> { new Vec2(r.Item1, 0), new Vec2(r.Item2, 0), new Vec2(r.Item2, 4), new Vec2(r.Item1, 4) } },
            () => new double[7], -10, 100, () => { })).ToList();

        static SpeakerTypeGroup Group(string type, params double[] atX) => new SpeakerTypeGroup
        {
            TypeKey = "Fam : " + type, FamilyName = "Fam", TypeName = type,
            Mapping = new SpeakerProfileMapping { TypeKey = "Fam : " + type, ProfileSource = ProfileSourceType.WallMounted, OnAxisSplDb = 93, ConeHalfAngleDeg = 45 },
            Instances = atX.Select((x, i) => new SpeakerInstance { ElementId = i + 1, Position = new Vec3(x, 2, 2.5) }).ToList()
        };

        void Update(IEnumerable<RoomRowViewModel> rooms, params SpeakerTypeGroup[] groups) =>
            _options.Update(rooms, groups, new List<SpeakerLibraryEntry>(), _criteria, null);

        IEnumerable<string> Ticked => _options.Rooms.Where(r => r.IsChecked).Select(r => r.Name);

        [Fact]
        public void SaysWhatIsMissing()
        {
            Update(new List<RoomRowViewModel>());
            Assert.Equal("Detect the walls on the Model page first.", _options.BlockedReason);
            Update(Rooms);
            Assert.StartsWith("Choose a speaker", _options.BlockedReason);
            Update(Rooms, Group("Wall", 2));
            Assert.True(_options.IsReady);
            _options.TickAll(false);
            Assert.Equal("Tick at least one room.", _options.BlockedReason);
        }

        [Fact]
        public void RoomsWithSpeakersAreTicked_OrAllButTheSmallestWhenThereAreNone()
        {
            Update(Rooms, Group("Wall"));
            Assert.Equal(new[] { "Office", "Hall", "Cupboard" }, _options.Rooms.Select(r => r.Name));
            Assert.Equal(new[] { "Office", "Hall" }, Ticked);
            Update(Rooms, Group("Wall", 7, 8));
            Assert.Equal(new[] { "Hall" }, Ticked);
            Assert.EndsWith("2 speakers", _options.Rooms[1].Facts);
        }

        [Fact]
        public void TheUsersTicksStay_WhenThePagesChange()
        {
            Update(Rooms, Group("Wall", 7));
            _options.Rooms[0].IsChecked = true;
            _options.Rooms[1].IsChecked = false;
            Update(Rooms, Group("Wall", 7, 10.5));
            Assert.Equal(new[] { "Office", "Cupboard" }, Ticked);
        }

        [Fact]
        public void TheTargetsAreTheProjectsCriteria()
        {
            Update(Rooms, Group("Wall", 2));
            Assert.Equal(0, _edited);
            _options.LevelDbA = 80;
            _options.Sti = 0.55;
            Assert.Equal((80, 0.55, 2), (_criteria.SplMinDbA, _criteria.StiMin, _edited));
            Assert.Throws<ArgumentException>(() => _options.Sti = 1.5);
            Assert.Throws<ArgumentException>(() => _options.LevelDbA = double.NaN);
            Assert.Equal("Has to be met at every listening point, and so do variation ≤ 6 dB and above noise ≥ 10 dB.", _options.OtherTargets);
        }

        [Fact]
        public void TheRequestIsACopy()
        {
            SpeakerTypeGroup g = Group("Wall", 2, 7);
            Update(Rooms, g);
            _options.Height = "2,8";
            var r = _options.Request(new AnalysisArea(), "A");
            Assert.Equal(2.8, r.MountingHeightM);
            Assert.Equal(new[] { 2.0, 7.0 }, r.RoomPoints.Select(p => p.X));
            Assert.NotSame(g.Mapping, r.Speaker.Mapping);
            Assert.NotSame(_criteria, r.Criteria);
            Assert.Throws<ArgumentException>(() => _options.Height = "high");
            _options.Height = "";
            Assert.Null(_options.Request(new AnalysisArea(), "A").MountingHeightM);
        }

        [Fact]
        public void LibrarySpeakersCanBeChosen_AndTheChoiceStays()
        {
            var library = new List<SpeakerLibraryEntry> { new SpeakerLibraryEntry { Name = "Bosch LC1", Data = new SpeakerProfileMapping { ProfileSource = ProfileSourceType.SimpleConical, OnAxisSplDb = 96 } } };
            _options.Update(Rooms, new[] { Group("Wall", 2) }, library, _criteria, null);
            Assert.Equal(new[] { "Wall", "Bosch LC1 (library)" }, _options.Speakers.Select(s => s.Name));
            Assert.Equal("Wall-mounted, 90°, 93 dB at 1 m", _options.Speaker.Detail);

            _options.Speaker = _options.Speakers[1];
            _options.Update(Rooms, new[] { Group("Wall", 2), Group("Other", 7) }, library, _criteria, null);
            Assert.Equal("Bosch LC1 (library)", _options.Speaker.Name);
            Assert.Equal("Speaker library : Bosch LC1", _options.Request(new AnalysisArea(), "A").Speaker.TypeKey);
            Assert.StartsWith("Ceiling cone", _options.SpeakerDetail);
        }

        [Fact]
        public void BuiltInProducts_AreInTheListOnlyWhenChosenInTheLibrary()
        {
            _options.Update(Rooms, new SpeakerTypeGroup[0], SpeakerLibrary.WithCatalogue(null), _criteria, null);
            Assert.Empty(_options.Speakers);
            Assert.Null(_options.Speaker);
            Assert.Equal("Choose a speaker.", _options.BlockedReason);

            var own = new SpeakerLibraryEntry { Name = "Own", Data = new SpeakerProfileMapping { OnAxisSplDb = 96 } };
            var library = SpeakerLibrary.WithCatalogue(new[] { own });
            _options.Update(Rooms, new SpeakerTypeGroup[0], library, _criteria, null);
            Assert.Equal("Own (library)", _options.Speaker.Name);

            // A layout made with a product carries its name and source into the area and the report
            _options.Choose(library.Single(e => e.Name == "Bosch LBC3086/41"), SpeakerMounting.Unknown);
            Assert.Equal(new[] { "Own (library)", "Bosch LBC3086/41 (library)" }, _options.Speakers.Select(s => s.Name));
            SpeakerProfileMapping used = _options.Request(new AnalysisArea(), "A").Speaker.Mapping;
            Assert.Equal("Bosch LBC3086/41", used.Product);
            Assert.StartsWith("Bosch data sheet V9", used.ProductSource);

            // It stays in the list, and chosen, when the pages change
            _options.Update(Rooms, new[] { Group("Wall", 2) }, library, _criteria, null);
            Assert.Equal("Bosch LBC3086/41 (library)", _options.Speaker.Name);
            _options.Speaker = _options.Speakers[0];
            _options.Update(Rooms, new[] { Group("Wall", 2) }, library, _criteria, null);
            Assert.Equal("Wall", _options.Speaker.Name);
            Assert.Equal(3, _options.Speakers.Count);
        }

        [Fact]
        public void ASpeakerThatHangsEitherWay_GetsTheMountingChosen()
        {
            var library = SpeakerLibrary.WithCatalogue(null);
            SpeakerLibraryEntry either = library.First(e => e.Sheet.Mounting == SpeakerMounting.CeilingOrWall);
            _options.Update(Rooms, new SpeakerTypeGroup[0], library, _criteria, null);
            _options.Choose(either, SpeakerMounting.Wall);
            Assert.Equal(ProfileSourceType.WallMounted, _options.Speaker.Speaker.Mapping.ProfileSource);
            _options.Choose(either, SpeakerMounting.Ceiling);
            Assert.Equal(ProfileSourceType.SimpleConical, _options.Speaker.Speaker.Mapping.ProfileSource);
            Assert.Single(_options.Speakers);
        }

        [Fact]
        public void APickedRoom_IsTheOneTicked()
        {
            _options.Update(Rooms, new[] { Group("Wall", 2, 7) }, null, _criteria, new RoomSelection { Name = "Hall", Polygon = Rooms[1].Room });
            Assert.Equal(new[] { "Hall" }, Ticked);
        }
    }
}

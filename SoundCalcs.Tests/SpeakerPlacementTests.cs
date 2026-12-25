using System;
using System.Collections.Generic;
using System.Linq;
using SoundCalcs.Domain;
using Xunit;

namespace SoundCalcs.Tests
{
    /// <summary>Placing a suggested layout in the model: tiles, heights, levels, families and the speaker list afterwards.</summary>
    public class SpeakerPlacementTests
    {
        static RoomPolygon Rect(double x0, double y0, double x1, double y1, double ceiling = 3, double floor = 0, double raised = 0) => new RoomPolygon
        {
            Vertices = new List<Vec2> { new Vec2(x0, y0), new Vec2(x1, y0), new Vec2(x1, y1), new Vec2(x0, y1) },
            CeilingHeightM = ceiling, CeilingSource = ceiling > 0 ? CeilingHeightSource.ModelCeiling : CeilingHeightSource.Assumed,
            FloorElevationM = floor, RaisedM = raised
        };

        static SpeakerInstance Speaker(int id, double x, double y, double z = 3, string level = "1. korrus", double levelM = 0) => new SpeakerInstance
        {
            ElementId = id, TypeKey = "F : T", Position = new Vec3(x, y, z), LevelName = level, LevelElevationM = levelM, ElevationFromLevelM = z - levelM
        };

        static SpeakerTypeGroup Group(string key, double level, ProfileSourceType kind, params SpeakerInstance[] speakers)
        {
            foreach (SpeakerInstance s in speakers) s.TypeKey = key;
            string[] parts = key.Split(new[] { " : " }, StringSplitOptions.None);
            return new SpeakerTypeGroup
            {
                TypeKey = key, FamilyName = parts[0], TypeName = parts[1], Instances = speakers.ToList(),
                Mapping = new SpeakerProfileMapping { TypeKey = key, ProfileSource = kind, OnAxisSplDb = level, SensitivityDb = level }
            };
        }

        static SpeakerTypeGroup Ceiling(params SpeakerInstance[] speakers) => Group("F : T", 90, ProfileSourceType.SimpleConical, speakers);

        /// <summary>A model with one flat ceiling, or whatever <see cref="At"/> says.</summary>
        class Model : IPlacementModel
        {
            public Func<Vec2, CeilingAbove> At = _ => null;
            public List<CeilingItem> Items = new List<CeilingItem>();
            public Func<Vec3, Vec2, double?> Wall = (p, d) => null;
            public CeilingAbove Above(Vec2 at, double fromM) { CeilingAbove c = At(at); return c != null && c.ElevationM >= fromM ? c : null; }
            public IEnumerable<CeilingItem> InCeiling(Vec2 min, Vec2 max, double ceilingM) => Items;
            public double? ToWall(Vec3 from, Vec2 direction) => Wall(from, direction);
        }

        static readonly TileGrid Tiles600 = new TileGrid(new Vec2(0.15, 0.25), new Vec2(1, 0), 0.6, 0.6);
        static Model Flat(double z, TileGrid tiles = null) => new Model { At = _ => new CeilingAbove { ElevationM = z, Tiles = tiles } };

        static PlacementPlan Plan(SpeakerTypeGroup g, RoomPolygon room, IPlacementModel model, bool inTiles = false, IList<ShownTiles> shown = null,
            List<SpeakerInstance> existing = null) =>
            SpeakerPlacement.Plan(new[] { g }, new List<RoomPolygon> { room },
                existing == null ? null : new Dictionary<string, List<SpeakerInstance>> { [g.TypeKey] = existing }, inTiles, shown, model);

        static void At(double x, double y, Vec2? p)
        {
            Assert.NotNull(p);
            Assert.Equal(x, p.Value.X, 6);
            Assert.Equal(y, p.Value.Y, 6);
        }

        // ---- Tiles ----

        /// <summary>The lines of a ceiling's pattern, as Revit gives them: cut off at the ceiling's edge, turned with it.</summary>
        static List<(Vec2, Vec2)> Lines(double turnDeg, double w, double h, double sizeX, double sizeY, double firstX, double firstY)
        {
            double a = turnDeg * Math.PI / 180;
            Vec2 T(double x, double y) => new Vec2(10 + x * Math.Cos(a) - y * Math.Sin(a), -4 + x * Math.Sin(a) + y * Math.Cos(a));
            var lines = new List<(Vec2, Vec2)>();
            for (double x = firstX; x < w; x += sizeX) lines.Add((T(x, 0), T(x, h)));
            for (double y = firstY; y < h; y += sizeY) lines.Add((T(w, y), T(0, y)));
            return lines;
        }

        [Theory]
        [InlineData(0, 0.6, 0.6)]
        [InlineData(0, 1.2, 0.6)]
        [InlineData(23, 0.6, 1.2)]
        [InlineData(-61, 0.625, 0.625)]
        public void The_grid_is_found_from_the_lines_of_a_ceiling(double turn, double sizeX, double sizeY)
        {
            List<(Vec2, Vec2)> lines = Lines(turn, 8, 6, sizeX, sizeY, 0.35, 0.1);
            TileGrid grid = TileGrid.FromLines(lines);

            Assert.NotNull(grid);
            Assert.Equal(new[] { sizeX, sizeY }.OrderBy(s => s), new[] { grid.SizeAlong, grid.SizeAcross }.OrderBy(s => s), new Near(1e-6));
            // Every line lies on the grid
            foreach ((Vec2 A, Vec2 B) in lines)
            {
                Vec2 a = grid.ToGrid(A), b = grid.ToGrid(B);
                double On(double v, double size) => Math.Abs(v / size - Math.Round(v / size)) * size;
                Assert.True(Math.Abs(a.X - b.X) < 1e-6 && On(a.X, grid.SizeAlong) < 1e-6 || Math.Abs(a.Y - b.Y) < 1e-6 && On(a.Y, grid.SizeAcross) < 1e-6);
            }
            double off = grid.TurnDeg - turn;
            Assert.Equal(0, off - 90 * Math.Round(off / 90), 6);
        }

        class Near : IEqualityComparer<double>
        {
            readonly double _by;
            public Near(double by) { _by = by; }
            public bool Equals(double a, double b) => Math.Abs(a - b) <= _by;
            public int GetHashCode(double v) => 0;
        }

        [Fact]
        public void Lines_that_are_no_tiles_give_no_grid()
        {
            Assert.Null(TileGrid.FromLines(new List<(Vec2, Vec2)>()));
            // Planks: lines one way only
            Assert.Null(TileGrid.FromLines(Enumerable.Range(0, 20).Select(i => (new Vec2(0, i * 0.3), new Vec2(8, i * 0.3)))));
            // Strips of 5 cm
            Assert.Null(TileGrid.FromLines(Lines(0, 4, 4, 0.05, 0.6, 0, 0)));
            // No two the same distance apart
            Assert.Null(TileGrid.FromLines(new[] { 0, 0.4, 1.1, 2.3 }.SelectMany(v => new[] { (new Vec2(v, 0), new Vec2(v, 5)), (new Vec2(0, v), new Vec2(5, v)) })));
        }

        [Fact]
        public void Two_corners_of_a_tile_give_the_grid_whichever_way_they_are_clicked()
        {
            RoomPolygon room = Rect(0, 0, 8, 6);
            Vec2 a = new Vec2(2.15, 1.45), b = new Vec2(2.754, 2.047);     // clicked a few millimetres off
            foreach (var (from, to) in new[] { (a, b), (b, a), (new Vec2(a.X, b.Y), new Vec2(b.X, a.Y)) })
            {
                TileGrid g = TileGrid.FromCorners(from, to, room, out string problem);
                Assert.Null(problem);
                Assert.Equal(0.6, g.SizeAlong, 9);
                Assert.Equal(0.6, g.SizeAcross, 9);
                Vec2 m = g.ToGrid((a + b) * 0.5);
                Assert.Equal(0.5, m.X / 0.6 - Math.Floor(m.X / 0.6), 1);
                Assert.Equal(0.5, m.Y / 0.6 - Math.Floor(m.Y / 0.6), 1);
            }
            Assert.Equal("0.6 × 1.2 m", TileGrid.FromCorners(new Vec2(1, 1), new Vec2(1.6, 2.2), room, out _).SizeText.Replace("1.2 × 0.6", "0.6 × 1.2"));
        }

        [Fact]
        public void Corners_that_are_no_tile_are_refused_with_the_measure()
        {
            Assert.Null(TileGrid.FromCorners(new Vec2(1, 1), new Vec2(1.6, 1.0), Rect(0, 0, 8, 6), out string flat));
            Assert.Contains("0.60 × 0.00 m", flat);
            Assert.Null(TileGrid.FromCorners(new Vec2(1, 1), new Vec2(6, 4), Rect(0, 0, 8, 6), out string big));
            Assert.Contains("Click two opposite corners of one tile", big);
        }

        [Fact]
        public void A_tile_shown_in_a_turned_room_runs_along_its_walls()
        {
            double a = 30 * Math.PI / 180;
            Vec2 T(double x, double y) => new Vec2(x * Math.Cos(a) - y * Math.Sin(a), x * Math.Sin(a) + y * Math.Cos(a));
            var room = new RoomPolygon { Vertices = new List<Vec2> { T(0, 0), T(8, 0), T(8, 5), T(0, 5) } };
            TileGrid g = TileGrid.FromCorners(T(2, 2), T(2.6, 3.2), room, out string problem);
            Assert.Null(problem);
            Assert.Equal(30, Math.Abs(g.TurnDeg), 6);
            At(T(2.3, 2.6).X, T(2.3, 2.6).Y, CeilingTiles.Align(new[] { T(2.35, 2.5) }, g, room, null)[0]);
        }

        [Fact]
        public void A_speaker_goes_to_the_middle_of_the_nearest_tile()
        {
            RoomPolygon room = Rect(0, 0, 9, 9);
            Vec2? p = CeilingTiles.Align(new[] { new Vec2(4.0, 4.0) }, Tiles600, room, null)[0];
            At(0.15 + 6.5 * 0.6, 0.25 + 6.5 * 0.6, p);
        }

        [Fact]
        public void Speakers_in_a_row_stay_in_a_row_even_between_two_tiles()
        {
            // Exactly on the line between two rows of tiles
            double y = 0.25 + 7 * 0.6;
            var row = Enumerable.Range(0, 5).Select(i => new Vec2(1.3 + i * 2.7, y)).ToList();
            List<Vec2?> at = CeilingTiles.Align(row, Tiles600, Rect(0, 0, 15, 9), null);
            Assert.All(at, p => Assert.NotNull(p));
            Assert.Single(at.Select(p => Math.Round(p.Value.Y, 6)).Distinct());
        }

        [Fact]
        public void A_tile_with_a_luminaire_or_another_speaker_in_it_is_not_free()
        {
            RoomPolygon room = Rect(0, 0, 9, 9);
            Vec2 middle = Tiles600.Middle(6, 6);
            var luminaire = new CeilingItem { Min = middle - new Vec2(0.3, 0.3), Max = middle + new Vec2(0.3, 0.3) };
            Vec2 beside = Tiles600.Middle(7, 6);

            At(beside.X, beside.Y, CeilingTiles.Align(new[] { middle + new Vec2(0.05, 0) }, Tiles600, room, new[] { luminaire })[0]);
            // The luminaire fills its own tile only, and two speakers never share one
            List<Vec2?> two = CeilingTiles.Align(new[] { middle, middle }, Tiles600, room, null);
            Assert.NotEqual(two[0].Value, two[1].Value);
        }

        [Fact]
        public void A_luminaire_turned_with_the_tiles_takes_one_tile()
        {
            var grid = new TileGrid(new Vec2(4, 1), new Vec2(Math.Cos(0.5), Math.Sin(0.5)), 0.6, 0.6);
            Vec2 middle = grid.Middle(5, 3);
            double half = 0.3 * (Math.Cos(0.5) + Math.Sin(0.5));         // its box along the model's axes
            var luminaire = new CeilingItem { Min = middle - new Vec2(half, half), Max = middle + new Vec2(half, half) };
            RoomPolygon room = Rect(0, 0, 15, 15);
            Vec2 beside = grid.Middle(6, 3);
            At(beside.X, beside.Y, CeilingTiles.Align(new[] { beside }, grid, room, new[] { luminaire })[0]);
            Assert.NotEqual(middle, CeilingTiles.Align(new[] { middle }, grid, room, new[] { luminaire })[0].Value);
        }

        [Fact]
        public void Cut_tiles_at_the_walls_are_left_alone_and_a_full_ceiling_gives_none()
        {
            RoomPolygon room = Rect(0, 0, 9, 9);
            // The tile at the wall ends 0.15 m from the outline, which runs inside the wall: a cut one
            var grid = new TileGrid(new Vec2(-0.45, 0), new Vec2(1, 0), 0.6, 0.6);
            Vec2 p = CeilingTiles.Align(new[] { new Vec2(0.1, 4.5) }, grid, room, null)[0].Value;
            Assert.Equal(0.45, p.X, 6);
            var everything = new CeilingItem { Min = new Vec2(-1, -1), Max = new Vec2(10, 10) };
            Assert.Null(CeilingTiles.Align(new[] { new Vec2(4, 4) }, grid, room, new[] { everything })[0]);
        }

        // ---- Heights ----

        [Fact]
        public void A_ceiling_speaker_goes_to_the_models_ceiling()
        {
            SpeakerTypeGroup g = Ceiling(Speaker(-1, 2, 2), Speaker(-2, 5, 2));
            PlacementPlan plan = Plan(g, Rect(0, 0, 8, 6), Flat(2.86));
            Assert.All(plan.Spots, s => Assert.Equal(2.86, s.Position.Z, 9));
            Assert.Equal("", plan.Notes);
        }

        [Fact]
        public void Another_storeys_floor_over_a_gap_in_the_ceiling_is_not_the_ceiling()
        {
            var model = new Model { At = p => new CeilingAbove { ElevationM = p.X < 3 ? 6.5 : 3.05 } };
            PlacementPlan plan = Plan(Ceiling(Speaker(-1, 2, 2), Speaker(-2, 5, 2)), Rect(0, 0, 8, 6), model);
            Assert.Equal(new[] { 3.0, 3.05 }, plan.Spots.Select(s => s.Position.Z), new Near(1e-9));
            Assert.Equal(1, plan.WithoutCeiling);
            Assert.Contains("No ceiling found in the model over 1", plan.Notes);
        }

        [Fact]
        public void Where_the_height_was_only_assumed_any_ceiling_counts()
        {
            RoomPolygon unknown = Rect(0, 0, 8, 6, ceiling: 0);
            Assert.Equal(5.2, Plan(Ceiling(Speaker(-1, 2, 2)), unknown, Flat(5.2)).Spots[0].Position.Z, 9);
            // Not a landing or a duct at head height
            Assert.Equal(3.0, Plan(Ceiling(Speaker(-1, 2, 2)), unknown, Flat(1.5)).Spots[0].Position.Z, 9);
        }

        [Theory]
        [InlineData(3.0)]
        [InlineData(0.0)]
        public void A_height_the_user_gave_stays_unless_the_ceiling_is_lower(double ceiling)
        {
            RoomPolygon room = Rect(0, 0, 8, 6, ceiling);
            Assert.Equal(2.4, Plan(Ceiling(Speaker(-1, 2, 2, 2.4)), room, Flat(3.1)).Spots[0].Position.Z, 9);
            Assert.Equal(2.7, Plan(Ceiling(Speaker(-1, 2, 2, 2.8)), room, Flat(2.7)).Spots[0].Position.Z, 9);
        }

        [Fact]
        public void The_family_sits_as_far_under_the_ceiling_as_the_ones_already_there()
        {
            // Recessed speakers drawn from their front: 65 mm under the ceiling; one was placed carelessly
            var there = new List<SpeakerInstance> { Speaker(1, 1, 1, 2.935), Speaker(2, 2, 1, 2.935), Speaker(3, 3, 1, 2.93), Speaker(4, 4, 1, 2.75) };
            PlacementPlan plan = Plan(Ceiling(Speaker(-1, 5, 3)), Rect(0, 0, 8, 6), Flat(3.0), existing: there);
            Assert.Equal(2.935, plan.Spots[0].Position.Z, 9);

            // Hanging ones at any height say nothing
            var hanging = new List<SpeakerInstance> { Speaker(1, 1, 1, 2.0), Speaker(2, 2, 1, 2.3) };
            Assert.Equal(3.0, Plan(Ceiling(Speaker(-1, 5, 3)), Rect(0, 0, 8, 6), Flat(3.0), existing: hanging).Spots[0].Position.Z, 9);
        }

        [Fact]
        public void In_tiles_the_speakers_move_and_the_height_is_that_of_the_new_place()
        {
            var model = new Model { At = p => new CeilingAbove { ElevationM = p.X < 2 ? 2.9 : 3.0, Tiles = Tiles600 } };
            PlacementPlan plan = Plan(Ceiling(Speaker(-1, 1.98, 2)), Rect(0, 0, 8, 6), model, inTiles: true);
            Vec2 middle = Tiles600.Middle(3, 2);
            Assert.Equal(new Vec3(middle.X, middle.Y, 3.0), plan.Spots[0].Position);
            Assert.Equal(1, plan.InTiles);
        }

        [Fact]
        public void Tiles_the_user_showed_are_used_and_a_room_without_any_says_so()
        {
            RoomPolygon room = Rect(0, 0, 8, 6);
            var shown = new List<ShownTiles> { new ShownTiles { At = new Vec2(1, 1), Tiles = Tiles600 } };
            Assert.Equal(1, Plan(Ceiling(Speaker(-1, 2, 2)), room, Flat(3), true, shown).InTiles);

            shown[0].At = new Vec2(20, 1);         // another room's
            PlacementPlan none = Plan(Ceiling(Speaker(-1, 2, 2)), room, Flat(3), true, shown);
            Assert.Equal(0, none.InTiles);
            Assert.Equal(new Vec3(2, 2, 3), none.Spots[0].Position);
            Assert.Contains("1 not in tiles: the ceiling's tiles are not known there.", none.Notes);
        }

        // ---- Levels and lines ----

        [Fact]
        public void In_a_room_half_a_floor_up_the_speaker_belongs_to_the_storeys_level()
        {
            RoomPolygon room = Rect(0, 0, 8, 6, 3, floor: 40.775, raised: 1.6);
            PlacementSpot spot = Plan(Ceiling(Speaker(-1, 2, 2, 43.775, "", 40.775)), room, Flat(43.775)).Spots[0];
            Assert.Equal(39.175, spot.LevelM, 9);
            var levels = new List<(string, double)> { ("1.korrus", 34.9), ("2.korrus AR", 39.2), ("2.korrus", 39.175), ("Katus", 44) };
            Assert.Equal(2, SpeakerPlacement.LevelFor(spot, levels, null));
            // The level the other speakers are on, though another is a little nearer
            Assert.Equal(1, SpeakerPlacement.LevelFor(spot, levels, new[] { "2.korrus AR" }));
            Assert.Equal(-1, SpeakerPlacement.LevelFor(spot, new List<(string, double)>(), null));
        }

        [Fact]
        public void The_line_the_suggestion_was_made_on_goes_along()
        {
            SpeakerInstance s = Speaker(-1, 2, 2);
            s.AbLine = "A";
            Assert.Equal("A", Plan(Ceiling(s), Rect(0, 0, 8, 6), Flat(3)).Spots[0].AbLine);
        }

        // ---- Walls ----

        [Fact]
        public void A_wall_speaker_goes_to_the_walls_face_and_stays_in_its_room()
        {
            SpeakerInstance s = Speaker(-1, 0.15, 3, 2.5);
            s.FacingDirection = new Vec3(1, 0, 0);
            SpeakerTypeGroup g = Group("F : T", 90, ProfileSourceType.WallMounted, s);
            Vec2 asked = Vec2.Zero;
            var model = new Model { At = _ => new CeilingAbove { ElevationM = 3 }, Wall = (p, d) => { asked = d; return 0.05; } };
            PlacementSpot spot = Plan(g, Rect(0, 0, 8, 6), model).Spots[0];
            Assert.Equal(new Vec2(-1, 0), asked);
            Assert.Equal(new Vec3(0.10, 3, 2.5), spot.Position);
            Assert.True(spot.OnWall);

            // The outline runs along the wall's face: a hair inside, or it would be in no room
            model.Wall = (p, d) => 0.15;
            Assert.Equal(new Vec3(0.01, 3, 2.5), Plan(g, Rect(0, 0, 8, 6), model).Spots[0].Position);
            // No wall in the model: where it was suggested
            model.Wall = (p, d) => null;
            Assert.Equal(new Vec3(0.15, 3, 2.5), Plan(g, Rect(0, 0, 8, 6), model).Spots[0].Position);
        }

        [Fact]
        public void The_body_shows_which_way_a_wall_family_looks()
        {
            Assert.Equal(-90, SpeakerPlacement.BodyDirectionDeg(-0.1, 0.1, -0.12, 0));      // drawn in front of the wall below it
            Assert.Equal(90, SpeakerPlacement.BodyDirectionDeg(-0.1, 0.1, -0.01, 0.12));
            Assert.Equal(180, SpeakerPlacement.BodyDirectionDeg(-0.12, 0, -0.1, 0.1));
            Assert.Null(SpeakerPlacement.BodyDirectionDeg(-0.1, 0.1, -0.06, 0.06));         // drawn around its middle
            // … and that one's middle stands off the wall by half its depth
            Assert.Equal(0.06, SpeakerPlacement.BehindM(-0.1, 0.1, -0.06, 0.06, 90), 9);
            Assert.Equal(0, SpeakerPlacement.BehindM(-0.1, 0.1, -0.12, 0, -90), 9);
        }

        // ---- Families ----

        static SpeakerLibraryEntry Entry(string name, string model) => new SpeakerLibraryEntry { Name = name, Model = model, Data = new SpeakerProfileMapping { SensitivityDb = 90 } };
        static PlaceableType Type(string name, string model = null, string problem = null) => new PlaceableType
        {
            TypeId = 7, FamilyName = "Kõlar", TypeName = name, Problem = problem, FamilyData = model == null ? null : new SpeakerFamilyData { Model = model }
        };

        [Fact]
        public void The_suggestions_own_type_or_the_products_family_is_chosen_by_itself()
        {
            var library = new[] { Entry("Bosch A", "A-1"), Entry("Bosch B", "B-1") };
            var types = new[] { Type("sein", "B-1"), Type("lagi", "A-1"), Type("muu") };
            SpeakerTypeGroup own = Group("Kõlar : muu", 90, ProfileSourceType.SimpleConical);
            Assert.Equal("muu", SpeakerPlacement.TypeFor(own, types, library).TypeName);

            SpeakerTypeGroup product = Group("Speaker library : Bosch A", 90, ProfileSourceType.SimpleConical);
            product.Mapping.Product = "Bosch A";
            Assert.Equal("lagi", SpeakerPlacement.TypeFor(product, types, library).TypeName);
            product.Mapping.Product = "Bosch C";
            Assert.Null(SpeakerPlacement.TypeFor(product, types, library));

            // One that cannot be placed is not chosen
            Assert.Null(SpeakerPlacement.TypeFor(own, new[] { Type("muu", problem: "Needs a host.") }, library));
        }

        [Fact]
        public void Placing_as_another_product_is_said_before()
        {
            var library = new[] { Entry("Bosch A", "A-1"), Entry("Bosch B", "B-1") };
            SpeakerTypeGroup product = Group("Speaker library : Bosch A", 90, ProfileSourceType.SimpleConical);
            product.Mapping.Product = "Bosch A";
            var list = new List<SpeakerTypeGroup> { product };
            Assert.Equal("", SpeakerPlacement.DataNote(product, Type("lagi", "A-1"), list, library));
            Assert.Equal("The family says it is Bosch B, the layout was made with Bosch A.", SpeakerPlacement.DataNote(product, Type("sein", "B-1"), list, library));
            list.Add(Group("Kõlar : sein", 84, ProfileSourceType.SimpleConical, Speaker(5, 1, 1)));
            Assert.Contains("data of its own in this area", SpeakerPlacement.DataNote(product, Type("sein", "B-1"), list, library));
        }

        // ---- The list ----

        [Fact]
        public void The_placed_speakers_replace_the_suggested_ones_with_the_layouts_data()
        {
            SpeakerTypeGroup suggested = Group("Speaker library : Bosch A", 91, ProfileSourceType.SimpleConical, Speaker(-1, 1, 1), Speaker(-2, 3, 1));
            SpeakerTypeGroup office = Group("Kõlar : vana", 84, ProfileSourceType.SimpleConical, Speaker(4, 9, 1), Speaker(5, 12, 1));
            var placed = new[] { Speaker(101, 1.1, 1), Speaker(102, 3.1, 1) };
            foreach (SpeakerInstance s in placed) s.TypeKey = "Kõlar : lagi";
            var before = new[] { suggested, office };

            List<SpeakerTypeGroup> after = SpeakerPlacement.Swap(before, new Dictionary<string, string> { [suggested.TypeKey] = "Kõlar : lagi" }, placed, new[] { 5 });

            Assert.Equal(new[] { "Kõlar : lagi", "Kõlar : vana" }, after.Select(g => g.TypeKey));
            Assert.Equal(new[] { 101, 102 }, after[0].Instances.Select(i => i.ElementId));
            Assert.Equal(91, after[0].Mapping.OnAxisSplDb);
            Assert.Equal("Kõlar : lagi", after[0].Mapping.TypeKey);
            Assert.Equal(new[] { 4 }, after[1].Instances.Select(i => i.ElementId));
            // The list it came from is as it was: Undo puts it back
            Assert.Equal(2, suggested.Instances.Count);
            Assert.Equal("Speaker library : Bosch A", suggested.Mapping.TypeKey);
        }

        [Fact]
        public void A_type_with_data_of_its_own_in_the_list_keeps_it()
        {
            SpeakerTypeGroup suggested = Group("Speaker library : Bosch A", 91, ProfileSourceType.SimpleConical, Speaker(-1, 1, 1));
            SpeakerTypeGroup own = Group("Kõlar : lagi", 84, ProfileSourceType.SimpleConical, Speaker(4, 9, 1));
            SpeakerInstance placed = Speaker(101, 1, 1);
            placed.TypeKey = "Kõlar : lagi";
            List<SpeakerTypeGroup> after = SpeakerPlacement.Swap(new[] { suggested, own }, new Dictionary<string, string> { [suggested.TypeKey] = "Kõlar : lagi" }, new[] { placed });
            Assert.Equal(84, Assert.Single(after).Mapping.OnAxisSplDb);
            Assert.Equal(2, after[0].Count);
        }

        [Fact]
        public void The_same_type_suggested_and_placed_stays_one_group()
        {
            SpeakerTypeGroup g = Ceiling(Speaker(-1, 1, 1), Speaker(3, 9, 1));
            SpeakerTypeGroup after = Assert.Single(SpeakerPlacement.Swap(new[] { g }, new Dictionary<string, string> { ["F : T"] = "F : T" }, new[] { Speaker(101, 1, 1) }));
            Assert.Equal(new[] { 3, 101 }, after.Instances.Select(i => i.ElementId));
            Assert.Equal(90, after.Mapping.OnAxisSplDb);
        }

        [Fact]
        public void The_old_speakers_are_those_in_the_rooms_of_the_layout_on_that_floor()
        {
            var rooms = new List<RoomPolygon> { Rect(0, 0, 8, 6), Rect(8, 0, 12, 6) };
            var there = new[] { Speaker(1, 2, 2), Speaker(2, 10, 2), Speaker(3, 3, 3, 6.8, "2. korrus", 3.8), Speaker(4, 7, 5) };
            Assert.Equal(new[] { 1, 4 }, SpeakerPlacement.StandingThere(new[] { Ceiling(Speaker(-1, 5, 3)) }, rooms, there).Select(s => s.ElementId));
        }
    }
}

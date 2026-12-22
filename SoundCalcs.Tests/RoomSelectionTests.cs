using System.Collections.Generic;
using System.Linq;
using SoundCalcs.Domain;
using SoundCalcs.IO;
using Xunit;

namespace SoundCalcs.Tests
{
    public class RoomSelectionTests
    {
        static List<Vec2> Rect(double x0, double y0, double x1, double y1) =>
            new List<Vec2> { new Vec2(x0, y0), new Vec2(x1, y0), new Vec2(x1, y1), new Vec2(x0, y1) };

        static List<WallSegment2D> Walls(params (double, double, double, double)[] lines) =>
            lines.Select(l => new WallSegment2D { Start = new Vec2(l.Item1, l.Item2), End = new Vec2(l.Item3, l.Item4), ThicknessM = 0.1, HeightM = 3 }).ToList();

        /// <summary>16×8 m outline split at x = 10 into an 80 m² and a 48 m² room.</summary>
        static List<WallSegment2D> TwoRooms() =>
            Walls((0, 0, 16, 0), (16, 0, 16, 8), (16, 8, 0, 8), (0, 8, 0, 0), (10, 0, 10, 8));

        [Fact]
        public void PolygonFromLoops_TakesTheLargestLoopAsOutlineAndTheRestAsHoles()
        {
            var column = Rect(4, 4, 4.5, 4.5);
            var outline = Rect(0, 0, 8, 6);
            // A closed curve chain repeats its first point at the end, and segments meet at shared points
            var outlineClosed = outline.Concat(new[] { outline[0] }).ToList();
            outlineClosed.Insert(1, outline[0]);

            RoomPolygon p = RoomSelection.PolygonFromLoops(new[] { column, outlineClosed }, 3.0, " 101 Office ");

            Assert.Equal(4, p.Vertices.Count);
            Assert.Single(p.Holes);
            Assert.Equal(48 - 0.25, p.Area, 6);
            Assert.Equal("101 Office", p.Name);
            Assert.Equal(3.0, p.FloorElevationM);
            Assert.False(p.ContainsPoint(new Vec2(4.2, 4.2)));
            Assert.True(p.ContainsPoint(new Vec2(1, 1)));
        }

        [Fact]
        public void PolygonFromLoops_NullWithoutAUsableLoop()
        {
            Assert.Null(RoomSelection.PolygonFromLoops(new[] { new List<Vec2> { new Vec2(0, 0), new Vec2(1, 0) } }, 0, "x"));
            Assert.Null(RoomSelection.PolygonFromLoops(null, 0, "x"));
        }

        [Fact]
        public void RoomAtPoint_FindsTheWalledRoomAroundThePoint()
        {
            RoomPolygon small = JobInputBuilder.RoomAtPoint(TwoRooms(), new Vec2(13, 4), 0);
            RoomPolygon large = JobInputBuilder.RoomAtPoint(TwoRooms(), new Vec2(2, 2), 0);

            Assert.Equal(48, small.Area, 1);
            Assert.Equal(80, large.Area, 1);
            Assert.Null(JobInputBuilder.RoomAtPoint(TwoRooms(), new Vec2(20, 4), 0));
            Assert.Null(JobInputBuilder.RoomAtPoint(Walls((0, 0, 5, 0)), new Vec2(1, 1), 0));
        }

        [Fact]
        public void BuildRoomsAndReceivers_WithAPickedRoom_KeepsTheRoomsButOnlyItsReceivers()
        {
            var boundary = new List<RoomPolygon> { new RoomPolygon { Vertices = Rect(0, 0, 16, 8), Name = "Boundary" } };
            var settings = new AnalysisSettings { GridSpacingM = 1.0, ReceiverHeightM = 1.2, BoundaryOffsetM = 0.3 };
            var whole = JobInputBuilder.BuildRoomsAndReceivers(boundary, TwoRooms(), settings);
            var pick = new RoomSelection { Name = "B201", Polygon = JobInputBuilder.RoomAtPoint(TwoRooms(), new Vec2(13, 4), 0) };

            var limited = JobInputBuilder.BuildRoomsAndReceivers(boundary, TwoRooms(), settings, pick);

            Assert.Equal(whole.Rooms.Count, limited.Rooms.Count);
            Assert.Equal(whole.Receivers.Count(r => r.Position.X > 10), limited.Receivers.Count);
            Assert.All(limited.Receivers, r => Assert.True(r.Position.X > 10));
            Assert.Equal(Enumerable.Range(0, limited.Receivers.Count), limited.Receivers.Select(r => r.Index));
            Assert.All(limited.Receivers, r => Assert.Equal("B201", limited.Rooms[r.RoomIndex].Name));

            var none = JobInputBuilder.BuildRoomsAndReceivers(boundary, TwoRooms(), settings, null);
            Assert.Equal(whole.Receivers.Count, none.Receivers.Count);
        }

        [Fact]
        public void Fingerprint_UnchangedWithoutAPickAndChangedByOne()
        {
            var area = new AnalysisArea();
            area.BoundaryRooms.Add(new RoomPolygon { Vertices = Rect(0, 0, 16, 8) });
            string before = AreaFingerprint.Compute(area);

            area.SelectedRoom = new RoomSelection { Name = "B201", Polygon = new RoomPolygon { Vertices = Rect(10, 0, 16, 8) } };
            string picked = AreaFingerprint.Compute(area);
            area.SelectedRoom.Polygon.Vertices[1] = new Vec2(15, 0);
            string moved = AreaFingerprint.Compute(area);
            area.SelectedRoom = null;

            Assert.NotEqual(before, picked);
            Assert.NotEqual(picked, moved);
            Assert.Equal(before, AreaFingerprint.Compute(area));
        }

        [Fact]
        public void SelectedRoom_SurvivesCopyAndSaving()
        {
            var project = new SoundCalcsProject();
            var area = new AnalysisArea();
            area.SelectedRoom = new RoomSelection
            {
                Name = "101 Office", Source = RoomSelectionSource.RevitRoom, PickX = 1.5, PickY = 2.5, ElementId = 42, LinkInstanceId = 7,
                Polygon = new RoomPolygon { Vertices = Rect(0, 0, 4, 3), Holes = { Rect(1, 1, 1.2, 1.2) } }
            };
            project.Areas.Add(area);

            AnalysisArea copy = area.DeepCopy();
            copy.SelectedRoom.Polygon.Vertices[0] = new Vec2(-1, -1);
            Assert.Equal(new Vec2(0, 0), area.SelectedRoom.Polygon.Vertices[0]);

            SoundCalcsProject loaded = ProjectStore.Deserialize(ProjectStore.Serialize(project));
            RoomSelection r = loaded.Areas[0].SelectedRoom;
            Assert.Equal("101 Office", r.Name);
            Assert.Equal(RoomSelectionSource.RevitRoom, r.Source);
            Assert.Equal(42, r.ElementId);
            Assert.Equal(7, r.LinkInstanceId);
            Assert.Equal(2.5, r.PickY);
            Assert.Equal(4, r.Polygon.Vertices.Count);
            Assert.Single(r.Polygon.Holes);
            Assert.Equal(AreaFingerprint.Compute(area), AreaFingerprint.Compute(loaded.Areas[0]));
            Assert.Null(new AnalysisArea().DeepCopy().SelectedRoom);
        }

        [Fact]
        public void Preflight_ReportsTheRoomAndBlocksOneOutsideTheBoundary()
        {
            var speakers = new List<SpeakerInstance> { new SpeakerInstance { Position = new Vec3(5, 4, 3) } };
            PreflightInput Input(RoomSelection room) => new PreflightInput
            {
                Boundary = new List<RoomPolygon> { new RoomPolygon { Vertices = Rect(0, 0, 16, 8) } },
                WallLineStyleCount = 1,
                CalculationRoom = room,
                Speakers = speakers,
                IncludedSpeakers = speakers
            };

            var inside = RunPreflight.Check(Input(new RoomSelection { Name = "B201", Polygon = new RoomPolygon { Vertices = Rect(10, 0, 16, 8) } }));
            var outside = RunPreflight.Check(Input(new RoomSelection { Name = "C301", Polygon = new RoomPolygon { Vertices = Rect(30, 0, 36, 8) } }));
            var none = RunPreflight.Check(Input(null));

            Assert.Contains(inside, i => i.IsOk && i.Title == "Calculating one room" && i.Detail.Contains("B201, 48 m²"));
            Assert.Null(RunPreflight.BlockReason(inside));
            Assert.Contains(outside, i => i.IsBlocker && i.Title == "Selected room is outside the boundary");
            Assert.DoesNotContain(none, i => i.Title.Contains("room") && i.Title != "Room boundary");
        }
    }
}

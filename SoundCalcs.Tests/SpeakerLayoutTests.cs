using System;
using System.Collections.Generic;
using System.Linq;
using SoundCalcs.Domain;
using Xunit;

namespace SoundCalcs.Tests
{
    /// <summary>Where the layouts tried by "Suggest layout" put their speakers.</summary>
    public class SpeakerLayoutTests
    {
        static RoomPolygon Room(params (double X, double Y)[] corners) => new RoomPolygon
        {
            Name = "Room", FloorElevationM = 3.6, Vertices = corners.Select(c => new Vec2(c.X, c.Y)).ToList()
        };

        static RoomPolygon Rectangle(double w, double h) => Room((0, 0), (w, 0), (w, h), (0, h));

        static List<WallSegment2D> Walls(RoomPolygon room, double thickness) => room.Vertices.Select((a, i) =>
            new WallSegment2D { Start = a, End = room.Vertices[(i + 1) % room.Vertices.Count], ThicknessM = thickness }).ToList();

        static List<SpeakerLayout> Ceiling(RoomPolygon room) => SpeakerLayouts.ForRoom(room, null, false, 3.0);

        [Fact]
        public void Grid_HalfASpacingToTheWalls_AtTheCeiling()
        {
            SpeakerLayout l = Ceiling(Rectangle(9, 6)).First(x => x.Count == 6);
            Assert.Equal(new[] { 1.5, 4.5, 7.5 }, l.Positions.Select(p => p.X).Distinct().OrderBy(x => x));
            Assert.Equal(new[] { 1.5, 4.5 }, l.Positions.Select(p => p.Y).Distinct().OrderBy(y => y));
            Assert.All(l.Positions, p => Assert.Equal(6.6, p.Z, 9));         // 3 m above a floor at 3.6 m
            Assert.All(l.Facings, f => Assert.Equal(new Vec3(0, 0, -1), f));
            Assert.Equal("3 × 2 speakers, 3.0 × 3.0 m apart", l.Describe());
        }

        [Fact]
        public void FewestFirst_EachLayoutOnce_NeverCloserThanTheSmallestSpacing()
        {
            List<SpeakerLayout> all = Ceiling(Rectangle(9, 6));
            Assert.Equal(1, all[0].Count);
            Assert.Equal("1 speaker in the middle", all[0].Describe());
            Assert.Equal(all.Select(l => l.Count).OrderBy(n => n), all.Select(l => l.Count));
            Assert.Equal(all.Count, all.Select(l => string.Join(";", l.Positions)).Distinct().Count());
            Assert.Equal(6 * 4, all.Last().Count);
            foreach (SpeakerLayout l in all.Where(l => l.Count > 1))
                Assert.True(Nearest(l) >= SpeakerLayouts.MinSpacingM - 0.011, $"{l.Count}: {Nearest(l)}");
            Assert.DoesNotContain(SpeakerLayouts.ForRoom(Rectangle(9, 6), null, false, 3, maxCount: 10), l => l.Count > 10);
        }

        static double Nearest(SpeakerLayout l) => l.Positions.SelectMany((a, i) => l.Positions.Skip(i + 1).Select(b => (a - b).Length)).Min();

        [Fact]
        public void ACorridorGetsARow()
        {
            SpeakerLayout l = Ceiling(Rectangle(12, 2)).First(x => x.Count == 3);
            Assert.Equal("3 speakers in a row, 4.0 m apart", l.Describe());
            Assert.All(l.Positions, p => Assert.Equal(1.0, p.Y));
        }

        [Fact]
        public void ATurnedRoom_GetsTheSameGrid_Turned()
        {
            double a = 0.4, c = Math.Cos(a), s = Math.Sin(a);
            RoomPolygon turned = Room(new[] { (0.0, 0.0), (9.0, 0.0), (9.0, 6.0), (0.0, 6.0) }.Select(p => (p.Item1 * c - p.Item2 * s, p.Item1 * s + p.Item2 * c)).ToArray());
            SpeakerLayout l = Ceiling(turned).First(x => x.Count == 6);
            var back = l.Positions.Select(p => (X: p.X * c + p.Y * s, Y: -p.X * s + p.Y * c)).ToList();
            foreach (double x in new[] { 1.5, 4.5, 7.5 })
                foreach (double y in new[] { 1.5, 4.5 })
                    Assert.Contains(back, p => Math.Abs(p.X - x) < 0.02 && Math.Abs(p.Y - y) < 0.02);
        }

        [Fact]
        public void AnLShapedRoom_IsLaidOutAsTwoRectangles()
        {
            RoomPolygon room = Room((0, 0), (12, 0), (12, 4), (4, 4), (4, 12), (0, 12));
            List<SpeakerLayout> all = Ceiling(room);
            Assert.All(all, l => Assert.All(l.Positions, p => Assert.True(room.ContainsPoint(new Vec2(p.X, p.Y)))));
            Assert.Equal(1, all[0].Count);
            SpeakerLayout five = all.First(l => l.Count == 5);
            Assert.Equal(2, five.Blocks.Count);
            // 80 m² in 4 × 4 m squares: each has its speaker in the middle
            foreach (var (x, y) in new[] { (2.0, 2.0), (6.0, 2.0), (10.0, 2.0), (2.0, 6.0), (2.0, 10.0) })
                Assert.Contains(five.Positions, p => Math.Abs(p.X - x) < 0.1 && Math.Abs(p.Y - y) < 0.1);
            Assert.Equal("5 speakers, up to 4.0 m apart", five.Describe());
        }

        [Fact]
        public void ADoorRecess_GetsNoSpeakerOfItsOwn()
        {
            RoomPolygon room = Room((0, 0), (8, 0), (8, 6), (5, 6), (5, 6.8), (4, 6.8), (4, 6), (0, 6));
            Assert.All(Ceiling(room), l => Assert.All(l.Positions, p => Assert.True(p.Y < 6)));
        }

        [Fact]
        public void ASpeakerOnAFreeStandingWall_IsMovedOffIt()
        {
            RoomPolygon room = Rectangle(9, 6);
            var walls = new List<WallSegment2D> { new WallSegment2D { Start = new Vec2(4.4, 0), End = new Vec2(4.4, 2.5), ThicknessM = 0.1 } };
            SpeakerLayout l = SpeakerLayouts.ForRoom(room, walls, false, 3).First(x => x.Count == 6);
            Assert.Contains(l.Positions, p => Math.Abs(p.X - 4.9) < 1e-6 && Math.Abs(p.Y - 1.5) < 1e-6);
            Assert.Contains(l.Positions, p => Math.Abs(p.X - 4.5) < 1e-6 && Math.Abs(p.Y - 4.5) < 1e-6);
            Assert.Equal("6 speakers, up to 3.0 m apart", l.Describe());
        }

        [Fact]
        public void AlongASlantedWall_SpeakersKeepHalfAMetre()
        {
            RoomPolygon room = Room((0, 0), (12, 0), (12, 5), (0, 8));
            var wall = new WallSegment2D { Start = new Vec2(12, 5), End = new Vec2(0, 8) };
            foreach (SpeakerLayout l in Ceiling(room))
                Assert.All(l.Positions, p => Assert.True(Distance(new Vec2(p.X, p.Y), wall) >= 0.49 && room.ContainsPoint(new Vec2(p.X, p.Y))));
        }

        [Fact]
        public void ANarrowCorridor_HasItsRowInTheMiddle()
        {
            SpeakerLayout l = Ceiling(Rectangle(8, 0.9)).First(x => x.Count == 2);
            Assert.All(l.Positions, p => Assert.Equal(0.45, p.Y, 6));
        }

        [Fact]
        public void ASpeakerInAColumn_StandsBesideIt()
        {
            RoomPolygon room = Rectangle(9, 6);
            room.Holes = new List<List<Vec2>> { new List<Vec2> { new Vec2(4.2, 1.2), new Vec2(4.8, 1.2), new Vec2(4.8, 1.8), new Vec2(4.2, 1.8) } };
            SpeakerLayout l = Ceiling(room).First(x => x.Blocks.Count == 1 && x.Blocks[0].Columns == 3 && x.Blocks[0].Rows == 2);
            Assert.Equal(6, l.Count);
            Assert.False(l.IsRegular);
            Vec3 beside = l.Positions.Single(p => p.Y < 3 && p.X > 2 && p.X < 7);
            Assert.True(room.ContainsPoint(new Vec2(beside.X, beside.Y)) && Math.Abs(beside.X - 4.5) <= 0.81 && Math.Abs(beside.Y - 1.5) <= 0.81, $"{beside.X}, {beside.Y}");
            Assert.True(Math.Abs(beside.X - 4.5) >= 0.79 || Math.Abs(beside.Y - 1.5) >= 0.79, $"{beside.X}, {beside.Y}");
        }

        /// <summary>An open-plan floor around a core of closed rooms, with slanted outer walls: many parts, some narrow.</summary>
        [Fact]
        public void AnIrregularFloor_IsCoveredEvenly()
        {
            RoomPolygon room = Room((0, 21), (0, 32), (46, 32), (46, 26), (51, 26), (57, 0), (13.5, 9.5), (13.5, 15), (27, 15), (27, 26), (13.5, 26), (13.5, 21));
            double area = room.Area;
            foreach (SpeakerLayout l in Ceiling(room).Where(l => l.Count > 1 && l.Count <= 40))
            {
                double even = Math.Sqrt(area / l.Count);   // a square grid's spacing
                Assert.True(Nearest(l) > even * 0.5, $"{l.Count}: two speakers {Nearest(l):F1} m apart, {even:F1} m would be even");
                double far = 0;
                for (double x = 0.5; x < 57; x += 1)
                    for (double y = 0.5; y < 32; y += 1)
                        if (room.ContainsPoint(new Vec2(x, y))) far = Math.Max(far, l.Positions.Min(p => Vec2.Distance(new Vec2(p.X, p.Y), new Vec2(x, y))));
                Assert.True(far < even * 1.5, $"{l.Count}: {far:F1} m to the nearest speaker, {even:F1} m would be even");
            }
        }

        [Fact]
        public void ARoomTooNarrowForAGrid_StillGetsASpeaker()
        {
            // Under 0.6 m no place keeps the least clearance to both walls: a shaft, a service duct, a bent one
            RoomPolygon shaft = Rectangle(4.2, 0.56);
            RoomPolygon bent = Room((0, 0), (10, 0), (10, 9), (9.5, 9), (9.5, 0.5), (0.5, 0.5), (0.5, 9), (0, 9));
            foreach (RoomPolygon room in new[] { shaft, bent })
            {
                SpeakerLayout only = Assert.Single(Ceiling(room));
                Assert.Equal(1, only.Count);
                Assert.True(room.ContainsPoint(new Vec2(only.Positions[0].X, only.Positions[0].Y)));
            }
        }

        [Fact]
        public void WallSpeakers_HangInFrontOfTheWallsFace_FacingIn()
        {
            RoomPolygon room = Rectangle(12, 6);
            List<SpeakerLayout> all = SpeakerLayouts.ForRoom(room, Walls(room, 0.3), true, 2.5);

            SpeakerLayout both = all.First(l => l.Pattern == LayoutPattern.BothWalls && l.Count == 6);
            Assert.Equal("6 speakers on the two long walls, facing each other, 4.0 m apart", both.Describe());
            for (int i = 0; i < both.Count; i++)
            {
                bool lower = both.Positions[i].Y < 3;
                Assert.Equal(lower ? 0.2 : 5.8, both.Positions[i].Y, 6);     // half of 300 mm and 50 mm in front of it
                Assert.Equal(lower ? 1 : -1, both.Facings[i].Y, 6);
                Assert.Equal(3.6 + 2.5, both.Positions[i].Z, 9);
            }

            SpeakerLayout one = all.First(l => l.Pattern == LayoutPattern.OneWall && l.Count == 3);
            Assert.Single(one.Positions.Select(p => p.Y).Distinct());
            Assert.Equal(new[] { 2.0, 6.0, 10.0 }, one.Positions.Select(p => p.X).OrderBy(x => x));

            SpeakerLayout turns = all.First(l => l.Pattern == LayoutPattern.Alternating && l.Count == 3);
            Assert.Equal(new[] { true, false, true }, turns.Positions.OrderBy(p => p.X).Select(p => p.Y < 3));
        }

        [Fact]
        public void WallSpeakers_AreNotPutInTheOpeningBetweenTwoParts()
        {
            RoomPolygon room = Room((0, 0), (12, 0), (12, 4), (4, 4), (4, 12), (0, 12));
            List<WallSegment2D> walls = Walls(room, 0.2);
            foreach (SpeakerLayout l in SpeakerLayouts.ForRoom(room, walls, true, 2.5))
                Assert.All(l.Positions, p => Assert.Contains(walls, w => Distance(new Vec2(p.X, p.Y), w) < 0.2));
        }

        static double Distance(Vec2 p, WallSegment2D w)
        {
            Vec2 ab = w.End - w.Start;
            double t = Math.Max(0, Math.Min(1, Vec2.Dot(p - w.Start, ab) / ab.LengthSquared));
            return Vec2.Distance(p, w.Start + ab * t);
        }
    }
}

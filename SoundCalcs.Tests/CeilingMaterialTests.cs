using System;
using System.Collections.Generic;
using System.Linq;
using SoundCalcs.Domain;
using SoundCalcs.IO;
using SoundCalcs.UI.ViewModels;
using Xunit;
using P = SoundCalcs.Domain.WallAbsorptionPreset;

namespace SoundCalcs.Tests
{
    /// <summary>The material of a room's ceiling: what the model's names say, and that the room's sound counts with it.</summary>
    public class CeilingMaterialTests
    {
        static CeilingHit Ceiling(string type, params string[] layers) => new CeilingHit(2.7, true, type, layers) { LayersInOrder = true };
        static CeilingHit Slab(string type, params string[] layers) => new CeilingHit(3.5, false, type, layers) { LayersInOrder = true };

        [Theory]
        // Plasterboard
        [InlineData("SA_kipsripplagi", P.Drywall)]
        [InlineData("Compound Ceiling:SA_kipsripplagi 1xkips:123456", P.Drywall)]
        [InlineData("SA_EI120 TT kipsripplagi", P.Drywall)]
        [InlineData("GWB on Mtl. Stud", P.Drywall)]
        [InlineData("Gypsum board 2x13 mm", P.Drywall)]
        [InlineData("Gyptone Quattro 41 kipsplaat", P.PerforatedGypsum)]
        [InlineData("Perforeeritud kipsplaat", P.PerforatedGypsum)]
        [InlineData("Akustiline kipslagi", P.PerforatedGypsum)]
        // Tiles
        [InlineData("600 x 600mm Grid", P.AcousticTile)]
        [InlineData("2' x 4' ACT System", P.AcousticTile)]
        [InlineData("Moodulripplagi 600x600", P.AcousticTile)]
        [InlineData("Akustiline ripplagi", P.AcousticTile)]
        [InlineData("Armstrong 600x600 αw=0,95", P.MineralWoolTile)]
        [InlineData("Ripplagi, helineelduvusklass A", P.MineralWoolTile)]
        [InlineData("Akustiline ripplagi A-klass", P.MineralWoolTile)]
        [InlineData("Akustiline ripplagi, klass C", P.AcousticTile)]
        [InlineData("Ecophon Focus Ds", P.MineralWoolTile)]
        [InlineData("Rockfon Blanka", P.MineralWoolTile)]
        [InlineData("Perforeeritud metallkassett", P.AcousticTile)]
        // Boards, slats, panels
        [InlineData("TEP-plaat 25 mm", P.WoodWool)]
        [InlineData("Troldtekt", P.WoodWool)]
        [InlineData("Wood wool acoustic panel", P.WoodWool)]
        [InlineData("TEP-plaat + mineraalvill 40", P.WoodWoolOnMineralWool)]
        [InlineData("Puitliist-akustikalagi", P.WoodSlats)]
        [InlineData("Puitliistlagi", P.Wood)]
        [InlineData("Puitlagi", P.Wood)]
        [InlineData("L-8.1 CLT", P.Wood)]
        [InlineData("Akustilised bafflid", P.AcousticPanel)]
        [InlineData("Akustikapaneel 1200x1200", P.AcousticPanel)]
        // The rest
        [InlineData("Krohvitud lagi", P.Concrete)]
        [InlineData("Klaaslagi", P.Glass)]
        // Not said, or not what the values are of
        [InlineData("Ripplagi", null)]
        [InlineData("L-9.1 Tolmutõke", null)]
        [InlineData("ELM lagi", null)]
        [InlineData("SA_pinglagi_tagantvalgustatud", null)]
        [InlineData("AR_EI60 lagi", null)]
        [InlineData("Metallkassett 600x600", null)]
        [InlineData("Rockfon Blanka Bas", null)]
        [InlineData("Ecophon Gedina gamma", null)]
        [InlineData("Bronze aluminium", null)]
        [InlineData("RAL 9010", null)]
        [InlineData("", null)]
        public void NamesOfCeilings(string type, P? expected) => Assert.Equal(expected, CeilingMaterialEstimator.Estimate(Ceiling(type)));

        [Fact]
        public void LayersTellWhatTheNameDoesNot()
        {
            void Is(P? expected, CeilingHit hit) => Assert.Equal(expected, CeilingMaterialEstimator.Estimate(hit));

            // Slats over the wool behind them
            Is(P.WoodSlats, Ceiling("Compound Ceiling:L-3.2 puitliist ripplagi 2", "<Unnamed>", "CD_villaplaat", "<Unnamed>", "cd-puitliist 2"));
            Is(P.WoodWoolOnMineralWool, Ceiling("L-4", "Mineraalvill", "TEP-plaat"));
            Is(P.Wood, Ceiling("infrapuna sauna lagi", "SK_spoonitud_paneel"));
            Is(P.Drywall, Ceiling("SA_kipsripplagi", "SA_kipslaekarkass", "SA_lagi600x1800", "SA_kipsripplagi"));
            Is(P.Drywall, Ceiling("L-2", "*AB-Gypsum board", "*AB-Gypsum board"));
            // The visible layer is only a colour: the board behind it, never the wool or the frame
            Is(P.Drywall, Ceiling("L-2", "Mineraalvill", "Kipsplaat", "RAL 9010"));
            Is(null, Ceiling("L-9.1 Tolmutõke", "cd tolmutõke"));
            Is(null, Ceiling("AR_EI60 lagi", "*AB_Soojustus", "*AR_tsementplaat", "*AR_tsementplaat"));
            Is(null, Ceiling("L-7", "Kivivill", "RAL 9010"));
            // The layer tells the same more exactly; one left from the copied type does not count
            Is(P.PerforatedGypsum, Ceiling("Kipslagi", "Gyptone Line 4"));
            Is(P.WoodWool, Ceiling("TEP-plaat", "Kipsplaat"));
            // Explained in the description
            Is(P.MineralWoolTile, new CeilingHit(2.7, true, "L-3") { Notes = "Akustiline ripplagi, αw 0,95" });
            Is(P.WoodWool, new CeilingHit(2.7, true, "L-3") { FaceMaterial = "Troldtekt valge" });
        }

        [Fact]
        public void SlabsCountByWhatIsSeenFromBelow()
        {
            void Is(P? expected, CeilingHit hit) => Assert.Equal(expected, CeilingMaterialEstimator.Estimate(hit));
            var ifc = new CeilingHit(3.5, false, "VL-05", "*AB_siseviimistlus", "*AB_betoon", "*AB_Soojustus", "*õõnespaneel");
            Is(P.Concrete, ifc);
            Is(P.Concrete, Slab("VL-1", "Parkett", "Betoon C30/37"));
            Is(P.Concrete, Slab("Hollow core 265"));
            Is(P.Drywall, Slab("VL-2", "Betoon", "Kipsplaat"));
            Is(P.Wood, Slab("Katus", "PVC", "Soojustus", "Puitlaudis"));
            Is(null, Slab("KL-03", "PVC", "Soojutus", "*AB_profiilplekk"));
            Is(null, Slab("VL-14", "*AB_Soojustus"));
            Is(null, Slab("Parkett 14 mm"));     // what is on top
        }

        static ModelRoomInfo Info(params CeilingHit[] hits) => new ModelRoomInfo { RayCount = hits.Length, Hits = hits.ToList() };
        static CeilingHit At(double h, bool ceiling, string type) => new CeilingHit(h, ceiling, type) { LayersInOrder = true };

        [Fact]
        public void ARoomsCeilingIsMadeUpOfWhatTheRaysMet()
        {
            var (parts, source) = Info(At(2.7, true, "Ecophon Focus"), At(2.7, true, "Ecophon Focus"), At(2.7, true, "Ecophon Focus"),
                At(2.5, true, "Kipslagi"), At(3.5, false, "Betoon")).Ceiling(true).Value;
            Assert.Equal(CeilingSurfaceSource.ModelCeiling, source);
            Assert.Equal(new[] { ("Ecophon Focus", (P?)P.MineralWoolTile, 0.75), ("Kipslagi", P.Drywall, 0.25) }, parts.Select(p => (p.Name, p.Surface, p.Share)));

            // An island under the slab: all of both counts
            (parts, source) = Info(At(3.5, false, "Betoon"), At(3.5, false, "Betoon"), At(3.5, false, "Betoon"), At(2.7, true, "Akustikapaneel")).Ceiling(true).Value;
            Assert.Equal(CeilingSurfaceSource.ModelSlab, source);
            Assert.Equal(new[] { 0.75, 0.25 }, parts.Select(p => p.Share));

            // The architect's note tells what the ceiling element does not, only about this very room
            ModelRoomInfo plain = Info(At(2.7, true, "L-3"));
            plain.RevitRoomCeilingFinish = "Moodulripplagi 600x600";
            Assert.Equal(CeilingSurfaceSource.RoomFinish, plain.Ceiling(true).Value.Source);
            Assert.Equal(P.AcousticTile, plain.Ceiling(true).Value.Parts.Single().Surface);
            Assert.Equal(CeilingSurfaceSource.ModelCeiling, plain.Ceiling(false).Value.Source);
            Assert.Null(plain.Ceiling(false).Value.Parts.Single().Surface);
            Assert.Null(new ModelRoomInfo { RayCount = 5 }.Ceiling(true));
        }

        [Theory]
        [InlineData(5, 5, 0.5)]
        [InlineData(12, 4, 0.25)]
        [InlineData(10, 8, 0.7)]
        public void TwoCeilingsCountByTheirShareAlsoInATurnedRoom(double w, double d, double share)
        {
            for (int deg = 0; deg < 90; deg += 5)
            {
                double cos = Math.Cos(deg * Math.PI / 180), sin = Math.Sin(deg * Math.PI / 180);
                Vec2 Turn(double x, double y) => new Vec2(30 + x * cos - y * sin, -7 + x * sin + y * cos);
                var room = new RoomPolygon { Vertices = new List<Vec2> { Turn(0, 0), Turn(w, 0), Turn(w, d), Turn(0, d) } };
                double Along(Vec2 p) => (p.X - 30) * cos + (p.Y + 7) * sin;

                var info = new ModelRoomInfo();
                info.LookUp(room, p => new[] { At(2.7, true, Along(p) < share * w ? "Ecophon Focus" : "Kipslagi") });
                Assert.InRange(info.Ceiling(false).Value.Parts.Single(p => p.Surface == P.MineralWoolTile).Share, share - 0.09, share + 0.09);
            }
        }

        [Theory]
        [InlineData("Compound Ceiling-L-3.2 puitliist ripplagi 2", "Compound Ceiling:L-3.2 puitliist ripplagi 2:2917", "L-3.2 puitliist ripplagi 2")]
        [InlineData("Compound Ceiling-L-9.1", "Compound Ceiling:L-9.1:123456", "L-9.1")]
        [InlineData("Floor-VL-05 õõnespaneel 220", "Floor:VL-05 õõnespaneel 220:2823", "VL-05 õõnespaneel 220")]
        [InlineData("Ripplagi 600x600", "Lagi 3:12345", "Ripplagi 600x600")]   // another program's: the element's name is its own
        [InlineData("L-3", "Lagi-012", "L-3")]
        [InlineData("L-3", "", "L-3")]
        public void ACeilingInAnIfcIsCalledAsInTheRevitModel(string typeName, string ifcName, string name) =>
            Assert.Equal(name, CeilingMaterialEstimator.CleanName(CeilingMaterialEstimator.NameInIfc(typeName, ifcName)));

        [Fact]
        public void AShaftBesideTheRoomsMiddleDoesNotMakeItAHall()
        {
            // As on a real floor: tiles at 4.39 m over the middle, and along the walls more than half of the room is open up to 30 m
            var room = new RoomPolygon { Vertices = new List<Vec2> { new Vec2(0, 0), new Vec2(8, 0), new Vec2(8, 5), new Vec2(0, 5) } };
            bool Middle(Vec2 p) => p.X > 1.2 && p.X < 6.8 && p.Y > 0.9 && p.Y < 4.1;
            CeilingHit Met(Vec2 p) => Middle(p) ? At(4.39, true, "Ecophon Focus") : At(30.04, false, "Generic 350mm");

            Assert.True(room.EvenPoints(36).Count(Middle) < 18);
            var info = new ModelRoomInfo();
            info.LookUp(room, p => new[] { Met(p) });
            Assert.Equal(36, info.RayCount);
            Assert.Equal((4.39, CeilingHeightSource.ModelCeiling), info.Height());
            Assert.Equal("Ecophon Focus", info.Ceiling(false).Value.Parts.Single().Name);

            // The few rays met a ceiling, the many none: then the few tell the material too
            int cast = 0;
            info.LookUp(room, p => new[] { ++cast <= 5 ? At(2.7, true, "Kipslagi") : At(30, false, "Generic 350mm") });
            Assert.Equal((2.7, "Kipslagi"), (info.Height().Value.HeightM, info.Ceiling(false).Value.Parts.Single().Name));
        }

        [Fact]
        public void OneKindOfCeilingNeedsFewRays()
        {
            int cast = 0;
            var info = new ModelRoomInfo();
            info.LookUp(new RoomPolygon { Vertices = new List<Vec2> { new Vec2(0, 0), new Vec2(6, 0), new Vec2(6, 5), new Vec2(0, 5) } },
                p => { cast++; return cast == 3 ? Enumerable.Empty<CeilingHit>() : new[] { At(2.7, true, "Kipslagi") }; });
            Assert.Equal((7, 7, 6), (cast, info.RayCount, info.Hits.Count));
        }

        [Fact]
        public void TheSameCeilingInTwoModelsTakesTheNameThatTells()
        {
            var info = new ModelRoomInfo { RayCount = 1 };
            info.Add(new[] { At(3.5, false, "Betoon"), At(2.71, true, "Ecophon Focus"), At(2.70, true, "Ripplagi"), At(1.0, true, "Kipslagi") });
            Assert.Equal("Ecophon Focus", info.Hits.Single().TypeName);
            Assert.Equal(2.70, info.Hits.Single().HeightM);
            // A slab right above it is not the same thing, nor is another ceiling higher up
            info.Hits.Clear();
            info.Add(new[] { At(2.70, true, "Ripplagi"), At(2.72, false, "Betoon"), At(3.0, true, "Kipslagi") });
            Assert.Equal("Ripplagi", info.Hits.Single().TypeName);
            info.Hits.Clear();
            info.Add(new[] { At(1.0, true, "Kipslagi") });
            Assert.Empty(info.Hits);
        }

        static List<Vec2> Rect(double x0, double y0, double x1, double y1) =>
            new List<Vec2> { new Vec2(x0, y0), new Vec2(x1, y0), new Vec2(x1, y1), new Vec2(x0, y1) };
        static RoomPolygon Room() => new RoomPolygon { Vertices = Rect(0, 0, 10, 8) };

        static RoomSettings Read(CeilingSurfaceSource source, double heightM, params CeilingPart[] parts) => new RoomSettings
        {
            AnchorX = 5, AnchorY = 4, ModelHeightM = heightM, ModelCeiling = parts.ToList(), ModelCeilingSource = source,
            ModelHeightSource = source == CeilingSurfaceSource.ModelSlab ? CeilingHeightSource.ModelSlab : CeilingHeightSource.ModelCeiling
        };
        static CeilingPart Part(string name, P? surface, double share = 1) => new CeilingPart { Name = name, Surface = surface, Share = share };

        static RoomPolygon Resolve(RoomSettings s, IEnumerable<CeilingTypeChoice> types = null, params double[] speakers)
        {
            RoomPolygon r = Room();
            JobInputBuilder.ApplyRoomSettings(new[] { r }, speakers.Select(z => new SpeakerInstance { Position = new Vec3(5, 4, z) }), new[] { s }, types);
            return r;
        }

        [Fact]
        public void ChosenForTheRoomThenForTheTypeThenReadThenTheAreas()
        {
            RoomSettings s = Read(CeilingSurfaceSource.ModelCeiling, 2.7, Part("Ecophon", P.MineralWoolTile, 0.75), Part("L-9", null, 0.25));
            RoomPolygon r = Resolve(s);
            Assert.Equal(CeilingSurfaceSource.ModelCeiling, r.CeilingSurfaceSource);
            double[] concrete = OctaveBands.AbsorptionPresets[P.Concrete], wool = OctaveBands.AbsorptionPresets[P.MineralWoolTile];
            double[] a = r.CeilingAbsorption(concrete);
            for (int k = 0; k < a.Length; k++) Assert.Equal(0.75 * wool[k] + 0.25 * concrete[k], a[k], 9);

            r = Resolve(s, new[] { new CeilingTypeChoice { Name = "l-9", Surface = P.Glass }, new CeilingTypeChoice { Name = "Ecophon" } });
            Assert.Equal(new P?[] { null, P.Glass }, r.CeilingParts.Select(p => p.Surface));
            Assert.Equal(P.MineralWoolTile, s.ModelCeiling[0].Surface);   // what was read stays

            // Nothing known about any of it: the area's
            r = Resolve(s, new[] { new CeilingTypeChoice { Name = "Ecophon" } });
            Assert.Null(r.CeilingParts);
            Assert.Equal(CeilingSurfaceSource.Area, r.CeilingSurfaceSource);
            Assert.Same(concrete, r.CeilingAbsorption(concrete));

            s.CeilingSurface = P.Wood;
            r = Resolve(s);
            Assert.Equal(CeilingSurfaceSource.Entered, r.CeilingSurfaceSource);
            Assert.Equal(OctaveBands.AbsorptionPresets[P.Wood], r.CeilingAbsorption(concrete));
        }

        [Fact]
        public void TheSlabDoesNotCountAboveASuspendedCeilingTheModelLacks()
        {
            RoomSettings s = Read(CeilingSurfaceSource.ModelSlab, 3.5, Part("VL-1", P.Concrete));
            Assert.Equal(CeilingSurfaceSource.ModelSlab, Resolve(s).CeilingSurfaceSource);
            Assert.Equal(CeilingSurfaceSource.ModelSlab, Resolve(s, null, 3.4).CeilingSurfaceSource);
            Assert.Equal(CeilingSurfaceSource.Area, Resolve(s, null, 2.7).CeilingSurfaceSource);   // the ceiling the speakers are in
            s.CeilingHeightM = 2.7;
            Assert.Equal(CeilingSurfaceSource.Area, Resolve(s).CeilingSurfaceSource);
        }

        [Fact]
        public void ReverberationFollowsTheRoomsOwnCeiling()
        {
            double Rt500(RoomSettings s)
            {
                RoomPolygon r = Resolve(s);
                List<WallSegment2D> walls = r.Vertices.Select((p, i) => new WallSegment2D { Start = p, End = r.Vertices[(i + 1) % 4] }).ToList();
                double[] hard = OctaveBands.AbsorptionPresets[P.Concrete];
                JobInputBuilder.EstimateRoomRt60s(new List<RoomPolygon> { r },
                    new List<JobInputBuilder.WallLines> { new JobInputBuilder.WallLines { Segments = walls, Absorption = hard } }, hard, hard, 0, 20, 50);
                return r.RT60ByBand[2];
            }
            double concrete = Rt500(Read(CeilingSurfaceSource.ModelCeiling, 2.7, Part("L-9", null)));
            double half = Rt500(Read(CeilingSurfaceSource.ModelCeiling, 2.7, Part("L-9", null, 0.5), Part("Ecophon", P.MineralWoolTile, 0.5)));
            double wool = Rt500(Read(CeilingSurfaceSource.ModelCeiling, 2.7, Part("Ecophon", P.MineralWoolTile)));
            Assert.True(concrete > 4 && half < 1.1 && wool < 0.6 && wool < half, $"{concrete:F2} {half:F2} {wool:F2}");
        }

        [Fact]
        public void StoredCopiedAndFingerprinted()
        {
            var area = new AnalysisArea();
            RoomSettings s = Read(CeilingSurfaceSource.ModelCeiling, 2.7, Part("L-9", null));
            area.RoomSettings.Add(s);
            string unknown = AreaFingerprint.Compute(area);
            s.ModelCeiling = null;
            Assert.Equal(unknown, AreaFingerprint.Compute(area));   // the area's either way

            s.ModelCeiling = new List<CeilingPart> { Part("L-9", null), };
            area.CeilingTypes.Add(new CeilingTypeChoice { Name = "L-9", Surface = P.WoodWool });
            string chosen = AreaFingerprint.Compute(area);
            s.CeilingSurface = P.Glass;
            string entered = AreaFingerprint.Compute(area);
            Assert.Equal(3, new[] { unknown, chosen, entered }.Distinct().Count());
            s.ModelCeiling[0].Name = "Renamed";
            Assert.Equal(entered, AreaFingerprint.Compute(area));

            var project = new SoundCalcsProject();
            project.Areas.Add(area.DeepCopy());
            area.RoomSettings[0].ModelCeiling[0].Name = area.CeilingTypes[0].Name = "changed";
            AnalysisArea loaded = ProjectStore.Deserialize(ProjectStore.Serialize(project)).Areas[0];
            Assert.Equal(entered, AreaFingerprint.Compute(loaded));
            Assert.Equal("Renamed", loaded.RoomSettings[0].ModelCeiling[0].Name);
            Assert.Equal("L-9", loaded.CeilingTypes.Single().Name);
        }

        [Fact]
        public void TheListOfCeilingTypesCountsRoomsAndSortsByArea()
        {
            var big = new RoomPolygon { Vertices = Rect(0, 0, 20, 10) };
            var small = new RoomPolygon { Vertices = Rect(20, 0, 25, 4) };
            List<CeilingTypeUse> types = CeilingTypeUse.In(new[]
            {
                (big, Read(CeilingSurfaceSource.ModelCeiling, 2.7, Part("L-9", null, 0.4), Part("Ecophon", P.MineralWoolTile, 0.6))),
                (small, Read(CeilingSurfaceSource.ModelCeiling, 2.7, Part("ecophon", P.MineralWoolTile))),
                (Room(), new RoomSettings())
            }, null);
            // The one nobody knows first
            Assert.Equal(new[] { ("L-9", (P?)null, 1, 80.0), ("Ecophon", P.MineralWoolTile, 2, 140.0) },
                types.Select(t => (t.Name, t.Read, t.RoomCount, System.Math.Round(t.AreaM2, 6))));
        }

        [Fact]
        public void ATypeNeedsALookOnlyWhileARoomCountsWithIt()
        {
            RoomSettings s = Read(CeilingSurfaceSource.ModelCeiling, 2.7, Part("L-9", null));
            RoomPolygon r = Resolve(s);
            bool Unknown(params CeilingTypeChoice[] choices) => CeilingTypeUse.In(new[] { (r, s) }, choices).Single().IsUnknown;
            Assert.True(Unknown());
            Assert.False(Unknown(new CeilingTypeChoice { Name = "L-9" }));   // "as chosen above" is an answer too
            s.CeilingSurface = P.Glass;
            Assert.False(Unknown());

            // The slab above a ceiling the model lacks is not the room's ceiling
            s = Read(CeilingSurfaceSource.ModelSlab, 3.5, Part("VL-1", P.Concrete));
            Assert.Empty(CeilingTypeUse.In(new[] { (Resolve(s, null, 2.7), s) }, null));
        }

        [Fact]
        public void AnotherFloorTakesOverWhatWasChosenForTheSameTypes()
        {
            var own = new List<CeilingTypeChoice> { new CeilingTypeChoice { Name = "L-1", Surface = P.Glass } };
            CeilingTypeChoice.TakeOver(own, new[] { "L-1", "l-2", "L-4" }, new[]
            {
                new CeilingTypeChoice { Name = "L-1", Surface = P.Wood }, new CeilingTypeChoice { Name = "L-2", Surface = P.WoodWool },
                new CeilingTypeChoice { Name = "L-3", Surface = P.Wood }
            });
            Assert.Equal(new[] { ("L-1", (P?)P.Glass), ("L-2", P.WoodWool) }, own.Select(c => (c.Name, c.Surface)));
        }

        [Fact]
        public void TheTypeRowStoresOnlyWhatDiffersFromTheModel()
        {
            var said = new List<(string, P?, bool)>();
            CeilingTypeRowViewModel Row(P? read, bool chosen = false, P? surface = null) => new CeilingTypeRowViewModel(
                new CeilingTypeUse { Name = "L-9", Read = read, IsChosen = chosen, Surface = chosen ? surface : read }, (n, s, c) => said.Add((n, s, c)));

            CeilingTypeRowViewModel row = Row(null);
            Assert.Equal(CeilingTypeRowViewModel.NotKnown, row.Choice);
            row.Choice = null!;                             // the list being replaced
            row.Choice = CeilingTypeRowViewModel.NotKnown;  // nothing new
            Assert.Empty(said);
            row.Choice = CeilingTypeRowViewModel.AsChosenAbove;
            row.Choice = "Glass";
            Row(null, true, P.Glass).Choice = CeilingTypeRowViewModel.NotKnown;
            row = Row(P.Drywall, true, P.PerforatedGypsum);
            Assert.DoesNotContain(CeilingTypeRowViewModel.NotKnown, row.Choices);
            Assert.Equal("Perforated plasterboard", row.Choice);
            row.Choice = "Plasterboard / gypsum";           // what the model says
            row.Choice = CeilingTypeRowViewModel.AsChosenAbove;
            Assert.Equal(new[] { ("L-9", (P?)null, true), ("L-9", P.Glass, true), ("L-9", null, false), ("L-9", P.Drywall, false), ("L-9", null, true) }, said);
        }

        [Fact]
        public void TheRoomRowOffersTheModelsMaterialAndTheRest()
        {
            RoomSettings s = Read(CeilingSurfaceSource.ModelCeiling, 2.7, Part("Ecophon", P.MineralWoolTile, 0.75), Part("L-9", null, 0.25));
            RoomRowViewModel row = null!;
            row = new RoomRowViewModel(s, Resolve(s), () => OctaveBands.DefaultBackgroundNoise, 0, 100, () => row.Update(Resolve(s)));
            const string read = "Class A acoustic tiles 75 %, as chosen above 25 % (model)";
            Assert.Equal(read, row.MaterialChoice);
            Assert.Equal(read, row.MaterialChoices[0]);
            Assert.Contains("Ecophon: class A acoustic tiles (75 %), L-9: as chosen above (25 %)", row.CeilingDetail);
            row.MaterialChoice = "Glass";
            Assert.Equal(P.Glass, s.CeilingSurface);
            Assert.Equal("Glass", row.MaterialChoice);
            Assert.Equal(RoomRowViewModel.AutomaticMaterial, row.MaterialChoices[0]);
            Assert.Contains("chosen for this room", row.CeilingDetail);
            row.MaterialChoice = RoomRowViewModel.AutomaticMaterial;
            Assert.Null(s.CeilingSurface);
            Assert.Equal(read, row.MaterialChoice);
        }

        [Fact]
        public void ThePageSaysWhatIsKnown()
        {
            RoomPolygon known = Resolve(Read(CeilingSurfaceSource.ModelCeiling, 2.7, Part("Ecophon", P.MineralWoolTile)));
            RoomPolygon partly = Resolve(Read(CeilingSurfaceSource.ModelCeiling, 2.7, Part("Ecophon", P.MineralWoolTile, 0.5), Part("L-9", null, 0.5)));
            RoomPolygon open = Room();
            var told = new CeilingTypeUse { Name = "Ecophon", Read = P.MineralWoolTile };
            var unknown = new CeilingTypeUse { Name = "L-9" };
            PageSummaries.Ceilings Say(RoomPolygon[] rooms, bool wasRead, params CeilingTypeUse[] types) => PageSummaries.CeilingMaterials(rooms, types, wasRead);

            Assert.Equal("Material not read yet", Say(new[] { open }, false).Title);
            Assert.True(Say(new[] { open }, true).IsOpen);
            PageSummaries.Ceilings some = Say(new[] { known, open, open }, true, told);
            Assert.Equal(("Material known for 1 of 3 rooms", "The other 2 count as the ceiling chosen above", false), (some.Title, some.Detail, some.IsGuess));
            Assert.Equal("Material known for all 2 rooms", Say(new[] { known, known }, true, told).Title);
            Assert.Equal("Class A acoustic tiles", Say(new[] { known }, true, told).Title);
            Assert.True(Say(new[] { known, partly }, true, told, unknown).IsGuess);
            Assert.Equal("1 ceiling type is not known", Say(new[] { known, partly }, true, told, unknown).Title);
            Assert.Equal("2 types, 1 not known", PageSummaries.CeilingTypes(2, 1));

            Assert.Equal("For 2 of 3 rooms, see Ceilings", PageSummaries.CeilingCountsFor(new[] { known, partly, open }));
            Assert.StartsWith("Not used", PageSummaries.CeilingCountsFor(new[] { known }));
        }

        [Fact]
        public void EveryFinishOfTheListHasANameAndValues()
        {
            Assert.Equal(SurfaceMaterialCatalog.CeilingOptions.Count, SurfaceMaterialCatalog.CeilingOptions.Select(o => o.Preset).Distinct().Count());
            foreach (var o in SurfaceMaterialCatalog.CeilingOptions)
            {
                Assert.Equal(OctaveBands.Count, OctaveBands.AbsorptionPresets[o.Preset].Length);
                Assert.Equal(o.DisplayName, SurfaceMaterialCatalog.CeilingName(o.Preset));
            }
        }
    }
}

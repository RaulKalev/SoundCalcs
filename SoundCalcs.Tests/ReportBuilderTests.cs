using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using SoundCalcs.Domain;
using SoundCalcs.Report;
using SoundCalcs.UI.ViewModels;
using SoundCalcs.Visualization;
using Xunit;

namespace SoundCalcs.Tests
{
    public class ReportBuilderTests
    {
        static RoomPolygon Box(string name, double x0, double x1) => new RoomPolygon
        {
            Name = name,
            Vertices = new List<Vec2> { new Vec2(x0, 0), new Vec2(x1, 0), new Vec2(x1, 4), new Vec2(x0, 4) }
        };

        /// <summary>Two 4×4 m rooms with a 1 m grid; room A has a speaker, values chosen per room.</summary>
        static ReportAreaData Area(string id, double stiA = 0.62, double splA = 75)
        {
            var rooms = new List<RoomPolygon> { Box("Boundary – A", 0, 4), Box("Boundary – B", 4, 8) };
            var results = new List<ReceiverResult>();
            var receivers = new List<ReceiverPoint>();
            int n = 0;
            for (int x = 0; x < 8; x++)
                for (int y = 0; y < 4; y++)
                {
                    int room = x < 4 ? 0 : 1;
                    double spl = room == 0 ? splA + (x + y) * 0.5 : 50;
                    results.Add(new ReceiverResult
                    {
                        ReceiverIndex = n, RoomIndex = room, Position = new Vec3(x + 0.5, y + 0.5, 1.2),
                        SplDb = spl, SplDbA = spl - 2, Sti = room == 0 ? stiA + y * 0.01 : 0.2, C80Db = 2,
                        SplDbByBand = Enumerable.Repeat(spl - 8, 7).ToArray()
                    });
                    receivers.Add(new ReceiverPoint(new Vec3(x + 0.5, y + 0.5, 1.2), n) { RoomIndex = room });
                    n++;
                }
            var input = new AcousticJobInput
            {
                AreaId = id, Rooms = rooms, Receivers = receivers,
                Sources = new List<ComputeSource> { new ComputeSource { Position = new Vec3(2, 2, 3), FacingDirection = new Vec3(0, 0, -1), Profile = new SpeakerProfileMapping() } }
            };
            return new ReportAreaData
            {
                AreaId = id, AreaName = "Area " + id, Input = input,
                Output = new AcousticJobOutput { Rooms = rooms, Results = results }
            };
        }

        static ReportRequest Request(params ReportAreaData[] areas) => new ReportRequest
        {
            Areas = areas.ToList(),
            Options = new ReportOptions { IncludeSpeakerContributions = false, SmallRoomsInTable = false }
        };

        /// <summary>Titles of the rooms with pages of their own, and the table of the others (null = none).</summary>
        static (List<string> Own, TableBlock Table) RoomPages(ReportRequest req)
        {
            List<ReportBlock> blocks = ReportBuilder.Build(req).Document.Blocks;
            return (blocks.OfType<HeadingBlock>().Where(h => h.Level == 3 && h.Text != "Speaker positions").Select(h => h.Text).ToList(),
                blocks.OfType<TableBlock>().SingleOrDefault(tb => tb.Columns.Any(c => c.Header == "Ceiling m")));
        }

        [Fact]
        public void SmallRooms_ShareOneTable()
        {
            var req = Request(Area("1"));                            // two rooms of 16 m², only A has a speaker
            var (own, table) = RoomPages(req);
            Assert.Equal(new[] { "A", "B" }, own);
            Assert.Null(table);

            req.Options.SmallRoomsInTable = true;                    // the default: both are small
            (own, table) = RoomPages(req);
            Assert.Empty(own);
            Assert.Equal(new[] { "A", "B" }, table.Rows.Select(r => r.Cells[0]));
            Assert.Equal(new[] { "Pass", "Not assessed" }, table.Rows.Select(r => r.Cells.Last()));
            Assert.All(table.Rows, r => Assert.Equal(table.Columns.Count, r.Cells.Length));
            Assert.True(new ReportOptions().SmallRoomsInTable);

            req.Options.SmallRoomMaxM2 = 15;                         // B has no speaker, so it needs no pages at any size
            (own, table) = RoomPages(req);
            Assert.Equal(new[] { "A" }, own);
            Assert.Equal("B", table.Rows.Single().Cells[0]);

            req.Criteria.SkipRoomsWithoutSpeakers = false;           // now B is judged like every other room
            (own, table) = RoomPages(req);
            Assert.Equal(new[] { "A", "B" }, own);
            Assert.Null(table);
        }

        [Fact]
        public void SmallRooms_ASingleRoomKeepsItsPages()
        {
            var req = Request(Area("1"));
            req.Options.SmallRoomsInTable = true;
            req.Options.ExcludedRooms = new List<string> { ReportOptions.RoomKey("1", "Boundary – B") };
            var (own, table) = RoomPages(req);
            Assert.Equal(new[] { "A" }, own);
            Assert.Null(table);
        }

        [Fact]
        public void SmallRooms_TableMarksWhatIsMissed()
        {
            var req = Request(Area("1", stiA: 0.40));                // STI 0.40..0.43 in A misses 0.50
            req.Options.SmallRoomsInTable = true;
            TableBlock table = RoomPages(req).Table;
            int Col(string name) => table.Columns.FindIndex(c => c.Header.Replace('\u00A0', ' ') == name);
            TableRow a = table.Rows[0], b = table.Rows[1];
            Assert.Equal("0.40", a.Cells[Col("STI ≥ 0.50")]);
            Assert.Equal(new[] { Col("STI ≥ 0.50"), Col("Result") }, a.Status.Select((s, i) => (s, i)).Where(x => x.s == CellStatus.Fail).Select(x => x.i));
            Assert.Equal("73.0", a.Cells[Col("Level ≥ 65 dBA")]);

            // B is not judged: the same numbers, in grey
            Assert.Equal("0.20", b.Cells[Col("STI ≥ 0.50")]);
            Assert.Equal(CellStatus.Muted, b.Status[Col("STI ≥ 0.50")]);
            Assert.DoesNotContain(CellStatus.Fail, b.Status);
        }

        [Fact]
        public void SmallRooms_TitleSaysWhatIsInTheTable()
        {
            var t = new ReportText(ReportLanguage.English);
            var req = Request(Area("1"));
            req.Options.SmallRoomsInTable = true;
            string Title() => SmallRoomTable.Title(ReportBuilder.Analyse(req).Single(), req.Options, t);
            string Intro() => SmallRoomTable.Intro(ReportBuilder.Analyse(req).Single(), req.Options, t);
            Assert.Equal("Small rooms", Title());
            Assert.StartsWith("Small rooms are those of up to 20 m².", Intro());
            req.Options.SmallRoomMaxM2 = 15;
            Assert.Equal("Rooms without speakers", Title());
            Assert.DoesNotContain("m²", Intro());
        }

        [Fact]
        public void SmallRooms_AssumedCeilingIsMarked()
        {
            ReportAreaData area = Area("1");
            area.Input.Rooms[1].CeilingSource = CeilingHeightSource.Assumed;
            var req = Request(area);
            req.Options.SmallRoomsInTable = true;
            var a = ReportBuilder.Analyse(req).Single();
            var t = new ReportText(ReportLanguage.English);
            Assert.Equal("* The ceiling height is assumed.", SmallRoomTable.Footnote(a, t));
            Assert.EndsWith("*", RoomPages(req).Table.Rows[1].Cells[2]);
            Assert.False(RoomPages(req).Table.Rows[0].Cells[2].EndsWith("*"));
        }

        [Theory]
        [InlineData(ReportLanguage.English, "Speaker data", "Bosch data sheet V9, 15 March 2017", "values changed in the project")]
        [InlineData(ReportLanguage.Estonian, "Kõlarite andmed", "Bosch, andmeleht V9, 15. märts 2017", "väärtusi on projektis muudetud")]
        public void SpeakerData_NamesProductAndSource(ReportLanguage language, string caption, string source, string changed)
        {
            ReportAreaData area = Area("1");
            ReportRequest request = Request(area);
            request.Options.Language = language;
            TableBlock Data() => ReportBuilder.Build(request).Document.Blocks.OfType<TableBlock>().SingleOrDefault(b => b.Caption == caption);
            Assert.Null(Data());                                     // no product, nothing to say

            SpeakerLibraryEntry product = SpeakerCatalogue.All.First(e => e.Model == "LBC3086/41");
            SpeakerProfileMapping m = SpeakerLibrary.Apply(product, new SpeakerProfileMapping { TypeKey = "F : A" });
            area.Input.Sources[0].Profile = m;
            List<string> row = Data().Rows.Single().Cells.ToList();
            Assert.Equal("Bosch LBC3086/41", row[1]);
            Assert.Equal(source, row[2]);
            m.SensitivityDb = 90;
            Assert.Equal($"Bosch LBC3086/41 ({changed})", Data().Rows.Single().Cells[1]);
        }

        [Fact]
        public void TheProgramsOwnNames_AreInTheReportsLanguage()
        {
            ReportAreaData area = Area("1");
            area.WallGroups = new List<WallLineGroup>
            {
                new WallLineGroup { LineStyleName = "Glass wall", WallType = WallTypeCatalog.All.First(w => w.DisplayName.StartsWith("200mm Concrete")) }
            };
            area.Input.Sources[0].TypeName = "Speaker library : Glass 5";
            ReportRequest request = Request(area);
            request.Options.IncludeCover = true;
            (List<string> Cells, string Cover) Texts(ReportLanguage language)
            {
                request.Options.Language = language;
                List<ReportBlock> blocks = ReportBuilder.Build(request).Document.Blocks;
                return (blocks.OfType<TableBlock>().SelectMany(b => b.Rows).SelectMany(r => r.Cells).Concat(blocks.OfType<KeyValueBlock>().SelectMany(b => b.Items).Select(i => i.Value)).ToList(),
                    blocks.OfType<CoverBlock>().Single().ListItems.Single());
            }

            var (english, cover) = Texts(ReportLanguage.English);
            Assert.Equal("Area 1 – 2 rooms", cover);
            foreach (string name in new[] { "200mm Concrete — STC 55", "Concrete", "Hard floor (concrete / tile / vinyl)", "Speaker library : Glass 5", "Flat" }) Assert.Contains(name, english);

            // Names from the model and the library stay as they are
            var (estonian, kaas) = Texts(ReportLanguage.Estonian);
            Assert.Equal("Area 1 – 2 ruumi", kaas);
            foreach (string name in new[] { "Glass wall", "Betoon 200 mm — STC 55", "Betoon", "Kõva (betoon / plaat / PVC)", "Kõlarite kogu : Glass 5", "Ühtlane" }) Assert.Contains(name, estonian);
            Assert.DoesNotContain(estonian, c => c.Contains("Concrete") || c.Contains("Speaker library"));

            // Every wall type, surface, floor, ceiling and response there is
            var t = new ReportText(ReportLanguage.Estonian);
            IEnumerable<string> all = WallTypeCatalog.All.Select(w => w.DisplayName).Concat(WallTypeCatalog.All.Select(w => HeatmapMath.WallSurfaceLabel(w.Surface)))
                .Concat(SurfaceMaterialCatalog.FloorOptions.Concat(SurfaceMaterialCatalog.CeilingOptions).Select(o => o.DisplayName)).Concat(SpeakerResponsePresets.Names);
            Assert.Empty(all.Where(n => t.Name(n) == n));
        }

        [Theory]
        [InlineData("Door SU (IFC)", "Uks SU (IFC)")]
        [InlineData("Window KFA", "Aken KFA")]
        [InlineData("Doors (IFC)", "Uksed (IFC)")]
        [InlineData("Column Betoon 500 x 500 (IFC)", "Post Betoon 500 x 500 (IFC)")]
        [InlineData("Opening (no door)", "Ava (ukseta)")]
        [InlineData("Glass wall 100, low (IFC)", "Glass wall 100, madal (IFC)")]
        // Names of the model's own stay
        [InlineData("Glass", "Glass")]
        [InlineData("Door panel 20", "Door panel 20")]
        [InlineData("Window", "Window")]
        public void WallNames_OnlyWhatSoundCalcsAddedIsTranslated(string name, string estonian)
        {
            var g = new WallLineGroup { LineStyleName = name, IsObstacle = name.StartsWith("Column"), Models = new List<string>() };
            Assert.Equal(name, g.ShownName(new ReportText(ReportLanguage.English).Name));
            Assert.Equal(estonian, g.ShownName(new ReportText(ReportLanguage.Estonian).Name));
            g.Models = null;                                         // a drawn line's style is a name too
            Assert.Equal(name.EndsWith("(IFC)") ? estonian : name, g.ShownName(new ReportText(ReportLanguage.Estonian).Name));
        }

        [Fact]
        public void Criteria_PassFailAndNotAssessed()
        {
            var a = ReportBuilder.Analyse(Request(Area("1"))).Single();
            Assert.Equal(2, a.Rooms.Count);
            // Room A: STI ≥ 0.62, SPL 75..78 (spread 3 ≤ 6), dBA ≥ 73 → pass; room B has no speaker → not assessed
            Assert.Equal(RoomOutcome.Pass, a.Assessments[0].Outcome);
            Assert.Equal(RoomOutcome.NotAssessed, a.Assessments[1].Outcome);

            var low = ReportBuilder.Analyse(Request(Area("1", stiA: 0.40))).Single();
            Assert.Equal(RoomOutcome.Fail, low.Assessments[0].Outcome);
            Assert.False(low.Assessments[0].Results.Single(r => r.Name == "STI at every point").Passed);
        }

        [Fact]
        public void Criteria_CoverageIgnoresTheWorstPoints()
        {
            var req = Request(Area("1", stiA: 0.49));    // STI 0.49 .. 0.52 over the rows
            Assert.Equal(RoomOutcome.Fail, ReportBuilder.Analyse(req).Single().Assessments[0].Outcome);
            req.Criteria.PointCoverage = 0.7;            // the worst 30 % (the 0.49 row = 25 %) left out
            Assert.Equal(RoomOutcome.Pass, ReportBuilder.Analyse(req).Single().Assessments[0].Outcome);
            req.Criteria.SkipRoomsWithoutSpeakers = false;
            Assert.Equal(RoomOutcome.Fail, ReportBuilder.Analyse(req).Single().Assessments[1].Outcome);
        }

        [Fact]
        public void Options_SelectAreasAndExcludeRooms()
        {
            var req = Request(Area("1"), Area("2"), new ReportAreaData { AreaId = "3", AreaName = "Not calculated" });
            Assert.Equal(new[] { "1", "2" }, ReportBuilder.IncludedAreas(req).Select(a => a.AreaId));
            req.Options.ExcludedAreaIds = new List<string> { "1" };
            req.Options.ExcludedRooms = new List<string> { ReportOptions.RoomKey("2", "Boundary – B") };
            var a = ReportBuilder.Analyse(req).Single();
            Assert.Equal("2", a.Area.AreaId);
            Assert.Equal(new[] { "Boundary – A" }, a.Rooms.Select(r => r.Name));
        }

        [Fact]
        public void Document_HasTheRequestedSections()
        {
            var req = Request(Area("1"), Area("2"));
            req.Options.IncludeCover = true;
            var doc = ReportBuilder.Build(req).Document;
            Assert.IsType<CoverBlock>(doc.Blocks[0]);
            Assert.IsType<ContentsBlock>(doc.Blocks[1]);
            var h1 = doc.Blocks.OfType<HeadingBlock>().Where(h => h.Level == 1).Select(h => h.Text).ToList();
            Assert.Equal(new[] { "Summary", "Area: Area 1", "Area: Area 2", "Requirements", "Calculation method" }, h1);
            Assert.Equal(doc.Blocks.OfType<HeadingBlock>().Count(), doc.Blocks.OfType<HeadingBlock>().Select(h => h.Anchor).Distinct().Count());

            // Two plan figures per area, a value chart per room and quantity
            var figs = doc.Blocks.OfType<FigureBlock>().ToList();
            Assert.Equal(2 * 2 + 2 * 2 * 2, figs.Count);

            req.Options = new ReportOptions
            {
                IncludeCover = false, IncludeContents = false, IncludeValueCharts = false, IncludeMethod = false,
                IncludeSpeakerContributions = false, SmallRoomsInTable = false, PlanModes = new List<VisualizationMode>(), Language = ReportLanguage.Estonian
            };
            doc = ReportBuilder.Build(req).Document;
            Assert.Empty(doc.Blocks.OfType<FigureBlock>());
            Assert.DoesNotContain(doc.Blocks, b => b is CoverBlock || b is ContentsBlock);
            Assert.Contains(doc.Blocks.OfType<HeadingBlock>(), h => h.Text == "Kokkuvõte");
        }

        [Fact]
        public void TableQuantities_LimitSummaryStatisticsAndCsv()
        {
            var req = Request(Area("1"));
            req.Options.TableModes = new List<VisualizationMode> { VisualizationMode.SPL, VisualizationMode.STI };
            req.Options.IncludeOctaveBands = false;
            ReportBuildResult built = ReportBuilder.Build(req);

            // Summary: SPL and STI columns, no dBA or C80
            TableBlock summary = built.Document.Blocks.OfType<TableBlock>().First();
            var headers = summary.Columns.Select(c => c.Header).ToList();
            Assert.Contains(headers, h => h.StartsWith("SPL dB"));
            Assert.Contains(headers, h => h.StartsWith("STI"));
            Assert.DoesNotContain(headers, h => h.StartsWith("dBA") || h.StartsWith("C80"));
            Assert.All(summary.Rows, r => Assert.Equal(headers.Count, r.Cells.Length));

            // Room statistics: only the SPL and STI rows
            var stats = built.Document.Blocks.OfType<TableBlock>().Where(tb => tb.Columns.Count > 0 && tb.Columns[0].Header == "Quantity").ToList();
            Assert.NotEmpty(stats);
            Assert.All(stats, tb => Assert.Equal(new[] { "SPL dB", "STI" }, tb.Rows.Select(r => r.Cells[0])));
            Assert.NotEmpty(built.Document.Blocks.OfType<DistributionBlock>());

            var t = new ReportText(ReportLanguage.English);
            string rooms = ReportBuilder.SummaryCsv(built.Areas, t, CultureInfo.InvariantCulture, req.Options);
            Assert.Contains("SPL dB mean", rooms);
            Assert.Contains("STI mean", rooms);
            Assert.DoesNotContain("dBA", rooms);
            Assert.DoesNotContain("C80", rooms);
            string values = ReportBuilder.ValuesCsv(built.Areas, t, CultureInfo.InvariantCulture, req.Options);
            Assert.Equal("Area,Room,X m,Y m,SPL dB,STI", values.Split('\n')[0].Trim());

            // Without STI in the tables the distribution goes too; criteria are still checked
            req.Options.TableModes = new List<VisualizationMode> { VisualizationMode.SPL };
            built = ReportBuilder.Build(req);
            Assert.Empty(built.Document.Blocks.OfType<DistributionBlock>());
            Assert.Equal(RoomOutcome.Pass, built.Areas[0].Assessments[0].Outcome);
        }

        [Fact]
        public void SummaryCsv_UsesTheCulturesSeparators()
        {
            var areas = ReportBuilder.Analyse(Request(Area("1")));
            var t = new ReportText(ReportLanguage.English);
            string et = ReportBuilder.SummaryCsv(areas, t, new CultureInfo("et-EE"));
            string[] lines = et.Trim().Split('\n');
            Assert.Equal(3, lines.Length);
            Assert.Contains(";", lines[1]);
            Assert.Contains(";16,0;", lines[1]);      // floor area with a decimal comma
            string inv = ReportBuilder.SummaryCsv(areas, t, CultureInfo.InvariantCulture);
            Assert.Contains(",16.0,", inv);
            string values = ReportBuilder.ValuesCsv(areas, t, CultureInfo.InvariantCulture);
            Assert.Equal(1 + 32, values.Trim().Split('\n').Length);
        }

        [Fact]
        public void Figures_RoomFigureShowsOnlyThatRoomInTheColoursOfTheArea()
        {
            ReportAreaData area = Area("1");
            var stats = RoomStatisticsCalculator.Compute(area.Input, area.Output);
            var fig = PlanFigureBuilder.ForRoom(area.Input, area.Output, stats[0], VisualizationMode.SPL, true, false);
            PlanSurface room = Assert.Single(fig.Picture.Surfaces);
            Assert.Equal(16, room.Values.Count);
            Assert.All(room.Values, v => Assert.True(v.Position.X < 4));
            Assert.Equal(1, room.Values.Count(v => v.IsMin));
            Assert.Equal(1, room.Values.Count(v => v.IsMax));

            var whole = PlanFigureBuilder.ForArea(area.Input, area.Output, VisualizationMode.SPL, true);
            Assert.Equal(2, whole.Picture.Surfaces.Count);
            Assert.Equal(whole.Picture.Colours.Limits, fig.Picture.Colours.Limits);
            Assert.Equal("S1", whole.Speakers.Single().Label);
            Assert.Equal("A", whole.Rooms[0].Label);
        }
    }
}

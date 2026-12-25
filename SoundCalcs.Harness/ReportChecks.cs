using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using SoundCalcs.Domain;
using SoundCalcs.Report;
using SoundCalcs.Report.Pdf;
using SoundCalcs.UI.ViewModels;
using SoundCalcs.Visualization;

namespace SoundCalcs.Harness
{
    /// <summary>Checks of the report inputs: room bookkeeping on the results and the per-room statistics.</summary>
    public static class ReportChecks
    {
        /// <summary>Every result carries its receiver's room, and the room statistics account for every receiver once.</summary>
        public static void RoomIndices(AcousticJobInput input, AcousticJobOutput output, CheckContext ctx)
        {
            if (output.Results.Count == 0) return;
            var byIndex = input.Receivers.ToDictionary(r => r.Index, r => r.RoomIndex);
            int wrong = output.Results.Count(r => !byIndex.TryGetValue(r.ReceiverIndex, out int ri) || ri != r.RoomIndex);
            ctx.Assert("report: each result carries its receiver's room", wrong == 0, $"{wrong} result(s) with another room index");

            List<RoomStatistics> rooms = RoomStatisticsCalculator.Compute(input, output);
            int counted = rooms.Sum(r => r.ReceiverCount);
            int distinct = rooms.SelectMany(r => r.ResultIndices).Distinct().Count();
            ctx.Assert("report: room statistics cover every receiver once",
                counted == output.Results.Count && distinct == counted,
                $"{counted} counted, {distinct} distinct, {output.Results.Count} results");
        }
    
        /// <summary>The scenario as a report area, with the wall and speaker groups the plugin would keep.</summary>
        public static ReportAreaData Area(ScenarioRun run) => new ReportAreaData
        {
            AreaId = run.Spec.Name,
            AreaName = run.Spec.Name,
            LevelName = "Level 1",
            Notes = run.Spec.Description,
            Input = run.Input,
            Output = run.Output,
            WallGroups = run.Area?.WallGroups ?? run.Spec.WallGroups(),
            SpeakerGroups = run.Area?.SpeakerGroups ?? run.Spec.SpeakerGroups()
        };

        /// <summary>--report-quantities: mode names (SPL, SPL_A, STI, C80) and "bands"; null = the defaults.</summary>
        public static List<string> TableQuantities;

        static ReportOptions Options(ReportLanguage lang)
        {
            var o = new ReportOptions { Language = lang };
            if (TableQuantities != null)
            {
                o.TableModes = TableQuantities.Where(q => Enum.TryParse(q, true, out VisualizationMode _))
                    .Select(q => (VisualizationMode)Enum.Parse(typeof(VisualizationMode), q, true)).ToList();
                o.IncludeOctaveBands = TableQuantities.Any(q => q.Equals("bands", StringComparison.OrdinalIgnoreCase));
            }
            return o;
        }

        public static ReportRequest Request(IEnumerable<ReportAreaData> areas, ReportLanguage lang) => new ReportRequest
        {
            Project = new ProjectInfo
            {
                ProjectName = "SoundCalcs harness", ProjectNumber = "H-001", Client = "Test client", Company = "RK Tools",
                Author = "Harness", CheckedBy = "Reviewer", Revision = "A", Description = "Headless report built from the harness scenarios."
            },
            Options = Options(lang),
            Areas = areas.ToList(),
            ModelName = "harness.rvt",
            PluginVersion = "harness",
            Date = new DateTime(2026, 1, 15, 10, 0, 0)
        };

        /// <summary>
        /// Builds and paints the scenario's report: report.pdf and one PNG per page in <paramref name="dir"/>, with
        /// checks of the content (rooms, figures, value charts, speaker contributions) and of the PDF.
        /// </summary>
        public static void WriteReport(ScenarioRun run, string dir, ReportLanguage lang, CheckContext ctx, List<string> images, string outDir)
        {
            ReportRequest req = Request(new[] { Area(run) }, lang);
            ReportBuildResult built = ReportBuilder.Build(req);
            ReportDocument doc = built.Document;
            AreaAnalysis area = built.Areas.Single();

            // Plan figures have the viewer's colours and lines
            foreach (FigureBlock f in doc.Blocks.OfType<FigureBlock>().Where(f => f.Figure.Display == PlanDisplay.Colours))
            {
                PlanPicture viewer = PlanPicture.Of(run.Input, run.Output, f.Figure.Mode);
                string Of(PlanPicture p) => string.Join(" ", p.Legend.Select(e => $"{e.Label}={e.Color.R:X2}{e.Color.G:X2}{e.Color.B:X2}")) + " | " + string.Join(" ", p.Isolines().Select(l => l.Label));
                ctx.Assert($"report: {f.Figure.Mode} plan is the viewer's picture", Of(viewer) == Of(f.Figure.Picture), $"figure {Of(f.Figure.Picture)}, viewer {Of(viewer)}");
            }

            // Value charts: one number per receiver of the room, one min and one max
            var charts = doc.Blocks.OfType<FigureBlock>().Where(f => f.Figure.Display == PlanDisplay.Values).ToList();
            List<RoomStatistics> ownPages = area.Rooms.Where((r, i) => !area.TableRooms.Contains(i)).ToList();
            int expectedCharts = ownPages.Count * req.Options.ValueChartModes.Distinct().Count();
            ctx.Assert("report: a value chart per quantity for each room with pages of its own", charts.Count == expectedCharts, $"{charts.Count} charts, expected {expectedCharts}");
            int bad = 0;
            for (int i = 0; i < charts.Count && i < expectedCharts; i++)
            {
                RoomStatistics room = ownPages[i / req.Options.ValueChartModes.Distinct().Count()];
                PlanFigure fig = charts[i].Figure;
                List<FigureValue> values = fig.Picture.Surfaces.SelectMany(s => s.Values).ToList();
                if (values.Count != room.ReceiverCount || values.Count(v => v.IsMin) != 1 ||
                    values.Count(v => v.IsMax) != (room.ReceiverCount > 1 ? 1 : 0)) bad++;
            }
            ctx.Assert("report: value charts list every point of their room, with one min and one max", bad == 0, $"{bad} chart(s) wrong");

            // A room is not lost between the pages and the table of small rooms: each is in one of them, once
            TableBlock small = area.TableRooms.Count == 0 ? null : doc.Blocks.OfType<TableBlock>().Single(t => t.Columns.Any(c => c.Header == new ReportText(lang).CeilingShort));
            var places = doc.Blocks.OfType<HeadingBlock>().Where(h => h.Level == 3).Select(h => h.Text).Concat(small?.Rows.Select(r => r.Cells[0]) ?? new string[0]).ToList();
            var lost = area.Rooms.Select(r => PlanFigureBuilder.RoomDisplayName(r.Name, new ReportText(lang))).GroupBy(n => n).Where(g => places.Count(p => p == g.Key) != g.Count()).Select(g => g.Key).ToList();
            ctx.Assert("report: every room has its own pages or a row in the table of small rooms", lost.Count == 0, string.Join(", ", lost));
            if (small != null)
            {
                // The table must give the same verdict, and mark the requirements that are missed
                bool same = true;
                foreach (var (row, i) in area.TableRooms.OrderBy(i => i).Select((room, k) => (small.Rows[k], room)))
                    same &= row.Status.Take(row.Cells.Length - 1).Count(s => s == CellStatus.Fail) == area.Assessments[i].Results.Count(r => !r.Passed)
                            && row.Cells.Last() == CriteriaEvaluator.OutcomeText(area.Assessments[i].Outcome, new ReportText(lang));
                ctx.Assert("report: the table of small rooms marks every missed requirement", same, $"{area.TableRooms.Count} rooms");
            }

            // Speaker contributions add up to the job's level (the model is additive in energy over speakers)
            foreach (var rc in area.Contributions.Values)
            {
                if (double.IsNaN(rc.SumDbA)) continue;
                string name = area.Rooms.First(r => r.RoomIndex == rc.RoomIndex).Name;
                ctx.Assert($"report: speaker contributions in '{name}' sum to the level there", Math.Abs(rc.SumDbA - rc.TotalDbA) <= 0.5,
                    $"sum {rc.SumDbA:0.00} dBA, job {rc.TotalDbA:0.00} dBA", CheckSeverity.Warn);
            }

            // Paint: every heading gets a page; the PDF is a PDF; pages as PNG to look at
            string pdf = Path.Combine(dir, "report.pdf");
            int pages = PdfReportWriter.Write(doc, pdf);
            using (var painter = new SkiaReportPainter(doc))
            {
                var headings = doc.Blocks.OfType<HeadingBlock>().ToList();
                ctx.Assert("report: every heading is placed on a page", headings.All(h => painter.AnchorPages.ContainsKey(h.Anchor)),
                    $"{headings.Count(h => !painter.AnchorPages.ContainsKey(h.Anchor))} missing");
                var order = headings.Select(h => painter.AnchorPages[h.Anchor]).ToList();
                ctx.Assert("report: headings appear in order", order.Zip(order.Skip(1), (a, b) => a <= b).All(x => x), string.Join(",", order));
                List<string> split = doc.Blocks.OfType<TableBlock>().SelectMany(painter.SplitWords).Distinct().ToList();
                ctx.Assert("report: no table splits a word", split.Count == 0, string.Join(", ", split.Take(5)));
                List<string> alone = HeadingsAlone(doc, painter);
                ctx.Assert("report: no heading stays alone at the foot of a page", alone.Count == 0, string.Join(", ", alone));
                for (int i = 0; i < painter.PageCount; i++)
                {
                    string png = Path.Combine(dir, $"report_p{i + 1:00}.png");
                    PdfReportWriter.SavePagePng(painter, i, 110, png);
                    images.Add(Path.GetRelativePath(outDir, png));
                }
            }
            byte[] head = File.ReadAllBytes(pdf).Take(5).ToArray();
            ctx.Assert("report: PDF written", pages >= 3 && System.Text.Encoding.ASCII.GetString(head) == "%PDF-", $"{pages} pages");

            string text = PdfText(pdf);
            if (text != null)
            {
                var missing = area.Rooms.Select(r => PlanFigureBuilder.RoomDisplayName(r.Name, new ReportText(lang))).Where(n => !text.Contains(n)).ToList();
                ctx.Assert("report: PDF text holds every room name (text is selectable)", missing.Count == 0, string.Join(", ", missing));
            }
        }

        /// <summary>Headings whose content begins on a later page than they do.</summary>
        static List<string> HeadingsAlone(ReportDocument doc, SkiaReportPainter painter)
        {
            var alone = new List<string>();
            for (int i = 0; i < doc.Blocks.Count; i++)
            {
                if (!(doc.Blocks[i] is HeadingBlock h)) continue;
                int next = i + 1;
                while (next < doc.Blocks.Count && painter.BlockPages[next] < 0 && !(doc.Blocks[next] is PageBreakBlock)) next++;
                if (next == doc.Blocks.Count || doc.Blocks[next] is PageBreakBlock || (doc.Blocks[next] as HeadingBlock)?.PageBreakBefore == true) continue;
                if (painter.BlockPages[next] != painter.BlockPages[i]) alone.Add($"'{h.Text}' on page {painter.BlockPages[i] + 1}");
            }
            return alone;
        }

        /// <summary>
        /// The headings of the scenario's report, and some before rows that take several lines, moved down the page in
        /// steps of about a point: wherever a heading falls, what it is about has to begin on the same page.
        /// </summary>
        public static void HeadingsKeepTheirContent(ScenarioRun run, CheckContext ctx)
        {
            List<ReportBlock> blocks = ReportBuilder.Build(Request(new[] { Area(run) }, ReportLanguage.English)).Document.Blocks;
            var tails = new List<List<ReportBlock>>();
            for (int i = 0; i < blocks.Count; i++)
                if (blocks[i] is HeadingBlock h && !h.PageBreakBefore)
                {
                    int n = 1;
                    while (i + n < blocks.Count - 1 && blocks[i + n] is HeadingBlock) n++;
                    tails.Add(blocks.GetRange(i, Math.Min(n + 1, blocks.Count - i)));
                }

            string wrapped = string.Join(" ", Enumerable.Repeat("a value that takes several lines", 6));
            var table = new TableBlock { Caption = "Caption", Columns = { new TableColumn("Name", 1), new TableColumn("Value", 1) } };
            table.AddRow("Row", wrapped);
            var pairs = new KeyValueBlock { Items = { new KeyValuePair<string, string>("Name", wrapped), new KeyValuePair<string, string>("Name", "Value") } };
            foreach (ReportBlock block in new ReportBlock[] { table, pairs })
            {
                tails.Add(new List<ReportBlock> { new HeadingBlock { Level = 3, Text = "Minor", Anchor = "a" }, block });
                tails.Add(new List<ReportBlock>
                {
                    new HeadingBlock { Level = 2, Text = "Section", Anchor = "a" }, new HeadingBlock { Level = 3, Text = "Minor", Anchor = "b" },
                    new ParagraphBlock(), block
                });
            }

            var alone = new List<string>();
            foreach (List<ReportBlock> tail in tails)
                for (int lines = 2; lines <= 54; lines++)
                    for (int notes = 0; notes < 10; notes++)
                    {
                        // A line of a note is 1.4 pt lower than one of body text
                        var doc = new ReportDocument { Blocks = { new PageBreakBlock() } };
                        doc.Blocks.Add(new ParagraphBlock { Text = "x" + string.Concat(Enumerable.Repeat("\nx", lines - 1)) });
                        if (notes > 0) doc.Blocks.Add(new ParagraphBlock { Text = "x" + string.Concat(Enumerable.Repeat("\nx", notes - 1)), Style = ParagraphStyle.Note });
                        doc.Blocks.AddRange(tail);
                        using (var painter = new SkiaReportPainter(doc))
                            if (HeadingsAlone(doc, painter).Count > 0) alone.Add($"'{((HeadingBlock)tail[0]).Text}' before a {tail.Last().GetType().Name}");
                    }
            ctx.Assert("report: a heading stays with its content wherever it falls on the page", tails.Count > 4 && alone.Count == 0,
                $"{tails.Count} headings; " + string.Join(", ", alone.GroupBy(a => a).Select(g => $"{g.Key}: {g.Count()} places")));
        }

        /// <summary>The PDF's text by pdftotext, or null when the tool is not installed.</summary>
        static string PdfText(string pdf)
        {
            try
            {
                var psi = new ProcessStartInfo("pdftotext", $"-layout \"{pdf}\" -") { RedirectStandardOutput = true, UseShellExecute = false };
                using (var p = Process.Start(psi))
                {
                    string s = p.StandardOutput.ReadToEnd();
                    p.WaitForExit(20000);
                    return p.ExitCode == 0 ? s : null;
                }
            }
            catch { return null; }
        }
    }
}

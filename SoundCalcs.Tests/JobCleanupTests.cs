using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using SoundCalcs.Domain;
using SoundCalcs.IO;
using Xunit;

namespace SoundCalcs.Tests
{
    [Collection("Project files")]
    public class JobCleanupTests : IDisposable
    {
        const string OfficeKey = @"C:\Jobs\Office ""A"".rvt";
        static readonly DateTime Now = new DateTime(2026, 12, 24, 12, 0, 0, DateTimeKind.Utc);

        readonly string _dir = Path.Combine(Path.GetTempPath(), "sc_jobs_" + Guid.NewGuid().ToString("N"));
        readonly string _jobsBefore = JobSerializer.Folder;

        public JobCleanupTests()
        {
            ProjectStore.Folder = Path.Combine(_dir, "projects");
            JobSerializer.Folder = Path.Combine(_dir, "jobs");
            Directory.CreateDirectory(JobSerializer.Folder);
        }

        public void Dispose()
        {
            JobSerializer.Folder = _jobsBefore;
            try { Directory.Delete(_dir, true); } catch { }
        }

        /// <summary>A run <paramref name="daysAgo"/> days ago; returns its id.</summary>
        static string Run(double daysAgo, AnalysisArea area, string projectKey = OfficeKey, bool canceled = false)
        {
            DateTime at = Now.AddDays(-daysAgo);
            string id = $"job_{at:yyyyMMdd_HHmmss_fff}";
            JobSerializer.SaveInput(new AcousticJobInput { JobId = id, ProjectKey = projectKey, AreaId = area?.Id ?? "", AreaName = area?.Name ?? "" });
            File.SetLastWriteTimeUtc(JobSerializer.GetInputPath(id), at);
            if (canceled) return id;
            JobSerializer.SaveOutput(new AcousticJobOutput
            {
                JobId = id, ProjectKey = projectKey, AreaId = area?.Id ?? "", Results = new List<ReceiverResult> { new ReceiverResult() }
            });
            File.SetLastWriteTimeUtc(JobSerializer.GetOutputPath(id), at);
            return id;
        }

        static SoundCalcsProject Project(string key, params AnalysisArea[] areas) =>
            new SoundCalcsProject { ProjectKey = key, Areas = areas.ToList(), ModelJobIds = new List<string>() };

        static List<string> Left() => Directory.GetFiles(JobSerializer.Folder).Select(Path.GetFileName)
            .Select(f => f.Substring(0, f.LastIndexOf('_'))).Distinct().OrderBy(f => f, StringComparer.Ordinal).ToList();

        static void AssertLeft(params string[] ids) => Assert.Equal(ids.OrderBy(i => i, StringComparer.Ordinal), Left());

        [Fact]
        public void DeletesOldRunsThatALaterRunReplaced()
        {
            var area = new AnalysisArea();
            string first = Run(90, area), canceled = Run(80, area, canceled: true), recent = Run(29, area), last = Run(1, area);
            area.LastJobId = last;
            ProjectStore.Save(Project(OfficeKey, area));

            Assert.Equal(2, JobCleanup.Run(Now));
            AssertLeft(recent, last);
            Assert.False(File.Exists(JobSerializer.GetInputPath(first)) || File.Exists(JobSerializer.GetInputPath(canceled)));
        }

        [Fact]
        public void KeepsTheResultsAnyProjectUses_HoweverOld()
        {
            var a = new AnalysisArea();
            var b = new AnalysisArea();
            string aUsed = Run(400, a), aNewer = Run(300, a), aNewest = Run(200, a), bUsed = Run(500, b, @"C:\Jobs\Other.rvt");
            a.LastJobId = aUsed;
            b.LastJobId = bUsed;
            ProjectStore.Save(Project(OfficeKey, a));
            ProjectStore.Save(Project(@"C:\Jobs\Other.rvt", b));

            // An older run can be the area's results (areas loaded from the model); Import latest results takes the newest
            Assert.Equal(1, JobCleanup.Run(Now));
            AssertLeft(aUsed, aNewest, bUsed);
        }

        [Fact]
        public void KeepsTheResultsOfTheAreasStoredInTheModel()
        {
            var area = new AnalysisArea();
            string stored = Run(100, area), replaced = Run(90, area), last = Run(50, area);
            area.LastJobId = stored;
            SoundCalcsProject p = Project(OfficeKey, area);
            string inModel = ProjectStore.Serialize(p);   // Store in model
            area.LastJobId = last;

            // Until the model has been looked at, nothing of this project is deleted
            p.ModelJobIds = null;
            ProjectStore.Save(p);
            Assert.Equal(0, JobCleanup.Run(Now));

            Assert.True(p.RememberModelJobs(JobCleanup.JobIdsIn(inModel)));
            Assert.False(p.RememberModelJobs(JobCleanup.JobIdsIn(inModel)));
            ProjectStore.Save(p);
            Assert.Equal(1, JobCleanup.Run(Now));
            AssertLeft(stored, last);

            // Storing again keeps the earlier copy's results as well: an older version of the file still has it
            p.RememberModelJobs(new[] { last });
            Assert.Equal(new[] { stored, last }, ProjectStore.Deserialize(ProjectStore.Serialize(p)).ModelJobIds);
        }

        [Fact]
        public void ADeletedAreasRunsGo_ButOnlyWhenTheirProjectIsKnown()
        {
            var gone = new AnalysisArea();
            var area = new AnalysisArea();
            Run(60, gone);
            string otherProject = Run(61, new AnalysisArea(), @"C:\Jobs\Unknown.rvt");
            string beforeAreas = Run(62, null, "");
            ProjectStore.Save(Project(OfficeKey.ToUpperInvariant(), area));   // paths compare without case

            Assert.Equal(1, JobCleanup.Run(Now));
            AssertLeft(otherProject, beforeAreas);
        }

        [Fact]
        public void KeepsRunsOfUnreadableProjects()
        {
            var area = new AnalysisArea();
            string old = Run(60, area), last = Run(40, area);
            area.LastJobId = last;
            ProjectStore.Save(Project(OfficeKey, area));

            // A damaged project file: nothing is deleted at all
            string damaged = Path.Combine(ProjectStore.Folder, "Damaged_0123456789.json");
            File.WriteAllText(damaged, "{ \"Areas\": [ { \"LastJobId\": ");
            Assert.Equal(0, JobCleanup.Run(Now));

            // Kept aside as .bad.json: the runs it mentions stay
            File.Delete(damaged);
            File.WriteAllText(damaged + ".bad.json", "{ \"Areas\": [ { \"LastJobId\": \"" + old + "\", ");
            Assert.Equal(0, JobCleanup.Run(Now));
            File.Delete(damaged + ".bad.json");
            Assert.Equal(1, JobCleanup.Run(Now));
        }

        [Fact]
        public void KeepsWhatTheOpenProjectUses_AndFilesThatAreNotRuns()
        {
            var area = new AnalysisArea();
            string old = Run(60, area);
            Run(50, area);
            ProjectStore.Save(Project(OfficeKey, area));
            string copy = Path.Combine(JobSerializer.Folder, "job_20260101_120000_000_input - copy.json");
            File.WriteAllText(copy, "{}");
            File.SetLastWriteTimeUtc(copy, Now.AddDays(-300));

            Assert.Equal(0, JobCleanup.Run(Now, new[] { old }));   // the other one is the area's newest result
            Assert.Equal(1, JobCleanup.Run(Now));
            Assert.True(File.Exists(copy));
        }

        [Fact]
        public void WithoutFolders_NothingHappens()
        {
            Directory.Delete(JobSerializer.Folder, true);
            Assert.Equal(0, JobCleanup.Run(Now));
        }

        [Fact]
        public void LinksReadAgain_KeepTheirChosenIfcFile()
        {
            LinkSelection Link(int id, string ifc = "") => new LinkSelection { LinkInstanceId = id, LinkName = "L" + id, IfcFileOverride = ifc };
            var fresh = new List<LinkSelection> { Link(1), Link(2), Link(3) };
            LinkSelection.KeepIfcFiles(fresh, new[] { Link(1, "a.ifc"), Link(2, "old.ifc") }, Link(2, "b.ifc"));
            Assert.Equal(new[] { "a.ifc", "b.ifc", "" }, fresh.Select(l => l.IfcFileOverride));
            Assert.True(fresh[1].SameAs(Link(2, "b.ifc")));
            Assert.False(fresh[1].SameAs(Link(2)));
        }
    }
}

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using Newtonsoft.Json;
using SoundCalcs.Domain;

namespace SoundCalcs.IO
{
    /// <summary>
    /// Deletes the files of old runs that nothing uses any more. Every run writes its input and output (several MB on a
    /// large floor), and only an area's last run is shown afterwards.
    ///
    /// A run is deleted only when all of this holds; when in doubt it stays:
    ///   1. its files are older than <see cref="KeepDays"/> days;
    ///   2. no project file mentions it: not as an area's results, and not as one of the results the areas stored in a
    ///      Revit model use (<see cref="SoundCalcsProject.ModelJobIds"/>);
    ///   3. it is not the newest result of an area that still exists (Import latest results would load it);
    ///   4. the project it was run in is known, and the areas stored in that project's model have been looked at.
    /// </summary>
    public static class JobCleanup
    {
        /// <summary>Runs younger than this always stay.</summary>
        public const int KeepDays = 30;

        private static readonly Regex JobId = new Regex(@"job_\d{8}_\d{6}_\d{3}", RegexOptions.Compiled);
        private static readonly Regex JobFile = new Regex(@"^(job_\d{8}_\d{6}_\d{3})_(input|output)\.json$", RegexOptions.Compiled);

        /// <summary>The ids of the runs mentioned in <paramref name="json"/> (a project, or the areas stored in a model).</summary>
        public static HashSet<string> JobIdsIn(string json) =>
            new HashSet<string>(JobId.Matches(json ?? "").Cast<Match>().Select(m => m.Value));

        /// <summary>
        /// Deletes the runs nothing uses and returns how many. Reads the project files and the start of the old job
        /// files, so call it off the UI thread. Deletes nothing when any project file cannot be read.
        /// <paramref name="alsoKeep"/> are runs the open project uses, in case it could not be saved.
        /// </summary>
        public static int Run(DateTime nowUtc, IEnumerable<string> alsoKeep = null)
        {
            try
            {
                List<JobFiles> unused = FindUnused(nowUtc, alsoKeep);
                long bytes = 0;
                int deleted = 0;
                foreach (JobFiles run in unused)
                {
                    try
                    {
                        long size = run.Files.Sum(f => f.Length);
                        foreach (FileInfo f in run.Files) f.Delete();
                        bytes += size;
                        deleted++;
                    }
                    catch (Exception ex)
                    {
                        FileLogger.Log($"Old run {run.Id} could not be deleted: {ex.Message}");
                    }
                }
                if (deleted > 0)
                    FileLogger.Log($"Deleted {deleted} run(s) older than {KeepDays} days that no area uses ({bytes / 1048576.0:F1} MB).");
                return deleted;
            }
            catch (Exception ex)
            {
                FileLogger.Log($"Old runs were not cleaned up: {ex.Message}");
                return 0;
            }
        }

        private class JobFiles
        {
            public string Id;
            public List<FileInfo> Files;
            public string ProjectKey = "", AreaId = "";
        }

        private static List<JobFiles> FindUnused(DateTime nowUtc, IEnumerable<string> alsoKeep)
        {
            if (!Directory.Exists(JobSerializer.Folder)) return new List<JobFiles>();
            DateTime limit = nowUtc.AddDays(-KeepDays);
            List<JobFiles> runs = new DirectoryInfo(JobSerializer.Folder).GetFiles("job_*.json")
                .Select(f => new { File = f, Match = JobFile.Match(f.Name) })
                .Where(x => x.Match.Success)
                .GroupBy(x => x.Match.Groups[1].Value)
                .Select(g => new JobFiles { Id = g.Key, Files = g.Select(x => x.File).ToList() })
                .ToList();
            if (!runs.Any(r => IsOld(r, limit))) return new List<JobFiles>();

            // Every file of the folder counts, also unreadable projects kept as .bad.json; one that cannot be read at
            // all throws, and then nothing is deleted
            var used = new HashSet<string>(alsoKeep ?? Enumerable.Empty<string>());
            var projects = new List<SoundCalcsProject>();
            if (Directory.Exists(ProjectStore.Folder))
                foreach (string path in Directory.GetFiles(ProjectStore.Folder))
                {
                    string json = ReadShared(path);
                    used.UnionWith(JobIdsIn(json));
                    if (!path.EndsWith(".json", StringComparison.OrdinalIgnoreCase) || path.EndsWith(".bad.json", StringComparison.OrdinalIgnoreCase)) continue;
                    SoundCalcsProject p = ProjectStore.Deserialize(json);
                    if (p != null) projects.Add(p);
                }

            List<JobFiles> old = runs.Where(r => IsOld(r, limit) && !used.Contains(r.Id)).ToList();
            var unused = new List<JobFiles>();
            foreach (JobFiles r in old)
            {
                ReadOrigin(r);
                List<SoundCalcsProject> owners = projects.Where(p => Owns(p, r)).ToList();
                if (owners.Count == 0 || owners.Any(p => p.ModelJobIds == null)) continue;
                unused.Add(r);
            }

            // The newest result of each area stays
            foreach (string areaId in unused.Select(r => r.AreaId).Where(id => id.Length > 0).Distinct().ToList())
            {
                if (!projects.Any(p => p.Areas != null && p.Areas.Any(a => a?.Id == areaId))) continue;   // deleted area
                AcousticJobOutput latest = JobSerializer.LoadLatestOutputForArea(areaId);
                if (latest != null) unused.RemoveAll(r => r.Id == latest.JobId);
            }
            return unused;
        }

        private static bool IsOld(JobFiles run, DateTime limitUtc) => run.Files.All(f => f.LastWriteTimeUtc < limitUtc);

        /// <summary>Whether the run was made in this project: for one of its areas, or for one deleted since.</summary>
        private static bool Owns(SoundCalcsProject p, JobFiles run) =>
            (run.AreaId.Length > 0 && p.Areas != null && p.Areas.Any(a => a?.Id == run.AreaId)) ||
            (run.ProjectKey.Length > 0 && string.Equals(p.ProjectKey, run.ProjectKey, StringComparison.OrdinalIgnoreCase));

        /// <summary>The project and area a run was made for, from the start of its file; empty when not recorded.</summary>
        private static void ReadOrigin(JobFiles run)
        {
            foreach (FileInfo f in run.Files)
            {
                char[] head = new char[4096];
                int n;
                using (var r = new StreamReader(Open(f.FullName))) n = r.ReadBlock(head, 0, head.Length);
                string text = new string(head, 0, n);
                if (run.ProjectKey.Length == 0) run.ProjectKey = StringValue(text, "ProjectKey");
                if (run.AreaId.Length == 0) run.AreaId = StringValue(text, "AreaId");
            }
        }

        private static string StringValue(string json, string name)
        {
            Match m = Regex.Match(json, "\"" + name + "\":\\s*(\"(?:[^\"\\\\]|\\\\.)*\")");
            return m.Success ? JsonConvert.DeserializeObject<string>(m.Groups[1].Value) ?? "" : "";
        }

        // Shared for writing and replacing: another Revit, or this one's autosave, may save a project meanwhile
        private static FileStream Open(string path) =>
            new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);

        private static string ReadShared(string path)
        {
            using (var r = new StreamReader(Open(path))) return r.ReadToEnd();
        }
    }
}

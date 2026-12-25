using System;
using System.Collections.Generic;
using System.Linq;

namespace SoundCalcs.Domain
{
    public enum PreflightSeverity { Ok, Warning, Blocker }

    /// <summary>One line of the Run page checklist.</summary>
    public class PreflightItem
    {
        public PreflightSeverity Severity { get; set; }
        public string Title { get; set; }
        public string Detail { get; set; }

        /// <summary>Page that fixes it ("Model", "Speakers", "Room"), or null when it is fixed where it is shown.</summary>
        public string FixPage { get; set; }

        /// <summary>The step it says something about ("Model", "Speakers", "Room"), whether or not there is something to fix.</summary>
        public string Step { get; set; }

        /// <summary>The step has not been started: nothing is wrong, there is only nothing yet.</summary>
        public bool IsMissing { get; set; }

        /// <summary>The speaker type to choose a speaker for, when that is what fixes it.</summary>
        public string SpeakerTypeKey { get; set; }

        /// <summary>Reading the ceiling heights from the model is what fixes it; it can be done from where it is shown.</summary>
        public bool ReadsCeilings { get; set; }

        /// <summary>Why it matters, for those who want to know; null when the text says it all.</summary>
        public string Why { get; set; }

        /// <summary>What the button that fixes it says; null without one.</summary>
        public string FixLabel => FixPage == null ? null : SpeakerTypeKey != null ? "Choose speaker" : ReadsCeilings ? "Read from model" : $"Go to {FixPage}";

        public bool IsOk => Severity == PreflightSeverity.Ok;
        public bool IsWarning => Severity == PreflightSeverity.Warning;
        public bool IsBlocker => Severity == PreflightSeverity.Blocker;
    }

    public enum StepState { ToDo, Done, Warning, Error }

    /// <summary>How far one step of the set-up is, for its mark in the sidebar.</summary>
    public class StepStatus
    {
        public StepState State { get; set; }

        /// <summary>What is open, in a few words; empty when nothing is.</summary>
        public string Tip { get; set; } = "";

        /// <summary>Whether the next step is what to do now. A speaker still to be chosen comes first.</summary>
        public bool IsReady { get; set; }

        public bool IsToDo => State == StepState.ToDo;
        public bool IsDone => State == StepState.Done;
        public bool IsWarning => State == StepState.Warning;
        public bool IsError => State == StepState.Error;
    }

    /// <summary>What the checklist looks at. Project keys identify a Revit document (its path, else its title).</summary>
    public class PreflightInput
    {
        public List<RoomPolygon> Boundary { get; set; } = new List<RoomPolygon>();
        public int WallLineStyleCount { get; set; }

        /// <summary>How many of the wall types are only a guess (<see cref="WallLineGroup.NeedsCheck"/>).</summary>
        public int GuessedWallTypeCount { get; set; }

        /// <summary>The room the run is limited to, or null for the whole boundary.</summary>
        public RoomSelection CalculationRoom { get; set; }

        /// <summary>The rooms the run splits the boundary into, with their ceiling heights worked out.</summary>
        public List<RoomPolygon> Rooms { get; set; } = new List<RoomPolygon>();

        /// <summary>The ceiling heights were read from the model in this session: those still missing are not in it.</summary>
        public bool CeilingsWereRead { get; set; }

        /// <summary>All picked speakers.</summary>
        public List<SpeakerInstance> Speakers { get; set; } = new List<SpeakerInstance>();

        /// <summary>The speakers the run will use (after the A/B line filter).</summary>
        public List<SpeakerInstance> IncludedSpeakers { get; set; } = new List<SpeakerInstance>();

        /// <summary>The settings of the speaker types the run will use.</summary>
        public List<SpeakerProfileMapping> SpeakerTypes { get; set; } = new List<SpeakerProfileMapping>();

        /// <summary>"A line" / "B line" when a line filter is on, else null.</summary>
        public string LineFilterName { get; set; }

        public string ProjectKey { get; set; }
        public string LayoutProjectKey { get; set; }
        public string LayoutProjectName { get; set; }
        public string SpeakersProjectKey { get; set; }
        public string SpeakersProjectName { get; set; }

        /// <summary>Settings fields that currently hold a value out of range.</summary>
        public int InvalidFieldCount { get; set; }
    }

    /// <summary>
    /// Checks a run's inputs before it starts, so a wrong setup is reported instead of computed:
    /// missing boundary or speakers (blockers), and speakers that do not belong to the boundary –
    /// outside it, on another level, or picked in another project (warnings).
    /// </summary>
    public static class RunPreflight
    {
        /// <summary>A speaker's level may differ from the boundary floor by this much before it is reported.</summary>
        public const double LevelToleranceM = 0.5;

        /// <summary>Speakers this close to the boundary outline count as inside (wall-mounted speakers sit on it).</summary>
        public const double EdgeToleranceM = 0.5;

        /// <summary>Whether <paramref name="room"/> and the boundary share some floor (a vertex of one inside the other).</summary>
        private static bool Overlaps(List<RoomPolygon> boundary, RoomPolygon room)
        {
            foreach (RoomPolygon b in boundary.Where(r => r.Vertices.Count >= 3))
            {
                if (room.Vertices.Any(v => b.ContainsPoint(v)) || b.Vertices.Any(v => room.ContainsPoint(v))) return true;
                Vec2 c = new Vec2(room.Vertices.Average(v => v.X), room.Vertices.Average(v => v.Y));
                if (b.ContainsPoint(c)) return true;
            }
            return false;
        }

        public static List<PreflightItem> Check(PreflightInput input)
        {
            var items = new List<PreflightItem>();
            bool hasBoundary = input.Boundary != null && input.Boundary.Any(r => r.Vertices.Count >= 3);

            // ── Boundary ──
            if (!hasBoundary)
            {
                items.Add(Blocker("No walls yet", "Open the floor's plan view in Revit and detect its walls.", "Model", missing: true));
            }
            else
            {
                double area = input.Boundary.Sum(r => r.Area);
                if (input.WallLineStyleCount == 0)
                    items.Add(Warning("No walls",
                        $"The {area:F0} m² count as one open room. Detect the walls to divide it.", "Model"));
                else
                    items.Add(Ok("Floor and walls",
                        $"{area:F0} m², " + (input.Rooms?.Count > 0 ? $"{input.Rooms.Count} room{Plural(input.Rooms.Count)}, " : "") +
                        $"{input.WallLineStyleCount} wall type{Plural(input.WallLineStyleCount)}" +
                        (input.GuessedWallTypeCount > 0 ? $" ({input.GuessedWallTypeCount} guessed)" : ""), "Model"));

                if (Differs(input.LayoutProjectKey, input.ProjectKey))
                    items.Add(Warning("The walls are from another project",
                        $"They were read in {Name(input.LayoutProjectName)}. Detect them again here.", "Model"));

                RoomSelection room = input.CalculationRoom;
                if (room != null)
                {
                    if (!room.IsValid)
                        items.Add(Blocker("Selected room has no outline",
                            "Pick the room again, or calculate the whole floor.", "Model"));
                    else if (!Overlaps(input.Boundary, room.Polygon))
                        items.Add(Blocker("Selected room is outside the walls",
                            $"{room.Name} is not on this floor. Pick the room again, or calculate the whole floor.",
                            "Model"));
                    else
                        items.Add(Ok("Only one room", $"{room.Summary}. The rest of the layout still counts.", "Model"));
                }
            }

            // ── Speakers ──
            int total = input.Speakers?.Count ?? 0;
            var included = input.IncludedSpeakers ?? new List<SpeakerInstance>();
            if (total == 0)
            {
                items.Add(Blocker("No speakers", "Add the speakers of the model, or let SoundCalcs suggest where they could be.", "Speakers", missing: true));
            }
            else if (included.Count == 0)
            {
                items.Add(Blocker($"No speakers on the {input.LineFilterName ?? "selected line"}",
                    "Choose All under 'Only one speaker line' on the Run page, or check the A/B line parameter on the Speakers page and press Refresh there.", "Speakers"));
            }
            else
            {
                string detail = input.LineFilterName != null
                    ? $"{included.Count} of {total} ({input.LineFilterName})"
                    : $"{included.Count} speaker{Plural(included.Count)}";
                var withoutData = (input.SpeakerTypes ?? new List<SpeakerProfileMapping>()).Where(m => !m.HasData).ToList();
                if (withoutData.Count == 0) items.Add(Ok("Speakers", detail, "Speakers"));
                else items.Add(WithoutData(withoutData, included));

                if (Differs(input.SpeakersProjectKey, input.ProjectKey))
                    items.Add(Warning("Speakers are from another project",
                        $"They were picked in {Name(input.SpeakersProjectName)}. Pick them again in this project.", "Speakers"));
            }

            if (included.Count > 0) CheckDirectivity(items, input.SpeakerTypes);

            // ── Do the speakers belong to the boundary? ──
            if (hasBoundary && included.Count > 0)
            {
                int outside = included.Count(s => !IsInsideOrNear(input.Boundary, s.Position));
                if (outside == included.Count)
                    items.Add(Warning("No speaker is inside the walls",
                        "The walls and the speakers may be of different floors. Detect the walls again in the speakers' plan.",
                        "Model"));
                else if (outside > 0)
                    items.Add(Warning($"{outside} of {included.Count} speakers are outside the walls",
                        "They are heard, but the levels are only calculated inside.", null, "Speakers"));

                double floor = input.Boundary[0].FloorElevationM;
                var otherLevel = included
                    .Where(s => !string.IsNullOrEmpty(s.LevelName) && Math.Abs(s.LevelElevationM - floor) > LevelToleranceM && !IsOnRaisedFloor(s, input.Rooms))
                    .ToList();
                if (otherLevel.Count > 0)
                {
                    var top = otherLevel.GroupBy(s => s.LevelName).OrderByDescending(g => g.Count()).First();
                    double delta = top.First().LevelElevationM - floor;
                    PreflightItem level = Warning(
                        $"{otherLevel.Count} speaker{Plural(otherLevel.Count)} on another level",
                        FormattableString.Invariant($"Level '{top.Key}' is {delta:+0.00;-0.00} m from the floor of the walls. Detect the walls in the speakers' plan."),
                        "Model");
                    level.Why = "The listeners stand on the floor of the walls, so the distances to these speakers would be wrong.";
                    items.Add(level);
                }

                int below = included.Count(s => s.Position.Z < floor - 0.1);
                if (below > 0)
                    items.Add(Warning($"{below} speaker{Plural(below)} below the floor",
                        "They are lower than the floor of the walls. Check which plan the walls were read in.", "Model"));
            }

            // ── Ceiling heights ──
            if (hasBoundary && input.Rooms != null)
            {
                var assumed = input.Rooms.Where(r => r.CeilingSource == CeilingHeightSource.Assumed).ToList();
                if (assumed.Count > 0)
                {
                    PreflightItem ceilings = Warning(input.Rooms.Count == 1 ? "Ceiling height missing"
                            : $"Ceiling height missing in {assumed.Count} of {input.Rooms.Count} rooms",
                        input.CeilingsWereRead ? "The model has none there, so 3 m is assumed. Type the height if you know it." : "3 m is assumed.", "Room");
                    ceilings.ReadsCeilings = !input.CeilingsWereRead;
                    ceilings.Why = "In a taller room speech is really less clear than calculated.";
                    items.Add(ceilings);
                }

                int above = included.Count(s => input.Rooms.Any(r => r.CeilingHeightM > 0.5 && r.ContainsSpeakerPosition(s.Position)
                    && s.Position.Z > r.FloorElevationM + r.CeilingHeightM + 0.3));
                if (above > 0)
                    items.Add(Warning($"{above} speaker{Plural(above)} above the ceiling",
                        "Check the height of their room.", "Room"));
            }

            if (input.InvalidFieldCount > 0)
                items.Add(Blocker("Some values are not valid",
                    $"{input.InvalidFieldCount} field{Plural(input.InvalidFieldCount)} on the Room page " +
                    $"need{(input.InvalidFieldCount == 1 ? "s" : "")} a value in range.", "Room"));

            return items;
        }

        /// <summary>Types nobody has chosen a speaker for: the calculation takes a general speaker, which must not pass unnoticed.</summary>
        static PreflightItem WithoutData(List<SpeakerProfileMapping> types, List<SpeakerInstance> included)
        {
            string names = string.Join(", ", types.Select(m =>
            {
                int count = included.Count(s => s.TypeKey == m.TypeKey);
                return TypeName(m.TypeKey) + (count > 0 ? $" ({count})" : "");
            }));
            bool one = types.Count == 1;
            PreflightItem item = Warning(one ? "1 speaker type has no data" : $"{types.Count} speaker types have no data",
                $"{names} {(one ? "is" : "are")} counted as {(one ? "a general speaker" : "general speakers")} of {types[0].OnAxisSplDb:F0} dB, so the results are only a guess.", "Speakers");
            item.SpeakerTypeKey = types[0].TypeKey ?? "";
            return item;
        }

        /// <summary>The type's own name out of "Family : Type".</summary>
        static string TypeName(string typeKey)
        {
            string key = typeKey ?? "";
            int colon = key.IndexOf(" : ", StringComparison.Ordinal);
            return colon < 0 ? key : key.Substring(colon + 3);
        }

        /// <summary>Types whose directivity is not what the user asked for: the run would use a generic cone.</summary>
        static void CheckDirectivity(List<PreflightItem> items, List<SpeakerProfileMapping> types)
        {
            var all = types ?? new List<SpeakerProfileMapping>();
            int gll = all.Count(m => m.ProfileSource == ProfileSourceType.GllFile);
            if (gll > 0)
                items.Add(Warning("GLL files are not read",
                    $"{gll} speaker type{Plural(gll)} would use a generic 140° cone. Choose another profile, or a directivity CSV file.", "Speakers"));

            foreach (SpeakerProfileMapping m in all.Where(m => m.ProfileSource == ProfileSourceType.SimpleConical && m.IsColumn && string.IsNullOrWhiteSpace(m.DirectivityFilePath)))
                items.Add(Warning("Column speaker aimed at the floor",
                    $"{m.TypeKey} has the ceiling profile: it points straight down, with the mean of its horizontal and vertical angles. " +
                    "Choose the wall-mounted profile for a standing column.", "Speakers"));

            foreach (SpeakerProfileMapping m in all)
            {
                if (string.IsNullOrWhiteSpace(m.DirectivityFilePath) || m.ProfileSource == ProfileSourceType.GllFile) continue;
                if (m.ProfileSource == ProfileSourceType.SimpleOmni)
                    items.Add(Warning("Directivity file is not used",
                        $"{m.TypeKey} is set to omnidirectional. Choose the ceiling or wall profile to use its CSV file.", "Speakers"));
                else if (!PolarTable.TryLoad(m.DirectivityFilePath, out _, out string error))
                    items.Add(Warning("Directivity file can't be read",
                        $"{m.TypeKey} would use the cone model instead. {error}", "Speakers"));
            }
        }

        public static bool CanRun(IEnumerable<PreflightItem> items) => !items.Any(i => i.IsBlocker);

        /// <summary>How far <paramref name="step"/> ("Model", "Speakers", "Room") is. The rooms come with the boundary.</summary>
        public static StepStatus StatusOf(IEnumerable<PreflightItem> items, string step)
        {
            List<PreflightItem> all = items.ToList(), own = all.Where(i => i.Step == step).ToList();
            PreflightItem missing = own.FirstOrDefault(i => i.IsMissing) ?? (step == "Room" ? all.FirstOrDefault(i => i.IsMissing && i.Step == "Model") : null);
            if (missing != null) return new StepStatus { State = StepState.ToDo, Tip = missing.Title };

            List<PreflightItem> open = own.Where(i => !i.IsOk).ToList();
            return new StepStatus
            {
                State = open.Any(i => i.IsBlocker) ? StepState.Error : open.Count > 0 ? StepState.Warning : StepState.Done,
                Tip = string.Join("\n", open.Select(i => i.Title)),
                IsReady = !open.Any(i => i.IsBlocker || i.SpeakerTypeKey != null)
            };
        }

        /// <summary>Why Run is disabled (the first blocker), or null when it can run.</summary>
        public static string BlockReason(IEnumerable<PreflightItem> items)
        {
            PreflightItem b = items.FirstOrDefault(i => i.IsBlocker);
            return b == null ? null : $"{b.Title}. {b.Detail}";
        }

        /// <summary>
        /// Whether the speaker stands in a room half a floor up (<see cref="RoomPolygon.RaisedM"/>) on that part's own level:
        /// its listeners stand there too.
        /// </summary>
        public static bool IsOnRaisedFloor(SpeakerInstance s, IEnumerable<RoomPolygon> rooms) => rooms != null &&
            rooms.Any(r => r.RaisedM > 0 && JobInputBuilder.IsOnFloorOf(s, r) && IsInsideOrNear(new[] { r }, s.Position));

        /// <summary>True when the point lies inside a boundary polygon or within <see cref="EdgeToleranceM"/> of its outline.</summary>
        public static bool IsInsideOrNear(IEnumerable<RoomPolygon> boundary, Vec3 position)
        {
            var p = new Vec2(position.X, position.Y);
            foreach (RoomPolygon room in boundary)
            {
                if (room.Vertices.Count < 3) continue;
                if (room.ContainsPoint(p) || DistanceToOutline(room.Vertices, p) <= EdgeToleranceM) return true;
            }
            return false;
        }

        static double DistanceToOutline(List<Vec2> vertices, Vec2 p)
        {
            double best = double.MaxValue;
            for (int i = 0; i < vertices.Count; i++)
            {
                Vec2 a = vertices[i];
                Vec2 b = vertices[(i + 1) % vertices.Count];
                double abx = b.X - a.X, aby = b.Y - a.Y;
                double len2 = abx * abx + aby * aby;
                double t = len2 < 1e-12 ? 0 : Math.Max(0, Math.Min(1, ((p.X - a.X) * abx + (p.Y - a.Y) * aby) / len2));
                double dx = a.X + t * abx - p.X, dy = a.Y + t * aby - p.Y;
                best = Math.Min(best, Math.Sqrt(dx * dx + dy * dy));
            }
            return best;
        }

        // Unknown origin (settings from before projects were recorded) is not reported.
        static bool Differs(string stored, string current)
            => !string.IsNullOrEmpty(stored) && !string.IsNullOrEmpty(current)
               && !string.Equals(stored, current, StringComparison.OrdinalIgnoreCase);

        static string Name(string projectName) => string.IsNullOrEmpty(projectName) ? "another project" : $"'{projectName}'";
        static string Plural(int n) => n == 1 ? "" : "s";

        static PreflightItem Ok(string title, string detail, string step)
            => new PreflightItem { Severity = PreflightSeverity.Ok, Title = title, Detail = detail, Step = step };
        static PreflightItem Warning(string title, string detail, string fixPage, string step = null)
            => new PreflightItem { Severity = PreflightSeverity.Warning, Title = title, Detail = detail, FixPage = fixPage, Step = step ?? fixPage };
        static PreflightItem Blocker(string title, string detail, string fixPage, bool missing = false)
            => new PreflightItem { Severity = PreflightSeverity.Blocker, Title = title, Detail = detail, FixPage = fixPage, Step = fixPage, IsMissing = missing };
    }
}

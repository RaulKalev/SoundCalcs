using System;
using System.Collections.Generic;
using System.Linq;
using Newtonsoft.Json.Linq;

namespace SoundCalcs.Domain
{
    /// <summary>
    /// Horizontal aim of a speaker: the family's facing in Revit plus the user's correction from the viewer.
    /// </summary>
    public static class SpeakerAim
    {
        /// <summary>Horizontal angle of <paramref name="direction"/> in degrees (0 = East, CCW), or null when it is vertical.</summary>
        public static double? HorizontalAngleDeg(Vec3 direction)
        {
            if (Math.Sqrt(direction.X * direction.X + direction.Y * direction.Y) < 1e-6) return null;
            return Math.Atan2(direction.Y, direction.X) * 180.0 / Math.PI;
        }

        /// <summary>Angle in (−180, 180].</summary>
        public static double Normalize(double deg)
        {
            deg %= 360.0;
            if (deg <= -180.0) deg += 360.0;
            else if (deg > 180.0) deg -= 360.0;
            return deg;
        }

        /// <summary><paramref name="facing"/> turned to <paramref name="aimDeg"/> in plan, keeping its vertical component.</summary>
        public static Vec3 WithHorizontalAim(Vec3 facing, double aimDeg)
        {
            double rad = aimDeg * Math.PI / 180.0;
            Vec3 f = facing.Normalized();
            double fz = f.Z;
            double hLen = Math.Sqrt(Math.Max(0.0, 1.0 - fz * fz));
            // A family facing straight up or down: aiming it means pointing it horizontally
            if (hLen < 1e-6) return new Vec3(Math.Cos(rad), Math.Sin(rad), 0);
            return new Vec3(Math.Cos(rad) * hLen, Math.Sin(rad) * hLen, fz);
        }

        /// <summary>The correction that aims a speaker whose family faces <paramref name="modelAimDeg"/> at <paramref name="aimDeg"/>.</summary>
        public static double OffsetFor(double aimDeg, double? modelAimDeg)
            => Normalize(aimDeg - (modelAimDeg ?? 0.0));

        /// <summary>Turns the speaker by its stored correction, if it has one.</summary>
        public static void ApplyOffset(SpeakerInstance speaker)
        {
            if (speaker.AimOffsetDeg is double offset)
                speaker.FacingDirection = WithHorizontalAim(speaker.FacingDirection,
                    Normalize((speaker.ModelAimDeg ?? 0.0) + offset));
        }
    }

    /// <summary>What a speaker refresh changed.</summary>
    public class SpeakerSyncResult
    {
        /// <summary>The new groups, one per type, ordered by type.</summary>
        public List<SpeakerTypeGroup> Groups { get; set; } = new List<SpeakerTypeGroup>();

        /// <summary>Speakers already in the list whose position, height or level changed.</summary>
        public int Moved { get; set; }

        /// <summary>Speakers already in the list whose family or type changed.</summary>
        public int Retyped { get; set; }

        /// <summary>Speakers added that were not in the list before.</summary>
        public int Added { get; set; }

        /// <summary>Speakers in the list that are no longer in the model.</summary>
        public List<int> MissingIds { get; set; } = new List<int>();

        /// <summary>Speakers that keep an aim correction made in the viewer.</summary>
        public int AimsKept { get; set; }

        /// <summary>Types whose settings changed because their family's data did.</summary>
        public int FamilyUpdates { get; set; }

        /// <summary>New types that got their data from the speaker library.</summary>
        public int FromLibrary { get; set; }
    }

    /// <summary>
    /// Brings the picked speakers and the traced walls up to date with the model without losing what the
    /// user set in SoundCalcs: speaker type settings, aim corrections, wall types and heights.
    /// </summary>
    public static class ModelSync
    {
        /// <summary>Distance below which a speaker counts as not moved (metres).</summary>
        public const double MoveToleranceM = 0.001;

        /// <summary>
        /// Rebuilds the speaker groups from <paramref name="fresh"/> (the speakers as read from the model now).
        /// Each type keeps the settings of its current group, else of <paramref name="savedMappings"/>; a type without
        /// (or with only default) settings starts from <paramref name="library"/> or its family's data. A speaker the model has no aim correction for keeps the one it had in the list, and so do the
        /// speakers in <paramref name="listAimWins"/> (aimed since the model was last written).
        /// <paramref name="wantedIds"/> are the speakers that should be there; those not in
        /// <paramref name="fresh"/> are reported missing. Suggested speakers stay as they are.
        /// </summary>
        public static SpeakerSyncResult MergeSpeakers(IEnumerable<SpeakerTypeGroup> current, IEnumerable<SpeakerInstance> fresh,
            IEnumerable<int> wantedIds, IEnumerable<SpeakerProfileMapping> savedMappings, ICollection<int> listAimWins = null,
            IEnumerable<SpeakerLibraryEntry> library = null)
        {
            var currentGroups = (current ?? Enumerable.Empty<SpeakerTypeGroup>()).ToList();
            var oldById = new Dictionary<int, SpeakerInstance>();
            foreach (var g in currentGroups)
                foreach (var inst in g.Instances)
                    oldById[inst.ElementId] = inst;

            var result = new SpeakerSyncResult();
            var seen = new HashSet<int>();
            var instances = new List<SpeakerInstance>();
            foreach (SpeakerInstance inst in fresh ?? Enumerable.Empty<SpeakerInstance>())
            {
                if (inst == null || !seen.Add(inst.ElementId)) continue;
                instances.Add(inst);

                if (!oldById.TryGetValue(inst.ElementId, out SpeakerInstance old))
                {
                    result.Added++;
                    if (inst.AimOffsetDeg != null) result.AimsKept++;
                    continue;
                }

                if (Vec3.Distance(inst.Position, old.Position) > MoveToleranceM || inst.LevelName != old.LevelName)
                    result.Moved++;
                if (inst.TypeKey != old.TypeKey)
                    result.Retyped++;

                // The model's stored correction wins, unless the list's is newer than the model's (an aim that
                // could not be stored yet: <paramref name="listAimWins"/>); a speaker without one keeps the list's.
                bool listWins = listAimWins != null && listAimWins.Contains(inst.ElementId);
                if (old.AimOffsetDeg != null && (inst.AimOffsetDeg == null || listWins))
                {
                    inst.AimOffsetDeg = old.AimOffsetDeg;
                    SpeakerAim.ApplyOffset(inst);
                }
                if (inst.AimOffsetDeg != null) result.AimsKept++;
            }

            foreach (int id in wantedIds ?? Enumerable.Empty<int>())
                if (!seen.Contains(id) && !result.MissingIds.Contains(id))
                    result.MissingIds.Add(id);

            var mappings = (savedMappings ?? Enumerable.Empty<SpeakerProfileMapping>()).ToList();
            result.Groups = GroupByType(instances, typeKey => null);
            foreach (SpeakerTypeGroup g in result.Groups)
            {
                SpeakerTypeGroup old = currentGroups.FirstOrDefault(c => c.TypeKey == g.TypeKey);
                SpeakerProfileMapping known = old?.Mapping ?? mappings.FirstOrDefault(m => m.TypeKey == g.TypeKey);
                if (known == null || known.IsDefault)
                {
                    SpeakerProfileMapping start = SpeakerFamilyData.StartMapping(g.TypeKey, g.FamilyData, library, out SpeakerLibraryEntry used);
                    start.TiltDownDeg = known?.TiltDownDeg ?? 0;
                    if (known?.TapPowerW != null && known.TapPowerW != old?.FamilyData?.PowerW)
                    {
                        start.TapPowerW = known.TapPowerW;   // entered by the user
                        start.UpdateLevel();
                    }
                    g.Mapping = start;
                    if (used != null) result.FromLibrary++;
                }
                else
                {
                    g.Mapping = SpeakerFamilyData.Follow(known, old?.FamilyData, g.FamilyData);
                    if (g.Mapping != known) result.FamilyUpdates++;
                }
            }

            // Suggested speakers are not in the model, so reading it again says nothing about them
            foreach (SpeakerTypeGroup old in currentGroups)
            {
                List<SpeakerInstance> suggested = old.Instances.Where(i => i.IsSuggested).ToList();
                if (suggested.Count == 0) continue;
                SpeakerTypeGroup g = result.Groups.FirstOrDefault(x => x.TypeKey == old.TypeKey);
                if (g == null)
                {
                    g = old.Clone();
                    g.Instances.Clear();
                    result.Groups.Add(g);
                }
                g.Instances.AddRange(suggested);
            }
            return result;
        }

        /// <summary>Largest difference of two numbers that count as the same in <see cref="SameSpeakers"/>.</summary>
        private const double SameNumber = 1e-5;

        /// <summary>
        /// Whether two speaker lists say the same: the same speakers with the same places, directions, types and lines, and the
        /// same family data and settings for each type. The order does not matter.
        /// </summary>
        public static bool SameSpeakers(IEnumerable<SpeakerTypeGroup> a, IEnumerable<SpeakerTypeGroup> b)
        {
            JToken Type(SpeakerTypeGroup g) => JToken.FromObject(new { g.FamilyData, g.Mapping });
            List<SpeakerTypeGroup> one = a.ToList(), two = b.ToList();
            ILookup<string, SpeakerTypeGroup> types = one.ToLookup(g => g.TypeKey ?? "");
            if (one.Count != two.Count || !two.All(g => types[g.TypeKey ?? ""].Any(t => Same(Type(t), Type(g))))) return false;

            ILookup<int, SpeakerInstance> speakers = one.SelectMany(g => g.Instances).ToLookup(s => s.ElementId);
            return one.Sum(g => g.Count) == two.Sum(g => g.Count) &&
                two.SelectMany(g => g.Instances).All(s => speakers[s.ElementId].Any(old => Same(JToken.FromObject(old), JToken.FromObject(s))));
        }

        private static bool Same(JToken a, JToken b)
        {
            bool IsNumber(JToken t) => t.Type == JTokenType.Float || t.Type == JTokenType.Integer;
            if (IsNumber(a) && IsNumber(b))
                return a.Value<double>().Equals(b.Value<double>()) || Math.Abs(a.Value<double>() - b.Value<double>()) < SameNumber;
            if (a is JObject x && b is JObject y)
                return x.Properties().Select(p => p.Name).Union(y.Properties().Select(p => p.Name))
                    .All(n => Same(x[n] ?? JValue.CreateNull(), y[n] ?? JValue.CreateNull()));
            if (a is JArray m && b is JArray k) return m.Count == k.Count && m.Zip(k, Same).All(same => same);
            return JToken.DeepEquals(a, b);
        }

        /// <summary>
        /// Takes the suggested speakers out of every room one of <paramref name="placed"/> (speakers just read from the
        /// model) stands in: the layout was built there. Returns how many were taken out.
        /// </summary>
        public static int DropSuggestedNear(List<SpeakerTypeGroup> groups, IEnumerable<SpeakerInstance> placed, List<RoomPolygon> rooms)
        {
            List<SpeakerInstance> real = placed.ToList();
            List<RoomPolygon> built = rooms.Where(r => real.Any(p => r.ContainsSpeakerPosition(p.Position))).ToList();
            int dropped = groups.Sum(g => g.Instances.RemoveAll(i => i.IsSuggested && built.Any(r => r.ContainsSpeakerPosition(i.Position))));
            groups.RemoveAll(g => g.Instances.Count == 0);
            return dropped;
        }

        /// <summary>Groups speakers by "Family : Type", ordered by type key.</summary>
        public static List<SpeakerTypeGroup> GroupByType(IEnumerable<SpeakerInstance> speakers,
            Func<string, SpeakerProfileMapping> mappingFor)
        {
            return speakers
                .GroupBy(s => s.TypeKey ?? "")
                .OrderBy(g => g.Key, StringComparer.Ordinal)
                .Select(g =>
                {
                    string[] parts = g.Key.Split(new[] { " : " }, StringSplitOptions.None);
                    SpeakerFamilyData family = SpeakerFamilyData.Combine(g.Select(s => s.FamilyData));
                    foreach (SpeakerInstance s in g) s.FamilyData = null;
                    return new SpeakerTypeGroup
                    {
                        FamilyData = family,
                        TypeKey = g.Key,
                        FamilyName = parts.Length > 0 ? parts[0] : g.Key,
                        TypeName = parts.Length > 1 ? parts[1] : "",
                        Instances = g.ToList(),
                        Mapping = mappingFor(g.Key) ?? new SpeakerProfileMapping { TypeKey = g.Key }
                    };
                })
                .ToList();
        }

        /// <summary>
        /// Gives each re-read wall group the wall type, insulation and height the user set for the group of the same
        /// line style (or wall type) name; guesses the user never changed are replaced by the new detection's.
        /// Returns how many groups kept their settings.
        /// </summary>
        public static int KeepWallSettings(IEnumerable<WallLineGroup> previous, IEnumerable<WallLineGroup> fresh)
        {
            var byName = new Dictionary<string, WallLineGroup>();
            foreach (var g in previous ?? Enumerable.Empty<WallLineGroup>())
                if (g?.LineStyleName != null && !byName.ContainsKey(g.LineStyleName))
                    byName[g.LineStyleName] = g;

            int kept = 0;
            foreach (var g in fresh ?? Enumerable.Empty<WallLineGroup>())
            {
                if (g?.LineStyleName == null || !byName.TryGetValue(g.LineStyleName, out WallLineGroup old)) continue;
                if (old.UserEdited == false) continue;   // the old values were only a guess: take the new one
                g.WallType = old.WallType ?? g.WallType;
                g.InsulationByBand = (double[])old.InsulationByBand?.Clone();
                g.HeightM = old.HeightM;
                g.TypeGuessed = old.NeedsCheck;   // a height set by the user says nothing about the type
                g.UserEdited = true;
                kept++;
            }
            return kept;
        }
    }
}

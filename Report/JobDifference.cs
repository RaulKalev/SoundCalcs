using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using SoundCalcs.Domain;

namespace SoundCalcs.Report
{
    /// <summary>A speaker that is in another place than in the other calculation.</summary>
    public class SpeakerMove
    {
        public Vec3 From { get; set; }
        public Vec3 To { get; set; }
    }

    /// <summary>
    /// What is different in the inputs of two calculations: the speakers, and anything else that also changes the
    /// results. In English, like the window. Revit-free.
    /// </summary>
    public class JobDifference
    {
        /// <summary>Speakers this close did not move, and this little turned they did not turn.</summary>
        const double SamePlaceM = 0.01, SameAimDeg = 1.0;
        static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

        public List<SpeakerMove> Moved { get; } = new List<SpeakerMove>();
        public List<Vec3> Added { get; } = new List<Vec3>();
        public List<Vec3> Removed { get; } = new List<Vec3>();
        public int Turned { get; private set; }

        /// <summary>Speakers whose level, coverage or frequency response is another.</summary>
        public int OtherData { get; private set; }

        /// <summary>Inputs besides the speakers that differ, as nouns: "walls", "background noise".</summary>
        public List<string> OtherInputs { get; } = new List<string>();

        public bool SpeakersDiffer => Moved.Count + Added.Count + Removed.Count + Turned + OtherData > 0;

        /// <summary>"2 speakers moved, 1 added, 1 removed".</summary>
        public string SpeakerText { get; private set; } = "";

        /// <summary>How <paramref name="now"/> differs from <paramref name="before"/>.</summary>
        public static JobDifference Between(AcousticJobInput before, AcousticJobInput now)
        {
            var d = new JobDifference();
            d.CompareSpeakers(before.Sources ?? new List<ComputeSource>(), now.Sources ?? new List<ComputeSource>());
            d.CompareInputs(before, now);
            return d;
        }

        void CompareSpeakers(List<ComputeSource> before, List<ComputeSource> now)
        {
            // The same Revit element, wherever it is now; else (copies, other elements) whatever stands in the same place
            var left = new List<ComputeSource>(before);
            var pairs = new List<(ComputeSource Before, ComputeSource Now)>();
            var rest = new List<ComputeSource>();
            foreach (ComputeSource s in now)
            {
                int k = s.ElementId == 0 ? -1 : left.FindIndex(x => x.ElementId == s.ElementId);
                if (k < 0) { rest.Add(s); continue; }
                pairs.Add((left[k], s));
                left.RemoveAt(k);
            }
            foreach (ComputeSource s in rest)
            {
                int k = left.FindIndex(x => Vec3.Distance(x.Position, s.Position) <= SamePlaceM);
                if (k < 0) { Added.Add(s.Position); continue; }
                pairs.Add((left[k], s));
                left.RemoveAt(k);
            }
            Removed.AddRange(left.Select(s => s.Position));

            foreach ((ComputeSource a, ComputeSource b) in pairs)
            {
                if (Vec3.Distance(a.Position, b.Position) > SamePlaceM) Moved.Add(new SpeakerMove { From = a.Position, To = b.Position });
                double cos = Vec3.Dot(a.FacingDirection.Normalized(), b.FacingDirection.Normalized());
                if (cos < Math.Cos(SameAimDeg * Math.PI / 180)) Turned++;
                if (DataOf(a.Profile) != DataOf(b.Profile)) OtherData++;
            }

            var parts = new List<string>();
            void Part(int n, string what)
            {
                if (n > 0) parts.Add(n.ToString(Inv) + (parts.Count > 0 ? "" : n == 1 ? " speaker" : " speakers") + " " + what);
            }
            Part(Moved.Count, "moved");
            Part(Added.Count, "added");
            Part(Removed.Count, "removed");
            Part(Turned, "turned");
            Part(OtherData, "with another level, coverage or response");
            SpeakerText = parts.Count == 0 ? "The speakers are the same in both" : string.Join(", ", parts);
        }

        /// <summary>What the calculation uses of a speaker type's data.</summary>
        static string DataOf(SpeakerProfileMapping m)
        {
            m = m ?? new SpeakerProfileMapping();
            string Bands(double[] v) => v == null || v.All(x => x == 0) ? "" : string.Join(";", v.Select(x => x.ToString("0.###", Inv)));
            return string.Join("|", m.ProfileSource, m.OnAxisSplDb.ToString("0.###", Inv), m.ConeHalfAngleDeg.ToString("0.###", Inv),
                m.OffAxisAttenuationDb.ToString("0.###", Inv), Bands(m.SpectrumShapeByBand), Bands(m.CoverageAngleByBandDeg),
                m.HasTwoPlanes ? Bands(m.VerticalAngleByBandDeg) : "", m.DirectivityFilePath ?? "");
        }

        void CompareInputs(AcousticJobInput a, AcousticJobInput b)
        {
            void Check(bool same, string what) { if (!same) OtherInputs.Add(what); }
            List<RoomPolygon> ra = a.Rooms ?? new List<RoomPolygon>(), rb = b.Rooms ?? new List<RoomPolygon>();
            bool sameWalls = SameWalls(a.Walls ?? new List<ComputeWall>(), b.Walls ?? new List<ComputeWall>());
            bool sameRooms = ra.Count == rb.Count && Enumerable.Range(0, ra.Count).All(i => SameOutline(ra[i], rb[i]));
            Check(sameWalls, "walls");
            // Other walls make other rooms, so the outline and the rooms' values only say something new without them
            if (sameWalls) Check(sameRooms, "boundary");

            EnvironmentSettings ea = a.Environment ?? new EnvironmentSettings(), eb = b.Environment ?? new EnvironmentSettings();
            Check(Same(ea.RT60ByBand, eb.RT60ByBand) && a.Settings?.AutoRt60PerRoom == b.Settings?.AutoRt60PerRoom
                && (!sameRooms || All(ra, rb, (x, y) => Same(x.RT60ByBand, y.RT60ByBand))), "reverberation time");
            Check(!sameRooms || All(ra, rb, (x, y) => Same(x.CeilingHeightM, y.CeilingHeightM)), "ceiling heights");
            Check(Same(ea.BackgroundNoiseByBand, eb.BackgroundNoiseByBand)
                && (!sameRooms || All(ra, rb, (x, y) => Same(x.BackgroundNoiseByBand, y.BackgroundNoiseByBand))), "background noise");
            double[] ca = OctaveBands.AbsorptionPresets[ea.CeilingSurface], cb = OctaveBands.AbsorptionPresets[eb.CeilingSurface];
            Check(ea.FloorSurface == eb.FloorSurface && (sameRooms && ra.Count > 0
                ? All(ra, rb, (x, y) => Same(x.CeilingAbsorption(ca), y.CeilingAbsorption(cb))) : ea.CeilingSurface == eb.CeilingSurface), "floor and ceiling finishes");
            Check(Same(ea.TemperatureC, eb.TemperatureC) && Same(ea.RelativeHumidityPct, eb.RelativeHumidityPct), "temperature and humidity");
            if (a.Settings != null && b.Settings != null)
                Check(Same(a.Settings.ReceiverHeightM, b.Settings.ReceiverHeightM), "listening height");
            Check(a.SpeakerLineFilter == b.SpeakerLineFilter, "speaker lines included");
        }

        static bool All(List<RoomPolygon> a, List<RoomPolygon> b, Func<RoomPolygon, RoomPolygon, bool> same) =>
            Enumerable.Range(0, a.Count).All(i => same(a[i], b[i]));

        static bool Same(double a, double b) => Math.Abs(a - b) < 1e-3;

        static bool Same(double[] a, double[] b) =>
            a == null || b == null ? a == b : a.Length == b.Length && Enumerable.Range(0, a.Length).All(i => Same(a[i], b[i]));

        static bool SamePoint(Vec2 a, Vec2 b) => Math.Abs(a.X - b.X) < 0.002 && Math.Abs(a.Y - b.Y) < 0.002;

        static bool SameOutline(RoomPolygon a, RoomPolygon b) =>
            a.Vertices.Count == b.Vertices.Count && Same(a.FloorElevationM, b.FloorElevationM)
            && Enumerable.Range(0, a.Vertices.Count).All(i => SamePoint(a.Vertices[i], b.Vertices[i]));

        static bool SameWalls(List<ComputeWall> a, List<ComputeWall> b)
        {
            if (a.Count != b.Count) return false;
            var left = new List<ComputeWall>(b);
            foreach (ComputeWall w in a)
            {
                int k = left.FindIndex(x => SameWall(w, x));   // the first one when nothing changed, so this stays quick
                if (k < 0) return false;
                left.RemoveAt(k);
            }
            return true;
        }

        static bool SameWall(ComputeWall a, ComputeWall b) =>
            ((SamePoint(a.Start, b.Start) && SamePoint(a.End, b.End)) || (SamePoint(a.Start, b.End) && SamePoint(a.End, b.Start)))
            && a.StcRating == b.StcRating && a.IsObstacle == b.IsObstacle && Same(a.HeightM, b.HeightM)
            && Same(a.HalfThicknessM, b.HalfThicknessM) && Same(a.InsulationByBand, b.InsulationByBand) && Same(a.AbsorptionByBand, b.AbsorptionByBand);
    }
}

using System.Collections.Generic;
using Newtonsoft.Json;
using SoundCalcs.Domain;
using SoundCalcs.IO;
using Xunit;

namespace SoundCalcs.Tests
{
    /// <summary>What decides whether the window follows the model and calculates by itself.</summary>
    public class AutomaticTests
    {
        static SpeakerInstance Speaker(int id, double x, string type = "Wall Spk : 10W") => new SpeakerInstance
        {
            ElementId = id, TypeKey = type, Position = new Vec3(x, 2, 2.7), FacingDirection = new Vec3(1, 0, 0),
            LevelName = "Level 1", ModelAimDeg = 0, AimOffsetDeg = 30, AbLine = "A",
            FamilyData = new SpeakerFamilyData { SensitivityDb = 90 }
        };

        static List<SpeakerTypeGroup> Groups(params SpeakerInstance[] speakers) =>
            ModelSync.GroupByType(speakers, k => new SpeakerProfileMapping { TypeKey = k, OnAxisSplDb = 91 });

        [Fact]
        public void StoppedRun_IsNotStartedAgainUntilTheInputsChange()
        {
            var runs = new AutomaticRuns();
            Assert.True(runs.MayStart("a", "1"));
            runs.Started("a", "1");
            Assert.False(runs.MayStart("a", "1"));
            Assert.True(runs.MayStart("a", "2"));
            Assert.True(runs.MayStart("b", "1"));
            runs.Clear();
            Assert.True(runs.MayStart("a", "1"));
        }

        [Fact]
        public void SupersededRun_MayStartAgainWithTheSameInputs()
        {
            var runs = new AutomaticRuns();
            runs.Started("a", "1");
            runs.Superseded("a");
            Assert.True(runs.MayStart("a", "1"));
        }

        [Fact]
        public void SameSpeakers_IgnoresOrderAndRounding()
        {
            SpeakerInstance rounded = Speaker(1, 1 + 1e-9);
            rounded.AimOffsetDeg = 30 + 1e-9;
            Assert.True(ModelSync.SameSpeakers(Groups(Speaker(1, 1), Speaker(2, 5, "B")), Groups(Speaker(2, 5, "B"), rounded)));
            Assert.True(ModelSync.SameSpeakers(Groups(), Groups()));
        }

        [Fact]
        public void SameSpeakers_SeesEveryChange()
        {
            List<SpeakerTypeGroup> before = Groups(Speaker(1, 1), Speaker(2, 5));
            void Differs(params SpeakerInstance[] now) => Assert.False(ModelSync.SameSpeakers(before, Groups(now)));

            Differs(Speaker(1, 1.01), Speaker(2, 5));
            Differs(Speaker(1, 1));
            Differs(Speaker(1, 1), Speaker(3, 5));
            Differs(Speaker(1, 1), Speaker(2, 5), Speaker(3, 9));
            Differs(Speaker(1, 1), Speaker(2, 5, "Wall Spk : 20W"));

            void DiffersWith(System.Action<SpeakerInstance> change)
            {
                SpeakerInstance changed = Speaker(2, 5);
                change(changed);
                Differs(Speaker(1, 1), changed);
            }
            DiffersWith(s => s.FacingDirection = new Vec3(0, 1, 0));
            DiffersWith(s => s.AimOffsetDeg = null);
            DiffersWith(s => s.AbLine = "B");
            DiffersWith(s => s.LevelElevationM = 3);
        }

        [Fact]
        public void SameSpeakers_SeesTheTypesDataAndSettings()
        {
            List<SpeakerTypeGroup> before = Groups(Speaker(1, 1)), data = Groups(Speaker(1, 1)), settings = Groups(Speaker(1, 1));
            data[0].FamilyData = new SpeakerFamilyData { SensitivityDb = 93 };
            settings[0].Mapping.OnAxisSplDb = 95;
            Assert.False(ModelSync.SameSpeakers(before, data));
            Assert.False(ModelSync.SameSpeakers(before, settings));
        }

        [Fact]
        public void ReadingAnUnchangedModel_ChangesNothing_AndAMoveDoes()
        {
            List<SpeakerTypeGroup> current = Groups(Speaker(1, 1), Speaker(2, 5));
            SpeakerSyncResult same = ModelSync.MergeSpeakers(current, new List<SpeakerInstance> { Speaker(2, 5), Speaker(1, 1) }, new[] { 1, 2 }, null);
            Assert.True(ModelSync.SameSpeakers(current, same.Groups));
            SpeakerSyncResult moved = ModelSync.MergeSpeakers(current, new List<SpeakerInstance> { Speaker(2, 5), Speaker(1, 1.5) }, new[] { 1, 2 }, null);
            Assert.False(ModelSync.SameSpeakers(current, moved.Groups));
            Assert.Equal(1, moved.Moved);
        }

        [Fact]
        public void BothChoices_StartOff_AndAreKept()
        {
            Assert.False(new PluginSettings().FollowSpeakers);
            Assert.False(new PluginSettings().CalculateAutomatically);
            var s = new PluginSettings { FollowSpeakers = true, CalculateAutomatically = true };
            var back = JsonConvert.DeserializeObject<PluginSettings>(JsonConvert.SerializeObject(s, SettingsStore.JsonSettings), SettingsStore.JsonSettings);
            Assert.True(back.FollowSpeakers && back.CalculateAutomatically);
        }
    }
}

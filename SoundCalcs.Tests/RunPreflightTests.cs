using System.Collections.Generic;
using System.Linq;
using SoundCalcs.Domain;
using Xunit;

namespace SoundCalcs.Tests
{
    public class RunPreflightTests
    {
        static RoomPolygon Box(double x0, double y0, double x1, double y1, double floor = 0)
            => new RoomPolygon
            {
                Vertices = new List<Vec2> { new Vec2(x0, y0), new Vec2(x1, y0), new Vec2(x1, y1), new Vec2(x0, y1) },
                FloorElevationM = floor,
                Name = "Boundary"
            };

        static SpeakerInstance Speaker(double x, double y, double z, string level = "Level 1", double levelElev = 0, string line = "")
            => new SpeakerInstance { Position = new Vec3(x, y, z), LevelName = level, LevelElevationM = levelElev, AbLine = line };

        static PreflightInput Valid()
        {
            var speakers = new List<SpeakerInstance> { Speaker(2, 2, 3), Speaker(8, 6, 3) };
            return new PreflightInput
            {
                Boundary = new List<RoomPolygon> { Box(0, 0, 10, 8) },
                WallLineStyleCount = 2,
                Speakers = speakers,
                IncludedSpeakers = speakers,
                ProjectKey = @"C:\p\a.rvt",
                LayoutProjectKey = @"C:\p\a.rvt",
                SpeakersProjectKey = @"C:\p\a.rvt"
            };
        }

        [Fact]
        public void ValidSetup_OnlyOkItems_AndCanRun()
        {
            var items = RunPreflight.Check(Valid());
            Assert.All(items, i => Assert.Equal(PreflightSeverity.Ok, i.Severity));
            Assert.True(RunPreflight.CanRun(items));
            Assert.Null(RunPreflight.BlockReason(items));
        }

        [Fact]
        public void MissingBoundaryAndSpeakers_Block_WithReason()
        {
            var items = RunPreflight.Check(new PreflightInput());
            Assert.False(RunPreflight.CanRun(items));
            Assert.Contains(items, i => i.IsBlocker && i.FixPage == "Model");
            Assert.Contains(items, i => i.IsBlocker && i.FixPage == "Speakers");
            Assert.StartsWith("No walls yet", RunPreflight.BlockReason(items));
        }

        [Fact]
        public void FirstSteps_HaveOneButtonAtATime_AndEndWithCalculate()
        {
            List<FirstStep> steps = FirstSteps.From(RunPreflight.Check(new PreflightInput()));
            Assert.Equal(new[] { "Read the walls", "Add the speakers", "Calculate" }, steps.Select(s => s.Title));
            Assert.Equal(new[] { true, false, false }, steps.Select(s => s.IsNow));
            Assert.DoesNotContain(steps, s => s.IsDone);

            PreflightInput walls = Valid();
            walls.Speakers = walls.IncludedSpeakers = new List<SpeakerInstance>();
            steps = FirstSteps.From(RunPreflight.Check(walls));
            Assert.True(steps[0].IsDone);
            Assert.True(steps[1].IsNow);
            Assert.Equal(FirstStepAction.AddSpeakers, steps[1].Action);

            steps = FirstSteps.From(RunPreflight.Check(Valid()));
            Assert.Equal(new[] { true, true, false }, steps.Select(s => s.IsDone));
            Assert.True(steps[2].IsNow);
            Assert.Equal(FirstStepAction.Calculate, steps[2].Action);
        }

        [Fact]
        public void FirstSteps_AskWhichSpeakerItIs_BeforeCalculating()
        {
            PreflightInput input = Valid();
            input.SpeakerTypes = new List<SpeakerProfileMapping> { new SpeakerProfileMapping { TypeKey = "Family : Type" } };
            FirstStep now = FirstSteps.From(RunPreflight.Check(input)).Single(s => s.IsNow);
            Assert.Equal("2", now.Number);
            Assert.Equal("Say which speaker it is", now.Title);
            Assert.Equal(FirstStepAction.ChooseSpeaker, now.Action);
            Assert.Equal("Choose speaker", now.ButtonText);
            Assert.Equal("Family : Type", now.Item.SpeakerTypeKey);
        }

        [Fact]
        public void FirstSteps_SayWhatIsWrong_AndGoThere()
        {
            PreflightInput input = Valid();
            input.IncludedSpeakers = new List<SpeakerInstance>();
            input.LineFilterName = "B line";
            FirstStep now = FirstSteps.From(RunPreflight.Check(input)).Single(s => s.IsNow);
            Assert.Equal("2", now.Number);
            Assert.Equal("No speakers on the B line", now.Title);
            Assert.Equal(FirstStepAction.OpenPage, now.Action);
            Assert.Equal("Speakers", now.Item.FixPage);
        }

        [Fact]
        public void Steps_NothingYet_IsNotAFault_AndTheRoomWaitsForTheBoundary()
        {
            var items = RunPreflight.Check(new PreflightInput());
            foreach (string step in new[] { "Model", "Speakers", "Room" })
            {
                StepStatus s = RunPreflight.StatusOf(items, step);
                Assert.True(s.IsToDo, step);
                Assert.False(s.IsReady, step);
            }
        }

        [Fact]
        public void Steps_ValidSetup_AreDoneAndReady()
        {
            var items = RunPreflight.Check(Valid());
            foreach (string step in new[] { "Model", "Speakers", "Room" })
            {
                StepStatus s = RunPreflight.StatusOf(items, step);
                Assert.True(s.IsDone, step);
                Assert.True(s.IsReady, step);
                Assert.Equal("", s.Tip);
            }
        }

        [Fact]
        public void Steps_AWarningLeavesTheNextStepOpen_ABlockerDoesNot()
        {
            var input = Valid();
            input.Speakers.Add(Speaker(30, 30, 3));          // outside the boundary: a matter of the speakers, whose page has nothing to press for it
            input.InvalidFieldCount = 1;
            var items = RunPreflight.Check(input);

            StepStatus speakers = RunPreflight.StatusOf(items, "Speakers");
            Assert.True(speakers.IsWarning);
            Assert.True(speakers.IsReady);
            Assert.Contains("outside the walls", speakers.Tip);

            StepStatus room = RunPreflight.StatusOf(items, "Room");
            Assert.True(room.IsError);
            Assert.False(room.IsReady);
        }

        [Fact]
        public void SpeakerTypeWithoutData_Warns_NamesIt_AndLeadsToTheLibrary()
        {
            var input = Valid();
            foreach (SpeakerInstance s in input.Speakers) s.TypeKey = "Ceiling speaker : 6 W";
            input.SpeakerTypes = new List<SpeakerProfileMapping> { new SpeakerProfileMapping { TypeKey = "Ceiling speaker : 6 W" } };
            var items = RunPreflight.Check(input);

            PreflightItem item = Assert.Single(items, i => i.SpeakerTypeKey != null);
            Assert.True(item.IsWarning);
            Assert.True(RunPreflight.CanRun(items));
            Assert.Equal("Ceiling speaker : 6 W", item.SpeakerTypeKey);
            Assert.StartsWith("6 W (2) is counted as a general speaker of 90 dB", item.Detail);
            Assert.Equal("Speakers", item.FixPage);
            Assert.Equal("Choose speaker", item.FixLabel);
            Assert.DoesNotContain(items, i => i.IsOk && i.Title == "Speakers");

            StepStatus step = RunPreflight.StatusOf(items, "Speakers");
            Assert.True(step.IsWarning);
            Assert.False(step.IsReady);

            input.SpeakerTypes[0].SensitivityDb = 88;
            items = RunPreflight.Check(input);
            Assert.DoesNotContain(items, i => i.SpeakerTypeKey != null);
            Assert.True(RunPreflight.StatusOf(items, "Speakers").IsDone);
        }

        [Fact]
        public void LineFilterWithNoSpeakers_Blocks()
        {
            var input = Valid();
            input.IncludedSpeakers = new List<SpeakerInstance>();
            input.LineFilterName = "B line";
            var items = RunPreflight.Check(input);
            Assert.Contains(items, i => i.IsBlocker && i.Title.Contains("B line"));
        }

        // The 2026-09-22 job: a boundary saved at a 42.5 m floor with speakers on a level at 45.85 m.
        [Fact]
        public void SpeakersOnAnotherLevel_Warn_WithTheLevelAndOffset()
        {
            var input = Valid();
            input.Boundary = new List<RoomPolygon> { Box(0, 0, 10, 8, floor: 42.5) };
            var s = new List<SpeakerInstance> { Speaker(2, 2, 49.93, "3. korrus", 45.85), Speaker(8, 6, 49.93, "3. korrus", 45.85) };
            input.Speakers = s;
            input.IncludedSpeakers = s;
            var items = RunPreflight.Check(input);

            PreflightItem w = Assert.Single(items, i => i.IsWarning && i.Title.Contains("another level"));
            Assert.Contains("3. korrus", w.Detail);
            Assert.Matches(@"\+3[.,]35 m", w.Detail); // shown in the user's number format
            Assert.True(RunPreflight.CanRun(items)); // a warning, not a blocker
        }

        [Fact]
        public void BoundaryFromAnotherProject_Warns_UnknownOriginDoesNot()
        {
            var input = Valid();
            input.LayoutProjectKey = @"C:\p\other.rvt";
            input.LayoutProjectName = "other";
            Assert.Contains(RunPreflight.Check(input), i => i.IsWarning && i.Title == "The walls are from another project");

            input.LayoutProjectKey = null; // settings saved before projects were recorded
            Assert.DoesNotContain(RunPreflight.Check(input), i => i.Title.Contains("another project"));
        }

        [Fact]
        public void SpeakersOutsideBoundary_AllVsSome()
        {
            var input = Valid();
            var far = new List<SpeakerInstance> { Speaker(200, 200, 3), Speaker(210, 200, 3) };
            input.Speakers = far;
            input.IncludedSpeakers = far;
            Assert.Contains(RunPreflight.Check(input), i => i.Title == "No speaker is inside the walls");

            var mixed = new List<SpeakerInstance> { Speaker(2, 2, 3), Speaker(200, 200, 3) };
            input.Speakers = mixed;
            input.IncludedSpeakers = mixed;
            Assert.Contains(RunPreflight.Check(input), i => i.Title == "1 of 2 speakers are outside the walls");
        }

        [Fact]
        public void WallMountedSpeakerOnTheOutline_CountsAsInside()
        {
            var boundary = new List<RoomPolygon> { Box(0, 0, 10, 8) };
            Assert.True(RunPreflight.IsInsideOrNear(boundary, new Vec3(10.3, 4, 2.2)));
            Assert.False(RunPreflight.IsInsideOrNear(boundary, new Vec3(11.0, 4, 2.2)));
        }

        [Fact]
        public void MissingCeilings_AreReadFromWhereTheyAreSaid_ThenTyped()
        {
            var input = Valid();
            RoomPolygon known = Box(0, 0, 5, 8), missing = Box(5, 0, 10, 8);
            known.CeilingHeightM = missing.CeilingHeightM = 3;
            known.CeilingSource = CeilingHeightSource.ModelCeiling;
            missing.CeilingSource = CeilingHeightSource.Assumed;
            input.Rooms = new List<RoomPolygon> { known, missing };

            PreflightItem item = Assert.Single(RunPreflight.Check(input), i => i.IsWarning);
            Assert.Equal("Ceiling height missing in 1 of 2 rooms", item.Title);
            Assert.Equal("Read from model", item.FixLabel);

            input.CeilingsWereRead = true;   // the model has none there: only typing helps
            item = Assert.Single(RunPreflight.Check(input), i => i.IsWarning);
            Assert.Equal("Go to Room", item.FixLabel);
            Assert.Contains("Type the height", item.Detail);
        }

        [Fact]
        public void GuessedWallTypes_AreCounted_ButStopNothing()
        {
            var input = Valid();
            input.WallLineStyleCount = 44;
            input.GuessedWallTypeCount = 18;
            PreflightItem item = Assert.Single(RunPreflight.Check(input), i => i.Step == "Model");
            Assert.True(item.IsOk);
            Assert.EndsWith("44 wall types (18 guessed)", item.Detail);
        }

        [Fact]
        public void InvalidFields_Block()
        {
            var input = Valid();
            input.InvalidFieldCount = 2;
            var items = RunPreflight.Check(input);
            Assert.False(RunPreflight.CanRun(items));
            Assert.Contains(items, i => i.IsBlocker && i.FixPage == "Room" && i.Detail.StartsWith("2 fields"));
        }
    }
}

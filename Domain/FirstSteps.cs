using System.Collections.Generic;
using System.Linq;

namespace SoundCalcs.Domain
{
    /// <summary>What the button of a step does.</summary>
    public enum FirstStepAction { DetectWalls, AddSpeakers, ChooseSpeaker, Calculate, OpenPage }

    /// <summary>One of the three steps on the empty plan.</summary>
    public class FirstStep
    {
        public string Number { get; set; }
        public string Title { get; set; }
        public string Detail { get; set; }
        public string ButtonText { get; set; }
        public FirstStepAction Action { get; set; }

        /// <summary>What there is to fix, for <see cref="FirstStepAction.ChooseSpeaker"/> and <see cref="FirstStepAction.OpenPage"/>.</summary>
        public PreflightItem Item { get; set; }

        public bool IsDone { get; set; }

        /// <summary>The step to do now, the only one with a button.</summary>
        public bool IsNow { get; set; }
    }

    /// <summary>
    /// The three steps from an empty window to a result: read the walls, add the speakers, calculate. How far they are comes from
    /// the Run checklist, like the marks in the sidebar.
    /// </summary>
    public static class FirstSteps
    {
        public static List<FirstStep> From(IEnumerable<PreflightItem> items)
        {
            List<PreflightItem> all = (items ?? Enumerable.Empty<PreflightItem>()).ToList();
            var steps = new List<FirstStep>
            {
                new FirstStep { Title = "Read the walls", Detail = "Open the floor's plan view in Revit first", ButtonText = "Detect walls", Action = FirstStepAction.DetectWalls },
                new FirstStep { Title = "Add the speakers", Detail = "Those inside the walls of this floor", ButtonText = "Add all", Action = FirstStepAction.AddSpeakers },
                new FirstStep { Title = "Calculate", Detail = "Then you see which rooms work", ButtonText = "Calculate", Action = FirstStepAction.Calculate }
            };
            string[] pages = { "Model", "Speakers", "Room" };
            for (int i = 0; i < steps.Count; i++)
            {
                FirstStep step = steps[i];
                step.Number = (i + 1).ToString();
                StepStatus status = RunPreflight.StatusOf(all, pages[i]);
                bool before = i == 0 || steps[i - 1].IsDone;
                step.IsDone = before && i < 2 && status.IsReady;
                step.IsNow = before && !step.IsDone;
                if (step.IsNow && !status.IsToDo) Fix(step, all.FirstOrDefault(p => p.Step == pages[i] && p.IsBlocker)
                    ?? all.FirstOrDefault(p => p.Step == pages[i] && p.SpeakerTypeKey != null));
            }
            return steps;
        }

        /// <summary>Something is there, but not right yet: the step says what, and its button goes there.</summary>
        private static void Fix(FirstStep step, PreflightItem item)
        {
            if (item == null) return;
            step.Item = item;
            step.Title = item.SpeakerTypeKey != null ? "Say which speaker it is" : item.Title;
            step.Detail = item.SpeakerTypeKey != null ? item.Title : item.Detail;
            step.ButtonText = item.FixLabel ?? "Show";
            step.Action = item.SpeakerTypeKey != null ? FirstStepAction.ChooseSpeaker : FirstStepAction.OpenPage;
        }
    }
}

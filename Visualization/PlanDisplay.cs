namespace SoundCalcs.Visualization
{
    /// <summary>
    /// How a result is drawn on the plan, the same in the window and in the Revit view.
    /// </summary>
    public enum PlanDisplay
    {
        /// <summary>Colours in steps, with isolines where one colour changes to the next.</summary>
        Colours,
        /// <summary>Isolines only, on pale paper.</summary>
        Isolines,
        /// <summary>The calculated values as numbers at their points.</summary>
        Values,
        /// <summary>Whether each room meets the project's criteria, and where it does not.</summary>
        Criteria
    }
}

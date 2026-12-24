namespace SoundCalcs.UI.ViewModels
{
    /// <summary>What the plan viewer shows when the area is compared with another one.</summary>
    public enum PlanView
    {
        /// <summary>This area's own heatmap, as without a comparison.</summary>
        ThisArea,
        /// <summary>Both layouts next to each other (or above each other), in one colour range.</summary>
        SideBySide,
        /// <summary>What changed at each point.</summary>
        Difference
    }
}

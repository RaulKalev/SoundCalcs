using System;
using SoundCalcs.Domain;
using SoundCalcs.IO;
using SoundCalcs.Report;

namespace SoundCalcs.UI.ViewModels
{
    /// <summary>The Results page's list of rooms: whether each one meets the project's criteria.</summary>
    public partial class MainViewModel
    {
        // The job the results shown came from (its speakers and noise are needed to judge the rooms), and the running one
        private AcousticJobInput _lastInput, _runningInput;

        private RoomResultList _roomResults;
        /// <summary>The rooms of the results shown; null when there are none or their inputs are gone.</summary>
        public RoomResultList RoomResults
        {
            get => _roomResults;
            private set
            {
                _roomResults = value;
                OnPropertyChanged(nameof(RoomResults));
                OnPropertyChanged(nameof(HasRoomResults));
            }
        }

        public bool HasRoomResults => _roomResults != null;

        /// <summary>Shows a job's results on the plan and the Results page (null, null = no results).</summary>
        private void ShowResults(AcousticJobInput input, AcousticJobOutput output)
        {
            _lastInput = output == null ? null : input;
            LastOutput = output;
            RefreshRoomResults();
        }

        /// <summary>Judges the rooms again: new results, or the criteria were changed in the report dialog.</summary>
        public void RefreshRoomResults()
        {
            try
            {
                RoomResults = RoomResultList.Build(_lastInput, _lastOutput, _project?.Criteria, _project?.ActiveArea?.SuggestedRooms);
            }
            catch (Exception ex)
            {
                FileLogger.Log($"The rooms could not be judged: {ex}");
                RoomResults = null;
            }
            RefreshComparison(true);
        }
    }
}

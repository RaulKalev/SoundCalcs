using System;
using System.Collections.Generic;
using System.Linq;
using Autodesk.Revit.ApplicationServices;
using Autodesk.Revit.DB;
using Autodesk.Revit.DB.Events;
using SoundCalcs.IO;

namespace SoundCalcs.Revit
{
    /// <summary>What <see cref="ModelWatcher"/> looks for in a model.</summary>
    public class ModelInterest
    {
        public Document Document { get; set; }

        /// <summary>The speakers whose changes matter.</summary>
        public HashSet<int> ElementIds { get; set; } = new HashSet<int>();

        /// <summary>The speakers' category: a changed type of it matters too.</summary>
        public BuiltInCategory Category { get; set; }
    }

    /// <summary>
    /// Tells when something the speaker list depends on changes in the model, also by Undo or a synchronisation. It only looks at
    /// which elements changed: reading them is left to the caller, in an API context of its own. Create and stop it in Revit's API context.
    /// </summary>
    public class ModelWatcher
    {
        private readonly Application _app;
        private readonly Func<ModelInterest> _interest;
        private readonly Action _changed;

        /// <param name="interest">Asked at every change; null = nothing is watched now.</param>
        public ModelWatcher(Application app, Func<ModelInterest> interest, Action changed)
        {
            _app = app;
            _interest = interest;
            _changed = changed;
            _app.DocumentChanged += OnDocumentChanged;
        }

        public void Stop() => _app.DocumentChanged -= OnDocumentChanged;

        private void OnDocumentChanged(object sender, DocumentChangedEventArgs e)
        {
            // Nothing thrown here may reach Revit: the user's own command is what is going on
            try
            {
                ModelInterest want = _interest();
                Document doc = e.GetDocument();
                if (want?.Document == null || !want.Document.IsValidObject || doc == null || !doc.Equals(want.Document)) return;
                if (e.GetDeletedElementIds().Any(id => IsListed(id, want)) ||
                    e.GetAddedElementIds().Concat(e.GetModifiedElementIds()).Any(id => IsListed(id, want) || Matters(doc.GetElement(id), want)))
                    _changed();
            }
            catch (Exception ex)
            {
                FileLogger.Log($"Watching the model failed: {ex}");
            }
        }

        private static bool IsListed(ElementId id, ModelInterest want) => want.ElementIds.Contains(RevitCompat.GetIdValue(id));

        /// <summary>What the speakers take a value from: their level's elevation, their family's and type's names and data.</summary>
        private static bool Matters(Element element, ModelInterest want)
        {
            if (element is Level) return true;
            Category category = element is Family family ? family.FamilyCategory : element is FamilySymbol ? element.Category : null;
            return category != null && RevitCompat.GetIdValue(category.Id) == (int)want.Category;
        }
    }
}

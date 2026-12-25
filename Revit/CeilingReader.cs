using System;
using System.Collections.Generic;
using System.Linq;
using Autodesk.Revit.DB;
using SoundCalcs.Domain;

namespace SoundCalcs.Revit
{
    /// <summary>
    /// Reads what the model says a ceiling, floor or roof is made of: its type's name, layers and description, and the
    /// material of the face a ray met. What that means is decided in <see cref="CeilingMaterialEstimator"/>.
    /// </summary>
    internal class CeilingReader
    {
        private readonly Document _doc;

        // Rays of all rooms meet the same few elements again and again
        private readonly Dictionary<(Document, ElementId), CeilingHit> _byElement = new Dictionary<(Document, ElementId), CeilingHit>();

        public CeilingReader(Document doc) => _doc = doc;

        /// <summary>The element <paramref name="reference"/> is on, in the host or in a link, with its document.</summary>
        public Element ElementOf(Reference reference, out Document doc)
        {
            doc = _doc;
            Element e = _doc.GetElement(reference.ElementId);
            if (!(e is RevitLinkInstance link)) return e;
            doc = link.GetLinkDocument();
            return doc?.GetElement(reference.LinkedElementId);
        }

        /// <summary>What a ray met at <paramref name="heightM"/> above the floor.</summary>
        public CeilingHit Read(Reference reference, double heightM, bool isCeiling)
        {
            var hit = new CeilingHit(heightM, isCeiling);
            Element e = ElementOf(reference, out Document doc);
            if (e == null) return hit;
            if (!_byElement.TryGetValue((doc, e.Id), out CeilingHit about))
                _byElement[(doc, e.Id)] = about = About(doc, e);
            hit.TypeName = about.TypeName;
            hit.Notes = about.Notes;
            hit.Layers = about.Layers;
            hit.LayersInOrder = about.LayersInOrder;
            hit.FaceMaterial = FaceMaterial(doc, e, reference);
            return hit;
        }

        private static CeilingHit About(Document doc, Element e)
        {
            Element type = doc.GetElement(e.GetTypeId());
            var about = new CeilingHit { TypeName = e is DirectShape
                ? CeilingMaterialEstimator.NameInIfc(ModelWallReader.IfcGroupName(doc, e), ModelWallReader.ParamString(e, "IfcName"))
                : type?.Name ?? e.Name ?? "" };
            try
            {
                about.Notes = string.Join(", ", Notes(type).Concat(Notes(e)).Where(n => !string.IsNullOrWhiteSpace(n)).Distinct());
                if (type is HostObjAttributes host && host.GetCompoundStructure() is CompoundStructure layers)
                {
                    // From top to bottom: the last one is what the room sees
                    about.Layers = layers.GetLayers().Select(l => doc.GetElement(l.MaterialId)?.Name ?? "").Where(n => n.Length > 0).ToList();
                    about.LayersInOrder = true;
                }
                if (about.Layers.Count == 0)
                {
                    about.Layers = e.GetMaterialIds(false).Select(id => doc.GetElement(id)?.Name ?? "").Where(n => n.Length > 0).ToList();
                    about.LayersInOrder = false;
                }
            }
            catch (Exception ex) { System.Diagnostics.Debug.WriteLine($"[SoundCalcs] Layers of {e.Id} unreadable: {ex.Message}"); }
            return about;
        }

        static readonly BuiltInParameter[] NoteParams =
        {
            BuiltInParameter.ALL_MODEL_DESCRIPTION, BuiltInParameter.ALL_MODEL_TYPE_COMMENTS,
            BuiltInParameter.ALL_MODEL_MANUFACTURER, BuiltInParameter.ALL_MODEL_MODEL
        };
        static readonly string[] IfcNoteParams = { "IfcName", "IfcDescription", "IfcObjectType", "ObjectType" };

        private static IEnumerable<string> Notes(Element e)
        {
            if (e == null) yield break;
            foreach (BuiltInParameter p in NoteParams) yield return e.get_Parameter(p)?.AsString();
            foreach (string p in IfcNoteParams) yield return ModelWallReader.ParamString(e, p);
        }

        private static string FaceMaterial(Document doc, Element e, Reference reference)
        {
            try
            {
                Reference here = reference.LinkedElementId != ElementId.InvalidElementId ? reference.CreateReferenceInLink() : reference;
                return e.GetGeometryObjectFromReference(here) is Face face ? doc.GetElement(face.MaterialElementId)?.Name ?? "" : "";
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine($"[SoundCalcs] Face material of {e.Id} unreadable: {ex.Message}");
                return "";
            }
        }
    }
}

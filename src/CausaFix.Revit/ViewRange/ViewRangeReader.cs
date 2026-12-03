using System;
using System.Collections.Generic;
using System.Linq;
using Autodesk.Revit.DB;
using CausaFix.ViewRange.Execution;
using CausaFix.ViewRange.Model;

namespace CausaFix.Revit.ViewRange
{
    /// <summary>
    /// Read-only access to plans, 3D views, levels and the View Range. Uses API enums and ids only (never localized
    /// names); never modifies anything.
    /// </summary>
    public static class ViewRangeReader
    {
        /// <summary>Upper bound of elements whose boxes are read for the model extent when the crop region is off.</summary>
        public const int MaxExtentElements = 20000;

        private static readonly (ViewRangePlane Plane, PlanViewPlane Api)[] Planes =
        {
            (ViewRangePlane.Top, PlanViewPlane.TopClipPlane),
            (ViewRangePlane.Cut, PlanViewPlane.CutPlane),
            (ViewRangePlane.Bottom, PlanViewPlane.BottomClipPlane),
            (ViewRangePlane.ViewDepth, PlanViewPlane.ViewDepthPlane),
        };

        /// <summary>Plan types that have a View Range. Sections, elevations, 3D, drafting, sheets … are not supported.</summary>
        public static bool IsSupportedPlan(View v)
            => v is ViewPlan && !v.IsTemplate &&
               (v.ViewType == ViewType.FloorPlan || v.ViewType == ViewType.CeilingPlan || v.ViewType == ViewType.EngineeringPlan || v.ViewType == ViewType.AreaPlan);

        public static string TypeLabel(ViewType t)
        {
            switch (t)
            {
                case ViewType.FloorPlan: return "Floor plan";
                case ViewType.CeilingPlan: return "Ceiling plan";
                case ViewType.EngineeringPlan: return "Structural plan";
                case ViewType.AreaPlan: return "Area plan";
                default: return t.ToString();
            }
        }

        public static List<PlanItem> ListPlans(Document doc)
        {
            var list = new List<PlanItem>();
            foreach (var v in new FilteredElementCollector(doc).OfClass(typeof(ViewPlan)).Cast<ViewPlan>())
            {
                if (!IsSupportedPlan(v)) continue;
                string level = string.Empty;
                try { level = v.GenLevel?.Name ?? string.Empty; } catch (Exception) { }
                list.Add(new PlanItem { Id = RevitCompat.Value(v.Id), Name = v.Name, TypeLabel = TypeLabel(v.ViewType), LevelName = level });
            }
            return list.OrderBy(p => p.Name, StringComparer.CurrentCultureIgnoreCase).ThenBy(p => p.Id).ToList();
        }

        public static List<View3DItem> List3DViews(Document doc)
        {
            var list = new List<View3DItem>();
            foreach (var v in new FilteredElementCollector(doc).OfClass(typeof(View3D)).Cast<View3D>())
            {
                if (v.IsTemplate) continue;
                bool persp = false;
                try { persp = v.IsPerspective; } catch (Exception) { }
                list.Add(new View3DItem { Id = RevitCompat.Value(v.Id), Name = v.Name, IsPerspective = persp });
            }
            return list.OrderBy(p => p.Name, StringComparer.CurrentCultureIgnoreCase).ThenBy(p => p.Id).ToList();
        }

        public static List<LevelInfo> ReadLevels(Document doc)
        {
            var list = new List<LevelInfo>();
            foreach (var l in new FilteredElementCollector(doc).OfClass(typeof(Level)).Cast<Level>())
            {
                bool story = true;
                try
                {
                    var p = l.get_Parameter(BuiltInParameter.LEVEL_IS_BUILDING_STORY);
                    if (p != null && p.HasValue) story = p.AsInteger() != 0;
                }
                catch (Exception) { }
                // ProjectElevation: from the project internal origin, whatever the level type's Elevation Base is.
                list.Add(new LevelInfo { Id = RevitCompat.Value(l.Id), Name = l.Name, ElevationFt = l.ProjectElevation, IsBuildingStory = story });
            }
            return list;
        }

        /// <summary>
        /// The view whose View Range is in effect: the plan's view template when it controls the View Range parameter,
        /// otherwise the plan itself.
        /// </summary>
        public static ViewPlan EffectiveRangeOwner(Document doc, ViewPlan plan, out string note)
        {
            note = string.Empty;
            try
            {
                var tid = plan.ViewTemplateId;
                if (!RevitCompat.IsValid(tid)) return plan;
                if (!(doc.GetElement(tid) is ViewPlan template)) return plan;
                var rangeParam = new ElementId(BuiltInParameter.PLAN_VIEW_RANGE);
                bool controlled = template.GetTemplateParameterIds().Contains(rangeParam) && !template.GetNonControlledTemplateParameterIds().Contains(rangeParam);
                if (!controlled) return plan;
                note = "The View Range is controlled by the view template '" + template.Name + "'.";
                return template;
            }
            catch (Exception)
            {
                return plan;
            }
        }

        public static PlanReading Read(Document doc, ViewPlan plan, out HashSet<long> watchIds)
        {
            watchIds = new HashSet<long> { RevitCompat.Value(plan.Id) };
            var reading = new PlanReading
            {
                PlanId = RevitCompat.Value(plan.Id),
                PlanName = plan.Name,
                PlanTypeLabel = TypeLabel(plan.ViewType),
                ReadUtc = DateTime.UtcNow
            };

            Level genLevel = null;
            try { genLevel = plan.GenLevel; } catch (Exception) { }
            reading.AssociatedLevelName = genLevel?.Name ?? string.Empty;
            long associatedId = genLevel != null ? RevitCompat.Value(genLevel.Id) : -1;

            var owner = EffectiveRangeOwner(doc, plan, out string templateNote);
            if (templateNote.Length > 0) { reading.Notes.Add(templateNote); watchIds.Add(RevitCompat.Value(owner.Id)); }

            var raw = new List<RawPlane>();
            PlanViewRange range = null;
            string rangeError = string.Empty;
            try { range = owner.GetViewRange(); }
            catch (Exception ex) { rangeError = ex.Message; }
            foreach (var (plane, api) in Planes)
            {
                var rp = new RawPlane { Plane = plane };
                if (range == null) { rp.Error = rangeError.Length > 0 ? rangeError : "View Range not available"; raw.Add(rp); continue; }
                try
                {
                    ElementId id = range.GetLevelId(api);
                    rp.Kind = KindOf(id, out long levelId);
                    rp.LevelId = levelId;
                    if (rp.Kind != PlaneReferenceKind.Unlimited) rp.OffsetFt = range.GetOffset(api);
                }
                catch (Exception ex) { rp.Error = ex.Message; }
                raw.Add(rp);
            }

            var levels = ReadLevels(doc);
            foreach (var l in levels) watchIds.Add(l.Id);
            reading.Planes.AddRange(ViewRangeResolver.Resolve(raw, levels, associatedId));
            foreach (var p in reading.Planes.Where(p => !p.IsResolved && p.Kind != PlaneReferenceKind.Unlimited))
                reading.Notes.Add(PlaneNames.Label(p.Plane) + ": " + p.Condition + ". It is not drawn.");

            try
            {
                reading.PlanRegionCount = new FilteredElementCollector(doc).OfCategory(BuiltInCategory.OST_PlanRegion).WhereElementIsNotElementType()
                    .Count(e => e.OwnerViewId == plan.Id);
            }
            catch (Exception) { reading.Notes.Add("Plan Regions could not be counted."); }

            ReadExtent(doc, plan, reading);
            return reading;
        }

        public static PlaneReferenceKind KindOf(ElementId id, out long levelId)
        {
            levelId = -1;
            if (id == null || id == ElementId.InvalidElementId) return PlaneReferenceKind.Unknown;
            if (id == PlanViewRange.Unlimited) return PlaneReferenceKind.Unlimited;
            if (id == PlanViewRange.Current) return PlaneReferenceKind.AssociatedLevel;
            if (id == PlanViewRange.LevelAbove) return PlaneReferenceKind.LevelAbove;
            if (id == PlanViewRange.LevelBelow) return PlaneReferenceKind.LevelBelow;
            levelId = RevitCompat.Value(id);
            return PlaneReferenceKind.Level;
        }

        /// <summary>Crop rectangle (rotation and transform included) or a bounded model extent; computed once per reading.</summary>
        private static void ReadExtent(Document doc, ViewPlan plan, PlanReading reading)
        {
            Frame2D frame = null;
            double minU = 0, minV = 0, maxU = 0, maxV = 0;
            bool haveBox = false, cropActive = false, shaped = false;
            try
            {
                BoundingBoxXYZ crop = plan.CropBox;
                if (crop != null)
                {
                    frame = FrameOf(crop.Transform);
                    minU = crop.Min.X; minV = crop.Min.Y; maxU = crop.Max.X; maxV = crop.Max.Y;
                    haveBox = frame != null;
                }
                cropActive = plan.CropBoxActive;
                try { shaped = plan.GetCropRegionShapeManager()?.ShapeSet == true; } catch (Exception) { }
            }
            catch (Exception) { }

            List<XY> extent = null;
            if (cropActive && haveBox)
            {
                extent = ViewRangeExtents.FromCrop(frame, minU, minV, maxU, maxV);
                if (extent != null)
                {
                    reading.ExtentSource = "crop region of the plan";
                    if (shaped) reading.Notes.Add("The crop region is not rectangular: its bounding rectangle is used.");
                }
            }
            if (extent == null)
            {
                var boxes = new List<Box2D>();
                int read = 0;
                bool capped = false;
                try
                {
                    foreach (var e in new FilteredElementCollector(doc, plan.Id).WhereElementIsNotElementType())
                    {
                        Category c = null;
                        try { c = e.Category; } catch (Exception) { }
                        if (c == null || c.CategoryType != CategoryType.Model) continue;
                        if (++read > MaxExtentElements) { capped = true; break; }
                        BoundingBoxXYZ bb = null;
                        try { bb = e.get_BoundingBox(null); } catch (Exception) { }
                        if (bb?.Min == null || bb.Max == null) continue;
                        boxes.Add(new Box2D(bb.Min.X, bb.Min.Y, bb.Max.X, bb.Max.Y));
                    }
                }
                catch (Exception) { }
                extent = ViewRangeExtents.FromBoxes(frame, boxes);
                if (extent != null)
                {
                    reading.ExtentSource = (cropActive ? "model elements shown in the plan (the crop region is not usable)" : "model elements shown in the plan (crop region off)");
                    if (capped) reading.Notes.Add("Only the first " + MaxExtentElements + " model elements were used for the extent.");
                }
            }
            if (extent == null && haveBox)
            {
                extent = ViewRangeExtents.FromCrop(frame, minU, minV, maxU, maxV);
                if (extent != null) reading.ExtentSource = "size of the inactive crop region (no model elements found)";
            }
            if (extent == null)
            {
                extent = ViewRangeExtents.Default(frame, 0, 0);
                reading.ExtentSource = "default 30 m square at the internal origin (no crop region or model elements)";
            }
            reading.Extent.AddRange(extent);
        }

        /// <summary>Horizontal frame of a crop box transform (null when it is not a plan-like transform).</summary>
        public static Frame2D FrameOf(Transform t)
        {
            if (t == null) return Frame2D.World;
            XYZ o = t.Origin, bx = t.BasisX, by = t.BasisY;
            if (o == null || bx == null || by == null) return Frame2D.World;
            if (Math.Abs(bx.Z) > 1e-6 || Math.Abs(by.Z) > 1e-6) return null;
            double lx = Math.Sqrt(bx.X * bx.X + bx.Y * bx.Y), ly = Math.Sqrt(by.X * by.X + by.Y * by.Y);
            if (lx < 1e-9 || ly < 1e-9) return null;
            var f = new Frame2D { Ox = o.X, Oy = o.Y, Xx = bx.X / lx, Xy = bx.Y / lx, Yx = by.X / ly, Yy = by.Y / ly };
            return f.IsValid() ? f : null;
        }
    }
}

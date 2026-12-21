// COMPILE-CHECK STUBS – see RevitApiStubs.csproj. Signatures follow the Revit 2024–2026 API documentation.
using System;
using System.Collections;
using System.Collections.Generic;

#pragma warning disable CS1591

namespace Autodesk.Revit.Exceptions
{
    public class ApplicationException : System.Exception { }
    public class InvalidOperationException : ApplicationException { }
    public class ArgumentException : ApplicationException { }
    public class OperationCanceledException : ApplicationException { }
}

namespace Autodesk.Revit.ApplicationServices
{
    public class Application
    {
        public event EventHandler<Autodesk.Revit.DB.Events.DocumentChangedEventArgs> DocumentChanged { add { } remove { } }
        public event EventHandler<Autodesk.Revit.DB.Events.DocumentClosingEventArgs> DocumentClosing { add { } remove { } }
        public string VersionNumber => throw new NotImplementedException();
        public Autodesk.Revit.DB.DocumentSet Documents => throw new NotImplementedException();
        public string VersionBuild => throw new NotImplementedException();
        public string SharedParametersFilename { get => throw new NotImplementedException(); set => throw new NotImplementedException(); }
        public Autodesk.Revit.DB.DefinitionFile OpenSharedParameterFile() => throw new NotImplementedException();
        public Autodesk.Revit.Creation.Application Create => throw new NotImplementedException();
    }
}

namespace Autodesk.Revit.DB
{
    internal static class X { public static Exception N() => new NotImplementedException("Revit API stub"); }

    public class APIObject : IDisposable
    {
        public virtual bool IsReadOnly => throw X.N();
        public void Dispose() { }
    }

    public class ElementId : IComparable<ElementId>
    {
        public ElementId(long id) { }
        public ElementId(BuiltInCategory c) { }
        public ElementId(BuiltInParameter p) { }
        public long Value => throw X.N();
        public static ElementId InvalidElementId => throw X.N();
        public int CompareTo(ElementId other) => throw X.N();
        public static bool operator ==(ElementId a, ElementId b) => throw X.N();
        public static bool operator !=(ElementId a, ElementId b) => throw X.N();
    }

    public class ForgeTypeId
    {
        public ForgeTypeId() { }
        public ForgeTypeId(string typeId) { }
        public string TypeId => throw X.N();
        public bool Empty() => throw X.N();
        public override bool Equals(object obj) => throw X.N();
        public override int GetHashCode() => throw X.N();
    }

    public static class SpecTypeId
    {
        public static class String { public static ForgeTypeId Text => throw X.N(); }
        public static class Boolean { public static ForgeTypeId YesNo => throw X.N(); }
        public static class Int { public static ForgeTypeId Integer => throw X.N(); }
        public static ForgeTypeId Length => throw X.N();
    }

    public static class UnitFormatUtils
    {
        public static string Format(Units units, ForgeTypeId specTypeId, double value, bool forEditing) => throw X.N();
    }

    public enum StorageType { None, Integer, Double, String, ElementId }
    public enum ViewFamily { Invalid, ThreeDimensional, Walkthrough, ImageView, Schedule, CostReport, LoadsReport, PressureLossReport, Legend, PanelSchedule, GraphicalColumnSchedule, StructuralPlan, AreaPlan, Detail, Section, Elevation, Drafting, Sheet, CeilingPlan, FloorPlan, SystemsAnalysisReport }
    public enum ViewDuplicateOption { Duplicate, AsDependent, WithDetailing }
    public enum ViewportRotation { None, Clockwise, Counterclockwise }
    public enum ElementTypeGroup { ViewportType }

    public class XYZ
    {
        public XYZ(double x, double y, double z) { }
        public double X => throw X_.N(); public double Y => throw X_.N(); public double Z => throw X_.N();
        public static XYZ Zero => throw X_.N();
        public static XYZ BasisZ => throw X_.N();
        public static XYZ operator -(XYZ a, XYZ b) => throw X_.N();
        public static XYZ operator +(XYZ a, XYZ b) => throw X_.N();
        public static XYZ operator *(XYZ a, double k) => throw X_.N();
        public double DistanceTo(XYZ b) => throw X_.N();
        public double GetLength() => throw X_.N();
    }
    internal static class X_ { public static Exception N() => new NotImplementedException(); }

    public class Transform : APIObject
    {
        public XYZ Origin => throw X.N(); public XYZ BasisX => throw X.N(); public XYZ BasisY => throw X.N(); public XYZ BasisZ => throw X.N();
        public XYZ OfPoint(XYZ p) => throw X.N();
        public Transform Multiply(Transform right) => throw X.N();
        public static Transform Identity => throw X.N();
        public Transform Inverse => throw X.N();
    }

    public class Outline : APIObject
    {
        public Outline(XYZ minimumPoint, XYZ maximumPoint) { }
        public XYZ MinimumPoint => throw X.N(); public XYZ MaximumPoint => throw X.N();
    }

    public class CurveLoop { }

    public class Reference { public Reference(Element e) { } public ElementId ElementId => throw X.N(); public XYZ GlobalPoint => throw X.N(); }

    public class TransformWithBoundary : IDisposable
    {
        public Transform GetModelToProjectionTransform() => throw X.N();
        public CurveLoop GetBoundary() => throw X.N();
        public void Dispose() { }
    }

    public class ViewCropRegionShapeManager : APIObject { public bool ShapeSet => throw X.N(); }

    public class Curve : APIObject { public XYZ GetEndPoint(int i) => throw X.N(); public XYZ Evaluate(double p, bool normalized) => throw X.N(); }
    public class Mesh : APIObject { }
    public class DocumentSet : APIObject, IEnumerable { public IEnumerator GetEnumerator() => throw X.N(); }
    public class OverrideGraphicSettings : APIObject
    {
        public static int InvalidPenNumber => throw X.N();
        public bool Halftone => throw X.N();
        public int ProjectionLineWeight => throw X.N();
        public Color ProjectionLineColor => throw X.N();
        public OverrideGraphicSettings SetHalftone(bool h) => throw X.N();
        public OverrideGraphicSettings SetProjectionLineWeight(int w) => throw X.N();
        public OverrideGraphicSettings SetProjectionLineColor(Color c) => throw X.N();
    }
    public class LocationPoint : Location { public XYZ Point => throw X.N(); }
    public enum TagOrientation { Horizontal, Vertical, AnyModelDirection }
    public enum FamilySource { Family, Project }
    public interface IFamilyLoadOptions
    {
        bool OnFamilyFound(bool familyInUse, out bool overwriteParameterValues);
        bool OnSharedFamilyFound(Family sharedFamily, bool familyInUse, out FamilySource source, out bool overwriteParameterValues);
    }
    public class Phase : Element { }
    public class PhaseArray : APIObject, IEnumerable { public IEnumerator GetEnumerator() => throw X.N(); public int Size => throw X.N(); }
    public class CategorySet : APIObject, IEnumerable
    {
        public bool Insert(Category c) => throw X.N();
        public bool Contains(Category c) => throw X.N();
        public IEnumerator GetEnumerator() => throw X.N();
    }
    public class ExternalDefinition : Definition { public Guid GUID => throw X.N(); }
    public class ExternalDefinitionCreationOptions
    {
        public ExternalDefinitionCreationOptions(string name, ForgeTypeId type) { }
        public bool Visible { get => throw X.N(); set => throw X.N(); }
        public string Description { get => throw X.N(); set => throw X.N(); }
    }
    public class Definitions : APIObject, IEnumerable
    {
        public Definition get_Item(string name) => throw X.N();
        public Definition Create(ExternalDefinitionCreationOptions o) => throw X.N();
        public IEnumerator GetEnumerator() => throw X.N();
    }
    public class DefinitionGroup : APIObject { public string Name => throw X.N(); public Definitions Definitions => throw X.N(); }
    public class DefinitionGroups : APIObject, IEnumerable
    {
        public DefinitionGroup get_Item(string name) => throw X.N();
        public DefinitionGroup Create(string name) => throw X.N();
        public IEnumerator GetEnumerator() => throw X.N();
    }
    public class DefinitionFile : APIObject { public DefinitionGroups Groups => throw X.N(); public string Filename => throw X.N(); }
    public static class GroupTypeId
    {
        public static ForgeTypeId IdentityData => throw X.N();
        public static ForgeTypeId Data => throw X.N();
        public static ForgeTypeId Text => throw X.N();
        public static ForgeTypeId General => throw X.N();
    }
    public class ViewSection : View { }
    public class SchedulableField : APIObject
    {
        public ScheduleFieldType FieldType => throw X.N();
        public string GetName(Document doc) => throw X.N();
    }
    public class ScheduleSortGroupField : APIObject
    {
        public ScheduleSortGroupField(ScheduleFieldId id) { }
        public bool ShowHeader { get => throw X.N(); set => throw X.N(); }
        public bool ShowFooter { get => throw X.N(); set => throw X.N(); }
    }
    public enum ScheduleFilterType { Equal, NotEqual, GreaterThan, GreaterThanOrEqual, LessThan, LessThanOrEqual, Contains, NotContains, BeginsWith, NotBeginsWith, EndsWith, NotEndsWith, HasParameter, HasValue, HasNoValue }
    public class ScheduleFilter : APIObject { public ScheduleFilter(ScheduleFieldId id, ScheduleFilterType t) { } }
    public class Line : Curve { public static Line CreateBound(XYZ a, XYZ b) => throw X.N(); }
    public class LocationCurve : Location { public Curve Curve { get => throw X.N(); set => throw X.N(); } }
    public class WorksetId { public int IntegerValue => throw X.N(); public static WorksetId InvalidWorksetId => throw X.N(); }
    public class DesignOption : Element { }
    public enum ConnectorType { Invalid = 0, End = 1, Curve = 2, Physical = 19, Logical = 64, BlankEnd = 129, AnyEnd = 131, MasterSurface = 256, NodeReference = 512, EndSurface = 1024, Reference = 2048 }
    public enum Domain { DomainUndefined, DomainHvac, DomainPiping, DomainElectrical, DomainCableTrayConduit }
    public class ConnectorSet : APIObject, IEnumerable
    {
        public int Size => throw X.N();
        public IEnumerator GetEnumerator() => throw X.N();
    }
    public class Connector : APIObject
    {
        public XYZ Origin => throw X.N();
        public Transform CoordinateSystem => throw X.N();
        public bool IsConnected => throw X.N();
        public ConnectorType ConnectorType => throw X.N();
        public Domain Domain => throw X.N();
        public Element Owner => throw X.N();
        public ConnectorSet AllRefs => throw X.N();
    }
    public class ConnectorManager : APIObject { public ConnectorSet Connectors => throw X.N(); }
    public class MEPCurveType : ElementType { public FamilySymbol Elbow => throw X.N(); public FamilySymbol Union => throw X.N(); }
    public class MEPCurve : Element
    {
        public ConnectorManager ConnectorManager => throw X.N();
        public Level ReferenceLevel => throw X.N();
        public double Diameter => throw X.N();
    }
    public enum CategoryType { Invalid, Model, Annotation, Internal, AnalyticalModel }
    public enum GraphicsStyleType { Projection, Cut }
    public enum BuiltInCategory { INVALID = -1, OST_TitleBlocks = -2000280, OST_VolumeOfInterest = -2006000, OST_Viewports = -2000510, OST_Rooms = -2000160, OST_MEPSpaces = -2003600, OST_Areas = -2003200, OST_Sheets = -2003100, OST_Views = -2000279, OST_Lines = -2000051, OST_ProjectInformation = -2003101, OST_KeynoteTags = -2005004, OST_Materials = -2000700, OST_PlanRegion = -2000191, OST_MultiCategoryTags = -2005020 }
    public enum BuiltInParameter { INVALID = -1, VIEW_SCALE_PULLDOWN_METRIC = -1005150, VIEW_SCALE = -1005151, VIEW_DISCIPLINE = -1005152, VIEWER_VOLUME_OF_INTEREST_CROP = -1005153, VIEWER_CROP_REGION = -1005154, SHEET_WIDTH = -1005155, SHEET_HEIGHT = -1005156, VIEW_DESCRIPTION = -1005157, ALL_MODEL_MARK = -1001203, ELEM_TYPE_PARAM = -1002052, ELEM_FAMILY_AND_TYPE_PARAM = -1002051, ELEM_FAMILY_PARAM = -1002053, SYMBOL_ID_PARAM = -1002050, KEY_VALUE = -1010106, KEY_SOURCE_PARAM = -1010107, KEYNOTE_PARAM = -1002002, RBS_CONDUIT_DIAMETER_PARAM = -1140106, RBS_CONDUIT_OUTER_DIAM_PARAM = -1140105, ELEM_PARTITION_PARAM = -1002067, PHASE_CREATED = -1012101, LEVEL_IS_BUILDING_STORY = -1007111, PLAN_VIEW_RANGE = -1007339, VIEWPORT_DETAIL_NUMBER = -1005158, ROOM_NAME = -1006917 }
    public enum ViewType { Undefined, FloorPlan, CeilingPlan, Elevation, ThreeD, Schedule, DrawingSheet, ProjectBrowser, Report, DraftingView, Legend, SystemBrowser, EngineeringPlan, AreaPlan, Section, Detail, CostReport, LoadsReport, PresureLossReport, ColumnSchedule, PanelSchedule, Walkthrough, Rendering, SystemsAnalysisReport, Internal }
    public enum TemporaryViewMode { RevealHiddenElements, TemporaryHideIsolate, WorksharingDisplay, RevealConstraints, TemporaryViewProperties }
    public enum CheckoutStatus { OwnedByCurrentUser, OwnedByOtherUser, NotOwned }
    public enum ModelUpdatesStatus { CurrentWithCentral, NotYetInCentral, UpdatedInCentral, DeletedInCentral }
    public enum TransactionStatus { Uninitialized, Started, RolledBack, Committed, Pending, Error, Proceed }
    public enum FailureSeverity { None, Warning, Error, DocumentCorruption }
    public enum FailureProcessingResult { Continue, ProceedWithRollBack, ProceedWithCommit, WaitForUserInput }
    public enum SectionType { None = -1, Header = 0, Body = 1, Summary = 2, Footer = 3 }
    public enum ScheduleFieldType { Instance, ElementType, Count, ViewBased, Formula, Percentage, Room, FromRoom, ToRoom, ProjectInfo, Material, MaterialQuantity, RevitLinkInstance, RevitLinkType, StructuralMaterial, Space }

    public class Color : APIObject
    {
        public Color(byte r, byte g, byte b) { }
        public static Color InvalidColorValue => throw X.N();
        public bool IsValid => throw X.N();
        public byte Red => throw X.N();
        public byte Green => throw X.N();
        public byte Blue => throw X.N();
    }

    public class Definition : APIObject
    {
        public string Name => throw X.N();
        public ForgeTypeId GetDataType() => throw X.N();
    }

    public class InternalDefinition : Definition
    {
        public BuiltInParameter BuiltInParameter => throw X.N();
        public bool VariesAcrossGroups => throw X.N();
        public ElementId Id => throw X.N();
    }

    public class Parameter : APIObject
    {
        public Definition Definition => throw X.N();
        public bool IsShared => throw X.N();
        public Guid GUID => throw X.N();
        public ElementId Id => throw X.N();
        public StorageType StorageType => throw X.N();
        public override bool IsReadOnly => throw X.N();
        public bool UserModifiable => throw X.N();
        public bool HasValue => throw X.N();
        public string AsString() => throw X.N();
        public int AsInteger() => throw X.N();
        public double AsDouble() => throw X.N();
        public ElementId AsElementId() => throw X.N();
        public string AsValueString() => throw X.N();
        public bool Set(string v) => throw X.N();
        public bool Set(int v) => throw X.N();
        public bool Set(double v) => throw X.N();
        public bool Set(ElementId v) => throw X.N();
        public bool ClearValue() => throw X.N();
        public Element Element => throw X.N();
        public ElementId GetAssociatedGlobalParameter() => throw X.N();
    }

    public abstract class Binding : APIObject { }
    public abstract class ElementBinding : Binding { public CategorySet Categories => throw X.N(); }
    public class InstanceBinding : ElementBinding { }
    public class TypeBinding : ElementBinding { }

    public class DefinitionBindingMapIterator : APIObject
    {
        public Definition Key => throw X.N();
        public object Current => throw X.N();
        public bool MoveNext() => throw X.N();
        public void Reset() => throw X.N();
    }

    public class DefinitionBindingMap : APIObject
    {
        public DefinitionBindingMapIterator ForwardIterator() => throw X.N();
    }

    public class BindingMap : DefinitionBindingMap
    {
        public bool Insert(Definition d, Binding b, ForgeTypeId group) => throw X.N();
        public bool ReInsert(Definition d, Binding b, ForgeTypeId group) => throw X.N();
    }

    public class ParameterSet : APIObject, IEnumerable
    {
        public IEnumerator GetEnumerator() => throw X.N();
    }

    public class CategoryNameMap : APIObject, IEnumerable
    {
        public IEnumerator GetEnumerator() => throw X.N();
    }

    public class Categories : APIObject, IEnumerable
    {
        public IEnumerator GetEnumerator() => throw X.N();
    }

    public class Settings : APIObject
    {
        public Categories Categories => throw X.N();
    }

    public class Material : Element { }

    public class Category : APIObject
    {
        public ElementId Id => throw X.N();
        public string Name => throw X.N();
        public Category Parent => throw X.N();
        public CategoryType CategoryType => throw X.N();
        public bool AllowsBoundParameters => throw X.N();
        public CategoryNameMap SubCategories => throw X.N();
        public Color LineColor => throw X.N();
        public Material Material => throw X.N();
        public int? GetLineWeight(GraphicsStyleType t) => throw X.N();
        public ElementId GetLinePatternId(GraphicsStyleType t) => throw X.N();
        public static Category GetCategory(Document doc, ElementId id) => throw X.N();
        public static Category GetCategory(Document doc, BuiltInCategory c) => throw X.N();
    }

    public class Location : APIObject { }

    public class Element : IDisposable
    {
        public ElementId Id => throw X.N();
        public string UniqueId => throw X.N();
        public Category Category => throw X.N();
        public virtual string Name { get => throw X.N(); set => throw X.N(); }
        public Document Document => throw X.N();
        public ElementId GroupId => throw X.N();
        public Location Location => throw X.N();
        public ParameterSet Parameters => throw X.N();
        public ElementId GetTypeId() => throw X.N();
        public Parameter get_Parameter(BuiltInParameter p) => throw X.N();
        public Parameter get_Parameter(Guid g) => throw X.N();
        public Parameter get_Parameter(Definition d) => throw X.N();
        public Parameter LookupParameter(string name) => throw X.N();
        public IList<Parameter> GetOrderedParameters() => throw X.N();
        public bool Pinned { get => throw X.N(); set => throw X.N(); }
        public ElementId OwnerViewId => throw X.N();
        public ElementId LevelId => throw X.N();
        public bool IsExternalFileReference() => throw X.N();
        public ElementId ChangeTypeId(ElementId typeId) => throw X.N();
        public Autodesk.Revit.DB.ExtensibleStorage.Entity GetEntity(Autodesk.Revit.DB.ExtensibleStorage.Schema schema) => throw X.N();
        public void SetEntity(Autodesk.Revit.DB.ExtensibleStorage.Entity entity) => throw X.N();
        public BoundingBoxXYZ get_BoundingBox(View view) => throw X.N();
        public bool IsValidObject => throw X.N();
        public DesignOption DesignOption => throw X.N();
        public WorksetId WorksetId => throw X.N();
        public void Dispose() { }
    }

    public class Level : Element { public double Elevation => throw X.N(); public double ProjectElevation => throw X.N(); }

    public class Grid : Element { public Curve Curve => throw X.N(); public bool IsCurved => throw X.N(); }

    public class SketchPlane : Element { }
    public class CurveElement : Element { }
    public class ModelCurve : CurveElement { }
    public class DetailCurve : CurveElement { }

    public class ViewFamilyType : ElementType { public ViewFamily ViewFamily => throw X.N(); }

    public class ElementType : Element
    {
        public string FamilyName => throw X.N();
    }

    public class FamilySymbol : ElementType
    {
        public Family Family => throw X.N();
        public bool IsActive => throw X.N();
        public void Activate() => throw X.N();
    }

    public class Instance : Element { public Transform GetTransform() => throw X.N(); }

    public class MEPModel : APIObject { public ConnectorManager ConnectorManager => throw X.N(); }
    public class FamilyInstance : Instance
    {
        public FamilySymbol Symbol => throw X.N();
        public MEPModel MEPModel => throw X.N();
        public Autodesk.Revit.DB.Architecture.Room get_Room(Phase p) => throw X.N();
        public Autodesk.Revit.DB.Mechanical.Space get_Space(Phase p) => throw X.N();
    }

    public class Family : Element
    {
        public Category FamilyCategory => throw X.N();
        public bool IsInPlace => throw X.N();
        public bool IsEditable => throw X.N();
        public ISet<ElementId> GetFamilySymbolIds() => throw X.N();
    }

    public class ProjectInfo : Element { public string Number => throw X.N(); }
    public class LinePatternElement : Element { public static ElementId GetSolidPatternId() => throw X.N(); }

    public class ParameterElement : Element
    {
        public InternalDefinition GetDefinition() => throw X.N();
    }

    public class SharedParameterElement : ParameterElement
    {
        public Guid GuidValue => throw X.N();
    }

    public class SpatialElement : Element
    {
        public string Number => throw X.N();
        public Level Level => throw X.N();
        public double Area => throw X.N();
    }

    public class AreaScheme : Element { }
    public class Area : SpatialElement { public AreaScheme AreaScheme => throw X.N(); }
    public class ElevationMarker : Element { }
    public class ReferencePlane : Element { }
    public class RevitLinkType : ElementType
    {
        public bool IsNestedLink => throw X.N();
        public ElementId GetRootId() => throw X.N();
    }
    public class CADLinkType : ElementType { }
    public class ImportInstance : Instance { public bool IsLinked => throw X.N(); }
    public class ImageType : ElementType { }
    public class ImageInstance : Element { }

    public static class DocumentValidation
    {
        public static bool CanDeleteElement(Document document, ElementId elementId) => throw X.N();
    }

    public class StartingViewSettings : Element
    {
        public static StartingViewSettings GetStartingViewSettings(Document doc) => throw X.N();
        public ElementId ViewId { get => throw X.N(); set => throw X.N(); }
    }

    public class View : Element
    {
        public ViewType ViewType => throw X.N();
        public bool IsTemplate => throw X.N();
        public bool CanUseTemporaryVisibilityModes() => throw X.N();
        public void IsolateElementsTemporary(ICollection<ElementId> ids) => throw X.N();
        public void DisableTemporaryViewMode(TemporaryViewMode mode) => throw X.N();
        public int Scale { get => throw X.N(); set => throw X.N(); }
        public ElementId ViewTemplateId { get => throw X.N(); set => throw X.N(); }
        public bool IsValidViewTemplate(ElementId templateId) => throw X.N();
        public ICollection<ElementId> GetTemplateParameterIds() => throw X.N();
        public ICollection<ElementId> GetNonControlledTemplateParameterIds() => throw X.N();
        public ElementId GetPrimaryViewId() => throw X.N();
        public bool IsTemporaryViewPropertiesModeEnabled() => throw X.N();
        public bool CanCategoryBeHidden(ElementId id) => throw X.N();
        public bool GetCategoryHidden(ElementId id) => throw X.N();
        public void SetCategoryHidden(ElementId id, bool hide) => throw X.N();
        public OverrideGraphicSettings GetCategoryOverrides(ElementId id) => throw X.N();
        public void SetCategoryOverrides(ElementId id, OverrideGraphicSettings o) => throw X.N();
        public bool CanViewBeDuplicated(ViewDuplicateOption o) => throw X.N();
        public ElementId Duplicate(ViewDuplicateOption o) => throw X.N();
        public bool CropBoxActive { get => throw X.N(); set => throw X.N(); }
        public ViewCropRegionShapeManager GetCropRegionShapeManager() => throw X.N();
        public IList<TransformWithBoundary> GetModelToProjectionTransforms() => throw X.N();
        public SketchPlane SketchPlane => throw X.N();
        public BoundingBoxXYZ CropBox { get => throw X.N(); set => throw X.N(); }
        public XYZ ViewDirection => throw X.N();
        public XYZ RightDirection => throw X.N();
        public XYZ UpDirection => throw X.N();
    }

    public class BoundingBoxXYZ : APIObject
    {
        public XYZ Min { get => throw X.N(); set => throw X.N(); }
        public XYZ Max { get => throw X.N(); set => throw X.N(); }
        public Transform Transform { get => throw X.N(); set => throw X.N(); }
        public bool Enabled { get => throw X.N(); set => throw X.N(); }
    }

    public class View3D : View
    {
        public bool IsPerspective => throw X.N();
        public static View3D CreateIsometric(Document doc, ElementId viewFamilyTypeId) => throw X.N();
    }

    public enum PlanViewPlane { TopClipPlane, CutPlane, BottomClipPlane, UnderlayBottom, ViewDepthPlane }

    public class PlanViewRange : APIObject
    {
        public static ElementId Current => throw X.N();
        public static ElementId LevelAbove => throw X.N();
        public static ElementId LevelBelow => throw X.N();
        public static ElementId Unlimited => throw X.N();
        public ElementId GetLevelId(PlanViewPlane plane) => throw X.N();
        public double GetOffset(PlanViewPlane plane) => throw X.N();
    }

    public enum DisplayStyle { Undefined = -1, Wireframe = 0, HLR = 1, Shading = 2, ShadingWithEdges = 3, Rendering = 4, Realistic = 5, FlatColors = 6, RealisticWithEdges = 7 }

    public class ColorWithTransparency : APIObject
    {
        public ColorWithTransparency(uint red, uint green, uint blue, uint transparency) { }
    }

    public class ViewPlan : View
    {
        public static ViewPlan Create(Document doc, ElementId viewFamilyTypeId, ElementId levelId) => throw X.N();
        public Level GenLevel => throw X.N();
        public AreaScheme AreaScheme => throw X.N();
        public PlanViewRange GetViewRange() => throw X.N();
    }

    public class ViewSheet : View
    {
        public static ViewSheet Create(Document doc, ElementId titleBlockTypeId) => throw X.N();
        public string SheetNumber { get => throw X.N(); set => throw X.N(); }
        public bool IsPlaceholder => throw X.N();
        public ISet<ElementId> GetAllPlacedViews() => throw X.N();
        public ISet<ElementId> GetAllViewports() => throw X.N();
    }

    public class Viewport : Element
    {
        public static Viewport Create(Document doc, ElementId sheetId, ElementId viewId, XYZ point) => throw X.N();
        public static bool CanAddViewToSheet(Document doc, ElementId sheetId, ElementId viewId) => throw X.N();
        public ElementId ViewId => throw X.N();
        public ElementId SheetId => throw X.N();
        public XYZ GetBoxCenter() => throw X.N();
        public void SetBoxCenter(XYZ p) => throw X.N();
        public Outline GetBoxOutline() => throw X.N();
        public Transform GetProjectionToSheetTransform() => throw X.N();
        public ViewportRotation Rotation { get => throw X.N(); set => throw X.N(); }
        public XYZ LabelOffset { get => throw X.N(); set => throw X.N(); }
        public double LabelLineLength { get => throw X.N(); set => throw X.N(); }
        public Outline GetLabelOutline() => throw X.N();
    }

    public class TableSectionData : APIObject
    {
        public int FirstRowNumber => throw X.N();
        public int FirstColumnNumber => throw X.N();
        public int NumberOfRows => throw X.N();
        public int NumberOfColumns => throw X.N();
    }

    public class TableData : APIObject
    {
        public TableSectionData GetSectionData(SectionType t) => throw X.N();
    }

    public class TableView : View
    {
        public TableData GetTableData() => throw X.N();
        public string GetCellText(SectionType sectionType, int row, int column) => throw X.N();
    }

    public class ScheduleFieldId { }

    public class ScheduleField : APIObject
    {
        public bool IsHidden => throw X.N();
        public bool IsCalculatedField => throw X.N();
        public bool IsCombinedParameterField => throw X.N();
        public ScheduleFieldType FieldType => throw X.N();
        public string ColumnHeading => throw X.N();
        public ElementId ParameterId => throw X.N();
        public string GetName() => throw X.N();
        public ScheduleFieldId FieldId => throw X.N();
    }

    public class ScheduleDefinition : APIObject
    {
        public bool IsItemized { get => throw X.N(); set => throw X.N(); }
        public bool IsFilteredBySheet => throw X.N();
        public bool HasEmbeddedSchedule => throw X.N();
        public bool IncludeLinkedFiles => throw X.N();
        public bool IsKeySchedule => throw X.N();
        public bool IsMaterialTakeoff => throw X.N();
        public bool ShowHeaders => throw X.N();
        public ElementId CategoryId => throw X.N();
        public ElementId FamilyId => throw X.N();
        public int GetFieldCount() => throw X.N();
        public ScheduleField GetField(int index) => throw X.N();
        public ScheduleField GetField(ScheduleFieldId id) => throw X.N();
        public IList<ScheduleFieldId> GetFieldOrder() => throw X.N();
        public void ClearSortGroupFields() => throw X.N();
        public void RemoveField(ScheduleFieldId id) => throw X.N();
        public IList<SchedulableField> GetSchedulableFields() => throw X.N();
        public ScheduleField AddField(SchedulableField f) => throw X.N();
        public void AddSortGroupField(ScheduleSortGroupField f) => throw X.N();
        public void AddFilter(ScheduleFilter f) => throw X.N();
        public bool ShowGrandTotal { get => throw X.N(); set => throw X.N(); }
        public bool ShowGrandTotalTitle { get => throw X.N(); set => throw X.N(); }
        public bool ShowGrandTotalCount { get => throw X.N(); set => throw X.N(); }
    }

    public class ViewSchedule : TableView
    {
        public ScheduleDefinition Definition => throw X.N();
        public bool IsTitleblockRevisionSchedule => throw X.N();
        public bool IsInternalKeynoteSchedule => throw X.N();
        public static ViewSchedule CreateSchedule(Document doc, ElementId categoryId) => throw X.N();
    }

    public class ScheduleSheetInstance : Element
    {
        public ElementId ScheduleId => throw X.N();
        public bool IsTitleblockRevisionSchedule => throw X.N();
        public static ScheduleSheetInstance Create(Document document, ElementId viewSheetId, ElementId scheduleId, XYZ origin) => throw X.N();
        public XYZ Point { get => throw X.N(); set => throw X.N(); }
    }

    public class RevitLinkInstance : Instance
    {
        public Document GetLinkDocument() => throw X.N();
        public Transform GetTotalTransform() => throw X.N();
    }

    public class ModelPath : APIObject
    {
        public Guid GetProjectGUID() => throw X.N();
        public Guid GetModelGUID() => throw X.N();
    }

    public static class ModelPathUtils
    {
        public static string ConvertModelPathToUserVisiblePath(ModelPath p) => throw X.N();
        public static ModelPath ConvertUserVisiblePathToModelPath(string p) => throw X.N();
    }

    public class FormatOptions : APIObject
    {
        public ForgeTypeId GetUnitTypeId() => throw X.N();
        public ForgeTypeId GetSymbolTypeId() => throw X.N();
    }

    public class Units : APIObject
    {
        public FormatOptions GetFormatOptions(ForgeTypeId specTypeId) => throw X.N();
    }

    public static class UnitUtils
    {
        public static double ConvertToInternalUnits(double value, ForgeTypeId unitTypeId) => throw X.N();
        public static double ConvertFromInternalUnits(double value, ForgeTypeId unitTypeId) => throw X.N();
        public static bool IsUnit(ForgeTypeId typeId) => throw X.N();
        public static bool IsMeasurableSpec(ForgeTypeId specTypeId) => throw X.N();
    }

    public static class LabelUtils
    {
        public static string GetLabelForUnit(ForgeTypeId unitTypeId) => throw X.N();
        public static string GetLabelForSymbol(ForgeTypeId symbolTypeId) => throw X.N();
        public static string GetLabelForSpec(ForgeTypeId specTypeId) => throw X.N();
    }

    public class WorksharingTooltipInfo : APIObject
    {
        public string Owner => throw X.N();
    }

    public static class WorksharingUtils
    {
        public static CheckoutStatus GetCheckoutStatus(Document doc, ElementId id) => throw X.N();
        public static ModelUpdatesStatus GetModelUpdatesStatus(Document doc, ElementId id) => throw X.N();
        public static WorksharingTooltipInfo GetWorksharingTooltipInfo(Document doc, ElementId id) => throw X.N();
    }

    public class Document : APIObject
    {
        public string Title => throw X.N();
        public string PathName => throw X.N();
        public bool IsFamilyDocument => throw X.N();
        public bool IsWorkshared => throw X.N();
        public bool IsDetached => throw X.N();
        public bool IsModelInCloud => throw X.N();
        public bool IsModifiable => throw X.N();
        public override bool IsReadOnly => throw X.N();
        public ProjectInfo ProjectInformation => throw X.N();
        public Settings Settings => throw X.N();
        public Element GetElement(ElementId id) => throw X.N();
        public Element GetElement(string uniqueId) => throw X.N();
        public ModelPath GetCloudModelPath() => throw X.N();
        public ModelPath GetWorksharingCentralModelPath() => throw X.N();
        public Units GetUnits() => throw X.N();
        public ElementId GetDefaultElementTypeId(ElementTypeGroup g) => throw X.N();
        public void Regenerate() => throw X.N();
        public BindingMap ParameterBindings => throw X.N();
        public ICollection<ElementId> Delete(ElementId id) => throw X.N();
        public ICollection<ElementId> Delete(ICollection<ElementId> ids) => throw X.N();
        public Autodesk.Revit.Creation.Document Create => throw X.N();
        public Autodesk.Revit.ApplicationServices.Application Application => throw X.N();
        public ElementId GetDefaultFamilyTypeId(ElementId categoryId) => throw X.N();
        public bool IsValidObject => throw X.N();
        public PhaseArray Phases => throw X.N();
        public Autodesk.Revit.DB.Architecture.Room GetRoomAtPoint(XYZ p) => throw X.N();
        public Autodesk.Revit.DB.Architecture.Room GetRoomAtPoint(XYZ p, Phase phase) => throw X.N();
        public Autodesk.Revit.DB.Mechanical.Space GetSpaceAtPoint(XYZ p) => throw X.N();
        public Autodesk.Revit.DB.Mechanical.Space GetSpaceAtPoint(XYZ p, Phase phase) => throw X.N();
        public bool LoadFamily(string path, IFamilyLoadOptions o, out Family family) => throw X.N();
    }

    public enum ExternalResourceLoadStatus { Uninitialized, Failure, Success, ResourceAlreadyCurrent }
    public class KeyBasedTreeEntriesLoadResults : APIObject
    {
        public KeyBasedTreeEntriesLoadResults() { }
        public IList<string> GetFailureMessages() => throw X.N();
    }
    public class KeyBasedTreeEntryTable : Element
    {
        public ExternalResourceLoadStatus Reload(KeyBasedTreeEntriesLoadResults r) => throw X.N();
    }
    public class KeynoteTable : KeyBasedTreeEntryTable
    {
        public static KeynoteTable GetKeynoteTable(Document doc) => throw X.N();
    }
    public class IndependentTag : Element
    {
        public bool IsMaterialTag => throw X.N();
        public ICollection<ElementId> GetTaggedLocalElementIds() => throw X.N();
        public string TagText => throw X.N();
        public static IndependentTag Create(Document doc, ElementId symbolId, ElementId ownerViewId, Reference r, bool addLeader, TagOrientation o, XYZ p) => throw X.N();
    }

    public abstract class ElementFilter : APIObject { }
    public class ElementMulticategoryFilter : ElementFilter { public ElementMulticategoryFilter(ICollection<ElementId> ids) { } public ElementMulticategoryFilter(ICollection<BuiltInCategory> c) { } }
    public class ElementCategoryFilter : ElementFilter { public ElementCategoryFilter(ElementId id) { } }

    public class FilteredElementCollector : IEnumerable<Element>
    {
        public FilteredElementCollector(Document doc) { }
        public FilteredElementCollector(Document doc, ElementId viewId) { }
        public FilteredElementCollector(Document doc, ICollection<ElementId> ids) { }
        public FilteredElementCollector WhereElementIsNotElementType() => throw X.N();
        public FilteredElementCollector WhereElementIsElementType() => throw X.N();
        public FilteredElementCollector WherePasses(ElementFilter f) => throw X.N();
        public FilteredElementCollector OfClass(Type t) => throw X.N();
        public FilteredElementCollector OfCategory(BuiltInCategory c) => throw X.N();
        public IEnumerator<Element> GetEnumerator() => throw X.N();
        IEnumerator IEnumerable.GetEnumerator() => throw X.N();
        public int GetElementCount() => throw X.N();
        public IList<Element> ToElements() => throw X.N();
    }

    public class FailureMessageAccessor : IDisposable
    {
        public FailureSeverity GetSeverity() => throw X.N();
        public string GetDescriptionText() => throw X.N();
        public void Dispose() { }
    }

    public class FailuresAccessor : IDisposable
    {
        public IList<FailureMessageAccessor> GetFailureMessages() => throw X.N();
        public void DeleteWarning(FailureMessageAccessor m) => throw X.N();
        public void Dispose() { }
    }

    public interface IFailuresPreprocessor
    {
        FailureProcessingResult PreprocessFailures(FailuresAccessor failuresAccessor);
    }

    public class FailureHandlingOptions : IDisposable
    {
        public FailureHandlingOptions SetFailuresPreprocessor(IFailuresPreprocessor p) => throw X.N();
        public FailureHandlingOptions SetClearAfterRollback(bool v) => throw X.N();
        public void Dispose() { }
    }

    public class Transaction : IDisposable
    {
        public Transaction(Document doc, string name) { }
        public TransactionStatus Start() => throw X.N();
        public TransactionStatus Commit() => throw X.N();
        public TransactionStatus RollBack() => throw X.N();
        public FailureHandlingOptions GetFailureHandlingOptions() => throw X.N();
        public void SetFailureHandlingOptions(FailureHandlingOptions o) => throw X.N();
        public string GetName() => throw X.N();
        public void Dispose() { }
    }

    public class SubTransaction : IDisposable
    {
        public SubTransaction(Document doc) { }
        public TransactionStatus Start() => throw X.N();
        public TransactionStatus Commit() => throw X.N();
        public TransactionStatus RollBack() => throw X.N();
        public void Dispose() { }
    }

    public class TransactionGroup : IDisposable
    {
        public TransactionGroup(Document doc, string name) { }
        public TransactionStatus Start() => throw X.N();
        public TransactionStatus Assimilate() => throw X.N();
        public TransactionStatus RollBack() => throw X.N();
        public void Dispose() { }
    }
}

namespace Autodesk.Revit.DB.ExtensibleStorage
{
    using System;
    public enum AccessLevel { Public, Vendor, Application }
    public class Schema
    {
        public static Schema Lookup(Guid g) => throw new NotImplementedException();
    }
    public class FieldBuilder { }
    public class SchemaBuilder
    {
        public SchemaBuilder(Guid g) { }
        public SchemaBuilder SetSchemaName(string n) => throw new NotImplementedException();
        public SchemaBuilder SetDocumentation(string d) => throw new NotImplementedException();
        public SchemaBuilder SetReadAccessLevel(AccessLevel a) => throw new NotImplementedException();
        public SchemaBuilder SetWriteAccessLevel(AccessLevel a) => throw new NotImplementedException();
        public FieldBuilder AddSimpleField(string name, Type t) => throw new NotImplementedException();
        public Schema Finish() => throw new NotImplementedException();
    }
    public class Entity
    {
        public Entity(Schema s) { }
        public bool IsValid() => throw new NotImplementedException();
        public T Get<T>(string field) => throw new NotImplementedException();
        public void Set<T>(string field, T value) => throw new NotImplementedException();
    }
}

namespace Autodesk.Revit.UI.Selection
{
    using Autodesk.Revit.DB;
    public enum ObjectType { Nothing, Element, PointOnElement, Edge, Face, LinkedElement, Subelement }
    public interface ISelectionFilter
    {
        bool AllowElement(Element elem);
        bool AllowReference(Reference reference, XYZ position);
    }
    public class Selection
    {
        public Reference PickObject(ObjectType t, ISelectionFilter f, string prompt) => throw new NotImplementedException();
        public IList<Reference> PickObjects(ObjectType t, ISelectionFilter f, string prompt) => throw new NotImplementedException();
        public XYZ PickPoint(string prompt) => throw new NotImplementedException();
        public ICollection<ElementId> GetElementIds() => throw new NotImplementedException();
        public void SetElementIds(ICollection<ElementId> ids) => throw new NotImplementedException();
    }
}

namespace Autodesk.Revit.UI
{
    using Autodesk.Revit.DB;

    public class UIDocument
    {
        public Document Document => throw new NotImplementedException();
        public View ActiveView => throw new NotImplementedException();
        public Selection.Selection Selection => throw new NotImplementedException();
        public void ShowElements(ICollection<ElementId> ids) => throw new NotImplementedException();
        public void ShowElements(ElementId id) => throw new NotImplementedException();
        public void RequestViewChange(View v) => throw new NotImplementedException();
        public void RefreshActiveView() => throw new NotImplementedException();
        public IList<UIView> GetOpenUIViews() => throw new NotImplementedException();
    }

    public class UIView : IDisposable
    {
        public ElementId ViewId => throw new NotImplementedException();
        public void Close() => throw new NotImplementedException();
        public void Dispose() { }
    }

    public enum PostableCommand { UserKeynote, ElementKeynote, MaterialKeynote }
    public class RevitCommandId
    {
        public static RevitCommandId LookupPostableCommandId(PostableCommand c) => throw new NotImplementedException();
    }

    public class UIApplication
    {
        public event EventHandler<Autodesk.Revit.UI.Events.IdlingEventArgs> Idling { add { } remove { } }
        public event EventHandler<Autodesk.Revit.UI.Events.ViewActivatedEventArgs> ViewActivated { add { } remove { } }
        public event EventHandler<Autodesk.Revit.UI.Events.DialogBoxShowingEventArgs> DialogBoxShowing { add { } remove { } }
        public void PostCommand(RevitCommandId id) => throw new NotImplementedException();
        public bool CanPostCommand(RevitCommandId id) => throw new NotImplementedException();
        public UIDocument ActiveUIDocument => throw new NotImplementedException();
        public Autodesk.Revit.ApplicationServices.Application Application => throw new NotImplementedException();
    }

    public enum ExternalEventRequest { Accepted, Pending, Denied, TimedOut }

    public interface IExternalEventHandler
    {
        void Execute(UIApplication app);
        string GetName();
    }

    public class ExternalEvent : IDisposable
    {
        public static ExternalEvent Create(IExternalEventHandler handler) => throw new NotImplementedException();
        public ExternalEventRequest Raise() => throw new NotImplementedException();
        public bool IsPending => throw new NotImplementedException();
        public void Dispose() { }
    }
}


namespace Autodesk.Revit.DB.Electrical
{
    using Autodesk.Revit.DB;
    public class PanelScheduleView : TableView { }
    public class PanelScheduleTemplate : Element { }
    public class PanelScheduleSheetInstance : Element { public ElementId ScheduleId => throw new System.NotImplementedException(); }
    public class ElectricalSystem : Element { }
    public class ConduitType : MEPCurveType { public bool IsWithFitting => throw new System.NotImplementedException(); }
    public class Conduit : MEPCurve
    {
        public static Conduit Create(Document document, ElementId conduitTypeId, XYZ startPoint, XYZ endPoint, ElementId levelId) => throw new System.NotImplementedException();
    }
}

namespace Autodesk.Revit.DB.Events
{
    using System;
    using System.Collections.Generic;
    using Autodesk.Revit.DB;
    public class DocumentChangedEventArgs : EventArgs
    {
        public Document GetDocument() => throw new NotImplementedException();
        public ICollection<ElementId> GetAddedElementIds() => throw new NotImplementedException();
        public ICollection<ElementId> GetModifiedElementIds() => throw new NotImplementedException();
        public ICollection<ElementId> GetDeletedElementIds() => throw new NotImplementedException();
    }
    public class DocumentClosingEventArgs : EventArgs
    {
        public Document Document => throw new NotImplementedException();
    }
}

namespace Autodesk.Revit.UI.Events
{
    using System;
    public class IdlingEventArgs : EventArgs { }
    public class ViewActivatedEventArgs : EventArgs
    {
        public Autodesk.Revit.DB.View CurrentActiveView => throw new NotImplementedException();
        public Autodesk.Revit.DB.View PreviousActiveView => throw new NotImplementedException();
        public Autodesk.Revit.DB.Document Document => throw new NotImplementedException();
    }
    public class DialogBoxShowingEventArgs : EventArgs
    {
        public string DialogId => throw new NotImplementedException();
        public bool Cancellable => throw new NotImplementedException();
        public void Cancel() => throw new NotImplementedException();
        public bool OverrideResult(int result) => throw new NotImplementedException();
    }
}

namespace Autodesk.Revit.DB.ExternalService
{
    using System;
    using System.Collections.Generic;
    public class ExternalServiceId { }
    public static class ExternalServices
    {
        public static class BuiltInExternalServices
        {
            public static ExternalServiceId DirectContext3DService => throw new NotImplementedException();
        }
    }
    public interface IExternalServer
    {
        Guid GetServerId();
        ExternalServiceId GetServiceId();
        string GetName();
        string GetVendorId();
        string GetDescription();
    }
    public class ExternalService
    {
        public void AddServer(IExternalServer server) => throw new NotImplementedException();
        public void RemoveServer(Guid serverId) => throw new NotImplementedException();
        public bool IsRegisteredServerId(Guid serverId) => throw new NotImplementedException();
    }
    public class MultiServerService : ExternalService
    {
        public IList<Guid> GetActiveServerIds() => throw new NotImplementedException();
        public void SetActiveServers(IList<Guid> serverIds) => throw new NotImplementedException();
    }
    public static class ExternalServiceRegistry
    {
        public static ExternalService GetService(ExternalServiceId serviceId) => throw new NotImplementedException();
    }
}

namespace Autodesk.Revit.DB.DirectContext3D
{
    using System;
    using Autodesk.Revit.DB;
    using Autodesk.Revit.DB.ExternalService;
    public interface IDirectContext3DServer : IExternalServer
    {
        string GetApplicationId();
        string GetSourceId();
        bool UsesHandles();
        bool CanExecute(View dBView);
        Outline GetBoundingBox(View dBView);
        bool UseInTransparentPass(View dBView);
        void RenderScene(View dBView, DisplayStyle displayStyle);
    }
    public enum VertexFormatBits { Position = 1, PositionNormal = 3, PositionColored = 5, PositionNormalColored = 7 }
    public enum PrimitiveType { TriangleList, LineList, PointList }
    public class VertexFormat : IDisposable { public VertexFormat(VertexFormatBits bits) { } public void Dispose() { } }
    public class EffectInstance : IDisposable { public EffectInstance(VertexFormatBits bits) { } public void Dispose() { } }
    public class VertexPositionColored
    {
        public VertexPositionColored(XYZ position, ColorWithTransparency color) { }
        public static int GetSizeInFloats() => throw new NotImplementedException();
    }
    public class VertexStreamPositionColored { public void AddVertex(VertexPositionColored vertex) => throw new NotImplementedException(); }
    public class VertexBuffer : IDisposable
    {
        public VertexBuffer(int sizeInFloats) { }
        public void Map(int sizeInFloats) => throw new NotImplementedException();
        public void Unmap() => throw new NotImplementedException();
        public bool IsValid() => throw new NotImplementedException();
        public VertexStreamPositionColored GetVertexStreamPositionColored() => throw new NotImplementedException();
        public void Dispose() { }
    }
    public class IndexTriangle { public IndexTriangle(int index0, int index1, int index2) { } public static int GetSizeInShortInts() => throw new NotImplementedException(); }
    public class IndexLine { public IndexLine(int index0, int index1) { } public static int GetSizeInShortInts() => throw new NotImplementedException(); }
    public class IndexStreamTriangle { public void AddTriangle(IndexTriangle triangle) => throw new NotImplementedException(); }
    public class IndexStreamLine { public void AddLine(IndexLine line) => throw new NotImplementedException(); }
    public class IndexBuffer : IDisposable
    {
        public IndexBuffer(int sizeInShorts) { }
        public void Map(int sizeInShorts) => throw new NotImplementedException();
        public void Unmap() => throw new NotImplementedException();
        public bool IsValid() => throw new NotImplementedException();
        public IndexStreamTriangle GetIndexStreamTriangle() => throw new NotImplementedException();
        public IndexStreamLine GetIndexStreamLine() => throw new NotImplementedException();
        public void Dispose() { }
    }
    public static class DrawContext
    {
        public static bool IsTransparentPass() => throw new NotImplementedException();
        public static bool IsInterrupted() => throw new NotImplementedException();
        public static void FlushBuffer(VertexBuffer vertexBuffer, int vertexCount, IndexBuffer indexBuffer, int indexCount, VertexFormat vertexFormat, EffectInstance effectInstance, PrimitiveType primitiveType, int start, int primitiveCount) => throw new NotImplementedException();
    }
}

namespace Autodesk.Revit.DB.Architecture
{
    public class Room : Autodesk.Revit.DB.SpatialElement { }
}

namespace Autodesk.Revit.DB.Mechanical
{
    public class Space : Autodesk.Revit.DB.SpatialElement { public Zone Zone => throw new System.NotImplementedException(); }
    public class Zone : Autodesk.Revit.DB.Element { }
}

namespace Autodesk.Revit.Creation
{
    using Autodesk.Revit.DB;
    public class Application
    {
        public CategorySet NewCategorySet() => throw new System.NotImplementedException();
        public InstanceBinding NewInstanceBinding(CategorySet c) => throw new System.NotImplementedException();
    }
    public class Document
    {
        public FamilyInstance NewElbowFitting(Connector connector1, Connector connector2) => throw new System.NotImplementedException();
        public FamilyInstance NewUnionFitting(Connector connector1, Connector connector2) => throw new System.NotImplementedException();
    }
}

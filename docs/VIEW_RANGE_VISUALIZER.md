# View Range Visualizer

Fifth CausaFixIt tool (ribbon tab **CausaFixIt**, panel **Views**). It reads the main View Range of a plan and draws its four planes in the 3D views of the model:

| Plane | Default colour |
|---|---|
| Top | bright green `#00E640` |
| Cut | vivid red `#FF1A1A` |
| Bottom | electric blue `#0A6CFF` |
| View Depth | bright orange `#FF8C00` |

It is a display tool only. It never changes the View Range, never edits anything and adds no elements to the model. Nothing is stored in the RVT. Everything disappears when the document closes or Revit exits.

## 1. Use

1. Open the tool from **CausaFixIt › Views › View Range Visualizer**. The window is modeless.
2. Pick a plan in the list. The search box filters by name, plan type or level. **Use Active Plan** selects the active view when it is a supported plan.
3. Press **Show / Update**.
   - If the active view is a 3D view, the planes appear there.
   - If it is not, a dialog offers three choices:
     - open an existing 3D view (the view is not modified);
     - open the working 3D view `View Range Visualizer 3D`, created once if missing (one Undo step);
     - stay in the current view. The planes then appear when a 3D view is opened.
4. Use the table to adjust the display. Per plane, it has a show/hide box, a colour swatch (click it to pick a colour) and these columns:
   - Reference Level;
   - Offset (mm), from the reference level;
   - Elevation (mm), relative to the project internal origin;
   - Coincident.

   Colours, visibility and **Transparency** (0–90 %) apply immediately.
5. **Reset** removes the graphics from the current model and clears the source plan and its values. It works from any view and can be pressed twice safely. Colours and transparency are kept as preferences.

What does **not** reset anything:
- closing the window;
- switching between 3D, plans, sections, elevations, sheets or other 3D views;
- selecting another plan in the list;
- switching to another open model.

The source plan only changes when you pick another plan and press **Show / Update**, or press **Reset**.

**Supported views:** floor plans, ceiling plans, structural plans and area plans. Templates, sections, elevations, 3D views, drafting views and sheets are not listed.

## 2. What is shown

- **Level references** are read exactly as Revit stores them (`PlanViewRange.GetLevelId` / `GetOffset`):
  - a specific level;
  - `PlanViewRange.Current`, the associated level (`ViewPlan.GenLevel`);
  - `LevelAbove`;
  - `LevelBelow`;
  - `Unlimited`.

  No plane is assumed to use the associated level.
- **Elevation** = level `ProjectElevation` + offset, in mm from the project internal origin. It does not depend on the level type's Elevation Base.
- **Planes with no finite elevation are not drawn.** This covers Unlimited, a missing level, no level above or below, and a non-finite value. The table shows the condition instead of a number, and nothing is invented.
- **Level Above / Level Below** resolve to the nearest level above or below the associated level. Only levels with *Building Story* set are considered, or all levels if none has it set. This must be confirmed in Revit (§6).
- **View template:** when the plan's template controls the View Range, the template's range is read and a note says so.
- **Plan Regions:** when the plan has them, the window shows how many. Only the main View Range is drawn.
- **Coincident planes** keep their real values. The table marks them with `= Cut`, `= Bottom` and so on (tolerance 0.5 mm).

## 3. Graphics: DirectContext3D

Planes are drawn with Revit's **DirectContext3D** service through one `IDirectContext3DServer` per Revit session (`CausaFix.Revit/ViewRange/ViewRangeDrawServer.cs`):

- **No model elements** are created: no DirectShape, model lines or anything else. There is nothing to purge, nothing goes into the RVT, and undo/redo is not affected.
- The server draws only:
  - in 3D views (`View3D`, not templates);
  - of a document whose session has a source plan;
  - from that document's own state.
- Faces use `PositionColored` vertices with `ColorWithTransparency` and are drawn in the transparent pass. With 0 % transparency they are drawn in the opaque pass. Edges are opaque line lists.
- Faces are emitted with both windings, so they are visible from above and below.
- **Z-fighting:** planes closer than 25 mm would compete for the same pixels. Such a group is drawn as interleaved bands (6 per plane):
  - the extent is cut into strips along its first edge;
  - each strip belongs to one plane and sits at that plane's real elevation;
  - strips never overlap in plan, so nothing flickers and every colour remains visible;
  - no plane is moved.
- **Restoration:**
  - The state lives in memory, per document (`VisualizerSessionStore`), separate from the graphics.
  - The GPU buffers are rebuilt from the state whenever its revision changes, and Revit asks the server again every time it draws a 3D view.
  - On *ViewActivated* the window refreshes, and a pending model change is re-read.
- The **horizontal extent** is computed when the plan is read, so it stays stable while you navigate:
  - **Crop region on:** the crop box, through its transform, so rotated plans work. A non-rectangular crop uses its bounding rectangle.
  - **Crop region off:** the union of the model elements shown in the plan, in the plan's frame. Absurd or non-finite boxes are ignored, the farthest 2 % on each side are trimmed, a margin is added, and the maximum is 3 km. If no elements are found, the size of the inactive crop region is used, and failing that, a 30 m square at the internal origin.

## 4. Session, events and documents

`ViewRangeController` (one per Revit session) holds:

- one `RevitDispatcher` (ExternalEvent) for every request from the window and for deferred refreshes;
- the per-document sessions;
- the draw server.

It subscribes once to `UIApplication.ViewActivated`, `Application.DocumentChanged` and `Application.DocumentClosing`. It never subscribes twice and never subscribes per window. Opening and closing the window only adds and removes the view model's handler of `Changed`.

| Event | Effect |
|---|---|
| View activated | Updates the 3D view name; re-reads if the model changed; never resets |
| Model change touching the source plan, its view template, a level, or a new level or Plan Region of the plan | Marks the session stale and re-reads it at the next valid API context (ExternalEvent) |
| Source plan deleted | Graphics removed, plan and values cleared; colours kept; message in the window |
| Document closing | That document's session and buffers are discarded |
| Another document activated | The window shows that document's own session |

Documents are identified by a runtime id assigned on first use and matched with `Document.Equals`, so Save As keeps the session.

## 5. Code

| Layer | Files |
|---|---|
| Logic (no Revit/WPF, tested) | `src/CausaFix.ViewRange/Model/ViewRangeModel.cs`, `ViewRangeMath.cs` (resolution, coincidence, mm, extents), `Geometry/PlaneMesh.cs` (mesh and bands), `Execution/ViewRangeGateway.cs` (gateway interface, snapshot, session store), `ViewModels/ViewRangeVisualizerViewModel.cs` |
| Revit adapter | `src/CausaFix.Revit/ViewRange/ViewRangeReader.cs` (reading), `ViewRangeDrawServer.cs` (DirectContext3D), `ViewRangeController.cs` (session, events, gateway) |
| UI | `src/CausaFix.Addin/Modules/ViewRange/` (module and command, window, dialogs) |
| Registration | One line in `ModuleRegistry.Modules` |

## 6. Checks to do in Revit (not done here: there is no Revit in this environment)

| # | Check | Expected |
|---|---|---|
| 1 | Show from a plan, choose an existing 3D view | Four coloured transparent planes with edges, at the elevations in the table |
| 2 | 3D → plan → 3D, section, elevation, sheet, another 3D view | Planes back in every 3D view; nothing reset |
| 3 | Close and reopen the window | Same plan, values, colours and transparency |
| 4 | Change colours, hide planes, change transparency | Immediate redraw |
| 5 | Top and Bottom at **Unlimited** or with a missing level above | Shown as a condition, not drawn |
| 6 | Cut = Bottom (same level and offset) | `= Bottom` / `= Cut`, interleaved red/blue bands, no flicker |
| 7 | Rotated plan with crop on; crop off | Extent aligned with the crop; bounded model extent |
| 8 | Change the View Range or move a level | Values and planes update by themselves |
| 9 | Delete the source plan | Graphics removed; message |
| 10 | Two models open, Show in both, Reset in one | The other keeps its planes |
| 11 | Reset from a sheet; Reset twice | No error; no element changed (check the Undo list) |
| 12 | Plan with Plan Regions; plan with a template controlling the View Range | Notice; template range used |

Points to confirm specifically, because they depend on Revit behaviour that could not be observed here:

- Transparency of vertex colours in the transparent pass. If faces look opaque, set an explicit transparency on the `EffectInstance`.
- Whether DirectContext3D faces are culled. If they are not, the double winding makes faces slightly more opaque.
- Whether Level Above / Level Below in Revit really follow *Building Story*.
- Whether a 3D view's **section box** clips DirectContext3D graphics. It is not expected to.
- How graphics behave in perspective views and with *Wireframe*.
- That `Level.ProjectElevation` matches the internal origin in models with a moved Project Base Point.
- Cancelling a document close: the session is discarded on *DocumentClosing* even if the close is then cancelled. The plan then has to be shown again.

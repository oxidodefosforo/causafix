# CausaFixIt 0.7 — short workflow guide

Three workflows added or reworked in 0.7.0: **Room & Zone Data**, **Connect Conduits** and **Project Setup › From Excel / From Profile**.
Samples are in `samples/` (next to this file in the installed package; `docs/samples/` in the repository).

> Validation status: the logic, the profiles, the Excel workbook and the WPF windows are covered by automated tests
> (pure logic on .NET Framework 4.8 and .NET 8; the windows with real mouse input on Windows). **None of this was run
> inside Revit.** The Revit side is compiled against the real Revit 2024/2025/2026 API, but every Revit behaviour listed
> under "Check in Revit" below still has to be confirmed in a real model.

---

## 1. Room & Zone Data (Data panel)

Writes Room / Space values into the elements inside them, then tags and schedules them.

### Data Mapping tab

1. **Find**: Rooms, Spaces, or one then the other. **Elements**: Selected elements, Active view or Entire project. **Phase** (blank = last phase).
2. **Search in**: the host model and/or linked models. Every instance of a ticked link is searched with its own position and rotation (moved, rotated and repeated links work).
3. **Mappings**, one row each:
   - **Source parameter**: Number, Name, Level, Zone (MEP Zone), Source Model, or any Room/Space parameter (e.g. Department).
   - **Target categories**: tick them in the list on the right.
   - **Destination parameter**: an instance text parameter of those categories. **Create Shared Parameter...** makes one (new GUID, written to your shared parameter file, or to CausaFixIt's own file when none is set) and binds it to the categories. An existing parameter with the same name but another GUID is reported, never replaced.
   - **Write policy**: *Fill empty only* or *Overwrite*.
4. **Detection**:
   - Inside the room first (Revit's own room/space of a family instance in the host).
   - Then **Vertical offset** below and above, for ceiling fixtures above a room's upper limit or floor boxes below it.
   - Then a ring at the horizontal **Tolerance**, for elements on a wall or in a door.
   - *Same level only* drops rooms on another level.
5. **No room/space**: *Keep value* (default), *Clear value* or *Fallback* (writes the fallback text).
6. **Preview** shows for every element and destination: ID, category, room/space, zone, parameter, current value, proposed value and **status**. The statuses are:
   - Write, Clear, Fallback, Unchanged.
   - Kept (not empty).
   - No room/space.
   - **Ambiguous**: on the boundary of rooms with different values. Select the row and click the room to use.
   - No source value, Missing parameter, Locked (read-only, not text, or owned by another user).
7. **Apply** writes only Write / Clear / Fallback rows, in one Undo step. A value changed since the preview is skipped and reported. **Select in Revit** selects the rows shown. Re-run **Preview** → **Apply** whenever rooms change: this is a manual sync, and nothing updates on its own.

### Tags tab
- Choose a tag type for each mapped category. **Load Tag Family...** loads an .rfa.
- Options: leader, vertical, offset in paper mm, skip elements already tagged with that type, only elements with a value.
- **Place Tags** creates native tags in the active view (plan, section or elevation).
- The tag family's label must use the **same shared parameter (same GUID)**. Tags that come out with no text are counted and reported.

### Schedules tab
- Pick the categories (one category gives a regular schedule; several give a multi-category schedule, filtered to the elements that have the first group field).
- Add fields (destination parameters, Family and Type, Level, Mark, Count…) and "Group by" fields (e.g. room number, zone), then choose Itemize and Grand totals.
- **Create / Update Schedule** builds a native schedule or rewrites the fields, grouping and sorting of the existing one with that name. Its formatting and filters are kept.

### Profiles
Kind **RoomZoneData**, versioned JSON in `%AppData%\CausaFix\RoomZoneData\Profiles`.
- Actions: Save, Save As, Duplicate, Rename, Delete, Import, Export.
- Portable: categories are stored by key, parameters by name and GUID, links by file name.

**Check in Revit:**
- Link transforms (moved, rotated, two instances).
- The phase used in links.
- Rooms with an upper limit below the fixtures, and the vertical offset.
- Shared parameter creation when no shared parameter file is set.
- Tags of a family whose label uses the shared parameter.
- The multi-category schedule filter.
- Worksharing ownership messages.

---

## 2. Connect Conduits (Conduit Modeling panel)

Compact panel, one pair at a time:
1. **Pick Start**, then **Pick End**.
2. Choose the route: Auto, Straight, 90° Elbow, Offset, Rolling Offset, Kick 90, 3-Point or 4-Point Saddle.
3. Check the route drawn in the Revit view.
4. Press **Connect**.

It creates native conduits and elbows in one Undo step. The batch tool for racks is the separate **Batch Connect (Advanced)** button. Details: `CONDUIT_MODELING.md` §0.

**Check in Revit:** pick precision in 3D views, the preview in each view type, conduit types without elbow fittings, and elbow angle limits.

---

## 3. Project Setup — From Excel... / From Profile... (Documentation panel)

One ribbon dropdown with two entries. Both open the same review window and apply through the same code.

### From Excel...
1. **Download Excel Template**, or **Export Project Lists** to get a template that already holds the current rows.
   - The workbook dropdowns list this project's templates, scope boxes, levels, view types, title blocks and viewport types.
   - SheetNumber and DetailNumber are text cells, so leading zeros are kept.
2. Fill the **Setup** sheet:
   - Core columns: ViewName, ViewTemplate, ScopeBox, SheetName, SheetNumber.
   - Optional columns: ViewType, Level, TitleBlock, SourceView, CreationMode, ViewportType, DetailNumber, ViewportX_mm, ViewportY_mm.
   - The **Defaults** sheet fills blank optional cells.
3. **Browse...** → **Validate** → **Preview** tab → **Apply**. After editing the workbook in Excel, use **Reload**.

### From Profile...
The same table saved as a reusable **ProjectSetup** profile (`%AppData%\CausaFix\ProjectSetup\TableProfiles`):
- Profile actions: New, Load, Save, Save As, Duplicate, Rename, Delete, Import, Export.
- Rows are edited in the window.
- **Open Rule Builder...** opens the earlier rule-based Project Setup. Its profiles are unchanged and still work.

### Rules
- **Row status**:
  - **Create**: a new view or sheet.
  - **Update**: rename, change template or scope box, or place the view.
  - **Reuse**: nothing to do.
  - **Skip**: the row is empty.
  - **Error**: the reason is shown.

  Valid rows are applied even when other rows have errors.
- **No duplicates on re-import**:
  - Views are found by the row key CausaFixIt stores on them, then by name.
  - Sheets are found by number.
  - Placements are found by view and sheet.
- **CreationMode**:
  - *Auto*: reuse the view if it exists, otherwise create it (or duplicate it when SourceView is given).
  - *Create*, *Reuse*, *Duplicate*, *DuplicateWithDetailing*, *DuplicateAsDependent*.
- **Missing resources** (template, scope box, level, view type, title block, viewport type, source view):
  - They are listed on the **Remap** tab, where you choose a replacement.
  - Remaps are saved with the profile.
- **Template conflicts**: a scope box given together with a template that controls the scope box is an error. The shared template is never changed.
- **Sheets**:
  - Rows with the same SheetNumber share one sheet; different names or title blocks for one number are flagged.
  - A view already placed on another sheet is an error.
  - Schedules are placed with the schedule API and may be on several sheets.
- **Placement**:
  - ViewportX_mm / ViewportY_mm are measured from the lower-left corner of the title block.
  - Blank coordinates use an automatic grid inside the title block's usable area (margins and a 180 mm title strip on the right).
  - After placement, overlaps and views larger than the sheet are reported.
- **Apply**: one Undo step, one transaction per row. A row that fails is rolled back alone and reported.

**Check in Revit:**
- Title blocks whose origin is not at the lower-left corner.
- The automatic layout with real view sizes.
- Duplicate-as-dependent rows with templates.
- Schedule placement.
- Re-import after renaming views.
- Worksharing.

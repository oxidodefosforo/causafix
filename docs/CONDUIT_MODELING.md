# Conduit Modeling

Sixth CausaFixIt tool, in its own ribbon panel **CausaFixIt › Conduit Modeling**:

| Button | Opens |
|---|---|
| **Connect Conduits** (large) | the compact panel for one pair: Pick Start → Pick End → choose a route → Connect (§0) |
| **Batch Connect (Advanced)** | the batch window for racks and duct banks (§1–§4) |

Both use the same geometry planner and the same Revit execution code; the batch window adds the pairing engine, the same geometry planner and the same Revit execution code.

The behaviour of Nodal's *Conduit Loom* (as shown on its public page and walkthrough videos) was used as a functional reference only. No Nodal code, binary, asset or licence is used or needed.

## 0. Connect Conduits (everyday, one pair)

1. **Pick Start**: click a conduit near the open end you want to connect (plans, sections, elevations, orthographic 3D). The open end nearest the click, compared in the view plane, is used. **Use selection** takes one or two selected conduits.
2. **Pick End**: the conduit end to reach. **Swap** exchanges start and end; **Flip** uses the other open end of a conduit.
3. **Choose the route**. Each choice shows a small diagram:
   - **Auto** picks the simplest valid route and says why (straight when collinear, 90° elbow when the runs cross at a right angle in one plane, offset / rolling offset when parallel, kick 90 when the runs are perpendicular and out of plane).
   - **Straight**, **90° Elbow**, **Offset**, **Rolling Offset**, **Kick 90**, **3-Point Saddle**, **4-Point Saddle**.
   - Offset only works when the shift is in one plane; otherwise the message asks for Rolling Offset. 90° Elbow needs both runs in one plane.
4. The planned route is drawn **in the Revit view** (DirectContext3D: a tube and its centreline; nothing is created). Angle, bend radius factor, minimum straight and saddle settings update it as you type.
5. **Connect** creates native conduits and elbows in **one Undo step**. **Clear** forgets the picks; **Close** removes the preview.

If either conduit is modified or deleted while the panel is open, the ends are read again and the route is planned again.

## 1. Workflow (Batch Connect)

1. **Select the source conduits.** Use **Pick…** to select in Revit and finish with *Finish*, or **Use selection** for conduits that are already selected.
   - Picking works in plans, sections, elevations and orthographic 3D views.
   - Only conduits in the host model are accepted. Linked conduits cannot be selected.
   - A conduit is used by its **open** end (not connected).
   - If both ends are open, the end nearest the other group is used; **Flip end** switches to the other end for the selected pair.
2. **Select the target conduits** the same way. **Swap source/target** exchanges the two groups.
3. **Set the first pair** in the **Profile**: click a source end (circle), then its target end (square).
   - The profile shows each group looking along the run, with the real relative positions of its rows and tiers.
   - The other pairs are predicted from the rack layout.
4. **Review the pairs:**
   - Click more pairs to override a prediction. Your pairs (bold border) are never changed when the rest is predicted again.
   - **Mirror** / **Rotate** force the mapping orientation. **Undo pairing** and **Clear pairs** are available.
   - An end marked **?** is unmatched. A **!** marks an ambiguous pair that you should check.
   - **Exclude pair** removes a pair from the batch.
5. **Choose the route and its settings** (§3). The 3D preview, the pair table and the summary update as you type.
   - Teal = valid planned route.
   - Red = blocked; the reason is in the *Details* column.
   - Orange = selected pair. Selecting a row or a profile marker also selects those conduits in Revit.
6. **Apply.** CausaFixIt creates native conduits and elbows in **one transaction**, which is one Undo step in Revit. Then the result review lists, for each pair, the ids it created and changed.
7. **Review the result** and choose what to do next:
   - **Revise**: change the settings, then remove the previous attempt and create the new one, in one Undo step.
   - **Remove last attempt**.
   - **New batch**.
   - **Close**.

Nothing is created in Revit before Apply. Until then everything is labelled *planned*.

## 2. Pairing

- **Cross-section frame.** Each group gets its own frame:
  - **Forward** is the travel direction: out of the source ends, into the target ends.
  - **Up** is the vertical, or plan Y for vertical runs.
  - **Right** = Forward × Up.
- **Rows and columns** are found in that frame, also along the rack's own tilt (principal direction), so rotated racks, multi-tier banks and tilted rows are recognised.
  - Global X/Y order, selection order and element ids are never used.
- **Prediction.** From your pair(s), the predicted target cell of each source is your target + (its offset from your source), for each of the 8 grid orientations (4 rotations × mirror). The cost of a candidate is:
  - the distance between the predicted and the actual cell;
  - plus a penalty for a different diameter or type.

  The assignment is the minimum total cost: one-to-one, every end used once (Hungarian method). Ties are broken by the shortest total distance between paired ends.
- **Ambiguity.** If another orientation fits equally well (for example a square rack with a diagonal offset), every predicted pair is marked ambiguous. A pair whose predicted cell is more than half a cell away from its target is also marked ambiguous. Add a second pair, or use Mirror / Rotate.
- **Unequal counts** leave unmatched ends visible.
- **Crossing or colliding routes are never fixed silently.** The pairs are marked *Blocked* with the other pair's number, and the mapping is left as you set it.

## 3. Routes, angles and units

Every route is a polyline of intersection points (PIs):

- the source end moves along its own axis to PI 1;
- the target end moves along its own axis to the last PI;
- new conduits join consecutive PIs;
- an elbow is placed at every PI.

| Mode | Geometry | Angle field means |
|---|---|---|
| **Offset** (vertical, horizontal or rolling) | 2 bends. Offset = the component of target − source perpendicular to the run. In a batch, bend 1 of every lane sits on a common plane just ahead of the front-most source end, so the rack keeps its spacing and order. | each of the two bends |
| **Kick 90** | 90° bend plus a kick (non-coplanar runs); a single 90° when the runs are coplanar. **Swap 90 / kick side** chooses which end receives the 90°. The leg between the bends is perpendicular to the run that receives the 90°. | the kick |
| **3-point saddle** | 3 bends: center bend θ and two side bends of θ/2, rising *Depth* toward the *Roll* direction | the **center** bend (sides = half) |
| **4-point saddle** | 4 bends of θ; rise *Depth*; *Width* = centerline distance between the PIs of bends 2 and 3 | each of the four bends |

Every distance below is a **centerline** value unless it says otherwise:

- **Depth** is the centerline rise from the original run axis.
- **Width** is centerline.
- **Clearance** is the **clear gap** required between the outside surfaces of routes, on top of their outside diameters.

To size a saddle for an obstacle:

- **Depth** = distance from the conduit's original centerline to the obstacle's far face + clear gap + outside diameter ÷ 2.
- **Width** = obstacle width + 2 × gap + 2 × the bend tangent length (*R* · tan(θ/2)).

**Roll**, looking along the run from the source: 0° = up, 90° = right, 180° = down, 270° = left; any value in between is allowed. A small dial shows the direction.

**Angle presets** are 7.5, 11.25, 15, 22.5, 30, 45, 60 and 90°, plus any typed value. A preset that cannot work for the mode is not offered: offsets and 4-point saddles need less than 90°. Every value is checked again against the geometry.

**Lengths:** an explicit unit is always honoured: `450 mm`, `45 cm`, `0.45 m`, `1'-6"`, `1' 6 1/2"`, `18"`, `1.5 ft`. A bare number uses the project's length unit. The parsed values are echoed in both mm and feet-inches.

**Bend radius** = *factor* × nominal diameter. It is used to plan, preview and check room. The final radius comes from the type's elbow family: if Revit cannot fit it, Apply fails with that reason and rolls back.

**Checks done before Apply:**
- Bends greater than 0 and no more than 90°.
- Room for each bend's tangent plus the *minimum straight* on every new conduit.
- Existing conduits are not trimmed past their far end, so their far-end connections are kept.
- Same nominal diameter on both sides. CausaFixIt does not place transitions, so different diameters are blocked.
- An elbow family is assigned for types with fittings.
- The conduit is not pinned, not in a group, not in a design option, not borrowed by another user, and the document is not read-only.
- Route-to-route clearance using outside diameters, including the existing conduits of the batch.

**Not checked:** clashes with the rest of the model (beams, ducts, other trades). The clearance check covers this batch only.

## 4. Revit execution

- **Before Apply:** the preview is a WPF 3D view inside the window. Nothing temporary is added to the model.
- **On Apply**, for each route:
  - both conduits are re-acquired by id;
  - their open ends must not have moved or become connected since the preview, otherwise *re-read*;
  - the ends are moved along their axes;
  - new conduits are created with `Conduit.Create`, with the source's type, diameter, reference level, workset and phase;
  - an elbow is placed at each PI with `NewElbowFitting`, from the actual connectors;
  - Revit regenerates and the result is **verified**: every new element must be connected at both ends, the source and target must be connected to the route, and nothing may be dangling or trimmed to zero.
- **Rollback.** By default the batch is **all-or-nothing**: any failure rolls back everything. With *Create valid routes only*, each route runs in a sub-transaction; the skipped pairs are listed before Apply and in the result.
- **Revise / Remove last attempt** delete exactly the elements that attempt created and restore exactly the ends it moved, and only if all of them are still as the attempt left them. Otherwise nothing is touched, and you are told to use Revit's Undo. Later work is never undone.
- **Stale previews.** A model change to the selected conduits (by you or by a sync) marks the preview stale: **Re-read** before Apply.
- **Document.** The window only works on the document it was opened for, and closes when that document closes.
- **Other tools.** Electrical circuits and equipment connectors are never touched or created.

## 5. Limitations that need checking in Revit

These could not be run here: there is no Revit in the build environment. The geometry, pairing and window logic have unit tests (§6).

- Conduit types **without fittings**: Apply calls `NewElbowFitting` for them too. Whether Revit creates its bend or refuses must be confirmed. A refusal rolls the batch back with Revit's message.
- Elbow families with a limited angle range or a different radius from the planned one: the failure is reported. Planning does not read the family's lookup table.
- Straight joins (no offset) use union fittings: this needs a type with a union.
- Workset and phase copying.
- Behaviour with borrowed elements in workshared models.
- Behaviour on sloped runs. These are planned in 3D, but were not tested.
- Concentric (same-center) bends for racks turning 90° are not implemented: each lane uses the same radius. The clearance check reports collisions instead.

## 6. Tests

- `tests/CausaFix.Core.Tests/ConduitTests.cs`, 26 tests:
  - Hungarian assignment;
  - two-tier rack, independent of selection order;
  - 30-pair bank rotated 30°;
  - reversed order and manual overrides;
  - unequal counts;
  - irregular and symmetric (ambiguous) layouts;
  - tilted rows;
  - single offset and rolling offset keeping spacing;
  - 30 routes without collisions;
  - crossed mapping blocked, not fixed;
  - Kick 90 with side swap and the coplanar case;
  - 3-point saddle (center angle, vertical and lateral roll);
  - 4-point saddle (two widths);
  - specific errors: not enough run length or room for the radius, different diameters, no elbow family, pinned, trimming past the far end;
  - angle validation by mode;
  - units;
  - preview meshes;
  - window flow: seed by clicking, preview, apply, revise, remove; all-or-nothing vs valid-only; failed apply; manual override, undo and clear; stale after a model change.
- `tests/CausaFix.Ui.Tests`: the real WPF window with mouse clicks on the profile markers, the pair table, Apply and Close.

## 7. Model scenarios to verify in Revit

| # | Scenario | Expected |
|---|---|---|
| 1 | 1 parallel pair; 2-tier rack needing a rolling offset | Native conduits + elbows, one Undo, spacing kept |
| 2 | 20–30 pair underground bank, rack not aligned to X/Y | All pairs predicted from one seed; valid; no overlaps |
| 3 | Rack to perpendicular panel stubs (Kick 90), then Swap side | 90° and kick on the chosen sides; no electrical circuit created |
| 4 | 3- and 4-point saddles, vertical and lateral roll, two widths, custom angle | True 3 or 4 bends at the planned elevations |
| 5 | Manual override, reversed order, unequal counts, ambiguous layout | Overrides kept; unmatched/ambiguous visible |
| 6 | Types with and without fittings, several diameters, mixed diameters | Valid ones created; mixed blocked with the reason |
| 7 | Too little room, type without elbow family, pinned segment, crossing mapping | Specific error, nothing half-created |
| 8 | Preview + cancel, failure in the middle, Undo, Revise twice | One Undo step; no duplicates |
| 9 | Reopen every other CausaFixIt tool | Unchanged, including the full Keynote **More** menu |

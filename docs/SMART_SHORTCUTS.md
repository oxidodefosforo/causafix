# Smart Shortcuts

CausaFixIt ribbon panel **Smart Shortcuts**:

| Button | What it does |
|---|---|
| **Template Actions** (split button; its face is always *Template Model Categories*) | Opens settings of the view template **assigned to the active view**. |
| **Recipe Slots** | Ten fixed commands that run your recipes. |
| **Shortcut Manager** | Opens the Actions, Recipes and Held-Key Combinations tabs. |
| **CausaFixIt - Pause Held-Key Combinations** | Pauses or resumes held-key input. |

> **Validation status (read first).** Nothing in this feature has been run inside Revit yet; this was built without Revit.
>
> What was checked:
> - **Logic:** context rules, recipes, the held-key state machine, binding validation and settings migration are covered by automated tests on .NET 8 and .NET Framework 4.8.
> - **Build:** the add-in compiles in CI against the Revit 2024, 2025 and 2026 API packages.
> - **Real Windows input:** the keyboard hook ran on Windows in CI, with key presses and releases sent through the operating system to a test window (no Revit).
> - **Manager window:** it was tested in CI with real mouse and keyboard input.
>
> What still needs Revit: navigating the native Revit dialogs, the eligibility rule (which keys are captured where) and every Revit behaviour. All of these are **marked "◐ Needs Revit check"** and listed in §8.

## 1. Feasibility gate — which route is used

The goal is to open Visibility/Graphics for the template assigned to the view, on the Model Categories tab, with one key.

**No public API opens it.** The Revit API can read `View.ViewTemplateId` and edit template settings. It has no method and no postable command that opens the native V/G dialog for a given template on a given tab. We did not use an undocumented command id, journal id or reflection.

Two routes were implemented, and they are kept apart:

### Route A — native dialog, reached with UI Automation (primary)

1. The command runs in Revit's API context.
   - It resolves the view (§3) and reads the template id. It checks that this template's name is unique among templates, because the native list can only be searched by name.
   - It then posts `PostableCommand.ManageViewTemplates`. This is a documented postable command; the CI build against the 2024–2026 API confirms the enum member exists.
2. After the command returns, Revit opens its modal **View Templates** dialog. A worker thread waits for that dialog. It never calls the Revit API, and it only looks at top-level windows of the current Revit process with the expected English title. Then it:
   1. selects the list item whose name is exactly the template's name, after verifying that it is selected (if the list is filtered, it picks `<all>` in the filter box, which is UI state only);
   2. finds the row caption (for example `V/G Overrides Model`) and the **Edit...** button on the same row (same row = their UI Automation bounding boxes overlap vertically), and presses it through `InvokePattern`;
   3. waits for the Visibility/Graphic Overrides window, checks that its title names the template, and selects the tab (Model Categories, Annotation Categories, Filters, Imported Categories, Revit Links or Worksets).
3. **What it never does:**
   - no clicks at screen positions, no typed keys, no Tab counting, no fixed delays;
   - no OK, Apply or Cancel: those decisions are yours;
   - no change to template assignment, *Include* flags or graphics.

   **How each wait is bounded:**
   - each stage waits at most 4–10 s;
   - the whole run is limited to 30 s;
   - one run at a time;
   - a run is cancelled when a document closes or Revit shuts down.
4. **If a stage fails:** it stops, says which stage (1 dialog, 2 list item, 3 row button, 4 editor) and leaves the dialog open, so you can finish by hand. It never opens a different template.

Limits:
- **Revit English UI only**: dialog titles and row captions are matched by text.
- Whether Revit's dialogs and property grid are visible to UI Automation is **not verified**. If the grid rows are not visible, stage 3 stops with a clear message: the View Templates dialog stays open with your template selected.

### Route B — CausaFixIt Model Categories editor (labelled fallback, public API)

This is the *CausaFixIt - Template Model Categories (Editor)* command. It is **not** the native dialog.

- It edits the template found by its id (never by name) through `View.GetCategoryHidden/SetCategoryHidden` and `GetCategoryOverrides/SetCategoryOverrides`.
- **Supported subset:** *Visible*, *Halftone*, *Projection line weight*, *Projection line colour*.
- **Everything else is preserved:** each override is read and only the changed fields are set. This covers patterns, cut, transparency, detail level, subcategories, filters and links.
- **Writing:** OK and Apply write in **one short transaction**; Cancel writes nothing.
- **Checks before writing:** same document, template still exists, not read-only, not borrowed by another user.

## 2. Actions and Keyboard Shortcuts (KS) names

The names are exactly the ribbon item texts. In Revit open **View › User Interface › Keyboard Shortcuts**, search for the name, then use *Press new keys* and *Assign*.

| KS name | Target | Route | Status |
|---|---|---|---|
| CausaFixIt - Template Model Categories | Assigned template › V/G Overrides Model › Model Categories | A | ◐ Needs Revit check |
| CausaFixIt - Template Model Categories (Editor) | Assigned template, model categories subset | B | ✔ API (compiled + tested logic) |
| CausaFixIt - Edit Current View Template | View Templates with the assigned template selected | A | ◐ |
| CausaFixIt - Template Annotation Categories | Assigned template › V/G Overrides Annotation | A | ◐ |
| CausaFixIt - Template Filters | Assigned template › V/G Overrides Filters | A | ◐ |
| CausaFixIt - Template Imported Categories | Assigned template › V/G Overrides Import | A | ◐ |
| CausaFixIt - Template Revit Links | Assigned template › V/G Overrides RVT Links | A | ◐ |
| CausaFixIt - Template Worksets | Assigned template › V/G Overrides Worksets (workshared models only) | A | ◐ |
| CausaFixIt - Template View Range | Assigned plan template › View Range | A | ◐ |
| CausaFixIt - Current View Range | Properties palette › View Range › Edit... of the current plan (not the template) | A (Properties palette) | ◐ |
| CausaFixIt - Recipe Slot 01 … 10 | The recipe mapped to the slot | — | — |
| CausaFixIt - Pause Held-Key Combinations | Pause / resume | — | — |

Suggested sequences such as **TM**, **TA** and **TF** are only suggestions: Revit's KS dialog shows conflicts. CausaFixIt does **not** read or write `KeyboardShortcuts.xml`. Native assignments are shown as *Not inspected*.

Command classes are stable and are never renamed or reused, so a key you assign keeps working after updates.

## 3. Which view and which template

The view is chosen in this order:
- **Active view:** that view. An activated viewport on a sheet should count as the active view, but this is **to verify in Revit**.
- **Sheet:**
  - exactly one selected viewport → its view;
  - no viewport or several viewports selected → a message asks for exactly one.
- **Schedules, browsers and family documents:** a short message, nothing runs.

Then the template:
- **Template:** the view's real `ViewTemplateId`, validated as an existing template. Never a name, never the first list item, never a cached choice.
- **No template:** a short message. Nothing is assigned for you.
- **Property not included** (*Include* unticked): a notice says so and *Include* is not changed. You can still edit the template's stored value.
- **Other notices:** dependent views and active Temporary View Properties are mentioned.
- **What you see while editing:** the template name and *Shared template: N views*, in a small notice that never takes the keyboard focus.

## 4. Recipes and slots

A recipe is a list of **typed steps**, checked before it can run or be mapped. It is not a click recorder.

**Step types:**
- Resolve current view
- Resolve assigned template
- Open template editor
- Navigate to *row*
- Open CausaFixIt Model Categories editor
- Open current view's View Range
- Run action

Invalid orders are rejected with a reason, for example a navigation before the editor, or a step after a terminal step.

**Slots:**
- There are **ten fixed commands** registered when Revit starts.
- Assign keys to a slot in KS **once**. After that, change which recipe it runs in Shortcut Manager, with no restart; the key keeps working.
- Deleting a recipe empties its slots, and the slot then says so when used.

**Settings:**
- Stored in `%AppData%\CausaFix\Shortcuts\shortcuts.json` (versioned).
- **Damaged file:** kept as `shortcuts.corrupt-<time>.json`; defaults are used.
- **Older format:** backed up as `shortcuts.v<n>.bak.json` before migrating.
- **File from a newer CausaFixIt:** used but never overwritten.

**Import (merge):**
- A clashing recipe id gets a new id.
- A name already in use gets " (imported)".
- An occupied slot is kept.
- Invalid bindings are disabled, with the reason.

**Export** includes recipes, slots and held-key profiles. It does not include Revit's own keyboard shortcuts.

## 5. Held-key combinations (opt-in)

Hold **1** and press **2**: only the action for *1 + 2* runs, once. These are overlapping presses, not typing 1, releasing it and typing 2.

### Two kinds of bindings

- **Native Revit sequence:** assigned in KS (for example `TM`). It is unaffected by this engine.
- **CausaFixIt held-key combination:** configured in Shortcut Manager, for example `1 + 2`, `1 + 3`, `2 + 4`, `Ctrl + 1` or `Shift + 2`.

Both call the same execution layer. Only two-key combinations are enabled; the profile format already allows more keys. Three or more keys are rejected, because no tested precedence over their two-key subsets exists.

### The two modes

1. **Preserve native singles** (default):
   - The first key still reaches Revit immediately, and its native single-key shortcut, if any, runs. Only the key that completes a combination is captured.
   - CausaFixIt cannot undo an action Revit already ran. If 1–4 have native shortcuts, both things happen; the binding status warns about this.
2. **Managed key group** (for example `1, 2, 3, 4`):
   - CausaFixIt captures these keys in the drawing area, before Revit sees them.
   - Their single actions are configured in CausaFixIt and run **when the key is released** (not on key-down).
   - Combinations take precedence. Each runs once and only once.

### State machine (pure, unit-tested)

**Managed key pressed alone:**
- On key-down it becomes **pending** and is swallowed.
- Released with nothing recognized, its single action runs **once**.
- Auto-repeat never runs anything.

**Second key while one is held:**
- If the pair is a binding, it runs once, both keys are consumed and the pending single is cancelled. The engine then **latches** until every key of the gesture is released.
- If the pair is not a binding, nothing runs, a small notice appears, and the engine latches.
- While latched, extra keys and re-presses cannot trigger anything.

**Keys pressed one after the other:** tapping 1, releasing it, then tapping 2 gives **two singles**.

**An unrelated key during a gesture:** it reaches Revit, and the pending single is cancelled.

**Ineligible context:**
- Pending gestures are cancelled and digits pass through normally.
- Keys already swallowed keep being swallowed until they are released. A combination that opens a dialog while you still hold the keys therefore never types digits into it, and Revit never receives an unbalanced key-up.

**Reset:** happens on focus loss, view switch, document closing, pause, any exception and shutdown, so no key can stay stuck.

**Supported keys:**
- Top-row digits and keypad digits are **different keys** (`1` and `Num1`; keypad digits need Num Lock on).
- Letters and F1–F12 can be used.
- Ctrl, Shift and Alt can be used as modifiers; left and right are the same key.
- Profiles store layout-independent key names.
- Mouse or keypad buttons work only if they send ordinary keyboard keys.

### Input mechanism and when it is active

The engine uses a **thread keyboard hook** (`WH_KEYBOARD`) on Revit's UI thread only:
- It is not a global (low-level) hook, so other applications are not affected.
- It needs no administrator rights and no helper service.
- It is installed only when enabled, removed when disabled, and removed when Revit shuts down.
- The callback only updates the state machine and swallows events.
- Actions are queued, at most one at a time, and run through an `ExternalEvent`. A queued action is dropped if it is older than 2 s or if focus moved to another view.

It is **active only when all of these are true**:
- Revit's main window is in front and enabled (no dialog, no floating palette);
- the keyboard focus is inside the view area (the MDI client window);
- the focused control is not a text-type control (edit, combo box, rich edit, list or tree, or a WPF host such as the Properties palette);
- **no contextual ribbon tab** is active. A contextual tab appears while a tool runs and while something is selected. It is read from Revit's ribbon (AdWindows) by reflection; if it cannot be read, the engine stays inactive.

**This is deliberately conservative:** combinations work only with nothing selected and no tool running. Digits typed for dimensions or offsets during a tool are never intercepted.

### Setting up 1–4 safely

1. Open **Shortcut Manager › Held-Key Combinations**.
2. Decide what happens to your current single keys 1–4:
   - **Keep them native:** stay in *Preserve native singles*. Combinations then also run the native action of the first key, if it has one.
   - **Let CausaFixIt run them:** choose *Managed key group* with `1, 2, 3, 4`. Then add single-key bindings for 1, 2, 3 and 4 with the actions they should run. Next, remove those single keys from Revit's KS dialog, or Revit will never see them anyway.
3. **Add** a binding, press **Record Combination** and hold 1 and 2 together. Choose *Template Model Categories*. Repeat for **1 + 3** (*Template Filters*).
4. Tick **On** for each binding, use **Test** (a simulation; nothing runs), then tick **Enable held-key combinations** and **Save**.
5. Use **Pause held-key combinations** (also a ribbon command) whenever needed.
6. To return to native-only use, untick **Enable** and **Save**. The hook is removed and nothing else changes.

## 6. Files

**Logic (no Revit, no WPF):** `src/CausaFix.Shortcuts`

| File | Contents |
|---|---|
| `Actions/ActionCatalog.cs` | stable action ids, KS names and command classes |
| `Context/ViewContext.cs` | view and template rules |
| `Context/TemplateCategories.cs` | editor view model |
| `Recipes/Recipe.cs` | steps, validation, slots |
| `Input/Keys.cs`, `Input/HeldKeyEngine.cs` | key names and the state machine |
| `Settings/ShortcutSettings.cs` | versioned store, migration, merge, binding validation |
| `ViewModels/ShortcutManagerViewModel.cs` | Shortcut Manager view model |

**Revit API side:** `src/CausaFix.Revit/Shortcuts/ShortcutContext.cs` reads the context, and the template editor service writes the template through the public API.

**Add-in:** `src/CausaFix.Addin/Modules/SmartShortcuts`

| File | Contents |
|---|---|
| `SmartShortcutCommands.cs` | stable command classes |
| `SmartShortcutsModule.cs` | ribbon |
| `ShortcutRuntime.cs` | shared execution, dispatch, notices |
| `NativeNavigator.cs` | UI Automation adapter |
| `HeldKeyHook.cs` | the hook |
| `ShortcutManagerWindow` | manager window |
| `TemplateCategoriesWindow` | fallback editor window |

**Tests:**
- `tests/CausaFix.Core.Tests/SmartShortcutsTests.cs`
- the `ShortcutManagerRecordsHeldKeys` and `HeldKeyHookOnRealKeyboard` checks in `tests/CausaFix.Ui.Tests`

## 7. Tested-version matrix

| | Revit 2024 (.NET 4.8) | Revit 2025 (.NET 8) | Revit 2026 (.NET 8) |
|---|---|---|---|
| Compiles against the API | CI | CI | CI |
| Logic tests | ✔ (net48) | ✔ (net8) | ✔ (net8) |
| Hook with real Windows input (no Revit) | CI (Windows runner) | CI | CI |
| Native dialog navigation (route A) | **not run** | **not run** | **not run** |
| Template editor (route B) inside Revit | **not run** | **not run** | **not run** |
| Held keys inside Revit | **not run** | **not run** | **not run** |

## 8. Checklist for checking it in Revit

1. **Template A:** in a plan with template A, the *Template Model Categories* key opens A's native V/G on Model Categories without choosing anything by hand. Note which stage stops, if any.
2. **Template B:** switch to a view with template B. The same key opens B, with no leftover from A.
3. **Shared change:** change one category and press OK. Template A changes, and another view using A shows the change when *V/G Overrides Model* is included.
4. **Cancel:** changes nothing.
5. **Other view cases:**
   - an activated viewport;
   - a sheet with one selected viewport, then two;
   - a dependent view;
   - a view without a template, a deleted template, a schedule, a family document.
6. **Existing shortcuts:** native shortcuts and the other CausaFixIt tools still work. The KS names can still be found after restarting Revit and after importing a profile.
7. **Display variations:** check different DPI settings and window sizes. With a non-English Revit UI, the action must stop at stage 1 or 2 with a message, never click somewhere else.
8. **Interruptions:** closing a dialog early, the 10 s timeout, Escape, switching documents or a borrowed template never edits another template, and no automation keeps running (see the log in `%LocalAppData%\CausaFix\Logs`).
9. **Held keys in Revit:**
   1. 1 tapped → its single runs once, on release.
   2. 1 held then 2, and the reverse order → only *1 + 2* runs.
   3. 1 + 3 and 1 + 4 → only their own actions run.
   4. Releasing in any order, extra keys and re-presses → nothing extra runs.
   5. 1 then 2 tapped one after the other → two singles.
   6. Digits are untouched in: dimension entry during Move or Copy, Properties, renaming, Project Browser search, dialogs, other applications.
   7. A combination that opens a dialog while the keys are still held, Alt-Tab, switching documents, pausing and restarting Revit → no stuck keys and no phantom input.
   8. KS shortcuts still work with the engine on.
10. **Contextual tab:** confirm whether a contextual tab is active at idle in your Revit. If it is, the engine never activates; the Held-Key tab status will look correct, but combinations will do nothing.

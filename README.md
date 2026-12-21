# CausaFixIt

Suite de herramientas para Autodesk Revit 2024–2026:

- **Excel Link** — intercambio de parámetros con archivos .xlsx locales y edición en tabla, con revisión de tres estados antes de escribir en el modelo.
- **Project Setup** (one dropdown: *From Excel...* / *From Profile...*) — creates or updates views and sheets from a table (Excel template with this project's lists, or a reusable profile): Create / Update / Reuse / Skip / Error per row, remapping of missing resources, no duplicates on re-import, viewport/schedule placement. The earlier rule-based setup stays available through *Open Rule Builder...*.
- **Smart Shortcuts** — keyboard commands (assign them in Revit's Keyboard Shortcuts: search "CausaFixIt -") that open the settings of the view template assigned to the active view: Model Categories (primary), Annotation, Filters, Imported, Links, Worksets, View Range, plus Current View Range, ten recipe slots and opt-in held-key combinations (1 + 2 …). Native dialogs are reached by UI Automation (needs a Revit check); a CausaFixIt Model Categories editor is the API fallback. See [docs/SMART_SHORTCUTS.md](docs/SMART_SHORTCUTS.md).
- **Room & Zone Data** — writes Room/Space values (host and links, any number of link instances) and MEP Zones into the elements inside them, with preview and write policies; native tags and schedules grouped by room or zone; RoomZoneData profiles.
- **Project Cleanup** — elimina documentación (vistas, planos, schedules, leyendas, panel schedules) conservando la vista activa y, como opción, CAD, vínculos de Revit e imágenes, con revisión previa y una sola operación atómica.
- **Keynote Manager** — editor de las keynotes de Revit: grupos, subgrupos y notas, edición de texto, cambio de clave, importación/exportación, filtros y uso; guarda el archivo de forma segura y recarga Revit verificando lo cargado.
- **Conduit Modeling** — **Connect Conduits**: Pick Start → Pick End → route (Auto, Straight, 90° Elbow, Offset, Rolling Offset, Kick 90, 3-/4-Point Saddle) → Connect, with the route previewed in the Revit view. **Batch Connect (Advanced)**: two groups of open conduit ends in one operation (pairing, profile, 3D preview). Native conduits and elbows, one Undo step.
- **View Range Visualizer** — muestra en 3D los cuatro planos del View Range de una planta (Top, Cut, Bottom, View Depth) con gráficos temporales (DirectContext3D), persistentes durante la sesión hasta Reset; no modifica el modelo.

| Documento | Para qué |
|---|---|
| [docs/GUIA.md](docs/GUIA.md) | Compilar, instalar, usar y probar Excel Link (en español) |
| [docs/PROJECT_SETUP.md](docs/PROJECT_SETUP.md) | Usar y probar Project Setup |
| [docs/PROJECT_CLEANUP.md](docs/PROJECT_CLEANUP.md) | Usar y probar Project Cleanup |
| [docs/KEYNOTE_MANAGER.md](docs/KEYNOTE_MANAGER.md) | Usar y probar Keynote Manager (formato, codificaciones, ACC) |
| [docs/CONDUIT_MODELING.md](docs/CONDUIT_MODELING.md) | Conduit Modeling: workflow, pairing, angles/units, Revit execution, checks to do in Revit |
| [docs/VIEW_RANGE_VISUALIZER.md](docs/VIEW_RANGE_VISUALIZER.md) | Usar y probar View Range Visualizer (gráficos, sesión, comprobaciones en Revit) |
| [docs/WORKFLOWS.md](docs/WORKFLOWS.md) | 0.7 short guide: Room & Zone Data, Connect Conduits, Project Setup from Excel / Profile (samples in docs/samples) |
| [docs/AGREGAR_MODULO.md](docs/AGREGAR_MODULO.md) | Añadir una herramienta a CausaFixIt |
| [docs/MATRIZ.md](docs/MATRIZ.md) | Funciones implementadas, verificadas, restringidas y pendientes |
| [docs/ARQUITECTURA.md](docs/ARQUITECTURA.md) | Proyectos, hilos, identidad de parámetros y documentos, decisiones |
| [docs/FORMATO_LIBRO.md](docs/FORMATO_LIBRO.md) | Esquema del libro .xlsx |
| [docs/EXCEL_LINK_CRASH.md](docs/EXCEL_LINK_CRASH.md) | Cierre de Revit al abrir Excel Link: hallazgos, diagnóstico y validación |
| [docs/CHECKPOINT.md](docs/CHECKPOINT.md) | Estado, verificación realizada y próximos pasos |
| [docs/GITHUB.md](docs/GITHUB.md) | Compilar en GitHub y descargar el instalador |

**Descarga directa del instalador (última versión):** https://github.com/oxidodefosforo/causafix/releases/latest/download/CausaFixIt.zip — cierra Revit, descomprime y ejecuta `Install.cmd`.

Inicio rápido (Windows, con Revit instalado):

```powershell
powershell -ExecutionPolicy Bypass -File .\build.ps1      # pruebas + builds por año + paquete en dist\
dist\CausaFixIt-0.8.0\Install.cmd            # solo para el usuario actual
dist\CausaFixIt-0.8.0\Install-AllUsers.cmd   # para todos los usuarios (administrador)
```

`samples/` contiene un libro de ejemplo generado por CausaFixIt (Lighting Fixtures de prueba) para ver el formato en Excel.

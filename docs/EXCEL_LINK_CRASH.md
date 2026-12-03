# Cierre de Revit al abrir Excel Link: investigación (CausaFixIt 0.4.3)

**Síntoma.** En otro equipo, con Revit 2025, al abrir Excel Link aparece «An unrecoverable error has occurred…» y Revit se cierra. En el equipo de desarrollo, con Revit 2025, funciona.

**Datos que aún faltan.**
- Build exacta de Revit en los dos equipos.
- Journal del fallo.
- Si la ventana de Excel Link llegó a mostrarse antes del cierre.

El mensaje de Revit es genérico. Con lo disponible, **no hay una causa confirmada**.

## 1. Recorrido de la apertura (antes de 0.4.3)

Al cargar Revit, `App.OnStartup` registra en el log, crea la pestaña y suscribe `DocumentClosing`. Los textos de la cinta se dibujan con WPF. Ese arranque no tocaba Excel ni el documento. Como el compañero llegó a pulsar el botón, el add-in sí cargó.

Al pulsar Excel Link, `ExcelLinkCommand.Execute`, dentro de su `try/catch`, hacía en este orden:
1. Usaba la clase estática `Services` por primera vez. Eso solo calcula rutas, sin E/S.
2. Creaba `RevitDispatcher` (`ExternalEvent.Create`; contexto API válido).
3. Creaba `ExcelLinkService` (sin E/S).
4. Construía `ExcelLinkWindow`: `InitializeComponent`, que carga BAML y `Theme.xaml` por pack URI.
5. Construía `ExcelLinkViewModel`. Lee `settings.json` (si está dañado, se usan valores por defecto) y crea la carpeta de perfiles con `ProfileStore`. **Si no podía crearla, lanzaba una excepción** y la herramienta no abría.
6. Llamaba a `Attach`: `PreviewView.Attach` y las columnas.
7. Llamaba a `SetOwner` y `Show()`.
8. Llamaba a `window.Initialize()`: un `async void` llamado directamente desde `Execute`.

Lo que ocurría después ya pasaba **fuera** de ese `try/catch`, en el dispatcher de WPF de Revit:
- el primer layout y render;
- converters y bindings;
- los `Loaded`;
- las continuaciones `await` de `InitializeAsync`;
- la lectura del documento, de las categorías y de las unidades por `ExternalEvent`.

**Sin documento activo, o con una familia**, el botón no está disponible (`ProjectDocumentAvailability`). Si el documento cambia, `BindActiveDocument` lanza `DocumentChangedException` dentro del dispatcher API. Esa excepción se captura y se muestra en la barra de estado. No es un cierre.

**Excel.** No se usa Interop, COM, EPPlus ni ClosedXML. Los `.xlsx` se leen y escriben con código propio sobre `System.IO.Compression`, que forma parte de .NET. No hace falta tener Excel instalado. Nada de Excel se inicializa al abrir la ventana: solo al exportar o importar, y en `Task.Run` (E/S de archivos, sin API de Revit).

## 2. Hallazgos confirmados

### C1. Excel Link era la única herramienta sin protección en el hilo de interfaz

**Archivos:** `ExcelLinkWindow.xaml.cs` frente a `ProjectSetupWindow`, `ProjectCleanupWindow` y `KeynoteManagerWindow`.

Project Setup, Project Cleanup y Keynote Manager se suscribían a `Dispatcher.UnhandledException`. Excel Link no.

Una excepción de código de Excel Link en el hilo de interfaz de Revit llegaba a Revit sin control. Eso incluye:
- bindings y converters;
- eventos;
- continuaciones `async` después de `Show()`.

Además, esas protecciones solo existían mientras su ventana estaba abierta. Marcaban como manejada cualquier excepción con «CausaFix» en la traza, aunque fuera de otra herramienta, y **dejaban la ventana abierta en un estado no fiable**.

Que esto cause el cierre que vio el compañero es una hipótesis (H1). Que la protección faltaba es un hecho.

### C2. La 2025 se compilaba contra la API de la última actualización

**Archivos:** `CausaFix.Addin.csproj` y `CausaFix.Revit.csproj`, en `PackageReference Version="$(RevitVersion).*"`.

El paquete 0.4.2 publicado referencia **RevitAPI/RevitAPIUI 25.4.60.0**, verificado leyendo los metadatos del zip publicado. La 2024 referencia 24.3.60.0.

En .NET 8 no se garantiza que un ensamblado que pide una versión mayor que la ya cargada en el proceso enlace con Revit 2025.0–2025.3.

**Corrección:** se compila contra el paquete de referencia más bajo de cada año (`<año>.0.0`). Todo lo que usa el código existe también en Revit 2024.

Riesgo: el paquete de referencia de Revit `<año>.0.x` exacto no se pudo verificar desde aquí. NuGet tomará la versión disponible más baja igual o superior. Hay que revisar la compilación en CI.

### C3. Sin carpeta de perfiles, Excel Link no abría

**Archivo:** `ProfileStore`, en su constructor. Si `%AppData%` estaba redirigido, sin permisos o en una unidad desconectada, `ExcelLinkViewModel` lanzaba una excepción y la herramienta no abría. Esto daba un error de comando, no un cierre de Revit.

**Corrección:** ahora abre igualmente e informa en la barra de estado.

### C4. Revit 2025.5 y 2026.5 cambian el runtime de Revit a .NET 10

Autodesk lo confirma:
- [Autodesk desktop products 2026: .NET 10 updates](https://blog.autodesk.io/autodesk-desktop-products-2026-net-10-updates/)
- [Call for preview testing: Revit 2026/2025 migration to .NET 10](https://aps.autodesk.com/blog/call-preview-testing-revit-20262025-migration-net-10)

Autodesk indica que «los complementos existentes deberían seguir funcionando salvo que les afecten cambios incompatibles de .NET 10», que no hay cambios de API, y que el mayor riesgo son el código nativo y las bibliotecas de terceros.

CausaFixIt:
- no tiene dependencias nativas ni de terceros;
- son ensamblados IL `AnyCPU`;
- no usa `BinaryFormatter`, recursos `.resx` serializados ni `Clipboard` con tipos propios;
- solo pasa texto por el portapapeles y en arrastrar y soltar.

No se encontró ninguna incompatibilidad concreta. **No se cambió el target**: la carpeta 2025 sigue en `net8.0-windows` y sirve para 2025.0–2025.5. El log ahora registra el runtime real (`Runtime: .NET …`).

### C5. Revisión del paquete 0.4.2

- No incluye RevitAPI, RevitAPIUI ni AdWindows.
- No incluye DLL de terceros.
- Los `.deps.json` de 2025 y 2026 solo listan ensamblados CausaFix.
- Todos los ensamblados son de la misma build (0.4.2+c14bec6).
- El instalador borra la carpeta `bin` del año antes de copiar, así que no quedan DLL antiguas.

Lo que no detectaba:
- una instalación «para todos los usuarios» (ProgramData) cuando se instala por usuario;
- copias incompletas.

Las dos cosas ya se informan (ver §4).

## 3. Hipótesis pendientes y evidencia necesaria

| # | Hipótesis | Cómo confirmarla |
|---|---|---|
| H1 | Excepción administrada en el hilo de interfaz de Excel Link, sin protección (C1). Dependería de datos del modelo, de la cultura de Windows o de la build. | Con 0.4.3 ya no cierra Revit: Excel Link se cierra y el log registra `Unhandled UI exception in CausaFixIt code` con la traza completa. |
| H2 | Continuaciones `await` fuera del hilo de interfaz, si el contexto de sincronización al ejecutar el comando no era el de WPF (otro add-in lo cambió, o el modo de invocación). Una excepción en un hilo de fondo termina el proceso. | El log 0.4.3 registra `synchronization context: …` al entrar al comando. Si aparece `none` o un tipo distinto de `DispatcherSynchronizationContext`, se confirma la condición. 0.4.3 ya inicia la carga desde el dispatcher de la ventana, así que deja de depender de ese contexto. |
| H3 | Versión de RevitAPI referenciada mayor que la del Revit del compañero (C2). | Comparar la build de Revit (en el log: `Revit 2025 (…), build …`) con 25.4. Si su Revit es anterior a 2025.4, la causa es muy probable. |
| H4 | Dos instalaciones de CausaFixIt cargadas (AppData + ProgramData, u otro `.addin`), mezclando versiones de DLL. | El log de arranque lista `Manifest:` y `Loaded:` y emite `WARNING` si hay más de un manifiesto o un ensamblado cargado desde otra carpeta. El instalador también lo informa. |
| H5 | Fallo nativo: driver gráfico o render WPF, otro add-in, desbordamiento de pila. No se puede capturar desde código administrado. | El log muestra el último paso alcanzado (`Excel Link: …`). Si el último es `window shown; loading data` y no hay excepción registrada, hace falta el journal y, si es posible, un volcado. |
| H6 | .NET 10 (Revit 2025.5): incompatibilidad no encontrada en la revisión. | El log registra el runtime. Si el fallo solo ocurre con .NET 10, comparar con el journal. |

**Evidencia que necesitamos del equipo afectado:**
- el log `%LOCALAPPDATA%\CausaFix\Logs\causafix-AAAAMMDD.log` del día del fallo, después de reproducirlo con 0.4.3;
- el log de instalación `install-*.log` de la misma carpeta;
- el journal `%LOCALAPPDATA%\Autodesk\Revit\Autodesk Revit 2025\Journals\journal.NNNN.txt`, el más reciente después del cierre;
- **Ayuda → Acerca de Revit** (build exacta) en los dos equipos.

## 4. Cambios en 0.4.3

### Diagnóstico

`Shared/Diagnostics.cs`, invocado desde `App.OnStartup`.

**Informe de entorno** al arrancar Revit:
- build de CausaFixIt y ruta de la DLL;
- versión, subversión y build de Revit;
- runtime efectivo, arquitectura del proceso, sistema operativo y cultura;
- DLL de la carpeta de instalación (versión, tamaño y fecha) y ensamblados CausaFix cargados, con su ruta (y su `AssemblyLoadContext` en .NET 8/10);
- RevitAPI/RevitAPIUI cargados y manifiestos `.addin` de CausaFixIt de ese año en los dos ámbitos;
- avisos si hay DLL de builds distintas, un ensamblado cargado dos veces o desde otra carpeta, o más de un manifiesto.

**Pasos de apertura** de cada herramienta, con `ToolLauncher`:
- entrada al comando, con el contexto de sincronización;
- creación del dispatcher;
- construcción de la ventana (XAML);
- lectura de configuración y perfiles;
- enlace;
- visualización;
- inicio de la carga.

Cada línea se escribe y se vacía a disco al momento. El log no registra datos del modelo salvo el título del documento, y escribir el log nunca lanza excepciones.

**Errores al abrir:** se escriben en el log con el paso en que ocurrieron, la excepción completa, `InnerException` y la traza. La herramienta devuelve `Result.Failed` con un mensaje breve en inglés que indica dónde está el log.

**Excepciones no controladas:**
- `AppDomain.UnhandledException` queda registrada como `FATAL`. No se puede evitar el cierre: solo deja la evidencia.
- `TaskScheduler.UnobservedTaskException` se registra si viene de código de CausaFixIt.

### Protección única del hilo de interfaz

Sustituye a las tres protecciones por ventana.
- **Solo** toma excepciones cuya traza contiene código de CausaFixIt.
- Las registra completas y **cierra la herramienta afectada**, porque su estado deja de ser fiable.
- Muestra un mensaje en inglés con la ruta del log.
- Las excepciones de Revit o de otros add-ins se registran y se dejan a Revit.

No hay transacciones abiertas en ese momento: toda la API de Revit corre en el `ExternalEvent`, con transacciones que se cierran o se revierten dentro de la misma llamada.

### Carga desde el dispatcher de la ventana

Todas las herramientas inician su carga con `Dispatcher.BeginInvoke(Loaded)` después de `Show()`. Las continuaciones `await` vuelven siempre al hilo de interfaz, con cualquier contexto con que se invocara el comando (H2).

### Otros cambios

- **RevitAPI:** se compila contra la versión más baja de cada año (C2).
- **ProfileStore:** tolera una carpeta de perfiles no disponible (C3).

### Instalador (`Install.ps1`)

- Guarda la instalación en `%LOCALAPPDATA%\CausaFix\Logs\install-*.log`.
- Muestra la versión de `Revit.exe` de cada año.
- Copia `BUILD.txt` a la carpeta del año.
- Verifica por hash cada archivo copiado y avisa de DLL ajenas al paquete.
- Avisa de **cualquier** manifiesto de CausaFixIt en AppData o ProgramData. No borra manifiestos de otros ámbitos ni toca otros complementos.

### Idioma

Toda la interfaz está en inglés:
- **Project Cleanup**: ventana, cinta, mensajes, motivos, consecuencias, informe CSV y etiquetas de tipos de vista.
- **Keynote Manager**: el texto que faltaba.

Excel Link, Project Setup, la cinta, Settings/About y el instalador ya estaban en inglés.

La prueba `UiLanguageTests` recorre todas las cadenas de C#, el XAML visible y los scripts del instalador, y falla si encuentra español.

La prueba WPF de CI (Windows real) comprueba dos cosas en las cuatro ventanas:
- que el texto visible está en inglés;
- que ningún botón tiene el texto cortado.

Los datos del usuario y los nombres del modelo no se traducen. La cultura del proceso no se cambia.

### Rutas y compatibilidad

Se mantienen los identificadores de compatibilidad:
- carpetas `%AppData%\CausaFix` y `%LocalAppData%\CausaFix`;
- `AddInId`;
- nombre del manifiesto.

Por eso los logs siguen en `%LOCALAPPDATA%\CausaFix\Logs` y no en `CausaFixIt\Logs`. Cambiarlos rompería las actualizaciones in situ.

## 5. Validación

### Hecho aquí (estático, compilación y pruebas)

- Pruebas del núcleo en .NET 8 y .NET Framework 4.8 (Mono), incluidas:
  - primera ejecución sin configuración;
  - carpeta de perfiles no disponible;
  - configuración dañada;
  - la prueba de idioma.
- Compilación del adaptador Revit con stubs 2024/2026.
- `Diagnostics.cs` compilado aparte para net48 y net8.0.
- Análisis sintáctico de todo el add-in y de las pruebas WPF.
- Análisis de los scripts PowerShell.
- Prueba del instalador con PowerShell 7 en una carpeta temporal: borra DLL antiguas, verifica la copia, detecta un segundo manifiesto y escribe el log de instalación.
- Metadatos del paquete 0.4.2 publicado: frameworks, referencias, versiones y arquitectura.

### Requiere CI (Windows)

Compilación real 2024/2025/2026 contra la API de NuGet, comprobación WPF de las cuatro ventanas (Excel Link incluida), y generación del paquete. Requiere subir los cambios.

### Requiere Revit real

1. **Mismo paquete en los dos equipos:** ver `BUILD.txt` y **CausaFixIt → About**.
2. **Comparar la build de Revit:** **Ayuda → Acerca de**, y la línea `Revit 2025 (…), build …` del log.
3. **Instalación sobre la versión anterior** con `Install.cmd`. Revisar el `install-*.log`: no debe haber avisos de manifiestos ni de archivos.
4. **Abrir Excel Link** con un modelo nuevo y con una copia del modelo donde falla. Si falla:
   - Si Revit sigue abierto y aparece un mensaje, enviar el log.
   - Si Revit se cierra, enviar el log y el journal. El log dice el último paso alcanzado.
5. **Repetir con los demás complementos desactivados** (mover sus `.addin` a una carpeta temporal) y volver a activarlos.
6. **Abrir y cerrar Excel Link** varias veces seguidas.
7. **Exportar e importar** un `.xlsx` en un modelo de prueba (por ejemplo, Lighting Fixtures).
8. **Revisar el idioma** en las cuatro herramientas, Settings, About y el instalador.
9. **Comprobar que nada se alteró:** perfiles, `settings.json` y otros complementos siguen igual.

No se afirma que el cierre esté resuelto hasta reproducirlo con 0.4.3 en el equipo afectado.

## Update 0.5.0: cause found by the WPF check in CI

The first CI run of the real Excel Link window (0.5.0) raised:
`InvalidOperationException: A TwoWay or OneWayToSource binding cannot work on the read-only property 'Progress' of type 'CausaFix.ExcelLink.ExcelLinkViewModel'`.

- `ExcelLinkWindow.xaml` bound `ProgressBar.Value` (two-way by default) to `Progress`, whose setter is private.
- WPF throws when the progress bar is shown, which happens during the initial load of the model.
- Inside Revit, an exception like this on the UI thread can close Revit. It matches hypothesis H1.
- Fix: `Mode=OneWay`. After the fix, the check opens and closes the window twice without errors (83/83).
- Still to confirm on the affected PC: that 0.5.0 opens Excel Link without closing Revit.

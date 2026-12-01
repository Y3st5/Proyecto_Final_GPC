# Diagnóstico técnico — JuegoGPC

**Fecha:** 01/12/2026
**Unity:** 6000.3.23f1 · **URP:** 17.3.0 · **Input System:** 1.20.0
**Escena de build:** `Assets/Scenes/SampleScene.unity` (única)

---

## 1. Resumen ejecutivo

| Área | Estado | Comentario corto |
|---|---|---|
| Código de gameplay | 🟢 Bien | Scripts claros, comentados y con validaciones. Hay 2–3 bugs latentes. |
| Menú / UI | 🟢 Bien | UI Toolkit funcional, modales, volumen y calidad persistentes. |
| Arte / shaders | 🟡 Mejorable | El look toon está aplicado **parcialmente**: 293 de 329 renderers en la escena principal, 35 siguen en URP/Lit. |
| Rendimiento | 🟡 Mejorable | Sin static batching ni occlusion; sin antialiasing; VSync apagado. |
| Assets / escenas | 🔴 Crítico | 101 MB de Assets, de los cuales 97,7 MB son 3 escenas enormes con mallas embebidas. |
| Versionado / backup | 🔴 Crítico | Proyecto dentro de OneDrive, repo Git sin LFS, `.gitignore` con reglas peligrosas. |
| Contenido de juego | 🟡 Incompleto | No hay audio, pausa, carga de escenas ni objetivo; la estación espacial no es accesible desde el build. |

**Conclusión:** el proyecto está bien encaminado en código y estilo visual, pero pierde muchísimo en **gestión de assets y reproducibilidad**. Los dos cambios con mayor retorno son: (1) sacar las mallas generadas de las escenas y eliminar la escena duplicada, y (2) arreglar el versionado (LFS + `.gitignore` + sacar `Library` de OneDrive).

---

## 2. Lo que está bien (mantener)

- Scripts con `[SerializeField]`, `[Header]`, `[Tooltip]`, validaciones y mensajes de error claros (`PlayerMovement`, `PlayerCameraFollow`, `MainMenuController`).
- Uso correcto del **New Input System** con asset asignado y fallback a la clase generada.
- Suavizados independientes del framerate con `1 - exp(-k·dt)` en movimiento y rotación.
- Menú con navegación por teclado, foco, modales con tokens anti-carrera y `PlayerPrefs` para volumen/calidad.
- URP en **Linear**, HDR, GC incremental y sin errores de compilación en los logs.
- No hay `.meta` huérfanos ni scripts rotos (los GUIDs "desconocidos" son de paquetes URP/Input System).
- La escena principal sí usa shaders toon en la mayoría del entorno (**293/329 renderers**).

---

## 3. Hallazgos priorizados

### 🔴 P0 — Impacto alto, arreglo relativamente barato

#### 3.1. Escenas gigantes con mallas embebidas
| Escena | Tamaño | GameObjects* | MeshRenderers | Mallas embebidas | En build |
|---|---:|---:|---:|---:|---|
| `espacio.unity` | **58,8 MB** | 1179 | 788 | 753 | ❌ |
| `prueba.unity` | **19,9 MB** | 474 | 334 | 335 | ❌ |
| `SampleScene.unity` | **19,0 MB** | 468 | 329 | 327 | ✅ |

`*` aproximado por conteo YAML.

- Las tres escenas suman **97,7 MB (96,6 % de `Assets`)**.
- Los generadores crean mallas con `new Mesh()` y las dejan guardadas dentro de la escena (`GeneradorVillaToon.cs:578`, `GeneradorEstacionEspacialToon.cs:133`). No existen como assets reutilizables ni como prefabs.
- `prueba.unity` es un **97 % idéntico** a `SampleScene.unity` (494 de ~500 nombres únicos en común). Parece una versión anterior sin toon: usa URP/Lit en 318/334 renderers, mientras que `SampleScene` usa toon en 293/329.

**Impacto:** escenas lentas de abrir/importar, memoria alta, conflictos de merge imposibles, repo y backups enormes, riesgo de superar límites de GitHub.

**Recomendación:**
1. Verificar que `prueba.unity` no tenga nada único y **eliminarla** (o moverla fuera del proyecto).
2. Guardar las mallas generadas con `AssetDatabase.CreateAsset(malla, "Assets/.../Nombre.asset")` y armar **prefabs** por edificio/grupo en lugar de hornear todo en la escena.
3. Renombrar `SampleScene` → `Villa` (o `Nivel_Villa`) y actualizar Build Settings.
4. Alternativa rápida si no quieren refactorizar: activar **Git LFS** para `*.unity` y asumir escenas grandes.

#### 3.2. Versionado y OneDrive
- El repositorio Git está en la carpeta padre (`..\.git`, ~45 MB) y el proyecto vive dentro de **OneDrive**.
- `Library/` pesa **2,07 GB** y se sincroniza con OneDrive → imports lentos, bloqueos de archivos y riesgo de corrupción.
- El `.gitignore` del padre tiene `*.json`, lo que ignora cualquier JSON nuevo (incluido `Packages/manifest.json` si se regenera). Hoy están trackeados, pero es una trampa.
- No se ignoran `*.csproj`, `*.slnx`, `.vs/`, `*.user`.
- No hay Git LFS para escenas de 58 MB.

**Recomendación:**
- Añadir al `.gitignore`: `*.csproj`, `*.slnx`, `*.user`, `.vs/`, `.idea/`, `obj/`, y quitar `*.json` (o reemplazarlo por reglas concretas).
- Configurar **Git LFS** para `*.unity`, `*.asset` pesados, `*.png` grandes.
- Sacar el proyecto de OneDrive **o** excluir de la sincronización `Library/`, `Temp/`, `Logs/`, `.vs/`, `obj/`.
- Añadir un README con pasos de apertura/regeneración.

#### 3.3. La estación espacial no es accesible desde el juego
- Solo `SampleScene` está en **Build Settings**.
- No existe ninguna llamada a `SceneManager.LoadScene` en el código (solo `GetActiveScene` para el rótulo del menú).
- `espacio.unity` (58 MB) y su contenido quedan como peso muerto.

**Recomendación:** decidir si la estación es un nivel jugable. Si sí: añadirla al build y un selector/carga desde el menú. Si no: sacarla del repo (o a una rama/backup) hasta que se use.

---

### 🟠 P1 — Rendimiento y calidad visual

#### 3.4. Sin static batching ni occlusion culling
- **0 objetos** con `StaticEditorFlags` en las 3 escenas.
- `SampleScene` tiene 329 renderers; `espacio` 788.
- La cámara tiene `OcclusionCulling = 1`, pero no hay bake de oclusión.

**Recomendación:** marcar como *Static* la villa/estación generada (excepto molino, aspas, luciérnagas y objetos animados), hornear **Occlusion Culling** y habilitar **Static Batching** en Player Settings. Es el cambio de rendimiento más rentable.

#### 3.5. Configuración gráfica mejorable
- `QualitySettings`: **antiAliasing = 0**, `vSyncCount = 0`, `pixelLightCount = 2`.
- URP PC: **MSAA = 1x**, `m_RequireDepthTexture = 1`, `m_RequireOpaqueTexture = 1`, SSAO activo, shadow cascades = 0.
- Ventana por defecto **1024×768** (el menú está diseñado a 1920×1080).
- Solo hay dos niveles de calidad: **Mobile** y **PC**; se usa PC.

**Recomendación:**
- Activar **MSAA 4x** en `PC_RPAsset` (el look toon gana mucho) o SMAA.
- `vSyncCount = 1` (o `Application.targetFrameRate = 60/120`).
- Resolución por defecto 1920×1080 y modo ventana/pantalla completa coherente.
- Desactivar `Opaque Texture` si ningún efecto lo usa; revisar coste de SSAO.
- Renombrar niveles a “Bajo / Alto” y, si no se apunta a móvil, eliminar el nivel Mobile y su RP asset.

#### 3.6. Trabajo por frame innecesario
- `CicloDiaNoche.Aplicar()` (`CicloDiaNoche.cs:206-283`) se ejecuta **cada frame** y reescribe `RenderSettings` (ambiente, niebla) y property blocks de todas las ventanas.
- `EstacionVida` en modo `Parpadeo` (`EstacionVida.cs:33-37`) activa/desactiva `Renderer.enabled` cada frame: rompe batching y no es apto para muchos objetos.
- La distancia de cámara se interpola con factores fijos por frame (`0.9f` / `0.12f` en `PlayerCameraFollow.cs:267`), por lo que cambia con los FPS.

**Recomendación:** actualizar luz/ambiente solo cuando cambie la hora de forma apreciable (p. ej. cada 0,1–0,25 s o con un `AnimationCurve`/evento), y para parpadeos usar emisión/property block o un shader, no `Renderer.enabled`. Suavizar la cámara con `1 - exp(-k·dt)`.

#### 3.7. Mezcla de estilos en la escena principal
En `SampleScene`, **35 renderers siguen en URP/Lit** aunque el resto es toon:

| Material | Renderers |
|---|---:|
| `Mat_Madera_Oscura` | 10 |
| `Mat_Pasto_Detalle` | 7 |
| `Mat_Madera_Clara` | 4 |
| `Mat_Flor_Rosa` | 3 |
| `Mat_Pasto_Claro` / `Mat_Flor_Amarilla` / `Mat_Roca` / `Mat_Flor_Blanca` | 2 c/u |
| `Mat_Hojas_Claras` / `Mat_Agua_Rio` / `Mat_Luz_Farol` | 1 c/u |

Además, en `espacio.unity` **`miShaderToon` está vacío** (`miShaderToon: {fileID: 0}`), por lo que la “Estación Espacial Toon” se generó con **URP/Lit** (749 de 788 renderers). El nombre promete toon, pero no lo usa.

**Recomendación:** asignar los materiales toon equivalentes a esos 35 renderers y, si la estación debe ser toon, asignar el shader antes de regenerar o hacer un script de migración de materiales.

---

### 🟠 P1 — Bugs y comportamiento

#### 3.8. El fallback por `Resources` deja el mapa de input sin habilitar
En `PlayerMovement.cs`:
- `ResolveAsset()` (líneas 95–105) puede devolver un asset cargado de `Resources` **sin** asignarlo a `inputActionsAsset` ni crear `generatedActions`.
- `EnableMap()` (líneas 149–161) solo habilita el mapa si `inputActionsAsset != null` o `generatedActions != null`.

Hoy funciona porque el asset está asignado en el Inspector, pero si alguien borra esa referencia y crea `Assets/Resources/InputSystem_Actions.inputactions`, **el jugador no se moverá**. Solución: guardar el asset resuelto en un campo (`resolvedAsset`) y habilitar siempre ese mapa.

#### 3.9. Salto en bordes
`OnJumpPerformed()` (`PlayerMovement.cs:261-265`) usa `controller.isGrounded`, no el raycast extra calculado en `ApplyGravityAndJump()`. En escalones/bordes puede rechazar un salto que visualmente debería permitirse. Guardar el estado `grounded` en un campo y usarlo también en el salto.

#### 3.10. La cámara gira mientras el menú está abierto
`PlayerCameraFollow.LateUpdate()` llama a `ReadLook()` sin comprobar si el menú está abierto o el cursor bloqueado (solo `CanToggleCameraMode` lo comprueba). Al mover el ratón sobre el menú, el yaw/pitch cambian y al pulsar Jugar apareces mirando a otro lado. Solución: no leer `Look` cuando `Cursor.lockState != Locked` o cuando `MainMenuController.IsMenuOpen`.

#### 3.11. El tiempo sigue corriendo en el menú
`CicloDiaNoche` usa `Time.deltaTime` y sigue avanzando mientras el jugador está desactivado. Con un día de **180 s**, un menú abierto un rato cambia la hora/noche. Considerar pausar el ciclo con el menú o usar `Time.unscaledDeltaTime` solo si se desea.

#### 3.12. Nombres de calidad poco amigables
`GetQualityDisplayName()` (`MainMenuController.cs:628-642`) solo traduce nombres estándar (“Low”, “High”…). Con los niveles actuales, el menú mostrará **“Mobile”** y **“PC”**. Renombrar los niveles en Project Settings o ampliar el mapeo.

#### 3.13. Generador de la estación dentro de `Assets/Script`
`GeneradorEstacionEspacialToon.cs` tiene **1585 líneas** y es un `MonoBehaviour` de runtime (no está en `Editor/`), además de estar adjunto a un GameObject en `espacio.unity`. Aunque use `#if UNITY_EDITOR`, se compila en el build y no registra `Undo`. Moverlo a `Assets/Editor/` (como el de la villa) o separar la generación en un editor script.

---

### 🟡 P2 — Organización y limpieza

- **Restos de plantilla:** `Assets/TutorialInfo/`, `Assets/Readme.asset`, componentes de ejemplo en los Volume Profiles (`TestVolume`, `CopyPasteTestComponent1..3`, `OutlineVolumeComponent`, `OasisFogVolumeComponent`).
- **Paquetes sin uso en el código:** `com.unity.cinemachine`, `com.unity.ai.navigation`, `com.unity.timeline`, `com.unity.visualscripting`, `com.unity.postprocessing` (PPv2 legacy, innecesario con URP) y `com.unity.modules.video`. Eliminarlos acelera imports y reduce superficie de errores.
- **Dependencia MCP sin versión fija:** `com.coplaydev.unity-mcp` apunta a `#main`; un cambio del repo externo puede romper el proyecto. Fijar un commit/tag o moverlo a un proyecto de herramientas.
- **Assets huérfanos:** 15 materiales sin usar, 2 shader graphs sin usar (`Shader_Toon_Puente`, `Shader_Toon_Puente_Oscuro`) y familias duplicadas de shaders (`Shader_Toon_*` vs `Toon_*`).
- **Nombres con espacios** (`Material_Casa 1.mat`, `Toon_Luz 1.shadergraph`, `Textura de agua azul estilizada.png`): incómodos para CLI, builds y automatización.
- **Estructura:** `Assets/Script` (singular) mezclado con `Assets/Shader_Graph`, `Assets/VillaGenerada`, `Assets/EstacionEspacial`. Conviene `Assets/_Project/{Scripts,Scenes,Prefabs,Art,Settings,UI,Shaders}` y `Scripts/Input/InputSystem_Actions.cs` (hoy en la raíz de `Assets`).
- **Sin asmdef, sin namespaces, sin tests** (aunque `com.unity.test-framework` está instalado). Para un proyecto final, al menos separar runtime/editor con asmdef.
- **Player Settings:** `companyName: DefaultCompany`, `bundleVersion: 0.1.0`, splash por defecto. Poner nombre real y versión antes de entregar.
- **Juego:** no hay `AudioSource` en ninguna escena, ni pausa, ni `Animator`, ni carga de niveles, ni condiciones de victoria/objetivo. Es un escenario caminable; si la entrega es un “juego”, falta el bucle jugable.

---

## 4. Plan de acción sugerido

### Quick wins (≈1–2 h)
1. Verificar y eliminar `prueba.unity`; sacar del repo `TutorialInfo`/`Readme.asset`.
2. Arreglar `.gitignore` (`*.json` fuera; añadir `*.csproj`, `*.slnx`, `.vs/`) y activar LFS para `*.unity`.
3. Excluir `Library/`, `Temp/`, `Logs/`, `.vs/` de OneDrive.
4. Activar MSAA 4x, VSync, resolución 1920×1080.
5. Marcar la villa como *Static* (excepto animados) y hornear Occlusion Culling.
6. Asignar materiales toon a los 35 renderers que siguen en URP/Lit.
7. Arreglar el nombre de los niveles de calidad y el bug de `Resources` en `PlayerMovement`.

### Medio plazo (≈1 día)
8. Guardar mallas generadas como assets + prefabs; bajar escenas a < 5–10 MB.
9. Añadir carga de escenas y decidir el rol de la estación; configurar Build Settings.
10. Pausa real (menú) + detener ciclo día/noche y lectura de cámara en el menú.
11. Mover el generador de la estación a `Editor/`; limpiar paquetes y assets huérfanos.
12. Añadir audio (al menos ambiente + pasos) y un primer objetivo jugable.

### Estructural (si hay tiempo)
13. Prefabs + escenas aditivas, asmdef, namespaces, tests básicos y CI de compilación.
14. Revisar presupuesto de render (draw calls, luces, SSAO) con Profiler/Rendering Debugger.
15. Documentar en README el flujo de generación y las convenciones.

---

## 5. Checklist de verificación

- [ ] Build de Windows compila y arranca en < 5 s sin errores en consola.
- [ ] `SampleScene` pesa < 5 MB y `prueba`/`espacio` no están en el repo (o están en LFS).
- [ ] Clone limpio del repo funciona sin `Library` ni `Temp`.
- [ ] 60 FPS estables en la escena principal (Profiler: CPU/GPU < 16 ms).
- [ ] 0 materiales `URP/Lit` en la villa (salvo decisión artística).
- [ ] El menú no mueve la cámara ni avanza el tiempo.
- [ ] Volumen/calidad persisten entre ejecuciones y los textos son correctos.
- [ ] El build no incluye paquetes/código de editor innecesario.

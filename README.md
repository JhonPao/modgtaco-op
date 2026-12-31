# OfflineCoop (GTA V Enhanced)

Cooperativo local para los papuamigos **offline** en un solo PC: el jugador 1 controla al personaje principal
(teclado o primer mando) y el jugador 2 controla a un segundo personaje con el segundo
mando (XInput), con camara independiente y pantalla dividida renderizada sobre Direct3D 12.

- Configuracion: `config/OfflineCoop.ini` (se copia a `dist\scripts\OfflineCoop.ini`).
- Interfaz y menus: **solo LemonUI** (`lib/LemonUI.SHVDN3.dll`); **no se usa `NativeUI.dll`**.
- Compilacion: `build-tools/build.ps1` -> `dist\`.

---

## Arquitectura objetivo

| Artefacto | Ubicacion final en GTA V Enhanced | Funcion |
| --- | --- | --- |
| `OfflineCoopMod.asi` | Raiz del juego | Plugin C++ de pantalla dividida (hook D3D12/DXGI): captura las dos vistas, compone la division vertical/horizontal, sincronia, cuadros por camara y proporciones; escribe `OfflineCoopMod.log`. |
| `xinputblock.asi` | Raiz del juego | Plugin C++ con hooks IAT de XInput que bloquea/aisla el segundo mando para que el juego no lo consuma como J1 y lo deje libre para el jugador 2; escribe `xinputblock.log`. |
| `scripts\OfflineCoop.dll` | `<GTA V Enhanced>\scripts\` | Script C# (SHVDN3, `net48`/`x64`): crea y controla al jugador 2, camara, movimiento, armas y municion compartidas, dibujo de mira/selector y menu LemonUI; lee `OfflineCoop.ini` y llama a las exportaciones del `.asi`. |
| `scripts\OfflineCoop.ini` | `<GTA V Enhanced>\scripts\` | Configuracion editable (teclas F5-F10, modelo, modos, mando, interfaz, debug). |
| `scripts\LemonUI.SHVDN3.dll` | `<GTA V Enhanced>\scripts\` | Unica libreria de menus/interfaz, incluida en `lib\`. |

`NativeUI.dll` **no forma parte de la arquitectura** y no debe copiarse al juego.

> **Artefactos generados por el build:** `build-tools\build.ps1` genera siempre
> `dist\OfflineCoopMod.asi`, `dist\xinputblock.asi`,
> `dist\scripts\LemonUI.SHVDN3.dll` y `dist\scripts\OfflineCoop.ini`;
> `dist\scripts\OfflineCoop.dll` se genera solo cuando
> `lib\ScriptHookVDotNet3.dll` este presente.

### Exports y lectura de `OfflineCoop.ini` en `main`

- `OfflineCoopMod.asi` (`src\OfflineCoopMod\OfflineCoopMod.cpp`) exporta
  `GetApiVersion`, `Ready`, `SetFrame2` y `Shutdown` (`extern "C"`). Lee
  `[Debug] LogActivo` de `scripts\OfflineCoop.ini` al cargarse y escribe
  `OfflineCoopMod.log` junto al modulo ASI (no junto al ejecutable del juego).
- `xinputblock.asi` (`src\xinputblock\xinputblock.cpp`) exporta
  `OfflineCoop_GetApiVersion`, `OfflineCoop_GetRawXInputState`,
  `OfflineCoop_SetBlockedMask`, `OfflineCoop_GetBlockedMask` y
  `OfflineCoop_SetEnabled` (`extern "C" __cdecl`, sin decorar, aptos para
  P/Invoke). Lee `[Debug] LogActivo` y `[Mando] IndiceMandoJ2` de
  `scripts\OfflineCoop.ini` y escribe `xinputblock.log` junto al modulo ASI.
  `IndiceMandoJ2` es valido en `1..3` (mascara `1 << IndiceMandoJ2`); un valor
  `<= 0` o `> 3` no bloquea el mando 0 (J1), deja la mascara efectiva en `0` y
  registra una advertencia en `xinputblock.log`.
### Modulo C# modular (`src\OfflineCoop\`)

`scripts\OfflineCoop.dll` se compila a partir de la arquitectura modular de `src\OfflineCoop\`,
ya refactorizada en Fase 3 (sin el antiguo monolito `SegundoJugador.3.cs`, sin
`SplitScreen.asi` y sin `NativeUI`):

| Archivo | Funcion |
| --- | --- |
| `Config.cs` | Carga y guardado real de `scripts\OfflineCoop.ini` (`GetPrivateProfileStringW` / `WritePrivateProfileStringW`), con validacion de rangos y persistencia desde el menu `F10` y al detectar mandos. |
| `NativeBridge.cs` | P/Invoke `__cdecl` seguro a `OfflineCoopMod.asi` y `xinputblock.asi` (_api version_ y `Ready` antes de usar exports), con fallback a `XInputGetState` de `xinput1_4.dll` cuando `xinputblock.asi` no esta disponible. |
| `MandoJ2.cs` | Deteccion dinamica de mandos en `1..3`, reconexion sin bloquear al jugador 1 (indice `0`), filtrado de botones espurios y zona muerta configurable. |
| `CamaraSplit.cs` | Camaras y renderizado con las APIs modernas `Camera.Create` y `ScriptCameraDirector`, sin warnings obsoletos; aplica modo, sincronia, cuadros por camara y proporciones. |
| `ArmasSync.cs` | Sincronizacion bidireccional de inventario y deltas de municion entre J1 y J2, incluidas armas cuerpo a cuerpo, con selector de armas. |
| `Jugador2.cs` | Maquina de estados `EstadoJ2` (pie, apuntar, disparar, cuerpo a cuerpo, vehiculo, pasajero, pausa, muerto), pausa/cinematicas y sin retraso fijo de 300 ms. |
| `MenuUI.cs` | Menu **LemonUI** en `F10`, mira y selector de armas respetando `Config`, con guardado de `OfflineCoop.ini`; sin `NativeUI`. |
| `OfflineCoopScript.cs` | Orquestador SHVDN3: carga `Config`, instancia los modulos, atiende las teclas configurables `F5`-`F10` y realiza limpieza completa en `Aborted`. |

---

## Estado y pendientes

- **Implementado en codigo (`main`):** Fases 0, 1, 2 y 3, incluida la arquitectura modular de `src\OfflineCoop\`, el menu `F10` con LemonUI y la lectura/guardado real de `OfflineCoop.ini`.
- **Pendiente:** pruebas en runtime dentro de GTA V Enhanced (despliegue, carga de `.asi`, mandos, pantalla dividida, menu y persistencia de INI).
- **Mejora opcional de Fase 4:** hooks globales DXGI (por ejemplo con MinHook) para maxima compatibilidad con overlays.

---

## Herramientas externas necesarias

Deben estar instaladas en la carpeta de **GTA V Enhanced** antes de compilar o probar
(provistas por ScriptHookV y ScriptHookVDotNet, no incluidas en este repositorio):

| Archivo | Ubicacion en GTA V Enhanced | Para que sirve |
| --- | --- | --- |
| `ScriptHookV.dll` | Raiz | Runtime base que carga los plugins `.asi`. |
| `dinput8.dll` | Raiz | Cargador/chain de `.asi` usado por ScriptHookV. |
| `ScriptHookVDotNet.asi` | Raiz | Carga el runtime de scripts .NET. |
| `ScriptHookVDotNet2.dll` | Raiz | Runtime SHVDN2 del paquete ScriptHookVDotNet. |
| `ScriptHookVDotNet3.dll` | Raiz | Runtime SHVDN3 que ejecuta `scripts\OfflineCoop.dll`; **ademas hay que copiar una copia a `lib\`** para compilar (ver `lib/README.md`). |

Ademas, para ejecutar el build: **Visual Studio 2019/2022** con herramientas C++ x64
(`vswhere.exe` + `vcvars64.bat`), **PowerShell 5.1** y **dotnet SDK / MSBuild** capaz de
compilar `net48`.

> **Requisito `net48`:** para compilar `src\OfflineCoop\OfflineCoop.csproj` hace falta el
> **targeting pack de .NET Framework 4.8** (referencia `net48`). Si `dotnet build` falla
> indicando que faltan las referencias de `net48`, instala el targeting pack (por ejemplo,
> el componente ".NET Framework 4.8 targeting pack" en Visual Studio Installer o el
> paquete `Microsoft.NETFramework.ReferenceAssemblies.net48`).

---

## Como ejecutar `build-tools\build.ps1`

Desde la raiz del repositorio, en PowerShell:

```powershell
.\build-tools\build.ps1
```

Si la politica de ejecucion lo bloquea:

```powershell
powershell -ExecutionPolicy Bypass -File .\build-tools\build.ps1
```

El script, en orden:
1. Localiza Visual Studio con `vswhere.exe` y carga `vcvars64.bat`.
2. Compila `src\OfflineCoopMod\OfflineCoopMod.cpp` -> `dist\OfflineCoopMod.asi`.
3. Compila `src\xinputblock\*.cpp` -> `dist\xinputblock.asi`.
4. Si existe `lib\ScriptHookVDotNet3.dll`, ejecuta
   `dotnet build src\OfflineCoop\OfflineCoop.csproj -c Release -o dist\scripts`
   -> `dist\scripts\OfflineCoop.dll`; si falta, avisa y omite este paso.
5. Copia `lib\LemonUI.SHVDN3.dll` y `config\OfflineCoop.ini` a `dist\scripts\`.

El build **no copia nada a la carpeta del juego**: hazlo manualmente con el checklist
siguiente tras cada build.

---

## Checklist: que copiar de `dist\` a `<GTA V Enhanced>\`

| Origen (`dist\`) | Destino en `<GTA V Enhanced>\` | Desde |
| --- | --- | --- |
| `dist\OfflineCoopMod.asi` | `OfflineCoopMod.asi` | Fase 2 |
| `dist\xinputblock.asi` | `xinputblock.asi` | Fase 3 |
| `dist\scripts\OfflineCoop.dll` | `scripts\OfflineCoop.dll` | Fase 1 |
| `dist\scripts\OfflineCoop.ini` | `scripts\OfflineCoop.ini` | Fase 1 |
| `dist\scripts\LemonUI.SHVDN3.dll` | `scripts\LemonUI.SHVDN3.dll` | Fase 1 (obligatorio desde la fase 4) |

**No copiar** a `scripts\`: `ScriptHookVDotNet3.dll` (va en la raiz del juego y en `lib\`
para compilar), `NativeUI.dll` (no se usa), ni `.pdb`/`.obj`/`.lib`/`.exp` de `build\`.
Si hay una version anterior del mod en el juego, reemplaza todos los archivos a la vez
y no dejes un `SplitScreen.asi` antiguo junto a `OfflineCoopMod.asi`.

---

## Checklist de pruebas por fase (Fases 0 a 5)

### Fase 0 - Entorno y build
- [ ] GTA V Enhanced arranca con `ScriptHookV.dll`, `dinput8.dll`, `ScriptHookVDotNet.asi`,
      `ScriptHookVDotNet2.dll` y `ScriptHookVDotNet3.dll` en la raiz, sin errores de carga.
- [ ] `ScriptHookVDotNet3.dll` copiado a `lib\` (ver `lib/README.md`).
- [ ] `.\build-tools\build.ps1` termina sin errores y genera `dist\OfflineCoopMod.asi`,
      `dist\xinputblock.asi`, `dist\scripts\LemonUI.SHVDN3.dll` y
      `dist\scripts\OfflineCoop.ini`; si la referencia SHVDN3 esta presente, genera
      tambien `dist\scripts\OfflineCoop.dll`.
- [ ] Estructura Fase 0A verificada: `src\OfflineCoop\`, `src\OfflineCoopMod\`,
      `src\xinputblock\`, `config\`, `lib\` y `build-tools\`.

### Fase 1 - Jugador 2 y segundo mando
- [ ] Copiar `dist\scripts\OfflineCoop.dll`, `dist\scripts\OfflineCoop.ini` y
      `dist\scripts\LemonUI.SHVDN3.dll` a `<GTA V Enhanced>\scripts\`.
- [ ] Conectar dos mandos; `MandoJ2` detecta dinamicamente un mando en `1..3` segun
      `IndiceMandoJ2` (por defecto, indice 1 = segundo mando).
- [ ] `F5` crea a Franklin junto a J1 con las armas y la municion copiadas; pulsar `F5`
      otra vez lo elimina y cierra la camara.
- [ ] Con el mando 2: stick izq. mover, stick der. orientar camara, `LT` apuntar,
      `RT` disparar, `A` correr, `X` saltar, `B` golpear, `LB/RB` cambiar arma
      (aparece el selector), `Y` entrar/salir de vehiculo (RT acelera, LT frena),
      `BACK` ver la camara del J2 a pantalla completa.
- [ ] La municion gastada por J2 se descuenta de J1.

### Fase 2 - Pantalla dividida D3D12 (`OfflineCoopMod.asi`)
- [ ] Copiar `dist\OfflineCoopMod.asi` a la raiz del juego.
- [ ] `F5` y luego `F6`: no aparece el aviso `OfflineCoopMod.asi no esta listo`; se genera
      `OfflineCoopMod.log` en la carpeta del juego con `ganchos instalados` y
      `listo: primer cuadro procesado`.
- [ ] `F6` cicla sin division -> vertical -> horizontal -> sin division sin parpadeos.
- [ ] `F7` cambia el retraso de sincronia (0..7, tambien en el menu `F10`), `F8` los cuadros
      por camara (1..4) y `F9` alterna proporcion original / llenar pantalla.
- [ ] En pausa o menus del juego la imagen vuelve a la vista normal; sin artefactos
      graves ni caida brusca de FPS.

### Fase 3 - Aislamiento de mando (`xinputblock.asi`)
- [ ] Copiar `dist\xinputblock.asi` a la raiz del juego.
- [ ] El mando 1 mueve exclusivamente a J1 y el mando 2 exclusivamente a J2:
      abrir menus, pausa o entrar en vehiculo no hace que el juego robe el mando 2.
- [ ] Desconectar/reconectar mandos mantiene los indices asignados y `BloquearMandoEnJuego=1`
      surte efecto; sin entradas duplicadas ni respuestas fantasma.

### Fase 4 - Interfaz LemonUI y configuracion INI
- [ ] En `<GTA V Enhanced>\scripts\` solo esta `LemonUI.SHVDN3.dll` como libreria de
      interfaz; **no existe `NativeUI.dll`**.
- [ ] `F10` abre/cierra el menu LemonUI y permite editar los valores de
      `config\OfflineCoop.ini` (teclas, modo, sincronia, cuadros por camara,
      proporcion, indice de mando, zona muerta, avisos, mira y selector).
- [ ] `MostrarAvisos=0`, `MostrarMira=0` y `MostrarSelectorArmas=0` ocultan los
      elementos correspondientes; los cambios persisten tras reiniciar el juego.
- [ ] `LogActivo=0` al arrancar desactiva el logging de ambos `.asi`
      (`OfflineCoopMod.log` y `xinputblock.log`) y `LogActivo=1` lo activa sin errores.

### Fase 5 - Integracion final y regresion
- [ ] Despliegue limpio: raiz con `OfflineCoopMod.asi` y `xinputblock.asi` (mas las DLL
      externas); `scripts\` con `OfflineCoop.dll`, `OfflineCoop.ini` y
      `LemonUI.SHVDN3.dll`; sin `SplitScreen.asi` ni `NativeUI.dll` sobrantes.
- [ ] Prueba completa en frio: arrancar el juego -> `F5` -> `F6` -> `F7`/`F8`/`F9` ->
      conduccion, combate, cambio de arma, vehiculos, pausa, guardado/carga y salida,
      sin crashes ni excepciones en `ScriptHookV.log`, `OfflineCoopMod.log` ni
      `xinputblock.log`.
- [ ] Recompilar desde cero con `build-tools\build.ps1` reproduce exactamente el
      contenido de `dist\` y los archivos desplegados coinciden con el commit de `main`.

# Dependencias de compilacion (`lib\`)

## `LemonUI.SHVDN3.dll` (ya incluida)

`lib/LemonUI.SHVDN3.dll` **ya esta incluida en el repositorio** y esta referenciada por
`src/OfflineCoop/OfflineCoop.csproj`. Es la **unica** libreria de menus e interfaz del
proyecto (compilada para ScriptHookVDotNet 3).

- **NO se usa `NativeUI.dll`**: no la añadas a `lib\`, no la referencies en el `.csproj`
  y no la copies a `scripts\`.
- `build-tools\build.ps1` copia automaticamente `lib\LemonUI.SHVDN3.dll` a
  `dist\scripts\LemonUI.SHVDN3.dll`; ese archivo si debe copiarse junto a
  `scripts\OfflineCoop.dll` en la carpeta de GTA V Enhanced.

## `ScriptHookVDotNet3.dll` (se debe copiar desde el juego)

Para compilar `scripts\OfflineCoop.dll` (proyecto `src\OfflineCoop\OfflineCoop.csproj`,
`net48` / `x64`) **hay que copiar `ScriptHookVDotNet3.dll` desde la carpeta de
GTA V Enhanced a `lib\`**:

```
copia "<GTA V Enhanced>\ScriptHookVDotNet3.dll" "lib\ScriptHookVDotNet3.dll"
```

Esta DLL es **solo referencia de compilacion**:

- Viene instalada por ScriptHookVDotNet en la raiz de GTA V Enhanced (junto a
  `ScriptHookVDotNet.asi` y `ScriptHookVDotNet2.dll`), donde ademas debe permanecer
  para que el juego ejecute los scripts.
- `build-tools\build.ps1` comprueba si existe `lib\ScriptHookVDotNet3.dll`: si esta,
  ejecuta `dotnet build src\OfflineCoop\OfflineCoop.csproj -c Release -o dist\scripts`
  y genera `dist\scripts\OfflineCoop.dll`; si falta, muestra un aviso y omite la
  compilacion del proyecto C# (el `.csproj` tambien falla explicitamente sin ella).
- No es necesario copiarla a `dist\scripts\` ni a `<GTA V Enhanced>\scripts\`.
- Al ser un binario de terceros, **no la subas al repositorio**.

## Resumen

| Archivo | Origen | Estado | Uso |
| --- | --- | --- | --- |
| `LemonUI.SHVDN3.dll` | Incluido en el repo | Presente | Unico motor de interfaz; se copia a `dist\scripts\` |
| `ScriptHookVDotNet3.dll` | `<GTA V Enhanced>\ScriptHookVDotNet3.dll` | Copiar a `lib\` | Referencia de compilacion de `OfflineCoop.dll` |
| `NativeUI.dll` | — | **No se usa** | No incluir ni referenciar |

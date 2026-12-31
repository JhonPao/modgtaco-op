// xinputblock.cpp - Aisla el mando del jugador 2 (XInput) para OfflineCoop.
//
// El modulo ASI engancha la IAT de XInputGetState, XInputGetStateEx (ordinal
// 100), XInputSetState y XInputGetCapabilities en el ejecutable principal y en
// modulos no-sistema. Cuando el bloqueo esta activo para un indice de mando,
// las llamadas del juego devuelven ERROR_DEVICE_NOT_CONNECTED (1167) y limpian
// la estructura de salida. OfflineCoop.dll (fase 3) puede leer el mando real y
// controlar el bloqueo mediante las funciones exportadas OfflineCoop_*.
#include <windows.h>
#include <tlhelp32.h>
#include <xinput.h>
#include <stdio.h>
#include <stdarg.h>
#include <string.h>

#ifndef ERROR_DEVICE_NOT_CONNECTED
#define ERROR_DEVICE_NOT_CONNECTED 1167L
#endif

typedef DWORD(WINAPI* PFN_XInputGetState)(DWORD, XINPUT_STATE*);
typedef DWORD(WINAPI* PFN_XInputSetState)(DWORD, XINPUT_VIBRATION*);
typedef DWORD(WINAPI* PFN_XInputGetCapabilities)(DWORD, DWORD, XINPUT_CAPABILITIES*);

static HINSTANCE g_hModule;
static HANDLE g_hStop;
static HANDLE g_hThread;
static CRITICAL_SECTION g_csMask;
static CRITICAL_SECTION g_csMods;
static CRITICAL_SECTION g_csLog;
static CRITICAL_SECTION g_csInit;

static DWORD g_blockedMask = 0;
static int g_enabled = 1;

static bool g_logEnabled = false;
static char g_iniPath[MAX_PATH];
static char g_logPath[MAX_PATH];

static PFN_XInputGetState g_realGetState = NULL;
static PFN_XInputGetState g_realGetStateEx = NULL;
static PFN_XInputSetState g_realSetState = NULL;
static PFN_XInputGetCapabilities g_realGetCapabilities = NULL;

static const int MAX_TRACKED_MODULES = 512;
static HMODULE g_trackedModules[MAX_TRACKED_MODULES];
static int g_trackedCount = 0;

static void Log(const char* fmt, ...)
{
    if (!g_logEnabled || g_logPath[0] == '\0')
        return;

    char msg[1024];
    va_list ap;
    va_start(ap, fmt);
    vsnprintf(msg, sizeof(msg), fmt, ap);
    va_end(ap);
    msg[sizeof(msg) - 1] = '\0';

    EnterCriticalSection(&g_csLog);
    FILE* f = fopen(g_logPath, "a");
    if (f)
    {
        fprintf(f, "%lu %s\n", (unsigned long)GetTickCount(), msg);
        fclose(f);
    }
    LeaveCriticalSection(&g_csLog);
}

static bool IsBlockedForIndex(DWORD dwUserIndex)
{
    bool blocked = false;
    if (dwUserIndex < 32)
    {
        EnterCriticalSection(&g_csMask);
        blocked = (g_enabled != 0) && ((g_blockedMask & (1u << dwUserIndex)) != 0);
        LeaveCriticalSection(&g_csMask);
    }
    return blocked;
}

static DWORD WINAPI HookGetState(DWORD dwUserIndex, XINPUT_STATE* pState)
{
    if (IsBlockedForIndex(dwUserIndex))
    {
        if (pState)
            memset(pState, 0, sizeof(XINPUT_STATE));
        return ERROR_DEVICE_NOT_CONNECTED;
    }
    if (!g_realGetState)
        return ERROR_DEVICE_NOT_CONNECTED;
    return g_realGetState(dwUserIndex, pState);
}

static DWORD WINAPI HookGetStateEx(DWORD dwUserIndex, XINPUT_STATE* pState)
{
    if (IsBlockedForIndex(dwUserIndex))
    {
        if (pState)
            memset(pState, 0, sizeof(XINPUT_STATE));
        return ERROR_DEVICE_NOT_CONNECTED;
    }
    if (!g_realGetStateEx)
        return ERROR_DEVICE_NOT_CONNECTED;
    return g_realGetStateEx(dwUserIndex, pState);
}

static DWORD WINAPI HookSetState(DWORD dwUserIndex, XINPUT_VIBRATION* pVibration)
{
    if (IsBlockedForIndex(dwUserIndex))
        return ERROR_DEVICE_NOT_CONNECTED;
    if (!g_realSetState)
        return ERROR_DEVICE_NOT_CONNECTED;
    return g_realSetState(dwUserIndex, pVibration);
}

static DWORD WINAPI HookGetCapabilities(DWORD dwUserIndex, DWORD dwFlags, XINPUT_CAPABILITIES* pCapabilities)
{
    if (IsBlockedForIndex(dwUserIndex))
    {
        if (pCapabilities)
            memset(pCapabilities, 0, sizeof(XINPUT_CAPABILITIES));
        return ERROR_DEVICE_NOT_CONNECTED;
    }
    if (!g_realGetCapabilities)
        return ERROR_DEVICE_NOT_CONNECTED;
    return g_realGetCapabilities(dwUserIndex, dwFlags, pCapabilities);
}

static void ResolveRealFunctions()
{
    EnterCriticalSection(&g_csInit);

    static const char* dllNames[3] = { "xinput1_4.dll", "xinput1_3.dll", "xinput9_1_0.dll" };

    for (int i = 0; i < 3; ++i)
    {
        bool needBasic = !(g_realGetState && g_realSetState && g_realGetCapabilities);
        bool needEx = !g_realGetStateEx && (i == 0 || i == 1);
        if (!needBasic && !needEx)
            break;

        HMODULE h = GetModuleHandleA(dllNames[i]);
        bool loadedNow = false;
        if (!h)
        {
            h = LoadLibraryA(dllNames[i]);
            loadedNow = true;
        }
        if (!h)
        {
            Log("XInput: no se pudo cargar %s", dllNames[i]);
            continue;
        }
        if (loadedNow)
            Log("XInput: cargada %s", dllNames[i]);

        if (!g_realGetState)
        {
            FARPROC p = GetProcAddress(h, "XInputGetState");
            if (p)
            {
                g_realGetState = reinterpret_cast<PFN_XInputGetState>(p);
                Log("XInput: %s XInputGetState=%p", dllNames[i], (void*)p);
            }
        }
        if (!g_realSetState)
        {
            FARPROC p = GetProcAddress(h, "XInputSetState");
            if (p)
            {
                g_realSetState = reinterpret_cast<PFN_XInputSetState>(p);
                Log("XInput: %s XInputSetState=%p", dllNames[i], (void*)p);
            }
        }
        if (!g_realGetCapabilities)
        {
            FARPROC p = GetProcAddress(h, "XInputGetCapabilities");
            if (p)
            {
                g_realGetCapabilities = reinterpret_cast<PFN_XInputGetCapabilities>(p);
                Log("XInput: %s XInputGetCapabilities=%p", dllNames[i], (void*)p);
            }
        }
        if (!g_realGetStateEx && (i == 0 || i == 1))
        {
            FARPROC p = GetProcAddress(h, (LPCSTR)MAKEINTRESOURCEA(100));
            if (!p)
                p = GetProcAddress(h, "XInputGetStateEx");
            if (p)
            {
                g_realGetStateEx = reinterpret_cast<PFN_XInputGetState>(p);
                Log("XInput: %s XInputGetStateEx(ordinal 100)=%p", dllNames[i], (void*)p);
            }
        }
    }

    LeaveCriticalSection(&g_csInit);
}

static bool PathHasDirPrefix(const char* path, const char* dir)
{
    size_t len = strlen(dir);
    while (len > 0 && (dir[len - 1] == '\\' || dir[len - 1] == '/'))
        --len;
    if (len == 0)
        return false;
    if (_strnicmp(path, dir, len) != 0)
        return false;
    char c = path[len];
    return c == '\\' || c == '/' || c == '\0';
}

static bool IsSystemPath(const char* path)
{
    char sys[MAX_PATH];
    UINT n = GetSystemDirectoryA(sys, MAX_PATH);
    if (n > 0 && n < MAX_PATH && PathHasDirPrefix(path, sys))
        return true;
    n = GetSystemWow64DirectoryA(sys, MAX_PATH);
    if (n > 0 && n < MAX_PATH && PathHasDirPrefix(path, sys))
        return true;
    return false;
}

static const char* BaseNameOf(const char* path)
{
    const char* base = path;
    for (const char* p = path; *p; ++p)
    {
        if (*p == '\\' || *p == '/')
            base = p + 1;
    }
    return base;
}

static int PatchModule(HMODULE hMod, const char* path)
{
    if (!hMod)
        return 0;

    BYTE* base = (BYTE*)hMod;
    IMAGE_DOS_HEADER* dos = (IMAGE_DOS_HEADER*)base;
    if (dos->e_magic != IMAGE_DOS_SIGNATURE)
        return 0;

    IMAGE_NT_HEADERS64* nt = (IMAGE_NT_HEADERS64*)(base + dos->e_lfanew);
    if (nt->Signature != IMAGE_NT_SIGNATURE)
        return 0;
    if (nt->OptionalHeader.Magic != IMAGE_NT_OPTIONAL_HDR64_MAGIC)
        return 0;

    DWORD impRva = nt->OptionalHeader.DataDirectory[IMAGE_DIRECTORY_ENTRY_IMPORT].VirtualAddress;
    if (impRva == 0)
        return 0;

    IMAGE_IMPORT_DESCRIPTOR* desc = (IMAGE_IMPORT_DESCRIPTOR*)(base + impRva);
    int patched = 0;

    for (; desc->Name != 0; ++desc)
    {
        const char* dllName = (const char*)(base + desc->Name);
        if (_strnicmp(dllName, "xinput", 6) != 0)
            continue;
        if (desc->FirstThunk == 0)
            continue;

        IMAGE_THUNK_DATA64* names = desc->OriginalFirstThunk
            ? (IMAGE_THUNK_DATA64*)(base + desc->OriginalFirstThunk)
            : (IMAGE_THUNK_DATA64*)(base + desc->FirstThunk);
        IMAGE_THUNK_DATA64* iat = (IMAGE_THUNK_DATA64*)(base + desc->FirstThunk);

        for (DWORD i = 0; names[i].u1.AddressOfData != 0; ++i)
        {
            ULONG_PTR hookAddr = 0;
            const char* hookName = NULL;

            if (IMAGE_SNAP_BY_ORDINAL64(names[i].u1.Ordinal))
            {
                WORD ord = (WORD)IMAGE_ORDINAL64(names[i].u1.Ordinal);
                if (ord == 100)
                {
                    hookAddr = (ULONG_PTR)&HookGetStateEx;
                    hookName = "XInputGetStateEx(ordinal 100)";
                }
                else if (ord == 2)
                {
                    hookAddr = (ULONG_PTR)&HookGetState;
                    hookName = "XInputGetState(ordinal 2)";
                }
                else if (ord == 3)
                {
                    hookAddr = (ULONG_PTR)&HookSetState;
                    hookName = "XInputSetState(ordinal 3)";
                }
                else if (ord == 4)
                {
                    hookAddr = (ULONG_PTR)&HookGetCapabilities;
                    hookName = "XInputGetCapabilities(ordinal 4)";
                }
            }
            else
            {
                IMAGE_IMPORT_BY_NAME* ibn = (IMAGE_IMPORT_BY_NAME*)(base + names[i].u1.AddressOfData);
                const char* name = (const char*)ibn->Name;
                if (strcmp(name, "XInputGetState") == 0)
                {
                    hookAddr = (ULONG_PTR)&HookGetState;
                    hookName = "XInputGetState";
                }
                else if (strcmp(name, "XInputGetStateEx") == 0)
                {
                    hookAddr = (ULONG_PTR)&HookGetStateEx;
                    hookName = "XInputGetStateEx";
                }
                else if (strcmp(name, "XInputSetState") == 0)
                {
                    hookAddr = (ULONG_PTR)&HookSetState;
                    hookName = "XInputSetState";
                }
                else if (strcmp(name, "XInputGetCapabilities") == 0)
                {
                    hookAddr = (ULONG_PTR)&HookGetCapabilities;
                    hookName = "XInputGetCapabilities";
                }
            }

            if (hookAddr == 0)
                continue;

            if (hookAddr == (ULONG_PTR)&HookGetState && !g_realGetState)
                continue;
            if (hookAddr == (ULONG_PTR)&HookGetStateEx && !g_realGetStateEx)
                continue;
            if (hookAddr == (ULONG_PTR)&HookSetState && !g_realSetState)
                continue;
            if (hookAddr == (ULONG_PTR)&HookGetCapabilities && !g_realGetCapabilities)
                continue;

            if (iat[i].u1.Function == hookAddr)
                continue;

            DWORD oldProt = 0;
            if (VirtualProtect(&iat[i].u1.Function, sizeof(ULONG_PTR), PAGE_READWRITE, &oldProt))
            {
                iat[i].u1.Function = hookAddr;
                DWORD tmp = 0;
                VirtualProtect(&iat[i].u1.Function, sizeof(ULONG_PTR), oldProt, &tmp);
                ++patched;
                Log("IAT: %s -> %s (%s)", path, hookName, dllName);
            }
        }
    }

    return patched;
}

static bool IsModuleTracked(HMODULE h)
{
    for (int i = 0; i < g_trackedCount; ++i)
    {
        if (g_trackedModules[i] == h)
            return true;
    }
    return false;
}

static void TrackModule(HMODULE h)
{
    if (g_trackedCount < MAX_TRACKED_MODULES)
        g_trackedModules[g_trackedCount++] = h;
}

static void ProcessModule(HMODULE h, const char* path)
{
    if (!h)
        return;

    EnterCriticalSection(&g_csMods);
    bool tracked = IsModuleTracked(h);
    LeaveCriticalSection(&g_csMods);
    if (tracked)
        return;

    char fullPath[MAX_PATH];
    fullPath[0] = '\0';
    if (!path || path[0] == '\0')
    {
        if (GetModuleFileNameA(h, fullPath, MAX_PATH) == 0)
            fullPath[0] = '\0';
        path = fullPath;
    }

    bool skip = false;
    if (h == g_hModule)
        skip = true;
    if (!skip && path[0] != '\0' && IsSystemPath(path))
        skip = true;
    if (!skip && path[0] != '\0')
    {
        const char* baseName = BaseNameOf(path);
        if (_stricmp(baseName, "xinputblock.asi") == 0 ||
            _stricmp(baseName, "OfflineCoopMod.asi") == 0)
            skip = true;
    }

    if (!skip && path[0] != '\0')
    {
        int n = PatchModule(h, path);
        if (n > 0)
            Log("Modulo parcheado: %s (%d entradas)", path, n);
    }

    EnterCriticalSection(&g_csMods);
    if (!IsModuleTracked(h))
        TrackModule(h);
    LeaveCriticalSection(&g_csMods);
}

static void ScanModules()
{
    HMODULE mainMod = GetModuleHandleA(NULL);
    if (mainMod)
        ProcessModule(mainMod, NULL);

    HANDLE snap = CreateToolhelp32Snapshot(TH32CS_SNAPMODULE | TH32CS_SNAPMODULE32, GetCurrentProcessId());
    if (snap == INVALID_HANDLE_VALUE)
        return;

    MODULEENTRY32 me;
    me.dwSize = sizeof(me);
    if (Module32First(snap, &me))
    {
        do
        {
            ProcessModule(me.hModule, me.szExePath);
        } while (Module32Next(snap, &me));
    }
    CloseHandle(snap);
}

static void BuildPaths()
{
    char modPath[MAX_PATH];
    modPath[0] = '\0';
    GetModuleFileNameA(g_hModule, modPath, MAX_PATH);

    char dir[MAX_PATH];
    lstrcpynA(dir, modPath, MAX_PATH);
    char* slash = strrchr(dir, '\\');
    if (!slash)
        slash = strrchr(dir, '/');
    if (slash)
        *slash = '\0';
    else
        dir[0] = '\0';

    if (dir[0] != '\0')
    {
        snprintf(g_iniPath, MAX_PATH, "%s\\scripts\\OfflineCoop.ini", dir);
        snprintf(g_logPath, MAX_PATH, "%s\\xinputblock.log", dir);
    }
    else
    {
        lstrcpynA(g_iniPath, "scripts\\OfflineCoop.ini", MAX_PATH);
        lstrcpynA(g_logPath, "xinputblock.log", MAX_PATH);
    }
}

static void LoadConfig()
{
    BuildPaths();

    int logActive = GetPrivateProfileIntA("Debug", "LogActivo", 1, g_iniPath);
    g_logEnabled = (logActive != 0);

    Log("=== xinputblock iniciado ===");
    Log("INI: %s", g_iniPath);

    int idx = GetPrivateProfileIntA("Mando", "IndiceMandoJ2", 1, g_iniPath);
    int originalIdx = idx;
    if (idx < 0)
        idx = 0;
    else if (idx > 3)
        idx = 3;
    if (idx != originalIdx)
        Log("Aviso: IndiceMandoJ2=%d fuera de rango 0..3; se usa %d", originalIdx, idx);
    if (idx == 0)
        Log("ADVERTENCIA: IndiceMandoJ2=0 bloquea el primer mando (J1); revisa scripts\\OfflineCoop.ini");

    int bloquear = GetPrivateProfileIntA("Mando", "BloquearMandoEnJuego", 1, g_iniPath);
    DWORD mask = (bloquear != 0) ? (1u << idx) : 0u;

    EnterCriticalSection(&g_csMask);
    g_blockedMask = mask;
    g_enabled = 1;
    LeaveCriticalSection(&g_csMask);

    Log("Config: IndiceMandoJ2=%d BloquearMandoEnJuego=%d mascara=0x%08lX LogActivo=%d",
        idx, bloquear != 0 ? 1 : 0, (unsigned long)mask, g_logEnabled ? 1 : 0);
}

static DWORD WINAPI WorkerThread(LPVOID)
{
    LoadConfig();
    ResolveRealFunctions();

    const int MAX_SCANS = 40;
    int scans = 0;
    for (int i = 0; i < MAX_SCANS; ++i)
    {
        if (WaitForSingleObject(g_hStop, 0) == WAIT_OBJECT_0)
            break;
        ScanModules();
        ++scans;
        if (i + 1 >= MAX_SCANS)
            break;
        if (WaitForSingleObject(g_hStop, 250) == WAIT_OBJECT_0)
            break;
    }

    Log("Re-escaneo finalizado (%d pasadas)", scans);
    return 0;
}

// ---------------------------------------------------------------------------
// API exportada para OfflineCoop.dll (fase 3)
// ---------------------------------------------------------------------------

extern "C" __declspec(dllexport) DWORD OfflineCoop_GetApiVersion()
{
    return 1;
}

extern "C" __declspec(dllexport) DWORD OfflineCoop_GetRawXInputState(DWORD userIndex, void* pState)
{
    if (!pState)
        return ERROR_INVALID_PARAMETER;
    if (!g_realGetState)
        ResolveRealFunctions();
    if (!g_realGetState)
        return ERROR_DEVICE_NOT_CONNECTED;
    memset(pState, 0, sizeof(XINPUT_STATE));
    return g_realGetState(userIndex, (XINPUT_STATE*)pState);
}

extern "C" __declspec(dllexport) DWORD OfflineCoop_SetBlockedMask(DWORD mask)
{
    EnterCriticalSection(&g_csMask);
    g_blockedMask = mask;
    LeaveCriticalSection(&g_csMask);
    Log("OfflineCoop_SetBlockedMask(0x%08lX)", (unsigned long)mask);
    return mask;
}

extern "C" __declspec(dllexport) DWORD OfflineCoop_GetBlockedMask()
{
    EnterCriticalSection(&g_csMask);
    DWORD mask = g_blockedMask;
    LeaveCriticalSection(&g_csMask);
    return mask;
}

extern "C" __declspec(dllexport) int OfflineCoop_SetEnabled(int enabled)
{
    int value = enabled ? 1 : 0;
    EnterCriticalSection(&g_csMask);
    g_enabled = value;
    LeaveCriticalSection(&g_csMask);
    Log("OfflineCoop_SetEnabled(%d)", value);
    return value;
}

BOOL WINAPI DllMain(HINSTANCE hinstDLL, DWORD fdwReason, LPVOID lpReserved)
{
    switch (fdwReason)
    {
    case DLL_PROCESS_ATTACH:
        g_hModule = hinstDLL;
        DisableThreadLibraryCalls(hinstDLL);
        InitializeCriticalSection(&g_csMask);
        InitializeCriticalSection(&g_csMods);
        InitializeCriticalSection(&g_csLog);
        InitializeCriticalSection(&g_csInit);
        g_hStop = CreateEventA(NULL, TRUE, FALSE, NULL);
        g_hThread = CreateThread(NULL, 0, WorkerThread, NULL, 0, NULL);
        break;

    case DLL_PROCESS_DETACH:
        if (g_hStop)
            SetEvent(g_hStop);
        if (lpReserved == NULL && g_hThread)
        {
            WaitForSingleObject(g_hThread, 3000);
            CloseHandle(g_hThread);
            g_hThread = NULL;
            if (g_hStop)
            {
                CloseHandle(g_hStop);
                g_hStop = NULL;
            }
            DeleteCriticalSection(&g_csMask);
            DeleteCriticalSection(&g_csMods);
            DeleteCriticalSection(&g_csLog);
            DeleteCriticalSection(&g_csInit);
        }
        break;
    }
    return TRUE;
}

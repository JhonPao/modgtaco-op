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
typedef BOOL(WINAPI* PFN_K32GetModuleInformation)(HANDLE, HMODULE, LPVOID, DWORD);

static HINSTANCE g_hModule;
static HANDLE g_hStop;
static HANDLE g_hThread;
static CRITICAL_SECTION g_csMask;
static CRITICAL_SECTION g_csMods;
static CRITICAL_SECTION g_csLog;
static CRITICAL_SECTION g_csInit;

static DWORD g_blockedMask = 0;
static int g_enabled = 1;
static volatile LONG g_bStopping = 0;
static volatile LONG g_bApiOverrideMask = 0;
static volatile LONG g_bApiOverrideEnabled = 0;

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

static bool IsStopping()
{
    return InterlockedCompareExchange(&g_bStopping, 0, 0) != 0;
}

static void Log(const char* fmt, ...)
{
    if (IsStopping() || !g_logEnabled || g_logPath[0] == '\0')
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
    if (dwUserIndex >= XUSER_MAX_COUNT)
        return false;

    bool blocked = false;
    EnterCriticalSection(&g_csMask);
    blocked = (g_enabled != 0) && ((g_blockedMask & (1u << dwUserIndex)) != 0);
    LeaveCriticalSection(&g_csMask);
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

    // Orden de preferencia: xinput1_4, xinput1_3, xinput9_1_0. Cada funcion se
    // resuelve solo si la DLL realmente la exporta; xinput9_1_0 no exporta el
    // ordinal 100 (XInputGetStateEx), asi que nunca se le consulta.
    static const char* dllNames[3] = { "xinput1_4.dll", "xinput1_3.dll", "xinput9_1_0.dll" };

    for (int i = 0; i < 3; ++i)
    {
        bool needBasic = !(g_realGetState && g_realSetState && g_realGetCapabilities);
        bool allowEx = (i == 0 || i == 1);
        bool needEx = allowEx && !g_realGetStateEx;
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
        if (needEx)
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

static DWORD GetModuleImageSize(HMODULE hMod)
{
    static PFN_K32GetModuleInformation pfn = NULL;
    if (!pfn)
    {
        HMODULE k32 = GetModuleHandleA("kernel32.dll");
        if (k32)
            pfn = reinterpret_cast<PFN_K32GetModuleInformation>(
                GetProcAddress(k32, "K32GetModuleInformation"));
    }
    if (pfn)
    {
        struct
        {
            LPVOID lpBaseOfDll;
            DWORD SizeOfImage;
            LPVOID EntryPoint;
        } mi;
        mi.lpBaseOfDll = NULL;
        mi.SizeOfImage = 0;
        mi.EntryPoint = NULL;
        if (pfn(GetCurrentProcess(), hMod, &mi, sizeof(mi)) && mi.SizeOfImage > 0)
            return mi.SizeOfImage;
    }
    return 0;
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

static bool IsRangeReadable(const void* ptr, size_t size)
{
    if (!ptr || size == 0)
        return false;
    const BYTE* cur = (const BYTE*)ptr;
    const BYTE* end = cur + size;
    if (end < cur)
        return false;
    while (cur < end)
    {
        MEMORY_BASIC_INFORMATION mbi;
        if (VirtualQuery(cur, &mbi, sizeof(mbi)) == 0)
            return false;
        if (mbi.State != MEM_COMMIT)
            return false;
        if (mbi.Protect & (PAGE_NOACCESS | PAGE_GUARD))
            return false;
        DWORD prot = mbi.Protect & 0xFF;
        if (!(prot == PAGE_READONLY || prot == PAGE_READWRITE || prot == PAGE_WRITECOPY ||
              prot == PAGE_EXECUTE_READ || prot == PAGE_EXECUTE_READWRITE || prot == PAGE_EXECUTE_WRITECOPY))
            return false;
        const BYTE* regionEnd = (const BYTE*)mbi.BaseAddress + mbi.RegionSize;
        if (regionEnd <= cur)
            return false;
        if (regionEnd >= end)
            break;
        cur = regionEnd;
    }
    return true;
}

static bool RvaRangeValid(DWORD rva, size_t size, DWORD imageSize)
{
    if (rva == 0 || size == 0)
        return false;
    if (rva >= imageSize)
        return false;
    if (size > (size_t)(imageSize - rva))
        return false;
    return true;
}

static bool SafePrefix(const BYTE* base, DWORD rva, DWORD imageSize, const char* text, size_t len)
{
    if (!RvaRangeValid(rva, len, imageSize))
        return false;
    if (!IsRangeReadable(base + rva, len))
        return false;
    return memcmp(base + rva, text, len) == 0;
}

static bool SafeCopyString(const BYTE* base, DWORD rva, DWORD imageSize, char* out, size_t outSize)
{
    if (!out || outSize < 2)
        return false;
    out[0] = '\0';
    if (rva == 0 || rva >= imageSize)
        return false;
    size_t avail = imageSize - rva;
    size_t want = (avail < outSize - 1) ? avail : (outSize - 1);
    if (want == 0)
        return false;
    if (!IsRangeReadable(base + rva, want))
    {
        for (size_t i = 0; i < want; ++i)
        {
            if (!IsRangeReadable(base + rva + i, 1))
            {
                out[i] = '\0';
                return false;
            }
            char c = (char)base[rva + i];
            out[i] = c;
            if (c == '\0')
                return true;
        }
        out[want] = '\0';
        return false;
    }
    for (size_t i = 0; i < want; ++i)
    {
        char c = (char)base[rva + i];
        out[i] = c;
        if (c == '\0')
            return true;
    }
    out[want] = '\0';
    return false;
}

static bool ImportNameEquals(const BYTE* base, ULONG_PTR addressOfData, DWORD imageSize, const char* expected)
{
    if (addressOfData == 0 || addressOfData > 0xFFFFFFFFull)
        return false;
    DWORD rva = (DWORD)addressOfData;
    if (!RvaRangeValid(rva, 2, imageSize))
        return false;
    if (!IsRangeReadable(base + rva, 2))
        return false;
    size_t len = strlen(expected) + 1;
    DWORD nameRva = rva + 2;
    if (!RvaRangeValid(nameRva, len, imageSize))
        return false;
    if (!IsRangeReadable(base + nameRva, len))
        return false;
    return memcmp(base + nameRva, expected, len) == 0;
}

static bool PatchIatSlot(IMAGE_THUNK_DATA64* iat, ULONG_PTR hookAddr, const char* hookName,
                         const char* dllName, const char* path, int* patched)
{
    if (iat->u1.Function == hookAddr)
        return false;
    DWORD oldProt = 0;
    if (!VirtualProtect(&iat->u1.Function, sizeof(ULONG_PTR), PAGE_READWRITE, &oldProt))
        return false;
    iat->u1.Function = hookAddr;
    DWORD tmp = 0;
    VirtualProtect(&iat->u1.Function, sizeof(ULONG_PTR), oldProt, &tmp);
    ++(*patched);
    Log("IAT: %s -> %s (%s)", path, hookName, dllName);
    return true;
}

static int PatchModule(HMODULE hMod, const char* path)
{
    int patched = 0;
    __try
    {
        if (!hMod)
            return 0;

        BYTE* base = (BYTE*)hMod;
        if (!IsRangeReadable(base, sizeof(IMAGE_DOS_HEADER)))
            return 0;

        IMAGE_DOS_HEADER* dos = (IMAGE_DOS_HEADER*)base;
        if (dos->e_magic != IMAGE_DOS_SIGNATURE)
            return 0;

        LONG e_lfanew = dos->e_lfanew;
        if (e_lfanew < (LONG)sizeof(IMAGE_DOS_HEADER) || e_lfanew > 0x10000000)
            return 0;
        if (!IsRangeReadable(base + e_lfanew, sizeof(IMAGE_NT_HEADERS64)))
            return 0;

        IMAGE_NT_HEADERS64* nt = (IMAGE_NT_HEADERS64*)(base + e_lfanew);
        if (nt->Signature != IMAGE_NT_SIGNATURE)
            return 0;
        if (nt->OptionalHeader.Magic != IMAGE_NT_OPTIONAL_HDR64_MAGIC)
            return 0;

        DWORD sizeOfImage = GetModuleImageSize(hMod);
        if (sizeOfImage == 0)
        {
            sizeOfImage = nt->OptionalHeader.SizeOfImage;
            if (sizeOfImage == 0 || sizeOfImage > 0x40000000u)
                return 0;
            MEMORY_BASIC_INFORMATION mbi;
            if (VirtualQuery(base + sizeOfImage - 1, &mbi, sizeof(mbi)) == 0)
                return 0;
            if (mbi.AllocationBase != base)
                return 0;
        }
        if (sizeOfImage < sizeof(IMAGE_DOS_HEADER) || sizeOfImage > 0x40000000u)
            return 0;

        if (nt->OptionalHeader.NumberOfRvaAndSizes <= IMAGE_DIRECTORY_ENTRY_IMPORT)
            return 0;

        IMAGE_DATA_DIRECTORY impDir = nt->OptionalHeader.DataDirectory[IMAGE_DIRECTORY_ENTRY_IMPORT];
        if (impDir.VirtualAddress == 0 || impDir.Size == 0)
            return 0;
        if (!RvaRangeValid(impDir.VirtualAddress, impDir.Size, sizeOfImage))
            return 0;
        if (impDir.Size < sizeof(IMAGE_IMPORT_DESCRIPTOR))
            return 0;

        DWORD maxDescs = impDir.Size / (DWORD)sizeof(IMAGE_IMPORT_DESCRIPTOR);
        if (maxDescs > 4096)
            maxDescs = 4096;

        for (DWORD di = 0; di < maxDescs; ++di)
        {
            DWORD descRva = impDir.VirtualAddress + di * (DWORD)sizeof(IMAGE_IMPORT_DESCRIPTOR);
            if (!RvaRangeValid(descRva, sizeof(IMAGE_IMPORT_DESCRIPTOR), sizeOfImage))
                break;
            IMAGE_IMPORT_DESCRIPTOR* d = (IMAGE_IMPORT_DESCRIPTOR*)(base + descRva);
            if (!IsRangeReadable(d, sizeof(*d)))
                break;
            if (d->Name == 0)
                break;

            if (!SafePrefix(base, d->Name, sizeOfImage, "xinput", 6))
                continue;
            char dllNameBuf[64];
            if (!SafeCopyString(base, d->Name, sizeOfImage, dllNameBuf, sizeof(dllNameBuf)))
                continue;
            if (d->FirstThunk == 0)
                continue;
            if (!RvaRangeValid(d->FirstThunk, sizeof(IMAGE_THUNK_DATA64), sizeOfImage))
                continue;

            const char* dllName = dllNameBuf;

            if (d->OriginalFirstThunk != 0)
            {
                if (!RvaRangeValid(d->OriginalFirstThunk, sizeof(IMAGE_THUNK_DATA64), sizeOfImage))
                    continue;

                for (DWORD i = 0; i < 4096; ++i)
                {
                    DWORD64 origEntryRva = (DWORD64)d->OriginalFirstThunk + (DWORD64)i * sizeof(IMAGE_THUNK_DATA64);
                    DWORD64 iatEntryRva = (DWORD64)d->FirstThunk + (DWORD64)i * sizeof(IMAGE_THUNK_DATA64);
                    if (origEntryRva > 0xFFFFFFFFull || iatEntryRva > 0xFFFFFFFFull)
                        break;
                    if (!RvaRangeValid((DWORD)origEntryRva, sizeof(IMAGE_THUNK_DATA64), sizeOfImage))
                        break;
                    if (!RvaRangeValid((DWORD)iatEntryRva, sizeof(IMAGE_THUNK_DATA64), sizeOfImage))
                        break;

                    IMAGE_THUNK_DATA64* orig = (IMAGE_THUNK_DATA64*)(base + (DWORD)origEntryRva);
                    IMAGE_THUNK_DATA64* iat = (IMAGE_THUNK_DATA64*)(base + (DWORD)iatEntryRva);
                    if (!IsRangeReadable(orig, sizeof(*orig)) || !IsRangeReadable(iat, sizeof(*iat)))
                        break;
                    if (orig->u1.AddressOfData == 0)
                        break;

                    ULONG_PTR hookAddr = 0;
                    const char* hookName = NULL;

                    if (IMAGE_SNAP_BY_ORDINAL64(orig->u1.Ordinal))
                    {
                        WORD ord = (WORD)IMAGE_ORDINAL64(orig->u1.Ordinal);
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
                        if (ImportNameEquals(base, orig->u1.AddressOfData, sizeOfImage, "XInputGetState"))
                        {
                            hookAddr = (ULONG_PTR)&HookGetState;
                            hookName = "XInputGetState";
                        }
                        else if (ImportNameEquals(base, orig->u1.AddressOfData, sizeOfImage, "XInputGetStateEx"))
                        {
                            hookAddr = (ULONG_PTR)&HookGetStateEx;
                            hookName = "XInputGetStateEx";
                        }
                        else if (ImportNameEquals(base, orig->u1.AddressOfData, sizeOfImage, "XInputSetState"))
                        {
                            hookAddr = (ULONG_PTR)&HookSetState;
                            hookName = "XInputSetState";
                        }
                        else if (ImportNameEquals(base, orig->u1.AddressOfData, sizeOfImage, "XInputGetCapabilities"))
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

                    PatchIatSlot(iat, hookAddr, hookName, dllName, path, &patched);
                }
            }
            else
            {
                // OriginalFirstThunk == 0: FirstThunk ya contiene direcciones
                // resueltas, NO RVAs a IMAGE_IMPORT_BY_NAME. Comparar contra las
                // direcciones reales de XInput y saltar si no coinciden.
                for (DWORD i = 0; i < 4096; ++i)
                {
                    DWORD64 iatEntryRva = (DWORD64)d->FirstThunk + (DWORD64)i * sizeof(IMAGE_THUNK_DATA64);
                    if (iatEntryRva > 0xFFFFFFFFull)
                        break;
                    if (!RvaRangeValid((DWORD)iatEntryRva, sizeof(IMAGE_THUNK_DATA64), sizeOfImage))
                        break;

                    IMAGE_THUNK_DATA64* iat = (IMAGE_THUNK_DATA64*)(base + (DWORD)iatEntryRva);
                    if (!IsRangeReadable(iat, sizeof(*iat)))
                        break;
                    ULONG_PTR fn = iat->u1.Function;
                    if (fn == 0)
                        break;

                    ULONG_PTR hookAddr = 0;
                    const char* hookName = NULL;
                    if (g_realGetState && fn == (ULONG_PTR)g_realGetState)
                    {
                        hookAddr = (ULONG_PTR)&HookGetState;
                        hookName = "XInputGetState";
                    }
                    else if (g_realGetStateEx && fn == (ULONG_PTR)g_realGetStateEx)
                    {
                        hookAddr = (ULONG_PTR)&HookGetStateEx;
                        hookName = "XInputGetStateEx";
                    }
                    else if (g_realSetState && fn == (ULONG_PTR)g_realSetState)
                    {
                        hookAddr = (ULONG_PTR)&HookSetState;
                        hookName = "XInputSetState";
                    }
                    else if (g_realGetCapabilities && fn == (ULONG_PTR)g_realGetCapabilities)
                    {
                        hookAddr = (ULONG_PTR)&HookGetCapabilities;
                        hookName = "XInputGetCapabilities";
                    }

                    if (hookAddr == 0)
                        continue;

                    PatchIatSlot(iat, hookAddr, hookName, dllName, path, &patched);
                }
            }
        }
    }
    __except (EXCEPTION_EXECUTE_HANDLER)
    {
        Log("PatchModule: excepcion al inspeccionar modulo 0x%p", (void*)hMod);
        return 0;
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

static void ProcessModule(HMODULE h)
{
    if (!h || IsStopping())
        return;

    // Tomar una referencia temporal al modulo por direccion para evitar que se
    // descargue mientras se inspecciona/parchea su IAT. Se suelta al terminar.
    HMODULE pinned = NULL;
    if (!GetModuleHandleExA(GET_MODULE_HANDLE_EX_FLAG_FROM_ADDRESS, (LPCSTR)h, &pinned) || !pinned)
        return;

    char fullPath[MAX_PATH];
    fullPath[0] = '\0';
    if (GetModuleFileNameA(pinned, fullPath, MAX_PATH) == 0)
        fullPath[0] = '\0';

    bool skip = false;
    if (pinned == g_hModule)
        skip = true;
    if (!skip && fullPath[0] != '\0' && IsSystemPath(fullPath))
        skip = true;
    if (!skip && fullPath[0] != '\0')
    {
        const char* baseName = BaseNameOf(fullPath);
        if (_stricmp(baseName, "xinputblock.asi") == 0 ||
            _stricmp(baseName, "OfflineCoopMod.asi") == 0 ||
            _stricmp(baseName, "SplitScreen.asi") == 0)
            skip = true;
    }

    if (!skip && fullPath[0] != '\0')
    {
        int n = PatchModule(pinned, fullPath);
        if (n > 0)
            Log("Modulo parcheado: %s (%d entradas)", fullPath, n);
    }

    EnterCriticalSection(&g_csMods);
    if (!IsModuleTracked(pinned))
        TrackModule(pinned);
    LeaveCriticalSection(&g_csMods);

    FreeLibrary(pinned);
}

static void ScanModules()
{
    if (IsStopping())
        return;

    HMODULE mainMod = GetModuleHandleA(NULL);
    if (mainMod)
        ProcessModule(mainMod);

    HANDLE snap = CreateToolhelp32Snapshot(TH32CS_SNAPMODULE | TH32CS_SNAPMODULE32, GetCurrentProcessId());
    if (snap == INVALID_HANDLE_VALUE)
        return;

    MODULEENTRY32 me;
    me.dwSize = sizeof(me);
    if (Module32First(snap, &me))
    {
        do
        {
            if (IsStopping())
                break;
            ProcessModule(me.hModule);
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
    int bloquear = GetPrivateProfileIntA("Mando", "BloquearMandoEnJuego", 1, g_iniPath);

    DWORD configMask = 0;
    if (idx < 1 || idx > 3)
    {
        Log("ADVERTENCIA: IndiceMandoJ2=%d fuera de rango valido (1..3); no se bloquea ningun mando", idx);
    }
    else if (bloquear != 0)
    {
        configMask = 1u << idx;
    }

    DWORD effectiveMask = 0;
    int effectiveEnabled = 0;
    EnterCriticalSection(&g_csMask);
    if (InterlockedCompareExchange(&g_bApiOverrideMask, 0, 0) == 0)
        g_blockedMask = configMask;
    if (InterlockedCompareExchange(&g_bApiOverrideEnabled, 0, 0) == 0)
        g_enabled = 1;
    effectiveMask = g_blockedMask;
    effectiveEnabled = g_enabled;
    LeaveCriticalSection(&g_csMask);

    Log("Config: IndiceMandoJ2=%d BloquearMandoEnJuego=%d mascaraConfig=0x%08lX mascaraEfectiva=0x%08lX habilitado=%d LogActivo=%d",
        idx, bloquear != 0 ? 1 : 0, (unsigned long)configMask, (unsigned long)effectiveMask,
        effectiveEnabled, g_logEnabled ? 1 : 0);
}

static DWORD WINAPI WorkerThread(LPVOID)
{
    LoadConfig();
    if (IsStopping())
        return 0;

    ResolveRealFunctions();
    if (IsStopping())
        return 0;

    int scans = 0;
    while (!IsStopping())
    {
        ScanModules();
        ++scans;
        if (IsStopping())
            break;

        // Arranque: pasadas rapidas para capturar modulos tempranos; luego
        // frecuencia baja indefinida hasta que se senalice la parada.
        DWORD waitMs = (scans <= 20) ? 250u : 3000u;
        if (WaitForSingleObject(g_hStop, waitMs) == WAIT_OBJECT_0)
            break;
    }

    if (!IsStopping())
        Log("Hilo de escaneo detenido (%d pasadas)", scans);
    return 0;
}

// ---------------------------------------------------------------------------
// API exportada para OfflineCoop.dll (fase 3)
//
// Convencion: extern "C" __cdecl. En x64 __cdecl y __stdcall son equivalentes;
// los nombres quedan sin decorar y son aptos para P/Invoke de C# usando
// CallingConvention.Cdecl (o Winapi, indistinto en x64).
//
// Codigos de retorno: DWORD estilo Win32 (ERROR_SUCCESS=0,
// ERROR_INVALID_PARAMETER=87, ERROR_DEVICE_NOT_CONNECTED=1167).
//
// - OfflineCoop_GetApiVersion(): devuelve 1.
// - OfflineCoop_GetRawXInputState(userIndex, pState): lee el mando real
//   saltandose el bloqueo y devuelve el codigo de XInputGetState. Si
//   userIndex >= XUSER_MAX_COUNT (4) devuelve ERROR_DEVICE_NOT_CONNECTED sin
//   llamar a XInput; si pState es NULL devuelve ERROR_INVALID_PARAMETER.
// - OfflineCoop_SetBlockedMask(mask): enmascara la entrada con 0x0F (solo
//   indices 0..3) y devuelve la mascara nueva efectiva.
// - OfflineCoop_GetBlockedMask(): devuelve la mascara efectiva actual (0..0x0F).
// - OfflineCoop_SetEnabled(enabled): activa/desactiva el bloqueo y devuelve el
//   estado nuevo (1 activo, 0 desactivado).
// ---------------------------------------------------------------------------

extern "C" __declspec(dllexport) DWORD OfflineCoop_GetApiVersion()
{
    return 1;
}

extern "C" __declspec(dllexport) DWORD OfflineCoop_GetRawXInputState(DWORD userIndex, void* pState)
{
    if (!pState)
        return ERROR_INVALID_PARAMETER;
    if (userIndex >= XUSER_MAX_COUNT)
        return ERROR_DEVICE_NOT_CONNECTED;
    if (!g_realGetState)
        ResolveRealFunctions();
    if (!g_realGetState)
        return ERROR_DEVICE_NOT_CONNECTED;
    memset(pState, 0, sizeof(XINPUT_STATE));
    return g_realGetState(userIndex, (XINPUT_STATE*)pState);
}

extern "C" __declspec(dllexport) DWORD OfflineCoop_SetBlockedMask(DWORD mask)
{
    DWORD effective = mask & 0x0Fu;
    EnterCriticalSection(&g_csMask);
    g_blockedMask = effective;
    InterlockedExchange(&g_bApiOverrideMask, 1);
    LeaveCriticalSection(&g_csMask);
    Log("OfflineCoop_SetBlockedMask(0x%08lX) -> 0x%08lX", (unsigned long)mask, (unsigned long)effective);
    return effective;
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
    InterlockedExchange(&g_bApiOverrideEnabled, 1);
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
        if (!g_hStop)
        {
            EnterCriticalSection(&g_csMask);
            g_blockedMask = 0;
            g_enabled = 0;
            LeaveCriticalSection(&g_csMask);
            break;
        }
        g_hThread = CreateThread(NULL, 0, WorkerThread, NULL, 0, NULL);
        if (!g_hThread)
        {
            EnterCriticalSection(&g_csMask);
            g_blockedMask = 0;
            g_enabled = 0;
            LeaveCriticalSection(&g_csMask);
            CloseHandle(g_hStop);
            g_hStop = NULL;
        }
        break;

    case DLL_PROCESS_DETACH:
        // Bajo loader lock no se hace wait, ni I/O, ni DeleteCriticalSection.
        // Solo se senaliza la parada al worker; si el proceso esta terminando
        // (lpReserved != NULL) no se libera ningun recurso.
        InterlockedExchange(&g_bStopping, 1);
        if (g_hStop)
            SetEvent(g_hStop);
        break;
    }
    return TRUE;
}

// OfflineCoopMod.asi - prototipo de pantalla dividida para Direct3D 12.
// El script C# alterna las camaras; aqui se guarda la ultima imagen de cada
// jugador y se componen las dos (recorte central, sin shaders).
#include <windows.h>
#include <d3d12.h>
#include <dxgi1_4.h>
#include <stdio.h>
#include <d3dcompiler.h>
#include <string.h>
#include <stdint.h>

#define TAM_RUTA 4096
static char gRutaLog[TAM_RUTA];
static volatile LONG gLogActivo = 1;
static HINSTANCE gModulo;
static INIT_ONCE gInitOnce = INIT_ONCE_STATIC_INIT;
static volatile LONG gDegradado;

// Escribe cada paso en OfflineCoopMod.log, junto al modulo ASI
static void EscribirLog(const char* texto, long codigo = 0)
{
    if (!gLogActivo || !gRutaLog[0]) return;
    FILE* f = fopen(gRutaLog, "a");
    if (!f) return;
    fprintf(f, "%lu %s (0x%08lX)\n", GetTickCount(), texto, (unsigned long)codigo);
    fclose(f);
}

// Lectura de INI y rutas: se ejecuta una sola vez fuera del loader lock
static void InicializarConfiguracion()
{
    gRutaLog[0] = 0;
    char rutaModulo[TAM_RUTA] = {};
    char ini[TAM_RUTA] = {};
    if (!gModulo) return;
    DWORD n = GetModuleFileNameA(gModulo, rutaModulo, (DWORD)TAM_RUTA);
    if (n == 0 || n >= TAM_RUTA) return;

    const char* barra = strrchr(rutaModulo, '\\');
    size_t largoDir = barra ? (size_t)(barra - rutaModulo + 1) : 0;

    int rl = snprintf(gRutaLog, sizeof(gRutaLog), "%.*sOfflineCoopMod.log", (int)largoDir, rutaModulo);
    if (rl < 0 || (size_t)rl >= sizeof(gRutaLog)) gRutaLog[0] = 0;

    int ri = snprintf(ini, sizeof(ini), "%.*sscripts\\OfflineCoop.ini", (int)largoDir, rutaModulo);
    if (ri > 0 && (size_t)ri < sizeof(ini))
    {
        // Si el INI falta, GetPrivateProfileInt devuelve el valor por defecto (1)
        LONG activo = (LONG)GetPrivateProfileIntA("Debug", "LogActivo", 1, ini);
        gLogActivo = (activo != 0) ? 1 : 0;
    }
    else
    {
        ini[0] = 0;
    }
}

static BOOL CALLBACK InicializarUnaVez(PINIT_ONCE, PVOID, PVOID*)
{
    InicializarConfiguracion();
    if (gRutaLog[0]) DeleteFileA(gRutaLog);
    EscribirLog("plugin cargado");
    return TRUE;
}

static void AsegurarInit()
{
    InitOnceExecuteOnce(&gInitOnce, InicializarUnaVez, NULL, NULL);
}

static void Log(const char* texto, long codigo = 0)
{
    AsegurarInit();
    EscribirLog(texto, codigo);
}

typedef HRESULT(STDMETHODCALLTYPE* PresentFn)(IDXGISwapChain*, UINT, UINT);
typedef HRESULT(STDMETHODCALLTYPE* Present1Fn)(IDXGISwapChain1*, UINT, UINT, const DXGI_PRESENT_PARAMETERS*);
typedef void(STDMETHODCALLTYPE* ExecuteFn)(ID3D12CommandQueue*, UINT, ID3D12CommandList* const*);
typedef HRESULT(STDMETHODCALLTYPE* ResizeBuffersFn)(IDXGISwapChain*, UINT, UINT, UINT, DXGI_FORMAT, UINT);
typedef HRESULT(STDMETHODCALLTYPE* ResizeBuffers1Fn)(IDXGISwapChain3*, UINT, UINT, UINT, DXGI_FORMAT, UINT, const UINT*, IUnknown* const*);

static PresentFn oPresent;
static Present1Fn oPresent1;
static ExecuteFn oExecute;
static ResizeBuffersFn oResizeBuffers;
static ResizeBuffers1Fn oResizeBuffers1;

static volatile LONG gVista, gModo, gRetraso = 1, gListo;
static volatile LONG gCapturar, gBarras;
static volatile LONG gActivo = 1;
static ID3D12CommandQueue* gCola;
static ID3D12Device* gDev;
static ID3D12CommandAllocator* gAlloc;
static ID3D12GraphicsCommandList* gList;
static ID3D12Fence* gFence;
static HANDLE gEvento;
static UINT64 gValor;
static ID3D12Resource* gTex[2];
static D3D12_RESOURCE_DESC gDesc;
static int gHist[8];
static volatile ULONGLONG gUltimo;
static thread_local ID3D12CommandQueue* gColaHilo;
static ID3D12RootSignature* gRaiz;
static ID3D12PipelineState* gPso;
static ID3D12DescriptorHeap* gRtv;
static ID3D12DescriptorHeap* gSrv;
static DXGI_FORMAT gFormatoPso;
static unsigned gCuadro;
static CRITICAL_SECTION gCS;

// capturar = guardar este cuadro; barras = 1 mantiene proporciones
extern "C" __declspec(dllexport) void SetFrame2(int vista, int modo, int retraso, int capturar, int barras)
{
    AsegurarInit();
    // Si el subsistema quedo degradado no se reactiva ni se reutilizan recursos
    if (gDegradado != 0) return;
    gVista = vista & 1;
    gModo = modo;
    gRetraso = retraso & 7;
    gCapturar = capturar;
    gBarras = barras;
    gUltimo = GetTickCount64();
}

extern "C" __declspec(dllexport) int GetApiVersion()
{
    AsegurarInit();
    return 1;
}

static DWORD WINAPI Iniciar(LPVOID);
static volatile LONG gArrancado;

// La primera llamada (al pulsar F6) instala los ganchos
extern "C" __declspec(dllexport) int Ready()
{
    AsegurarInit();
    // Si el subsistema quedo degradado no se reactiva ni se reutilizan recursos
    if (gDegradado != 0) return 0;
    if (InterlockedCompareExchange(&gArrancado, 1, 0) == 0)
    {
        Log("F6: iniciando");
        HANDLE h = CreateThread(NULL, 0, Iniciar, NULL, 0, NULL);
        if (h) CloseHandle(h);
    }
    return gListo;
}

static void MarcarDegradado()
{
    InterlockedExchange(&gDegradado, 1);
    InterlockedExchange(&gActivo, 0);
}

// Espera a que la GPU termine todo el trabajo enviado hasta el momento.
// Devuelve true solo si el fence alcanzo el valor esperado sin error ni timeout.
static bool EsperarGpu()
{
    if (!gFence) return true; // no hay trabajo GPU registrado por este modulo
    UINT64 completado = gFence->GetCompletedValue();
    if (completado == UINT64_MAX)
    {
        Log("fence: dispositivo removido", E_FAIL);
        return false;
    }
    if (completado >= gValor) return true;
    if (!gEvento)
    {
        Log("fence: sin evento de espera", E_FAIL);
        return false;
    }
    HRESULT r = gFence->SetEventOnCompletion(gValor, gEvento);
    if (FAILED(r))
    {
        Log("fence: SetEventOnCompletion fallo", r);
        return false;
    }
    DWORD espera = WaitForSingleObject(gEvento, 5000);
    if (espera != WAIT_OBJECT_0)
    {
        Log(espera == WAIT_TIMEOUT ? "fence: timeout esperando GPU" : "fence: espera fallo", (long)espera);
        return false;
    }
    completado = gFence->GetCompletedValue();
    if (completado == UINT64_MAX || completado < gValor)
    {
        Log("fence: valor no alcanzado tras la espera", (long)completado);
        return false;
    }
    return true;
}

// Desactiva la composicion y libera los recursos de render de forma segura.
// No se llama desde DllMain.
extern "C" __declspec(dllexport) void Shutdown()
{
    AsegurarInit();
    InterlockedExchange(&gActivo, 0);
    EnterCriticalSection(&gCS);
    if (!EsperarGpu())
    {
        // La GPU no confirmo: dejar vivos recursos, fence y evento.
        InterlockedExchange(&gDegradado, 1);
        gListo = 0;
        LeaveCriticalSection(&gCS);
        Log("shutdown omitido: GPU no confirmo el fence");
        return;
    }
    for (int i = 0; i < 2; i++)
        if (gTex[i]) { gTex[i]->Release(); gTex[i] = NULL; }
    if (gRtv) { gRtv->Release(); gRtv = NULL; }
    if (gSrv) { gSrv->Release(); gSrv = NULL; }
    if (gPso) { gPso->Release(); gPso = NULL; }
    if (gRaiz) { gRaiz->Release(); gRaiz = NULL; }
    if (gList) { gList->Release(); gList = NULL; }
    if (gAlloc) { gAlloc->Release(); gAlloc = NULL; }
    if (gFence) { gFence->Release(); gFence = NULL; }
    if (gEvento) { CloseHandle(gEvento); gEvento = NULL; }
    if (gDev) { gDev->Release(); gDev = NULL; }
    gCola = NULL;
    gValor = 0;
    gDesc = {};
    gFormatoPso = DXGI_FORMAT_UNKNOWN;
    gListo = 0;
    LeaveCriticalSection(&gCS);
    Log("shutdown");
}

static void Barrera(ID3D12Resource* r, D3D12_RESOURCE_STATES a, D3D12_RESOURCE_STATES b)
{
    if (!gList || !r) return;
    D3D12_RESOURCE_BARRIER x = {};
    x.Type = D3D12_RESOURCE_BARRIER_TYPE_TRANSITION;
    x.Transition.pResource = r;
    x.Transition.Subresource = 0;
    x.Transition.StateBefore = a;
    x.Transition.StateAfter = b;
    gList->ResourceBarrier(1, &x);
}

static void LiberarTexturas()
{
    for (int i = 0; i < 2; i++)
        if (gTex[i]) { gTex[i]->Release(); gTex[i] = NULL; }
}

static bool Preparar(IDXGISwapChain* sc, const D3D12_RESOURCE_DESC& d)
{
    if (!sc) return false;
    if (!gDev)
    {
        if (FAILED(sc->GetDevice(IID_PPV_ARGS(&gDev))) || !gDev) return false;
    }
    if (!gAlloc)
    {
        if (FAILED(gDev->CreateCommandAllocator(D3D12_COMMAND_LIST_TYPE_DIRECT, IID_PPV_ARGS(&gAlloc))) || !gAlloc)
            return false;
    }
    if (!gList)
    {
        if (FAILED(gDev->CreateCommandList(0, D3D12_COMMAND_LIST_TYPE_DIRECT, gAlloc, NULL, IID_PPV_ARGS(&gList))) || !gList)
            return false;
        gList->Close();
    }
    if (!gFence)
    {
        if (FAILED(gDev->CreateFence(0, D3D12_FENCE_FLAG_NONE, IID_PPV_ARGS(&gFence))) || !gFence)
            return false;
    }
    if (!gEvento)
    {
        gEvento = CreateEventA(NULL, FALSE, FALSE, NULL);
        if (!gEvento) return false;
    }
    if (gTex[0] && gTex[1] && d.Width == gDesc.Width && d.Height == gDesc.Height && d.Format == gDesc.Format)
        return true;
    if (d.Width == 0 || d.Height == 0) return false;

    // No liberar ni reutilizar las texturas anteriores si la GPU no confirmo
    if (!EsperarGpu())
    {
        MarcarDegradado();
        Log("preparar: GPU no confirmo el fence; no se reutilizan texturas");
        return false;
    }
    LiberarTexturas();
    D3D12_HEAP_PROPERTIES hp = {};
    hp.Type = D3D12_HEAP_TYPE_DEFAULT;
    D3D12_RESOURCE_DESC t = d;
    t.Flags = D3D12_RESOURCE_FLAG_NONE;
    for (int i = 0; i < 2; i++)
    {
        if (FAILED(gDev->CreateCommittedResource(&hp, D3D12_HEAP_FLAG_NONE, &t,
                D3D12_RESOURCE_STATE_COPY_DEST, NULL, IID_PPV_ARGS(&gTex[i]))) || !gTex[i])
        {
            LiberarTexturas();
            return false;
        }
    }
    gDesc = d;
    return true;
}

static const char* SOMBREADOR =
    "Texture2D t : register(t0); SamplerState m : register(s0);"
    "struct V { float4 p : SV_Position; float2 uv : TEXCOORD; };"
    "V vs(uint i : SV_VertexID) { V o; o.uv = float2((i << 1) & 2, i & 2);"
    " o.p = float4(o.uv * float2(2, -2) + float2(-1, 1), 0, 1); return o; }"
    "float4 ps(V v) : SV_Target { return t.Sample(m, v.uv); }";

static HMODULE gModCompiler;

// Prepara el dibujo que reduce cada vista completa a media pantalla
static bool CrearDibujo(DXGI_FORMAT formato)
{
    if (!gDev) return false;

    if (!gRaiz)
    {
        HMODULE m12 = GetModuleHandleA("d3d12.dll");
        if (!m12) return false;
        PFN_D3D12_SERIALIZE_ROOT_SIGNATURE serializar =
            (PFN_D3D12_SERIALIZE_ROOT_SIGNATURE)GetProcAddress(m12, "D3D12SerializeRootSignature");
        if (!serializar) return false;

        D3D12_DESCRIPTOR_RANGE rango = {};
        rango.RangeType = D3D12_DESCRIPTOR_RANGE_TYPE_SRV;
        rango.NumDescriptors = 1;
        D3D12_ROOT_PARAMETER par = {};
        par.ParameterType = D3D12_ROOT_PARAMETER_TYPE_DESCRIPTOR_TABLE;
        par.DescriptorTable.NumDescriptorRanges = 1;
        par.DescriptorTable.pDescriptorRanges = &rango;
        par.ShaderVisibility = D3D12_SHADER_VISIBILITY_PIXEL;
        D3D12_STATIC_SAMPLER_DESC sm = {};
        sm.Filter = D3D12_FILTER_MIN_MAG_MIP_LINEAR;
        sm.AddressU = sm.AddressV = sm.AddressW = D3D12_TEXTURE_ADDRESS_MODE_CLAMP;
        sm.MaxLOD = D3D12_FLOAT32_MAX;
        sm.ShaderVisibility = D3D12_SHADER_VISIBILITY_PIXEL;
        D3D12_ROOT_SIGNATURE_DESC rd = {};
        rd.NumParameters = 1;
        rd.pParameters = &par;
        rd.NumStaticSamplers = 1;
        rd.pStaticSamplers = &sm;
        ID3DBlob *bin = NULL, *err = NULL;
        HRESULT r = serializar(&rd, D3D_ROOT_SIGNATURE_VERSION_1, &bin, &err);
        if (err) { err->Release(); err = NULL; }
        if (FAILED(r) || !bin)
        {
            if (bin) bin->Release();
            Log("serializar raiz", r);
            return false;
        }
        HRESULT r2 = gDev->CreateRootSignature(0, bin->GetBufferPointer(), bin->GetBufferSize(), IID_PPV_ARGS(&gRaiz));
        bin->Release();
        if (FAILED(r2) || !gRaiz) { Log("crear raiz", r2); return false; }
    }

    if (!gRtv)
    {
        D3D12_DESCRIPTOR_HEAP_DESC hd = {};
        hd.Type = D3D12_DESCRIPTOR_HEAP_TYPE_RTV;
        hd.NumDescriptors = 1;
        if (FAILED(gDev->CreateDescriptorHeap(&hd, IID_PPV_ARGS(&gRtv))) || !gRtv) return false;
    }
    if (!gSrv)
    {
        D3D12_DESCRIPTOR_HEAP_DESC hd = {};
        hd.Type = D3D12_DESCRIPTOR_HEAP_TYPE_CBV_SRV_UAV;
        hd.NumDescriptors = 2;
        hd.Flags = D3D12_DESCRIPTOR_HEAP_FLAG_SHADER_VISIBLE;
        if (FAILED(gDev->CreateDescriptorHeap(&hd, IID_PPV_ARGS(&gSrv))) || !gSrv) return false;
    }

    if (gPso && formato == gFormatoPso) return true;
    if (gPso) { gPso->Release(); gPso = NULL; gFormatoPso = DXGI_FORMAT_UNKNOWN; }

    if (!gModCompiler)
    {
        gModCompiler = GetModuleHandleA("d3dcompiler_47.dll");
        if (!gModCompiler) gModCompiler = LoadLibraryA("d3dcompiler_47.dll");
    }
    if (!gModCompiler) return false;
    pD3DCompile compilar = (pD3DCompile)GetProcAddress(gModCompiler, "D3DCompile");
    if (!compilar) return false;

    ID3DBlob *vs = NULL, *ps = NULL, *err = NULL;
    size_t largo = strlen(SOMBREADOR);
    HRESULT r = compilar(SOMBREADOR, largo, NULL, NULL, NULL, "vs", "vs_5_0", 0, 0, &vs, &err);
    if (err) { err->Release(); err = NULL; }
    if (FAILED(r) || !vs)
    {
        if (vs) vs->Release();
        Log("compilar vs", r);
        return false;
    }
    r = compilar(SOMBREADOR, largo, NULL, NULL, NULL, "ps", "ps_5_0", 0, 0, &ps, &err);
    if (err) { err->Release(); err = NULL; }
    if (FAILED(r) || !ps)
    {
        if (ps) ps->Release();
        vs->Release();
        Log("compilar ps", r);
        return false;
    }

    D3D12_GRAPHICS_PIPELINE_STATE_DESC pd = {};
    pd.pRootSignature = gRaiz;
    pd.VS.pShaderBytecode = vs->GetBufferPointer();
    pd.VS.BytecodeLength = vs->GetBufferSize();
    pd.PS.pShaderBytecode = ps->GetBufferPointer();
    pd.PS.BytecodeLength = ps->GetBufferSize();
    pd.BlendState.RenderTarget[0].RenderTargetWriteMask = D3D12_COLOR_WRITE_ENABLE_ALL;
    pd.SampleMask = 0xFFFFFFFF;
    pd.RasterizerState.FillMode = D3D12_FILL_MODE_SOLID;
    pd.RasterizerState.CullMode = D3D12_CULL_MODE_NONE;
    pd.PrimitiveTopologyType = D3D12_PRIMITIVE_TOPOLOGY_TYPE_TRIANGLE;
    pd.NumRenderTargets = 1;
    pd.RTVFormats[0] = formato;
    pd.SampleDesc.Count = 1;
    r = gDev->CreateGraphicsPipelineState(&pd, IID_PPV_ARGS(&gPso));
    vs->Release();
    ps->Release();
    if (FAILED(r) || !gPso)
    {
        if (gPso) { gPso->Release(); gPso = NULL; }
        gFormatoPso = DXGI_FORMAT_UNKNOWN;
        Log("crear dibujo", r);
        return false;
    }
    Log("crear dibujo", r);
    gFormatoPso = formato;
    return true;
}

static bool Dibujar(ID3D12Resource* back, UINT w, UINT h)
{
    if (!gDev || !gRtv || !gSrv || !gList || !gRaiz || !gPso || !gTex[0] || !gTex[1] || !back) return false;
    D3D12_CPU_DESCRIPTOR_HANDLE rtv = gRtv->GetCPUDescriptorHandleForHeapStart();
    gDev->CreateRenderTargetView(back, NULL, rtv);
    UINT paso = gDev->GetDescriptorHandleIncrementSize(D3D12_DESCRIPTOR_HEAP_TYPE_CBV_SRV_UAV);
    D3D12_CPU_DESCRIPTOR_HANDLE srv = gSrv->GetCPUDescriptorHandleForHeapStart();
    for (int i = 0; i < 2; i++)
    {
        gDev->CreateShaderResourceView(gTex[i], NULL, srv);
        srv.ptr += paso;
    }

    const float negro[4] = { 0, 0, 0, 1 };
    gList->OMSetRenderTargets(1, &rtv, FALSE, NULL);
    gList->ClearRenderTargetView(rtv, negro, 0, NULL);
    gList->SetGraphicsRootSignature(gRaiz);
    gList->SetPipelineState(gPso);
    gList->SetDescriptorHeaps(1, &gSrv);
    gList->IASetPrimitiveTopology(D3D_PRIMITIVE_TOPOLOGY_TRIANGLELIST);

    bool vertical = gModo == 1;
    D3D12_GPU_DESCRIPTOR_HANDLE tabla = gSrv->GetGPUDescriptorHandleForHeapStart();
    for (int i = 0; i < 2; i++)
    {
        float cw = vertical ? w / 2.0f : (float)w;
        float ch = vertical ? (float)h : h / 2.0f;
        float x = vertical ? i * cw : 0, y = vertical ? 0 : i * ch;
        float vw = cw, vh = ch;
        if (gBarras)
        {
            float e = cw / w < ch / h ? cw / w : ch / h;
            vw = w * e;
            vh = h * e;
        }
        D3D12_VIEWPORT vp = { x + (cw - vw) / 2, y + (ch - vh) / 2, vw, vh, 0, 1 };
        D3D12_RECT rc = { 0, 0, (LONG)w, (LONG)h };
        gList->RSSetViewports(1, &vp);
        gList->RSSetScissorRects(1, &rc);
        gList->SetGraphicsRootDescriptorTable(0, tabla);
        gList->DrawInstanced(3, 1, 0, 0);
        tabla.ptr += paso;
    }
    return true;
}

static void ComponerInterno(IDXGISwapChain* sc)
{
    if (!sc) return;
    gHist[gCuadro & 7] = gVista | (gCapturar ? 2 : 0);
    int dato = gHist[(gCuadro - gRetraso) & 7];
    gCuadro++;

    if (!gCola) gCola = gColaHilo;   // se fija una sola vez
    if (!gCola) return;
    IDXGISwapChain3* sc3 = NULL;
    if (FAILED(sc->QueryInterface(IID_PPV_ARGS(&sc3))) || !sc3) return;
    UINT indice = sc3->GetCurrentBackBufferIndex();
    sc3->Release();

    ID3D12Resource* back = NULL;
    if (FAILED(sc->GetBuffer(indice, IID_PPV_ARGS(&back))) || !back) return;
    D3D12_RESOURCE_DESC d = back->GetDesc();

    if (d.SampleDesc.Count == 1 && d.Width > 0 && d.Height > 0 &&
        Preparar(sc, d) && CrearDibujo(d.Format) &&
        gAlloc && gList && gFence && gCola)
    {
        if (!gListo) Log("listo: primer cuadro procesado", d.Format);
        gListo = 1;
        // En pausa el script no avisa: se muestra la pantalla normal
        if (gModo != 0 && GetTickCount64() - gUltimo < 300)
        {
            if (SUCCEEDED(gAlloc->Reset()) && SUCCEEDED(gList->Reset(gAlloc, NULL)))
            {
                D3D12_RESOURCE_STATES estado = D3D12_RESOURCE_STATE_PRESENT;
                if (dato & 2)
                {
                    Barrera(back, estado, D3D12_RESOURCE_STATE_COPY_SOURCE);
                    gList->CopyResource(gTex[dato & 1], back);
                    estado = D3D12_RESOURCE_STATE_COPY_SOURCE;
                }
                Barrera(back, estado, D3D12_RESOURCE_STATE_RENDER_TARGET);
                for (int i = 0; i < 2; i++)
                    Barrera(gTex[i], D3D12_RESOURCE_STATE_COPY_DEST, D3D12_RESOURCE_STATE_PIXEL_SHADER_RESOURCE);
                if (Dibujar(back, (UINT)d.Width, d.Height))
                {
                    for (int i = 0; i < 2; i++)
                        Barrera(gTex[i], D3D12_RESOURCE_STATE_PIXEL_SHADER_RESOURCE, D3D12_RESOURCE_STATE_COPY_DEST);
                    Barrera(back, D3D12_RESOURCE_STATE_RENDER_TARGET, D3D12_RESOURCE_STATE_PRESENT);

                    if (SUCCEEDED(gList->Close()))
                    {
                        ID3D12CommandList* l[] = { gList };
                        oExecute(gCola, 1, l);
                        UINT64 siguiente = gValor + 1;
                        if (SUCCEEDED(gCola->Signal(gFence, siguiente)))
                        {
                            gValor = siguiente;
                            if (!EsperarGpu())
                            {
                                MarcarDegradado();
                                Log("componer: GPU no confirmo el fence; se detiene la composicion");
                            }
                        }
                        else
                        {
                            MarcarDegradado();
                            Log("componer: Signal del fence fallo");
                        }
                    }
                }
            }
        }
    }
    if (back) back->Release();
}

static void Componer(IDXGISwapChain* sc)
{
    EnterCriticalSection(&gCS);
    if (gActivo) ComponerInterno(sc);
    LeaveCriticalSection(&gCS);
}

static void STDMETHODCALLTYPE MiExecute(ID3D12CommandQueue* q, UINT n, ID3D12CommandList* const* l)
{
    AsegurarInit();
    // Cola grafica usada por el hilo que presenta
    if (q && q->GetDesc().Type == D3D12_COMMAND_LIST_TYPE_DIRECT) gColaHilo = q;
    if (oExecute) oExecute(q, n, l);
}

static HRESULT STDMETHODCALLTYPE MiPresent(IDXGISwapChain* sc, UINT s, UINT f)
{
    AsegurarInit();
    if (!(f & DXGI_PRESENT_TEST)) Componer(sc);
    return oPresent ? oPresent(sc, s, f) : E_FAIL;
}

static HRESULT STDMETHODCALLTYPE MiPresent1(IDXGISwapChain1* sc, UINT s, UINT f, const DXGI_PRESENT_PARAMETERS* p)
{
    AsegurarInit();
    if (!(f & DXGI_PRESENT_TEST)) Componer(sc);
    return oPresent1 ? oPresent1(sc, s, f, p) : E_FAIL;
}

// Debe llamarse con gCS tomado, antes del ResizeBuffers original.
// Devuelve false sin liberar nada si la GPU no confirmo el fence.
static bool LiberarAntesDeRedimensionar(DXGI_FORMAT nuevoFormato)
{
    if (!EsperarGpu())
    {
        MarcarDegradado();
        Log("resize: GPU no confirmo el fence; se omiten liberaciones");
        return false;
    }
    LiberarTexturas();
    if (gRtv) { gRtv->Release(); gRtv = NULL; }
    if (gSrv) { gSrv->Release(); gSrv = NULL; }
    gDesc = {};
    if (nuevoFormato != DXGI_FORMAT_UNKNOWN && gPso && nuevoFormato != gFormatoPso)
    {
        gPso->Release();
        gPso = NULL;
        gFormatoPso = DXGI_FORMAT_UNKNOWN;
    }
    return true;
}

static HRESULT STDMETHODCALLTYPE MiResizeBuffers(IDXGISwapChain* sc, UINT bc, UINT w, UINT h, DXGI_FORMAT fmt, UINT flags)
{
    AsegurarInit();
    EnterCriticalSection(&gCS);
    if (!LiberarAntesDeRedimensionar(fmt))
        Log("resize: se deja degradado y se reenvia al resize original");
    HRESULT r = oResizeBuffers ? oResizeBuffers(sc, bc, w, h, fmt, flags) : E_FAIL;
    LeaveCriticalSection(&gCS);
    return r;
}

static HRESULT STDMETHODCALLTYPE MiResizeBuffers1(IDXGISwapChain3* sc, UINT bc, UINT w, UINT h, DXGI_FORMAT fmt, UINT flags, const UINT* nodo, IUnknown* const* cola)
{
    AsegurarInit();
    EnterCriticalSection(&gCS);
    if (!LiberarAntesDeRedimensionar(fmt))
        Log("resize1: se deja degradado y se reenvia al resize original");
    HRESULT r = oResizeBuffers1 ? oResizeBuffers1(sc, bc, w, h, fmt, flags, nodo, cola) : E_FAIL;
    LeaveCriticalSection(&gCS);
    return r;
}

static bool Enganchar(void* objeto, int indice, void* nueva, void** original)
{
    if (!objeto || !nueva || !original) return false;
    void** tabla = *(void***)objeto;
    if (!tabla) return false;
    if (tabla[indice] == nueva) return true;
    DWORD previo;
    if (!VirtualProtect(&tabla[indice], sizeof(void*), PAGE_READWRITE, &previo)) return false;
    if (!*original) *original = tabla[indice];
    tabla[indice] = nueva;
    DWORD tmp;
    VirtualProtect(&tabla[indice], sizeof(void*), previo, &tmp);
    return true;
}

// Crea objetos temporales solo para localizar las tablas de funciones
static DWORD WINAPI Iniciar(LPVOID)
{
    HMODULE m12 = LoadLibraryA("d3d12.dll");
    HMODULE mgi = LoadLibraryA("dxgi.dll");
    if (!m12 || !mgi) { Log("no se cargaron las DLL de DirectX"); return 0; }
    PFN_D3D12_CREATE_DEVICE crearDev = (PFN_D3D12_CREATE_DEVICE)GetProcAddress(m12, "D3D12CreateDevice");
    typedef HRESULT(WINAPI* CrearFabFn)(REFIID, void**);
    CrearFabFn crearFab = (CrearFabFn)GetProcAddress(mgi, "CreateDXGIFactory1");
    if (!crearDev || !crearFab) { Log("faltan funciones de DirectX"); return 0; }
    HWND v = CreateWindowExA(0, "STATIC", "", WS_OVERLAPPED, 0, 0, 100, 100, NULL, NULL, NULL, NULL);
    ID3D12Device* dev = NULL;
    ID3D12CommandQueue* cola = NULL;
    IDXGIFactory4* fab = NULL;
    IDXGISwapChain1* sc = NULL;
    D3D12_COMMAND_QUEUE_DESC qd = {};
    DXGI_SWAP_CHAIN_DESC1 sd = {};
    sd.Width = 100;
    sd.Height = 100;
    sd.Format = DXGI_FORMAT_R8G8B8A8_UNORM;
    sd.SampleDesc.Count = 1;
    sd.BufferUsage = DXGI_USAGE_RENDER_TARGET_OUTPUT;
    sd.BufferCount = 2;
    sd.SwapEffect = DXGI_SWAP_EFFECT_FLIP_DISCARD;

    HRESULT r = crearDev(NULL, D3D_FEATURE_LEVEL_11_0, IID_PPV_ARGS(&dev));
    Log("crear dispositivo", r);
    if (SUCCEEDED(r)) { r = dev->CreateCommandQueue(&qd, IID_PPV_ARGS(&cola)); Log("crear cola", r); }
    if (SUCCEEDED(r)) { r = crearFab(IID_PPV_ARGS(&fab)); Log("crear fabrica", r); }
    if (SUCCEEDED(r)) { r = fab->CreateSwapChainForHwnd(cola, v, &sd, NULL, NULL, &sc); Log("crear swapchain", r); }
    if (SUCCEEDED(r) && sc)
    {
        bool ok = true;
        ok = Enganchar(cola, 10, (void*)MiExecute, (void**)&oExecute) && ok;
        ok = Enganchar(sc, 8, (void*)MiPresent, (void**)&oPresent) && ok;
        ok = Enganchar(sc, 22, (void*)MiPresent1, (void**)&oPresent1) && ok;
        ok = Enganchar(sc, 13, (void*)MiResizeBuffers, (void**)&oResizeBuffers) && ok;
        IDXGISwapChain3* sc3 = NULL;
        if (SUCCEEDED(sc->QueryInterface(IID_PPV_ARGS(&sc3))) && sc3)
        {
            ok = Enganchar(sc3, 39, (void*)MiResizeBuffers1, (void**)&oResizeBuffers1) && ok;
            sc3->Release();
        }
        Log(ok ? "ganchos instalados" : "algun gancho no se pudo instalar");
    }
    if (sc) sc->Release();
    if (fab) fab->Release();
    if (cola) cola->Release();
    if (dev) dev->Release();
    if (v) DestroyWindow(v);
    return 0;
}

BOOL WINAPI DllMain(HINSTANCE h, DWORD motivo, LPVOID)
{
    if (motivo == DLL_PROCESS_ATTACH)
    {
        DisableThreadLibraryCalls(h);
        InitializeCriticalSection(&gCS);
        gModulo = h;
    }
    else if (motivo == DLL_PROCESS_DETACH)
    {
        // Bajo loader lock: solo desactivar; sin I/O, waits ni Release de COM
        InterlockedExchange(&gActivo, 0);
        InterlockedExchange(&gArrancado, 1);
    }
    return TRUE;
}

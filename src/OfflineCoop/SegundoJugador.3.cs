using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Windows.Forms;
using GTA;
using GTA.Math;
using GTA.Native;

// F5 = crear / quitar al jugador 2.
// F6 = pantalla dividida: no / vertical / horizontal.
// F7 = sincronizar (si las vistas salen mezcladas o cambiadas).
// F8 = cuadros seguidos por camara (mas = menos fantasma, menos fluido).
// F9 = llenar la mitad / mantener proporciones.
public class SegundoJugador : Script
{
    [StructLayout(LayoutKind.Sequential)]
    struct Gamepad
    {
        public ushort Buttons;
        public byte LeftTrigger, RightTrigger;
        public short LX, LY, RX, RY;
    }

    [StructLayout(LayoutKind.Sequential)]
    struct State
    {
        public uint Packet;
        public Gamepad Pad;
    }

    [DllImport("xinput1_4.dll")]
    static extern uint XInputGetState(uint index, out State state);

    const uint MANDO = 1; // 0 = primer mando, 1 = segundo
    const ushort BACK = 0x0020, LB = 0x0100, RB = 0x0200;
    const ushort A = 0x1000, B = 0x2000, X = 0x4000, Y = 0x8000;
    const uint DESARMADO = 0xA2719263;
    const uint AUTOMATICO = 0xC6EE6B4C;

    [DllImport("SplitScreen.asi")]
    static extern void SetFrame2(int vista, int modo, int retraso, int capturar, int barras);

    [DllImport("SplitScreen.asi")]
    static extern int Ready();

    Camera cam1;
    int modo, retraso = 1, turno;
    int bloque = 2, cuenta, barras = 1;

    Ped p2;
    Camera cam;
    float giro, altura; // camara del jugador 2 (grados)
    ushort antes;
    int proximaOrden;
    bool actuando;

    List<uint> armas = new List<uint>();
    int arma;
    int balasAntes;
    List<string> nombres = new List<string>();
    int selectorHasta;
    Vector3 foco;

    public SegundoJugador()
    {
        Tick += AlActualizar;
        KeyDown += AlPulsar;
        Aborted += delegate { Quitar(); };
    }

    void AlPulsar(object sender, KeyEventArgs e)
    {
        if (e.KeyCode == Keys.F6) { CambiarModo(); return; }
        if (e.KeyCode == Keys.F7) { retraso = (retraso + 1) % 4; Aviso("Sincronia: " + retraso); return; }
        if (e.KeyCode == Keys.F8) { bloque = bloque % 4 + 1; cuenta = 0; Aviso("Cuadros por camara: " + bloque); return; }
        if (e.KeyCode == Keys.F9) { barras = 1 - barras; Aviso(barras == 1 ? "Proporcion original" : "Llenar pantalla"); return; }
        if (e.KeyCode != Keys.F5) return;
        if (p2 != null && p2.Exists()) Quitar();
        else Crear();
    }

    void Crear()
    {
        Model modelo = new Model(PedHash.Franklin);
        if (!modelo.Request(2000)) return;
        Ped yo = Game.Player.Character;
        p2 = World.CreatePed(modelo, yo.Position + yo.RightVector * 2f);
        modelo.MarkAsNoLongerNeeded();
        if (p2 == null) return;
        p2.IsPersistent = true;
        p2.BlockPermanentEvents = true;
        p2.AddBlip();
        giro = p2.Heading;
        altura = -10f;
        CopiarArmas();
    }

    static void Aviso(string texto)
    {
        GTA.UI.Screen.ShowSubtitle(texto, 2500);
    }

    void CambiarModo()
    {
        if (p2 == null || !p2.Exists() || p2.IsDead) { Aviso("Primero pulsa F5"); return; }

        // Sin el plugin no se alterna, para evitar parpadeos
        bool listo = false;
        try
        {
            listo = Ready() == 1;
            if (listo) SetFrame2(0, 0, retraso, 0, barras);
        }
        catch (Exception) { }
        if (!listo) { Aviso("SplitScreen.asi no esta listo"); return; }

        modo = (modo + 1) % 3;
        if (modo == 0) { CerrarDivision(); return; }
        if (cam == null) AbrirCamara();
        if (cam1 == null)
            cam1 = World.CreateCamera(GameplayCamera.Position, GameplayCamera.Rotation,
                GameplayCamera.FieldOfView);
    }

    void CerrarDivision()
    {
        modo = 0;
        try { SetFrame2(0, 0, retraso, 0, barras); }
        catch (Exception) { }
        if (cam1 != null) { cam1.Delete(); cam1 = null; }
        CerrarCamara();
    }

    // Un cuadro para cada jugador
    void Alternar()
    {
        if (modo == 0) return;
        if (++cuenta >= bloque) { cuenta = 0; turno = 1 - turno; }
        cam1.Position = GameplayCamera.Position;
        cam1.Rotation = GameplayCamera.Rotation;
        cam1.FieldOfView = GameplayCamera.FieldOfView;
        cam1.IsActive = turno == 0;
        cam.IsActive = turno == 1;
        // Solo se guarda el ultimo cuadro de cada bloque
        SetFrame2(turno, modo, retraso, cuenta == bloque - 1 ? 1 : 0, barras);
    }

    void AbrirCamara()
    {
        giro = p2.Heading;
        cam = World.CreateCamera(p2.Position, Vector3.Zero, 55f);
        World.RenderingCamera = cam;
    }

    void Quitar()
    {
        CerrarDivision();
        if (p2 != null && p2.Exists()) p2.Delete();
        p2 = null;
    }

    void CerrarCamara()
    {
        if (cam == null) return;
        World.RenderingCamera = null;
        cam.Delete();
        cam = null;
    }

    int Balas(Ped ped, uint h)
    {
        return Function.Call<int>(Hash.GET_AMMO_IN_PED_WEAPON, ped, h);
    }

    // Armas compartidas: el jugador 2 recibe las del jugador 1
    void CopiarArmas()
    {
        Ped yo = Game.Player.Character;
        armas.Clear();
        armas.Add(DESARMADO);
        nombres.Clear();
        nombres.Add("Desarmado");
        foreach (WeaponHash w in Enum.GetValues(typeof(WeaponHash)))
        {
            uint h = (uint)w;
            if (h == DESARMADO || armas.Contains(h)) continue;
            if (!Function.Call<bool>(Hash.HAS_PED_GOT_WEAPON, yo, h, false)) continue;
            armas.Add(h);
            nombres.Add(w.ToString());
            Function.Call(Hash.GIVE_WEAPON_TO_PED, p2, h, Balas(yo, h), false, false);
        }
        arma = 0;
        Equipar();
    }

    void Equipar()
    {
        uint h = armas[arma];
        if (h != DESARMADO)
            Function.Call(Hash.SET_PED_AMMO, p2, h, Balas(Game.Player.Character, h));
        Function.Call(Hash.SET_CURRENT_PED_WEAPON, p2, h, true);
        balasAntes = Balas(p2, h);
    }

    // Lo que gasta el jugador 2 se descuenta al jugador 1
    void CompartirBalas()
    {
        uint h = armas[arma];
        if (h == DESARMADO) return;
        int ahora = Balas(p2, h);
        int gastadas = balasAntes - ahora;
        if (gastadas > 0)
        {
            Ped yo = Game.Player.Character;
            Function.Call(Hash.SET_PED_AMMO, yo, h, Math.Max(0, Balas(yo, h) - gastadas));
        }
        balasAntes = ahora;
    }

    static float Rad(float g) { return g * (float)Math.PI / 180f; }

    Vector3 Mirada()
    {
        float z = Rad(cam != null ? giro : p2.Heading);
        float x = Rad(cam != null ? altura : 0f);
        float c = (float)Math.Cos(x);
        return new Vector3(-(float)Math.Sin(z) * c, (float)Math.Cos(z) * c, (float)Math.Sin(x));
    }

    static float Eje(short v)
    {
        float f = v / 32767f;
        return Math.Abs(f) < 0.25f ? 0f : f;
    }

    void MoverCamara(State s)
    {
        if (cam == null) return;
        float dt = Game.LastFrameTime;
        giro -= Eje(s.Pad.RX) * 120f * dt;
        altura = Math.Max(-45f, Math.Min(35f, altura + Eje(s.Pad.RY) * 80f * dt));
        foco = p2.Position + new Vector3(0f, 0f, 0.8f);
        // Al apuntar, camara sobre el hombro para que no tape la mira
        if (!p2.IsInVehicle() && (s.Pad.LeftTrigger > 60 || s.Pad.RightTrigger > 60))
            foco += new Vector3((float)Math.Cos(Rad(giro)), (float)Math.Sin(Rad(giro)), 0f) * 0.6f;
        cam.Position = foco - Mirada() * (p2.IsInVehicle() ? 7f : 3.5f);
        cam.PointAt(foco + Mirada() * 10f);
    }

    void AlActualizar(object sender, EventArgs e)
    {
        if (p2 == null || !p2.Exists()) return;
        if (p2.IsDead) { CerrarDivision(); return; }
        Alternar();

        State s;
        if (XInputGetState(MANDO, out s) != 0) return;

        ushort botones = s.Pad.Buttons;
        ushort nuevos = (ushort)(botones & ~antes);
        antes = botones;

        // BACK: ver la camara del jugador 2 a pantalla completa
        if ((nuevos & BACK) != 0 && modo == 0)
        {
            if (cam != null) CerrarCamara();
            else AbrirCamara();
        }
        MoverCamara(s);
        CompartirBalas();

        // LB / RB: cambiar arma
        if ((nuevos & (LB | RB)) != 0)
        {
            int paso = (nuevos & RB) != 0 ? 1 : -1;
            arma = (arma + paso + armas.Count) % armas.Count;
            Equipar();
            selectorHasta = Game.GameTime + 2500;
        }
        Interfaz(s);

        if ((nuevos & Y) != 0)
        {
            if (p2.IsInVehicle()) p2.Task.LeaveVehicle();
            else
            {
                Vehicle v = World.GetClosestVehicle(p2.Position, 6f);
                if (v != null)
                {
                    VehicleSeat asiento = v.IsSeatFree(VehicleSeat.Driver)
                        ? VehicleSeat.Driver : VehicleSeat.Passenger;
                    p2.Task.EnterVehicle(v, asiento);
                }
            }
            proximaOrden = Game.GameTime + 3000;
            return;
        }

        if (p2.IsInVehicle()) { Conducir(s); return; }

        if ((nuevos & X) != 0)
        {
            Function.Call(Hash.TASK_JUMP, p2, true);
            proximaOrden = Game.GameTime + 900;
            return;
        }

        // B / Circulo: golpe cuerpo a cuerpo (guarda el arma)
        if ((nuevos & B) != 0)
        {
            if (arma != 0) { arma = 0; Equipar(); }
            Golpear();
            return;
        }

        if (Game.GameTime < proximaOrden) return;

        bool apuntar = s.Pad.LeftTrigger > 60;
        bool atacar = s.Pad.RightTrigger > 60;
        Vector3 origen = cam != null ? foco : p2.Position + new Vector3(0f, 0f, 0.6f);
        Vector3 blanco = origen + Mirada() * 40f;

        if (atacar && armas[arma] == DESARMADO) { Golpear(); return; }

        if (atacar)
        {
            Function.Call(Hash.TASK_SHOOT_AT_COORD, p2,
                blanco.X, blanco.Y, blanco.Z, 300, AUTOMATICO);
            actuando = true;
            proximaOrden = Game.GameTime + 300;
            return;
        }

        if (apuntar)
        {
            Function.Call(Hash.TASK_AIM_GUN_AT_COORD, p2,
                blanco.X, blanco.Y, blanco.Z, 300, false, false);
            actuando = true;
            proximaOrden = Game.GameTime + 200;
            return;
        }

        float mx = Eje(s.Pad.LX);
        float my = Eje(s.Pad.LY);
        if (mx == 0f && my == 0f)
        {
            if (actuando) p2.Task.ClearAll();
            actuando = false;
            return;
        }

        float g = Rad(cam != null ? giro : GameplayCamera.Rotation.Z);
        Vector3 frente = new Vector3(-(float)Math.Sin(g), (float)Math.Cos(g), 0f);
        Vector3 derecha = new Vector3((float)Math.Cos(g), (float)Math.Sin(g), 0f);
        Vector3 dir = frente * my + derecha * mx;
        dir.Normalize();
        Vector3 destino = p2.Position + dir * 3f;

        float velocidad = (botones & A) != 0 ? 3f : 1f;
        Function.Call(Hash.TASK_GO_STRAIGHT_TO_COORD, p2,
            destino.X, destino.Y, destino.Z, velocidad, -1, 40000f, 0f);
        actuando = true;
        proximaOrden = Game.GameTime + 150;
    }

    static void Rect(float x, float y, float w, float h, int r, int g, int b, int a)
    {
        Function.Call(Hash.DRAW_RECT, x, y, w, h, r, g, b, a, false);
    }

    static void Texto(string t, float x, float y, float escala, int r, int g, int b)
    {
        Function.Call(Hash.SET_TEXT_FONT, 4);
        Function.Call(Hash.SET_TEXT_SCALE, escala, escala);
        Function.Call(Hash.SET_TEXT_COLOUR, r, g, b, 255);
        Function.Call(Hash.SET_TEXT_CENTRE, true);
        Function.Call(Hash.BEGIN_TEXT_COMMAND_DISPLAY_TEXT, "STRING");
        Function.Call(Hash.ADD_TEXT_COMPONENT_SUBSTRING_PLAYER_NAME, t);
        Function.Call(Hash.END_TEXT_COMMAND_DISPLAY_TEXT, x, y, 0);
    }

    static void Mira()
    {
        Rect(0.5f, 0.5f, 0.006f, 0.0105f, 0, 0, 0, 200);
        Rect(0.5f, 0.5f, 0.003f, 0.0053f, 255, 255, 255, 255);
    }

    // Se llama en cada cuadro: dibuja segun de quien sea la vista
    void Interfaz(State s)
    {
        bool vista1 = modo != 0 && turno == 0;
        bool vista2 = modo != 0 ? turno == 1 : cam != null;

        // La interfaz del jugador 1 no se muestra en la vista del 2
        if (modo != 0 && turno == 1)
            Function.Call(Hash.HIDE_HUD_AND_RADAR_THIS_FRAME);

        if (vista1 && Game.Player.IsAiming) Mira();
        if (vista2 && arma != 0 && !p2.IsInVehicle() &&
            (s.Pad.LeftTrigger > 60 || s.Pad.RightTrigger > 60)) Mira();

        // Selector de armas del jugador 2 (LB / RB)
        if (Game.GameTime >= selectorHasta || vista1) return;
        for (int i = -2; i <= 2; i++)
        {
            int n = ((arma + i) % armas.Count + armas.Count) % armas.Count;
            float y = 0.55f + (i + 2) * 0.055f;
            bool actual = i == 0;
            Rect(0.85f, y + 0.022f, 0.2f, 0.05f, 0, 0, 0, actual ? 220 : 120);
            Texto(nombres[n], 0.85f, y, actual ? 0.55f : 0.4f,
                255, actual ? 210 : 255, actual ? 60 : 255);
        }
    }

    void Golpear()
    {
        Ped objetivo = null;
        float mejor = 5f;
        foreach (Ped otro in World.GetNearbyPeds(p2, 5f))
        {
            if (otro == Game.Player.Character || otro.IsDead) continue;
            float d = otro.Position.DistanceTo(p2.Position);
            if (d < mejor) { mejor = d; objetivo = otro; }
        }
        if (objetivo == null) return;
        Function.Call(Hash.TASK_COMBAT_PED, p2, objetivo, 0, 16);
        actuando = true;
        proximaOrden = Game.GameTime + 1500;
    }

    // En vehiculo: RT acelera, LT frena / retrocede, stick izq. gira
    void Conducir(State s)
    {
        Vehicle v = p2.CurrentVehicle;
        if (v == null || v.Driver != p2 || Game.GameTime < proximaOrden) return;

        float x = Eje(s.Pad.LX);
        int accion;
        if (s.Pad.RightTrigger > 60) accion = x < 0f ? 7 : x > 0f ? 8 : 32;
        else if (s.Pad.LeftTrigger > 60) accion = x < 0f ? 13 : x > 0f ? 14 : 3;
        else accion = x < 0f ? 4 : x > 0f ? 5 : 1;

        Function.Call(Hash.TASK_VEHICLE_TEMP_ACTION, p2, v, accion, 200);
        proximaOrden = Game.GameTime + 100;
    }
}

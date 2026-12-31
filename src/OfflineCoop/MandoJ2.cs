using System;
using XInputState = OfflineCoop.NativeBridge.XInputState;

namespace OfflineCoop
{
    public sealed class MandoJ2 : IDisposable
    {
        public const ushort BTN_BACK = 0x0020;
        public const ushort BTN_LB = 0x0100;
        public const ushort BTN_RB = 0x0200;
        public const ushort BTN_A = 0x1000;
        public const ushort BTN_B = 0x2000;
        public const ushort BTN_X = 0x4000;
        public const ushort BTN_Y = 0x8000;

        private const int IntervaloEscaneoMs = 500;

        private readonly OfflineCoopConfig _config;

        private int _indiceActivo = -1;
        private bool _conectado;
        private bool _usandoBypass;
        private XInputState _estadoActual;
        private ushort _botonesNuevos;
        private bool _recienConectado;
        private bool _recienDesconectado;
        private ushort _botonesAnteriores;

        private int _ultimoEscaneoMs;
        private bool _escaneoInmediato = true;

        private bool _bloqueoInicializado;
        private bool _bloqueoActivo;
        private int _bloqueoIndice;

        public int IndiceActivo
        {
            get { return _indiceActivo; }
        }

        public bool Conectado
        {
            get { return _conectado; }
        }

        public bool UsandoBypass
        {
            get { return _usandoBypass; }
        }

        public XInputState EstadoActual
        {
            get { return _estadoActual; }
        }

        public ushort BotonesNuevos
        {
            get { return _botonesNuevos; }
        }

        public bool RecienConectado
        {
            get { return _recienConectado; }
        }

        public bool RecienDesconectado
        {
            get { return _recienDesconectado; }
        }

        public MandoJ2(OfflineCoopConfig config)
        {
            _config = config ?? new OfflineCoopConfig();
        }

        public bool[] DetectarMandosConectados()
        {
            bool[] conectados = new bool[4];
            for (uint i = 0; i < 4; i++)
            {
                XInputState estado;
                bool viaBypass;
                conectados[i] = NativeBridge.LeerEstadoMando(i, out estado, out viaBypass) == 0;
            }
            return conectados;
        }

        public void AplicarBloqueo()
        {
            if (_config.BloquearMandoEnJuego && _indiceActivo >= 1 && _indiceActivo <= 3)
            {
                NativeBridge.SetBlockEnabled(1);
                NativeBridge.SetBlockedMask(1u << _indiceActivo);
                _bloqueoInicializado = true;
                _bloqueoActivo = true;
                _bloqueoIndice = _indiceActivo;
            }
            else
            {
                LiberarBloqueo();
            }
        }

        public void LiberarBloqueo()
        {
            NativeBridge.SetBlockedMask(0);
            NativeBridge.SetBlockEnabled(0);
            _bloqueoInicializado = true;
            _bloqueoActivo = false;
            _bloqueoIndice = 0;
        }

        public void SeleccionarIndicePreferido(int indice, bool guardar)
        {
            int normalizado = indice <= 0 ? 0 : (indice > 3 ? 3 : indice);
            _config.IndiceMandoJ2 = normalizado;
            if (guardar)
                _config.Guardar();

            _recienConectado = false;
            _recienDesconectado = false;
            _botonesNuevos = 0;

            int elegido;
            XInputState estado;
            bool viaBypass;
            if (Escanear(normalizado, out elegido, out estado, out viaBypass))
            {
                _indiceActivo = elegido;
                _conectado = true;
                _usandoBypass = viaBypass;
                _estadoActual = estado;
                _botonesAnteriores = estado.Gamepad.Buttons;
                _escaneoInmediato = false;
            }
            else
            {
                _indiceActivo = -1;
                _conectado = false;
                _usandoBypass = false;
                _estadoActual = default(XInputState);
                _botonesAnteriores = 0;
                _escaneoInmediato = true;
            }

            AplicarBloqueo();
        }

        public bool Actualizar(int gameTimeMs)
        {
            _botonesNuevos = 0;
            _recienConectado = false;
            _recienDesconectado = false;

            if (_conectado && _indiceActivo >= 1 && _indiceActivo <= 3)
            {
                XInputState estado;
                bool viaBypass;
                uint resultado = NativeBridge.LeerEstadoMando((uint)_indiceActivo, out estado, out viaBypass);
                if (resultado == 0)
                {
                    _usandoBypass = viaBypass;
                    _estadoActual = estado;
                    ushort botones = estado.Gamepad.Buttons;
                    _botonesNuevos = (ushort)(botones & ~_botonesAnteriores);
                    _botonesAnteriores = botones;
                    ActualizarBloqueoSiCambia();
                    return true;
                }

                _indiceActivo = -1;
                _conectado = false;
                _usandoBypass = false;
                _estadoActual = default(XInputState);
                _botonesAnteriores = 0;
                _recienDesconectado = true;
                _escaneoInmediato = true;
                ActualizarBloqueoSiCambia();
                return false;
            }

            if (!_escaneoInmediato && gameTimeMs >= _ultimoEscaneoMs &&
                (gameTimeMs - _ultimoEscaneoMs) < IntervaloEscaneoMs)
            {
                ActualizarBloqueoSiCambia();
                return false;
            }

            _escaneoInmediato = false;
            _ultimoEscaneoMs = gameTimeMs;

            int indice;
            XInputState nuevoEstado;
            bool nuevoBypass;
            if (Escanear(_config.IndiceMandoJ2, out indice, out nuevoEstado, out nuevoBypass))
            {
                _indiceActivo = indice;
                _conectado = true;
                _usandoBypass = nuevoBypass;
                _estadoActual = nuevoEstado;
                _botonesAnteriores = 0;
                _botonesNuevos = nuevoEstado.Gamepad.Buttons;
                _recienConectado = true;
                ActualizarBloqueoSiCambia();
                return true;
            }

            ActualizarBloqueoSiCambia();
            return false;
        }

        public float Eje(short raw)
        {
            float zonaMuerta = _config.ZonaMuerta;
            if (float.IsNaN(zonaMuerta) || zonaMuerta < 0.05f)
                zonaMuerta = 0.05f;
            if (zonaMuerta > 0.95f)
                zonaMuerta = 0.95f;

            float valor = raw / 32767f;
            float magnitud = Math.Abs(valor);
            if (magnitud <= zonaMuerta)
                return 0f;

            float escala = (magnitud - zonaMuerta) / (1f - zonaMuerta);
            if (escala < 0f) escala = 0f;
            if (escala > 1f) escala = 1f;
            return valor < 0f ? -escala : escala;
        }

        public void Dispose()
        {
            LiberarBloqueo();
        }

        private bool Escanear(int preferido, out int indice, out XInputState estado, out bool viaBypass)
        {
            indice = -1;
            estado = default(XInputState);
            viaBypass = false;

            int inicio = (preferido >= 1 && preferido <= 3) ? preferido : 1;
            for (int paso = 0; paso < 3; paso++)
            {
                int candidato = ((inicio - 1 + paso) % 3) + 1;
                XInputState leido;
                bool bypass;
                if (NativeBridge.LeerEstadoMando((uint)candidato, out leido, out bypass) == 0)
                {
                    indice = candidato;
                    estado = leido;
                    viaBypass = bypass;
                    return true;
                }
            }
            return false;
        }

        private void ActualizarBloqueoSiCambia()
        {
            bool activo = _config.BloquearMandoEnJuego && _indiceActivo >= 1 && _indiceActivo <= 3;
            int indice = activo ? _indiceActivo : 0;
            if (!_bloqueoInicializado || _bloqueoActivo != activo || _bloqueoIndice != indice)
                AplicarBloqueo();
        }
    }
}

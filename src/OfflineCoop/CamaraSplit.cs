using System;
using GTA;
using GTA.Math;

namespace OfflineCoop
{
    public sealed class CamaraSplit : IDisposable
    {
        private readonly OfflineCoopConfig _config;
        private Camera _camaraJ1;
        private Camera _camaraJ2;
        private bool _rendering;
        private bool _vistaJ2Activa;
        private bool _apuntando;
        private int _modo;
        private int _turno;
        private int _cuadrosEnBloque;
        private float _giro;
        private float _altura = -10f;
        private Vector3 _foco;

        public int Modo
        {
            get { return _modo; }
        }

        public int Turno
        {
            get { return _turno; }
        }

        public bool VistaJ2Activa
        {
            get { return _modo == 0 ? _vistaJ2Activa : _turno == 1; }
        }

        public Camera CamaraJ2
        {
            get { return _camaraJ2; }
        }

        public CamaraSplit(OfflineCoopConfig config)
        {
            _config = config ?? new OfflineCoopConfig();
            _modo = 0;
        }

        public bool CambiarModo(Ped p2, out string mensaje)
        {
            mensaje = string.Empty;
            if (p2 == null || !p2.Exists() || p2.IsDead)
            {
                mensaje = "Primero crea al jugador 2";
                return false;
            }

            int nuevoModo = (_modo + 1) % 3;
            if (nuevoModo == 0)
            {
                CerrarDivision();
                return true;
            }

            if (NativeBridge.Ready() != 1)
            {
                NativeBridge.ReintentarCarga();
                if (NativeBridge.Ready() != 1)
                {
                    mensaje = "OfflineCoopMod.asi no esta listo";
                    return false;
                }
            }

            if (!CrearCamaraJ2(p2))
            {
                mensaje = "No se pudo crear la camara del jugador 2";
                return false;
            }

            _modo = nuevoModo;
            _cuadrosEnBloque = 0;
            if (_camaraJ1 == null || !_camaraJ1.Exists())
            {
                _camaraJ1 = Camera.Create(
                    "DEFAULT_SCRIPTED_CAMERA",
                    GameplayCamera.Position,
                    GameplayCamera.Rotation,
                    GameplayCamera.FieldOfView,
                    true,
                    EulerRotationOrder.YXZ);
                if (_camaraJ1 == null || !_camaraJ1.Exists())
                {
                    _camaraJ1 = null;
                    mensaje = "No se pudo crear la camara del jugador 1";
                    CerrarDivision();
                    return false;
                }
            }

            _turno = 0;
            ActivarCamaraActual();
            return true;
        }

        public void CerrarDivision()
        {
            _modo = 0;
            _turno = 0;
            _cuadrosEnBloque = 0;
            NativeBridge.SetFrame2(0, 0, _config.Sincronia, 0, Barras);

            if (_rendering)
            {
                ScriptCameraDirector.StopRendering(false);
                _rendering = false;
            }

            EliminarCamara(ref _camaraJ1);
            EliminarCamara(ref _camaraJ2);
            _vistaJ2Activa = false;
        }

        public void AlternarCamaraJ2(Ped p2)
        {
            if (_modo != 0)
                return;

            if (_vistaJ2Activa)
                CerrarCamaraJ2();
            else
                AbrirCamaraJ2(p2);
        }

        public void AbrirCamaraJ2(Ped p2)
        {
            if (p2 == null || !p2.Exists() || p2.IsDead)
                return;

            if (!CrearCamaraJ2(p2))
                return;

            if (_modo == 0)
            {
                _vistaJ2Activa = true;
                if (_camaraJ1 != null && _camaraJ1.Exists())
                    _camaraJ1.IsActive = false;
                _camaraJ2.IsActive = true;
                IniciarRendering();
            }
            else
            {
                ActivarCamaraActual();
            }
        }

        public void CerrarCamaraJ2()
        {
            _vistaJ2Activa = false;
            if (_modo != 0)
            {
                if (_camaraJ1 == null || !_camaraJ1.Exists() ||
                    _camaraJ2 == null || !_camaraJ2.Exists())
                    return;

                _turno = 0;
                _camaraJ1.IsActive = true;
                _camaraJ2.IsActive = false;
                IniciarRendering();
            }
            else if (_rendering)
            {
                ScriptCameraDirector.StopRendering(false);
                _rendering = false;
            }
        }

        public void ActualizarAlternancia()
        {
            if (_modo == 0)
                return;

            if (_camaraJ1 == null || !_camaraJ1.Exists())
            {
                _camaraJ1 = Camera.Create(
                    "DEFAULT_SCRIPTED_CAMERA",
                    GameplayCamera.Position,
                    GameplayCamera.Rotation,
                    GameplayCamera.FieldOfView,
                    true,
                    EulerRotationOrder.YXZ);
                if (_camaraJ1 == null || !_camaraJ1.Exists())
                {
                    _camaraJ1 = null;
                    return;
                }
            }

            _camaraJ1.Position = GameplayCamera.Position;
            _camaraJ1.Rotation = GameplayCamera.Rotation;
            _camaraJ1.FieldOfView = GameplayCamera.FieldOfView;

            int cuadrosPorCamara = Math.Max(1, _config.CuadrosPorCamara);
            bool capturar = ++_cuadrosEnBloque >= cuadrosPorCamara;
            if (capturar)
            {
                _cuadrosEnBloque = 0;
                _turno = 1 - _turno;
            }
            ActivarCamaraActual();
            // _turno ya representa el frame enviado a NativeBridge en este tick.
            NativeBridge.SetFrame2(_turno, _modo, _config.Sincronia, capturar ? 1 : 0, Barras);
        }

        public void MoverCamaraJ2(Ped p2, MandoJ2 mando, float dt)
        {
            if (p2 == null || !p2.Exists() || _camaraJ2 == null || !_camaraJ2.Exists())
                return;

            if (mando != null && mando.Conectado)
            {
                NativeBridge.XInputGamepad gamepad = mando.EstadoActual.Gamepad;
                float delta = float.IsNaN(dt) || float.IsInfinity(dt) || dt < 0f ? 0f : dt;
                _giro -= mando.Eje(gamepad.RX) * 120f * delta;
                _altura = Limitar(_altura + mando.Eje(gamepad.RY) * 80f * delta, -45f, 35f);
                _apuntando = gamepad.LeftTrigger > 60 || gamepad.RightTrigger > 60;
            }
            else
                _apuntando = false;

            _foco = ObtenerFoco(p2);
            _camaraJ2.Position = _foco - ObtenerMirada(p2) * (p2.IsInVehicle() ? 7f : 3.5f);
            _camaraJ2.PointAt(_foco + ObtenerMirada(p2) * 10f);
        }

        public Vector3 ObtenerMirada(Ped p2)
        {
            if (p2 == null || !p2.Exists())
                return Vector3.Zero;

            float giro = Radianes(_camaraJ2 != null ? _giro : (p2 == null ? 0f : p2.Heading));
            float altura = Radianes(_camaraJ2 != null ? _altura : 0f);
            float cosAltura = (float)Math.Cos(altura);
            return new Vector3(
                -(float)Math.Sin(giro) * cosAltura,
                (float)Math.Cos(giro) * cosAltura,
                (float)Math.Sin(altura));
        }

        public Vector3 ObtenerFoco(Ped p2)
        {
            if (p2 == null || !p2.Exists())
                return Vector3.Zero;

            Vector3 foco = p2.Position + new Vector3(0f, 0f, 0.8f);
            if (!p2.IsInVehicle() && (_apuntando || p2.IsAiming || p2.IsShooting))
            {
                float giro = Radianes(_giro);
                foco += new Vector3((float)Math.Cos(giro), (float)Math.Sin(giro), 0f) * 0.6f;
            }
            return foco;
        }

        public void Dispose()
        {
            CerrarDivision();
        }

        private int Barras
        {
            get { return _config.MantenerProporciones ? 1 : 0; }
        }

        private bool CrearCamaraJ2(Ped p2)
        {
            if (_camaraJ2 != null && _camaraJ2.Exists())
                return true;

            if (p2 == null || !p2.Exists())
                return false;

            _giro = p2.Heading;
            _altura = -10f;
            _foco = ObtenerFoco(p2);
            _camaraJ2 = Camera.Create(
                "DEFAULT_SCRIPTED_CAMERA",
                _foco - ObtenerMirada(p2) * (p2.IsInVehicle() ? 7f : 3.5f),
                Vector3.Zero,
                55f,
                false,
                EulerRotationOrder.YXZ);
            if (_camaraJ2 == null || !_camaraJ2.Exists())
            {
                _camaraJ2 = null;
                return false;
            }
            _camaraJ2.PointAt(_foco + ObtenerMirada(p2) * 10f);
            return true;
        }

        private void ActivarCamaraActual()
        {
            if (_camaraJ1 == null || !_camaraJ1.Exists() ||
                _camaraJ2 == null || !_camaraJ2.Exists())
                return;

            _camaraJ1.IsActive = _turno == 0;
            _camaraJ2.IsActive = _turno == 1;
            IniciarRendering();
        }

        private void IniciarRendering()
        {
            if (!_rendering || ScriptCameraDirector.RenderingCam == null ||
                !ScriptCameraDirector.RenderingCam.IsActive)
            {
                ScriptCameraDirector.StartRendering();
            }
            _rendering = true;
        }

        private static void EliminarCamara(ref Camera camara)
        {
            if (camara != null)
            {
                if (camara.Exists())
                {
                    camara.IsActive = false;
                    camara.Delete();
                }
                camara = null;
            }
        }

        private static float Radianes(float grados)
        {
            return grados * (float)Math.PI / 180f;
        }

        private static float Limitar(float valor, float minimo, float maximo)
        {
            return Math.Max(minimo, Math.Min(maximo, valor));
        }
    }
}

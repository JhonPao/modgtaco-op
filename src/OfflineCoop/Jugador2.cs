using GTA;
using GTA.Math;
using GTA.UI;
using GTA.Native;

namespace OfflineCoop
{
    public enum EstadoJ2
    {
        Inactivo,
        EnPie,
        Apuntando,
        Disparando,
        CombateCuerpo,
        EntrandoVehiculo,
        Conduciendo,
        Pasajero,
        Pausado,
        Muerto
    }

    public sealed class Jugador2 : System.IDisposable
    {
        private const byte UmbralGatillo = 60;

        private readonly OfflineCoopConfig _config;
        private readonly ArmasSync _armas;
        private readonly CamaraSplit _camara;
        private Ped _ped;
        private Blip _blip;
        private EstadoJ2 _estado = EstadoJ2.Inactivo;
        private EstadoJ2 _ultimaOrden = EstadoJ2.Inactivo;
        private Vector3 _ultimoObjetivo;
        private bool _tieneUltimoObjetivo;
        private bool _reanudarLimpio;
        private bool _enMovimiento;
        private bool _tareasLimpiasPausado;
        private bool _tareasLimpiasMuerto;
        private int _ultimaAccionVehiculo = int.MinValue;
        private int _ultimoRefrescoVehiculo = int.MinValue;

        public Ped Ped
        {
            get { return _ped; }
        }

        public bool Existe
        {
            get { return _ped != null && _ped.Exists(); }
        }

        public bool EstaVivo
        {
            get { return Existe && !_ped.IsDead; }
        }

        public EstadoJ2 Estado
        {
            get { return _estado; }
        }

        public Jugador2(OfflineCoopConfig config, ArmasSync armas, CamaraSplit camara)
        {
            _config = config ?? new OfflineCoopConfig();
            _armas = armas ?? new ArmasSync();
            _camara = camara;
        }

        public bool Crear(out string mensaje)
        {
            mensaje = string.Empty;
            if (Existe && !_ped.IsDead)
            {
                mensaje = "El jugador 2 ya existe";
                return false;
            }
            if (Existe)
                Quitar();

            Ped jugador1 = Game.Player.Character;
            if (jugador1 == null || !jugador1.Exists() || jugador1.IsDead)
            {
                mensaje = "El jugador 1 no esta disponible";
                return false;
            }

            Model modelo = new Model(_config.ResolverModeloJ2());
            if (!modelo.Request(2000))
            {
                mensaje = "No se pudo cargar el modelo del jugador 2";
                return false;
            }

            Ped creado = World.CreatePed(modelo, jugador1.Position + jugador1.RightVector * 2f, jugador1.Heading);
            modelo.MarkAsNoLongerNeeded();
            if (creado == null || !creado.Exists())
            {
                mensaje = "No se pudo crear el jugador 2";
                return false;
            }

            _ped = creado;
            _ped.IsPersistent = true;
            _ped.BlockPermanentEvents = true;
            _blip = _ped.AddBlip();
            _armas.SincronizarInicial(jugador1, _ped);
            _estado = EstadoJ2.EnPie;
            _ultimaOrden = EstadoJ2.Inactivo;
            _tieneUltimoObjetivo = false;
            _enMovimiento = false;
            _tareasLimpiasPausado = false;
            _tareasLimpiasMuerto = false;
            _ultimaAccionVehiculo = int.MinValue;
            _ultimoRefrescoVehiculo = int.MinValue;
            return true;
        }

        public void Quitar()
        {
            if (_camara != null)
                _camara.CerrarDivision();

            if (_blip != null && _blip.Exists())
                _blip.Delete();
            _blip = null;

            if (Existe)
                _ped.Delete();
            _ped = null;
            _armas.Limpiar();
            _estado = EstadoJ2.Inactivo;
            _ultimaOrden = EstadoJ2.Inactivo;
            _tieneUltimoObjetivo = false;
            _reanudarLimpio = false;
            _enMovimiento = false;
            _tareasLimpiasPausado = false;
            _tareasLimpiasMuerto = false;
            _ultimaAccionVehiculo = int.MinValue;
            _ultimoRefrescoVehiculo = int.MinValue;
        }

        public void Actualizar(MandoJ2 mando, int gameTimeMs)
        {
            if (!Existe)
            {
                _estado = EstadoJ2.Inactivo;
                _ultimaOrden = EstadoJ2.Inactivo;
                _enMovimiento = false;
                return;
            }
            if (_estado == EstadoJ2.Inactivo)
                return;

            Ped jugador1 = Game.Player.Character;
            if (jugador1 != null && jugador1.Exists() && !jugador1.IsDead &&
                _ped != null && _ped.Exists() && !_ped.IsDead)
            {
                _tareasLimpiasMuerto = false;
            }

            if (jugador1 == null || !jugador1.Exists() || jugador1.IsDead || _ped.IsDead)
            {
                _estado = EstadoJ2.Muerto;
                _ultimaOrden = EstadoJ2.Inactivo;
                _tieneUltimoObjetivo = false;
                _enMovimiento = false;
                if (!_tareasLimpiasMuerto)
                {
                    _ped.Task.ClearAll();
                    _tareasLimpiasMuerto = true;
                    if (_camara != null)
                        _camara.CerrarDivision();
                }
                return;
            }

            if (JuegoPausado() || !Game.Player.CanControlCharacter)
            {
                if (_estado != EstadoJ2.Pausado && !_tareasLimpiasPausado)
                {
                    _ped.Task.ClearAll();
                    _tareasLimpiasPausado = true;
                }
                _estado = EstadoJ2.Pausado;
                _ultimaOrden = EstadoJ2.Inactivo;
                _tieneUltimoObjetivo = false;
                _reanudarLimpio = true;
                _enMovimiento = false;
                return;
            }

            bool reanudando = _estado == EstadoJ2.Pausado || _reanudarLimpio;
            if (reanudando)
            {
                _ped.Task.ClearAll();
                _ultimaOrden = EstadoJ2.Inactivo;
                _tieneUltimoObjetivo = false;
                _reanudarLimpio = false;
                _tareasLimpiasPausado = false;
                _tareasLimpiasMuerto = false;
            }

            NativeBridge.XInputGamepad gamepad = mando != null && mando.Conectado
                ? mando.EstadoActual.Gamepad
                : default(NativeBridge.XInputGamepad);
            ushort botonesNuevos = reanudando || mando == null ? (ushort)0 : mando.BotonesNuevos;
            ushort botones = gamepad.Buttons;

            if ((botonesNuevos & MandoJ2.BTN_BACK) != 0 && _camara != null && _camara.Modo == 0)
                _camara.AlternarCamaraJ2(_ped);

            if (_camara != null)
            {
                _camara.MoverCamaraJ2(_ped, mando, Game.LastFrameTime);
                _camara.ActualizarAlternancia();
            }

            _armas.SincronizarBidireccional(jugador1, _ped, gameTimeMs);
            if ((botonesNuevos & MandoJ2.BTN_LB) != 0 || (botonesNuevos & MandoJ2.BTN_RB) != 0)
            {
                int paso = (botonesNuevos & MandoJ2.BTN_RB) != 0 ? 1 : -1;
                _armas.CambiarArma(jugador1, _ped, paso, gameTimeMs);
            }

            if (_ped.IsEnteringVehicle || _ped.IsExitingVehicle)
            {
                _estado = EstadoJ2.EntrandoVehiculo;
                return;
            }

            if (_ped.IsInVehicle())
            {
                ActualizarVehiculo(gamepad, botonesNuevos, gameTimeMs);
                return;
            }

            if ((botonesNuevos & MandoJ2.BTN_Y) != 0)
            {
                IntentarEntrarVehiculo();
                return;
            }

            if ((botonesNuevos & MandoJ2.BTN_X) != 0)
            {
                _ped.Task.Jump();
                CambiarEstado(EstadoJ2.EnPie);
                return;
            }

            if ((botonesNuevos & MandoJ2.BTN_B) != 0 ||
                (gamepad.RightTrigger > UmbralGatillo && _armas.ArmaActualHash == 0xA2719263))
            {
                AtacarCuerpo();
                return;
            }

            bool apuntar = gamepad.LeftTrigger > UmbralGatillo;
            bool disparar = gamepad.RightTrigger > UmbralGatillo;
            if (disparar && _armas.ArmaActualHash != 0xA2719263)
            {
                Vector3 objetivo = ObtenerObjetivo();
                AplicarOrden(EstadoJ2.Disparando, objetivo);
                return;
            }
            if (apuntar)
            {
                Vector3 objetivo = ObtenerObjetivo();
                AplicarOrden(EstadoJ2.Apuntando, objetivo);
                return;
            }

            float ejeX = mando == null ? 0f : mando.Eje(gamepad.LX);
            float ejeY = mando == null ? 0f : mando.Eje(gamepad.LY);
            if (ejeX != 0f || ejeY != 0f)
            {
                Mover(ejeX, ejeY, (botones & MandoJ2.BTN_A) != 0);
                return;
            }

            if (_enMovimiento)
            {
                _ped.Task.ClearAll();
                _enMovimiento = false;
                _ultimaOrden = EstadoJ2.Inactivo;
                _tieneUltimoObjetivo = false;
            }

            if (_estado == EstadoJ2.CombateCuerpo)
                return;

            if (_estado != EstadoJ2.EnPie)
            {
                if (_ultimaOrden != EstadoJ2.Inactivo)
                    _ped.Task.ClearAll();
                _ultimaOrden = EstadoJ2.Inactivo;
                _tieneUltimoObjetivo = false;
                _enMovimiento = false;
                _tareasLimpiasPausado = false;
                _tareasLimpiasMuerto = false;
                _ultimaAccionVehiculo = int.MinValue;
                _ultimoRefrescoVehiculo = int.MinValue;
            }
            _estado = EstadoJ2.EnPie;
        }

        public void Dispose()
        {
            Quitar();
        }

        private bool JuegoPausado()
        {
            return Game.IsPaused || Game.IsCutsceneActive ||
                Screen.IsFadingIn || Screen.IsFadingOut || Screen.IsFadedOut;
        }

        private void ActualizarVehiculo(NativeBridge.XInputGamepad gamepad, ushort botonesNuevos, int gameTimeMs)
        {
            Vehicle vehiculo = _ped.CurrentVehicle;
            if (vehiculo == null || !vehiculo.Exists())
            {
                _estado = _ped.IsEnteringVehicle ? EstadoJ2.EntrandoVehiculo : EstadoJ2.EnPie;
                return;
            }

            if ((botonesNuevos & MandoJ2.BTN_Y) != 0)
            {
                _ped.Task.LeaveVehicle();
                CambiarEstado(EstadoJ2.EntrandoVehiculo);
                return;
            }

            if (vehiculo.Driver != _ped)
            {
                _estado = EstadoJ2.Pasajero;
                return;
            }

            _estado = EstadoJ2.Conduciendo;
            float giro = gamepad.LX / 32767f;
            int accion;
            if (gamepad.RightTrigger > UmbralGatillo)
                accion = giro < 0f ? 7 : giro > 0f ? 8 : 32;
            else if (gamepad.LeftTrigger > UmbralGatillo)
                accion = giro < 0f ? 13 : giro > 0f ? 14 : 3;
            else
                accion = giro < 0f ? 4 : giro > 0f ? 5 : 1;

            if (accion != _ultimaAccionVehiculo || gameTimeMs < _ultimoRefrescoVehiculo ||
                gameTimeMs - _ultimoRefrescoVehiculo >= 150)
            {
                GTA.Native.Function.Call(GTA.Native.Hash.TASK_VEHICLE_TEMP_ACTION, _ped, vehiculo, accion, 200);
                _ultimaAccionVehiculo = accion;
                _ultimoRefrescoVehiculo = gameTimeMs;
            }
            _ultimaOrden = EstadoJ2.Conduciendo;
        }

        private void IntentarEntrarVehiculo()
        {
            Vehicle vehiculo = World.GetClosestVehicle(_ped.Position, 6f, new Model[0]);
            if (vehiculo == null || !vehiculo.Exists())
                return;

            VehicleSeat asiento = vehiculo.IsSeatFree(VehicleSeat.Driver)
                ? VehicleSeat.Driver
                : VehicleSeat.Passenger;
            _ped.Task.EnterVehicle(vehiculo, asiento, 0, 1f, EnterVehicleFlags.None);
            CambiarEstado(EstadoJ2.EntrandoVehiculo);
        }

        private void AtacarCuerpo()
        {
            if (_armas.IndiceActual != 0)
                _armas.EquiparDesarmado(Game.Player.Character, _ped);

            ScriptTaskStatus estadoTarea =
                _ped.GetScriptTaskStatus(ScriptTaskNameHash.CombatHatedTargetsAroundPed);
            if (estadoTarea != ScriptTaskStatus.Performing)
                _ped.Task.CombatHatedTargetsAroundPed(5f, TaskCombatFlags.None);
            _estado = EstadoJ2.CombateCuerpo;
            _ultimaOrden = EstadoJ2.CombateCuerpo;
            _tieneUltimoObjetivo = false;
        }

        private void Mover(float ejeX, float ejeY, bool correr)
        {
            float giro = 0f;
            if (_camara != null && _camara.CamaraJ2 != null)
                giro = _camara.CamaraJ2.Rotation.Z * (float)System.Math.PI / 180f;
            else
                giro = GameplayCamera.Rotation.Z * (float)System.Math.PI / 180f;

            Vector3 frente = new Vector3(-(float)System.Math.Sin(giro), (float)System.Math.Cos(giro), 0f);
            Vector3 derecha = new Vector3((float)System.Math.Cos(giro), (float)System.Math.Sin(giro), 0f);
            Vector3 direccion = frente * ejeY + derecha * ejeX;
            if (direccion.LengthSquared() <= 0f)
                return;
            direccion.Normalize();

            Vector3 destino = _ped.Position + direccion * 3f;
            AplicarOrden(EstadoJ2.EnPie, destino, correr ? 3f : 1f);
            _enMovimiento = true;
        }

        private Vector3 ObtenerObjetivo()
        {
            Vector3 origen = _camara == null
                ? _ped.Position + new Vector3(0f, 0f, 0.6f)
                : _camara.ObtenerFoco(_ped);
            Vector3 mirada = _camara == null
                ? _ped.ForwardVector
                : _camara.ObtenerMirada(_ped);
            return origen + mirada * 40f;
        }

        private void AplicarOrden(EstadoJ2 estado, Vector3 objetivo, float velocidad = 0f)
        {
            if (estado == EstadoJ2.Disparando || estado == EstadoJ2.Apuntando)
            {
                uint hash = _armas.ArmaActualHash;
                WeaponHash armaHash = (WeaponHash)hash;
                if (hash == 0xA2719263 || !_ped.Weapons.HasWeapon(armaHash) ||
                    _ped.Weapons[armaHash].MaxAmmo <= 0 ||
                    _ped.Weapons[armaHash].Ammo <= 0)
                {
                    if (_ultimaOrden == EstadoJ2.Disparando || _ultimaOrden == EstadoJ2.Apuntando)
                        _ped.Task.ClearAll();
                    _ultimaOrden = EstadoJ2.Inactivo;
                    _tieneUltimoObjetivo = false;
                    _estado = EstadoJ2.EnPie;
                    return;
                }
            }

            bool cambioEstado = _ultimaOrden != estado;
            bool cambioObjetivo = !_tieneUltimoObjetivo || _ultimoObjetivo.DistanceTo(objetivo) >= 1.5f;
            bool tareaInactiva;
            if (estado == EstadoJ2.Disparando)
                tareaInactiva = !_ped.IsShooting && !_ped.IsAiming;
            else if (estado == EstadoJ2.Apuntando)
                tareaInactiva = !_ped.IsAiming;
            else
                tareaInactiva = _ped.GetScriptTaskStatus(ScriptTaskNameHash.GoStraightToCoord) !=
                    ScriptTaskStatus.Performing;

            if (cambioEstado || cambioObjetivo || tareaInactiva)
            {
                if (_ultimaOrden != estado && _ultimaOrden != EstadoJ2.Inactivo)
                    _ped.Task.ClearAll();

                if (estado == EstadoJ2.Disparando)
                    _ped.Task.ShootAt(objetivo, -1, FiringPattern.FullAuto);
                else if (estado == EstadoJ2.Apuntando)
                    _ped.Task.AimGunAtPosition(objetivo, -1, false, false);
                else
                    Function.Call(Hash.TASK_GO_STRAIGHT_TO_COORD, _ped,
                        objetivo.X, objetivo.Y, objetivo.Z, velocidad, -1, 40000f, 0f);

                _ultimaOrden = estado;
                _ultimoObjetivo = objetivo;
                _tieneUltimoObjetivo = true;
            }

            _estado = estado;
        }

        private void CambiarEstado(EstadoJ2 nuevoEstado)
        {
            _estado = nuevoEstado;
            _ultimaOrden = EstadoJ2.Inactivo;
            _tieneUltimoObjetivo = false;
        }
    }
}

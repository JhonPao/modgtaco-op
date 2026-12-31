using System;
using System.Globalization;
using GTA;
using GTA.Native;
using LemonUI;
using LemonUI.Menus;

namespace OfflineCoop
{
    public sealed class MenuUI : IDisposable
    {
        private const uint DesarmadoHash = 0xA2719263;

        private readonly OfflineCoopConfig _config;
        private readonly MandoJ2 _mando;
        private readonly Jugador2 _jugador2;
        private readonly CamaraSplit _camara;
        private readonly Action<string> _mostrarAviso;

        private readonly ObjectPool _pool = new ObjectPool();
        private readonly NativeMenu _menu;

        private readonly NativeItem _itemEstado;
        private readonly NativeItem _itemJugador2;
        private readonly NativeListItem<string> _itemModo;
        private readonly NativeSliderItem _itemSincronia;
        private readonly NativeListItem<int> _itemCuadros;
        private readonly NativeCheckboxItem _itemProporciones;
        private readonly NativeListItem<string> _itemModelo;
        private readonly NativeListItem<string> _itemMando;
        private readonly NativeItem _itemDetectar;
        private readonly NativeCheckboxItem _itemBloquear;
        private readonly NativeListItem<string> _itemZonaMuerta;
        private readonly NativeCheckboxItem _itemMira;
        private readonly NativeCheckboxItem _itemSelector;
        private readonly NativeCheckboxItem _itemAvisos;
        private readonly NativeCheckboxItem _itemLog;
        private readonly NativeItem _itemGuardar;

        private bool _refrescando;

        public MenuUI(OfflineCoopConfig config, MandoJ2 mando, Jugador2 jugador2, CamaraSplit camara, Action<string> mostrarAviso)
        {
            _config = config ?? new OfflineCoopConfig();
            _mando = mando;
            _jugador2 = jugador2;
            _camara = camara;
            _mostrarAviso = mostrarAviso;

            _menu = new NativeMenu("Offline Coop", "Cooperativo local");
            _menu.Visible = false;
            _menu.MouseBehavior = MenuMouseBehavior.Disabled;
            _menu.ItemCount = CountVisibility.Auto;

            _itemEstado = new NativeItem("Estado J2");
            _menu.Add(_itemEstado);

            _itemJugador2 = new NativeItem("Crear jugador 2");
            _itemJugador2.Activated += AlActivarJugador2;
            _menu.Add(_itemJugador2);

            _menu.Add(new NativeSeparatorItem());

            _itemModo = new NativeListItem<string>("Modo pantalla dividida", "Pantalla dividida", new string[] { "Desactivada", "Vertical", "Horizontal" });
            _itemModo.ItemChanged += AlCambiarModo;
            _menu.Add(_itemModo);

            _itemSincronia = new NativeSliderItem("Sincronia");
            _itemSincronia.Maximum = 7;
            _itemSincronia.ValueChanged += AlCambiarSincronia;
            _menu.Add(_itemSincronia);

            _itemCuadros = new NativeListItem<int>("Cuadros por camara", "Cuadros por camara", new int[] { 1, 2, 3, 4 });
            _itemCuadros.ItemChanged += AlCambiarCuadros;
            _menu.Add(_itemCuadros);

            _itemProporciones = new NativeCheckboxItem("Mantener proporciones", _config.MantenerProporciones);
            _itemProporciones.CheckboxChanged += AlCambiarProporciones;
            _menu.Add(_itemProporciones);

            _menu.Add(new NativeSeparatorItem());

            _itemModelo = new NativeListItem<string>("Modelo J2", "Modelo J2", new string[] { "Franklin", "Michael", "Trevor" });
            _itemModelo.ItemChanged += AlCambiarModelo;
            _menu.Add(_itemModelo);

            _itemMando = new NativeListItem<string>("Indice mando J2", "Indice mando J2", new string[] { "Auto", "1", "2", "3" });
            _itemMando.ItemChanged += AlCambiarMando;
            _menu.Add(_itemMando);

            _itemDetectar = new NativeItem("Detectar mandos");
            _itemDetectar.Activated += AlDetectarMandos;
            _menu.Add(_itemDetectar);

            _itemBloquear = new NativeCheckboxItem("Bloquear mando en juego", _config.BloquearMandoEnJuego);
            _itemBloquear.CheckboxChanged += AlCambiarBloqueo;
            _menu.Add(_itemBloquear);

            string[] zonas = new string[19];
            for (int i = 0; i < zonas.Length; i++)
                zonas[i] = (0.05f + i * 0.05f).ToString("0.00", CultureInfo.InvariantCulture);

            _itemZonaMuerta = new NativeListItem<string>("Zona muerta", "Zona muerta", zonas);
            _itemZonaMuerta.ItemChanged += AlCambiarZonaMuerta;
            _menu.Add(_itemZonaMuerta);

            _menu.Add(new NativeSeparatorItem());

            _itemMira = new NativeCheckboxItem("Mostrar mira", _config.MostrarMira);
            _itemMira.CheckboxChanged += AlCambiarMira;
            _menu.Add(_itemMira);

            _itemSelector = new NativeCheckboxItem("Mostrar selector de armas", _config.MostrarSelectorArmas);
            _itemSelector.CheckboxChanged += AlCambiarSelector;
            _menu.Add(_itemSelector);

            _itemAvisos = new NativeCheckboxItem("Mostrar avisos", _config.MostrarAvisos);
            _itemAvisos.CheckboxChanged += AlCambiarAvisos;
            _menu.Add(_itemAvisos);

            _itemLog = new NativeCheckboxItem("Log activo", _config.LogActivo);
            _itemLog.CheckboxChanged += AlCambiarLog;
            _menu.Add(_itemLog);

            _menu.Add(new NativeSeparatorItem());

            _itemGuardar = new NativeItem("Guardar configuracion");
            _itemGuardar.Activated += AlGuardar;
            _menu.Add(_itemGuardar);

            _menu.Shown += AlMenuMostrado;
            _pool.Add(_menu);

            RefrescarValores();
        }

        public void ToggleMenu()
        {
            if (!_menu.Visible)
            {
                RefrescarValores();
                _menu.Visible = true;
            }
            else
            {
                _menu.Visible = false;
            }
        }

        public void Actualizar()
        {
            _pool.Process();
        }

        public void DibujarHud(Jugador2 j2, MandoJ2 mando, CamaraSplit camara, ArmasSync armas, int gameTimeMs)
        {
            bool dividido = camara != null && camara.Modo != 0;
            bool turnoJ2 = dividido && camara.Turno == 1;

            if (turnoJ2)
                Function.Call(Hash.HIDE_HUD_AND_RADAR_THIS_FRAME);

            bool vista1 = dividido && camara.Turno == 0;
            bool vista2 = dividido ? camara.Turno == 1 : camara != null && camara.VistaJ2Activa;

            if (_config.MostrarMira)
            {
                if (vista1 && Game.Player.IsAiming)
                    DibujarMira();

                if (vista2 && j2 != null && mando != null && armas != null && armas.TotalArmas > 0)
                {
                    Ped ped = j2.Ped;
                    if (ped != null && ped.Exists() && armas.ArmaActualHash != DesarmadoHash && !ped.IsInVehicle())
                    {
                        NativeBridge.XInputGamepad pad = mando.EstadoActual.Gamepad;
                        if (pad.LeftTrigger > 60 || pad.RightTrigger > 60)
                            DibujarMira();
                    }
                }
            }

            if (_config.MostrarSelectorArmas && vista2 && armas != null && armas.TotalArmas > 0 && gameTimeMs < armas.SelectorVisibleHastaMs)
                DibujarSelectorArmas(armas);
        }

        public void Dispose()
        {
            try
            {
                _menu.Visible = false;
                _pool.Remove(_menu);
            }
            catch (Exception)
            {
            }
        }

        private void AlMenuMostrado(object sender, EventArgs e)
        {
            RefrescarValores();
        }

        private void RefrescarValores()
        {
            _refrescando = true;
            try
            {
                bool existe = _jugador2 != null && _jugador2.Existe;
                _itemJugador2.Title = existe ? "Quitar jugador 2" : "Crear jugador 2";

                string estado = existe ? _jugador2.Estado.ToString() : EstadoJ2.Inactivo.ToString();
                _itemEstado.Title = "Estado J2: " + estado;
                _itemEstado.Description = "Mando: " + (_mando != null && _mando.Conectado ? "activo" : "desconectado") +
                    " | Bypass xinputblock: " + (_mando != null && _mando.UsandoBypass ? "si" : "no") +
                    " | OfflineCoopMod: " + (NativeBridge.ModDisponible ? "si" : "no");

                int modo = _camara != null ? _camara.Modo : 0;
                if (modo < 0) modo = 0;
                if (modo > 2) modo = 2;
                _itemModo.SelectedIndex = modo;

                _itemSincronia.Value = _config.Sincronia;

                int cuadros = _config.CuadrosPorCamara - 1;
                if (cuadros < 0) cuadros = 0;
                if (cuadros > 3) cuadros = 3;
                _itemCuadros.SelectedIndex = cuadros;

                _itemProporciones.Checked = _config.MantenerProporciones;
                _itemModelo.SelectedIndex = IndiceModelo(_config.ModeloJ2);
                _itemMando.SelectedIndex = IndiceMando(_config.IndiceMandoJ2);
                _itemBloquear.Checked = _config.BloquearMandoEnJuego;
                _itemZonaMuerta.SelectedIndex = IndiceZonaMuerta(_config.ZonaMuerta);
                _itemMira.Checked = _config.MostrarMira;
                _itemSelector.Checked = _config.MostrarSelectorArmas;
                _itemAvisos.Checked = _config.MostrarAvisos;
                _itemLog.Checked = _config.LogActivo;
            }
            finally
            {
                _refrescando = false;
            }
        }

        private static int IndiceModelo(string modelo)
        {
            string texto = (modelo ?? string.Empty).Trim();
            if (string.Equals(texto, "Michael", StringComparison.OrdinalIgnoreCase)) return 1;
            if (string.Equals(texto, "Trevor", StringComparison.OrdinalIgnoreCase)) return 2;
            return 0;
        }

        private static int IndiceMando(int indice)
        {
            if (indice >= 1 && indice <= 3) return indice;
            return 0;
        }

        private static int IndiceZonaMuerta(float zona)
        {
            int indice = (int)Math.Round((zona - 0.05f) / 0.05f);
            if (indice < 0) indice = 0;
            if (indice > 18) indice = 18;
            return indice;
        }

        private void Avisar(string texto)
        {
            if (_mostrarAviso != null && !string.IsNullOrEmpty(texto))
                _mostrarAviso(texto);
        }

        private void AlActivarJugador2(object sender, EventArgs e)
        {
            if (_jugador2 == null)
                return;

            if (_jugador2.Existe)
            {
                _jugador2.Quitar();
                Avisar("Jugador 2 quitado");
            }
            else
            {
                string mensaje;
                if (_jugador2.Crear(out mensaje))
                    Avisar(string.IsNullOrEmpty(mensaje) ? "Jugador 2 creado" : mensaje);
                else
                    Avisar(string.IsNullOrEmpty(mensaje) ? "No se pudo crear el jugador 2" : mensaje);
            }
            RefrescarValores();
        }

        private void AlCambiarModo(object sender, ItemChangedEventArgs<string> e)
        {
            if (_refrescando || _camara == null)
                return;

            int deseado = _itemModo.SelectedIndex;
            string mensaje = string.Empty;
            for (int i = 0; i < 3 && _camara.Modo != deseado; i++)
            {
                string paso;
                bool ok = _camara.CambiarModo(_jugador2 != null ? _jugador2.Ped : null, out paso);
                if (!string.IsNullOrEmpty(paso))
                    mensaje = paso;
                if (!ok)
                    break;
            }

            _config.ModoInicial = _camara.Modo;

            if (!string.IsNullOrEmpty(mensaje))
                Avisar(mensaje);

            RefrescarValores();
        }

        private void AlCambiarSincronia(object sender, EventArgs e)
        {
            if (_refrescando)
                return;
            _config.Sincronia = _itemSincronia.Value;
        }

        private void AlCambiarCuadros(object sender, ItemChangedEventArgs<int> e)
        {
            if (_refrescando)
                return;
            _config.CuadrosPorCamara = _itemCuadros.SelectedItem;
        }

        private void AlCambiarProporciones(object sender, EventArgs e)
        {
            if (_refrescando)
                return;
            _config.MantenerProporciones = _itemProporciones.Checked;
        }

        private void AlCambiarModelo(object sender, ItemChangedEventArgs<string> e)
        {
            if (_refrescando)
                return;
            _config.ModeloJ2 = _itemModelo.SelectedItem;
        }

        private void AlCambiarMando(object sender, ItemChangedEventArgs<string> e)
        {
            if (_refrescando)
                return;

            int seleccion = _itemMando.SelectedIndex;
            int valor = seleccion <= 0 ? 0 : seleccion;
            _config.IndiceMandoJ2 = valor;
            if (_mando != null)
                _mando.SeleccionarIndicePreferido(valor, false);
            RefrescarValores();
        }

        private void AlDetectarMandos(object sender, EventArgs e)
        {
            if (_mando == null)
                return;

            bool[] conectados = _mando.DetectarMandosConectados();
            string lista = string.Empty;
            for (int i = 0; i < conectados.Length; i++)
            {
                if (!conectados[i]) continue;
                if (lista.Length > 0) lista += ", ";
                lista += i.ToString(CultureInfo.InvariantCulture);
            }
            if (lista.Length == 0)
                lista = "ninguno";
            Avisar("Mandos conectados: " + lista);
        }

        private void AlCambiarBloqueo(object sender, EventArgs e)
        {
            if (_refrescando)
                return;

            _config.BloquearMandoEnJuego = _itemBloquear.Checked;
            if (_mando == null)
                return;
            if (_itemBloquear.Checked)
                _mando.AplicarBloqueo();
            else
                _mando.LiberarBloqueo();
        }

        private void AlCambiarZonaMuerta(object sender, ItemChangedEventArgs<string> e)
        {
            if (_refrescando)
                return;

            float valor;
            if (float.TryParse(_itemZonaMuerta.SelectedItem, NumberStyles.Float, CultureInfo.InvariantCulture, out valor))
                _config.ZonaMuerta = valor;
        }

        private void AlCambiarMira(object sender, EventArgs e)
        {
            if (_refrescando)
                return;
            _config.MostrarMira = _itemMira.Checked;
        }

        private void AlCambiarSelector(object sender, EventArgs e)
        {
            if (_refrescando)
                return;
            _config.MostrarSelectorArmas = _itemSelector.Checked;
        }

        private void AlCambiarAvisos(object sender, EventArgs e)
        {
            if (_refrescando)
                return;
            _config.MostrarAvisos = _itemAvisos.Checked;
        }

        private void AlCambiarLog(object sender, EventArgs e)
        {
            if (_refrescando)
                return;
            _config.LogActivo = _itemLog.Checked;
        }

        private void AlGuardar(object sender, EventArgs e)
        {
            _config.Guardar();
            Avisar("Configuracion guardada en OfflineCoop.ini");
        }

        private void DibujarSelectorArmas(ArmasSync armas)
        {
            int total = armas.TotalArmas;
            if (total <= 0)
                return;

            int actual = armas.IndiceActual;
            for (int i = -2; i <= 2; i++)
            {
                int n = ((actual + i) % total + total) % total;
                string nombre = armas.ObtenerNombre(n);
                if (nombre == null)
                    nombre = string.Empty;
                float y = 0.55f + (i + 2) * 0.055f;
                bool esActual = i == 0;
                Rect(0.85f, y + 0.022f, 0.2f, 0.05f, 0, 0, 0, esActual ? 220 : 120);
                Texto(nombre, 0.85f, y, esActual ? 0.55f : 0.4f,
                    255, esActual ? 210 : 255, esActual ? 60 : 255);
            }
        }

        private static void Rect(float x, float y, float w, float h, int r, int g, int b, int a)
        {
            Function.Call(Hash.DRAW_RECT, x, y, w, h, r, g, b, a, false);
        }

        private static void Texto(string t, float x, float y, float escala, int r, int g, int b)
        {
            Function.Call(Hash.SET_TEXT_FONT, 4);
            Function.Call(Hash.SET_TEXT_SCALE, escala, escala);
            Function.Call(Hash.SET_TEXT_COLOUR, r, g, b, 255);
            Function.Call(Hash.SET_TEXT_CENTRE, true);
            Function.Call(Hash.BEGIN_TEXT_COMMAND_DISPLAY_TEXT, "STRING");
            Function.Call(Hash.ADD_TEXT_COMPONENT_SUBSTRING_PLAYER_NAME, t);
            Function.Call(Hash.END_TEXT_COMMAND_DISPLAY_TEXT, x, y, 0);
        }

        private static void DibujarMira()
        {
            Rect(0.5f, 0.5f, 0.006f, 0.0105f, 0, 0, 0, 200);
            Rect(0.5f, 0.5f, 0.003f, 0.0053f, 255, 255, 255, 255);
        }
    }
}

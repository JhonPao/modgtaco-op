using System;
using System.Windows.Forms;
using GTA;

namespace OfflineCoop
{
    public sealed class OfflineCoopScript : Script
    {
        private readonly OfflineCoopConfig _config;
        private readonly MandoJ2 _mando;
        private readonly ArmasSync _armas;
        private readonly CamaraSplit _camara;
        private readonly Jugador2 _jugador2;
        private readonly MenuUI _menu;

        public OfflineCoopScript()
        {
            _config = OfflineCoopConfig.Cargar();

            if (!_config.Activo)
            {
                if (_config.MostrarAvisos)
                    GTA.UI.Screen.ShowSubtitle("OfflineCoop desactivado (Activo=0)", 2500);
                return;
            }

            NativeBridge.ReintentarCarga();

            _mando = new MandoJ2(_config);
            _armas = new ArmasSync();
            _camara = new CamaraSplit(_config);
            _jugador2 = new Jugador2(_config, _armas, _camara);
            _menu = new MenuUI(_config, _mando, _jugador2, _camara, MostrarAviso);

            Tick += AlActualizar;
            KeyDown += AlPulsar;
            Aborted += AlAbortar;
        }

        private void AlPulsar(object sender, KeyEventArgs e)
        {
            if (e.KeyCode == _config.TeclaToggleJ2)
            {
                if (_jugador2.Existe)
                {
                    _jugador2.Quitar();
                    MostrarAviso("Jugador 2 quitado");
                }
                else
                {
                    string mensaje;
                    if (_jugador2.Crear(out mensaje))
                        MostrarAviso(string.IsNullOrEmpty(mensaje) ? "Jugador 2 creado" : mensaje);
                    else
                        MostrarAviso(string.IsNullOrEmpty(mensaje) ? "No se pudo crear el jugador 2" : mensaje);
                }
                return;
            }

            if (e.KeyCode == _config.TeclaToggleDivision)
            {
                string mensaje;
                _camara.CambiarModo(_jugador2.Ped, out mensaje);
                MostrarAviso(mensaje);
                return;
            }

            if (e.KeyCode == _config.TeclaSincronia)
            {
                _config.Sincronia = (_config.Sincronia + 1) % 8;
                MostrarAviso("Sincronia: " + _config.Sincronia);
                return;
            }

            if (e.KeyCode == _config.TeclaCuadrosPorCamara)
            {
                int actual = _config.CuadrosPorCamara;
                _config.CuadrosPorCamara = actual >= 4 ? 1 : actual + 1;
                MostrarAviso("Cuadros por camara: " + _config.CuadrosPorCamara);
                return;
            }

            if (e.KeyCode == _config.TeclaProporcion)
            {
                _config.MantenerProporciones = !_config.MantenerProporciones;
                MostrarAviso(_config.MantenerProporciones ? "Mantener proporciones: si" : "Mantener proporciones: no");
                return;
            }

            if (e.KeyCode == _config.TeclaMenu)
            {
                _menu.ToggleMenu();
                return;
            }
        }

        private void AlActualizar(object sender, EventArgs e)
        {
            _menu.Actualizar();

            _mando.Actualizar(Game.GameTime);
            if (_mando.RecienConectado)
                MostrarAviso("Mando J2 conectado (indice " + _mando.IndiceActivo + ")");
            if (_mando.RecienDesconectado)
                MostrarAviso("Mando J2 desconectado");

            if (_jugador2.Existe)
            {
                _jugador2.Actualizar(_mando, Game.GameTime);
                Ped ped = _jugador2.Ped;
                if (ped != null && ped.Exists())
                    _menu.DibujarHud(_jugador2, _mando, _camara, _armas, Game.GameTime);
            }
        }

        private void AlAbortar(object sender, EventArgs e)
        {
            try { if (_menu != null) _menu.Dispose(); }
            catch (Exception) { }
            try { if (_jugador2 != null) _jugador2.Dispose(); }
            catch (Exception) { }
            try { if (_camara != null) _camara.Dispose(); }
            catch (Exception) { }
            try { if (_mando != null) _mando.Dispose(); }
            catch (Exception) { }
            try { NativeBridge.Shutdown(); }
            catch (Exception) { }
        }

        private void MostrarAviso(string texto)
        {
            if (_config == null || !_config.MostrarAvisos || string.IsNullOrEmpty(texto))
                return;
            GTA.UI.Screen.ShowSubtitle(texto, 2500);
        }
    }
}

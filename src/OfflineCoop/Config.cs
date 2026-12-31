using System;
using System.Globalization;
using System.IO;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows.Forms;
using GTA;

namespace OfflineCoop
{
    public sealed class OfflineCoopConfig
    {
        private const string SeccionGeneral = "General";
        private const string SeccionTeclas = "Teclas";
        private const string SeccionPantallaDividida = "PantallaDividida";
        private const string SeccionMando = "Mando";
        private const string SeccionInterfaz = "Interfaz";
        private const string SeccionDebug = "Debug";

        [DllImport("kernel32.dll", EntryPoint = "GetPrivateProfileStringW", CharSet = CharSet.Unicode, ExactSpelling = true, SetLastError = true)]
        private static extern uint GetPrivateProfileStringW(
            string lpAppName,
            string lpKeyName,
            string lpDefault,
            StringBuilder lpReturnedString,
            uint nSize,
            string lpFileName);

        [DllImport("kernel32.dll", EntryPoint = "WritePrivateProfileStringW", CharSet = CharSet.Unicode, ExactSpelling = true, SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool WritePrivateProfileStringW(
            string lpAppName,
            string lpKeyName,
            string lpString,
            string lpFileName);

        public static string RutaIni { get; } = ResolverRutaIni();

        public bool Activo { get; set; } = true;
        public string ModeloJ2 { get; set; } = "Franklin";
        public bool MostrarAvisos { get; set; } = true;
        public Keys TeclaToggleJ2 { get; set; } = Keys.F5;
        public Keys TeclaToggleDivision { get; set; } = Keys.F6;
        public Keys TeclaSincronia { get; set; } = Keys.F7;
        public Keys TeclaCuadrosPorCamara { get; set; } = Keys.F8;
        public Keys TeclaProporcion { get; set; } = Keys.F9;
        public Keys TeclaMenu { get; set; } = Keys.F10;

        private int _modoInicial = 0;
        private int _sincronia = 1;
        private int _cuadrosPorCamara = 2;
        private int _indiceMandoJ2 = 1;
        private float _zonaMuerta = 0.25f;

        public int ModoInicial
        {
            get { return _modoInicial; }
            set { _modoInicial = Limitar(value, 0, 2); }
        }

        public int Sincronia
        {
            get { return _sincronia; }
            set { _sincronia = Limitar(value, 0, 7); }
        }

        public int CuadrosPorCamara
        {
            get { return _cuadrosPorCamara; }
            set { _cuadrosPorCamara = Limitar(value, 1, 4); }
        }

        public bool MantenerProporciones { get; set; } = true;

        public int IndiceMandoJ2
        {
            get { return _indiceMandoJ2; }
            set { _indiceMandoJ2 = Limitar(value, -1, 3); }
        }

        public float ZonaMuerta
        {
            get { return _zonaMuerta; }
            set
            {
                if (float.IsNaN(value) || float.IsInfinity(value))
                    value = 0.25f;
                if (value < 0.05f) value = 0.05f;
                if (value > 0.95f) value = 0.95f;
                _zonaMuerta = value;
            }
        }

        public bool BloquearMandoEnJuego { get; set; } = true;
        public bool MostrarMira { get; set; } = true;
        public bool MostrarSelectorArmas { get; set; } = true;
        public bool LogActivo { get; set; } = true;

        private static string ResolverRutaIni()
        {
            try
            {
                string ubicacion = Assembly.GetExecutingAssembly().Location;
                if (!string.IsNullOrEmpty(ubicacion))
                {
                    string carpeta = Path.GetDirectoryName(ubicacion);
                    if (!string.IsNullOrEmpty(carpeta))
                        return Path.Combine(carpeta, "OfflineCoop.ini");
                }
            }
            catch (Exception)
            {
            }
            return Path.Combine("scripts", "OfflineCoop.ini");
        }

        public static OfflineCoopConfig Cargar()
        {
            OfflineCoopConfig config = new OfflineCoopConfig();
            try
            {
                string ini = RutaIni;
                if (!File.Exists(ini))
                    return config;

                config.Activo = LeerEntero(ini, SeccionGeneral, "Activo", config.Activo ? 1 : 0) != 0;
                config.ModeloJ2 = LeerTexto(ini, SeccionGeneral, "ModeloJ2", config.ModeloJ2);
                config.MostrarAvisos = LeerEntero(ini, SeccionGeneral, "MostrarAvisos", config.MostrarAvisos ? 1 : 0) != 0;

                config.TeclaToggleJ2 = LeerTecla(ini, SeccionTeclas, "ToggleJ2", config.TeclaToggleJ2);
                config.TeclaToggleDivision = LeerTecla(ini, SeccionTeclas, "ToggleDivision", config.TeclaToggleDivision);
                config.TeclaSincronia = LeerTecla(ini, SeccionTeclas, "Sincronia", config.TeclaSincronia);
                config.TeclaCuadrosPorCamara = LeerTecla(ini, SeccionTeclas, "CuadrosPorCamara", config.TeclaCuadrosPorCamara);
                config.TeclaProporcion = LeerTecla(ini, SeccionTeclas, "Proporcion", config.TeclaProporcion);
                config.TeclaMenu = LeerTecla(ini, SeccionTeclas, "Menu", config.TeclaMenu);

                config.ModoInicial = LeerEntero(ini, SeccionPantallaDividida, "Modo", config.ModoInicial);
                config.Sincronia = LeerEntero(ini, SeccionPantallaDividida, "Sincronia", config.Sincronia);
                config.CuadrosPorCamara = LeerEntero(ini, SeccionPantallaDividida, "CuadrosPorCamara", config.CuadrosPorCamara);
                config.MantenerProporciones = LeerEntero(ini, SeccionPantallaDividida, "MantenerProporciones", config.MantenerProporciones ? 1 : 0) != 0;

                config.IndiceMandoJ2 = LeerEntero(ini, SeccionMando, "IndiceMandoJ2", config.IndiceMandoJ2);
                config.ZonaMuerta = LeerFlotante(ini, SeccionMando, "ZonaMuerta", config.ZonaMuerta);
                config.BloquearMandoEnJuego = LeerEntero(ini, SeccionMando, "BloquearMandoEnJuego", config.BloquearMandoEnJuego ? 1 : 0) != 0;

                config.MostrarMira = LeerEntero(ini, SeccionInterfaz, "MostrarMira", config.MostrarMira ? 1 : 0) != 0;
                config.MostrarSelectorArmas = LeerEntero(ini, SeccionInterfaz, "MostrarSelectorArmas", config.MostrarSelectorArmas ? 1 : 0) != 0;

                config.LogActivo = LeerEntero(ini, SeccionDebug, "LogActivo", config.LogActivo ? 1 : 0) != 0;
            }
            catch (Exception)
            {
            }
            return config;
        }

        public void Guardar()
        {
            try
            {
                string ini = RutaIni;

                EscribirTexto(ini, SeccionGeneral, "Activo", Activo ? "1" : "0");
                EscribirTexto(ini, SeccionGeneral, "ModeloJ2", string.IsNullOrEmpty(ModeloJ2) ? "Franklin" : ModeloJ2);
                EscribirTexto(ini, SeccionGeneral, "MostrarAvisos", MostrarAvisos ? "1" : "0");

                EscribirTexto(ini, SeccionTeclas, "ToggleJ2", TeclaToggleJ2.ToString());
                EscribirTexto(ini, SeccionTeclas, "ToggleDivision", TeclaToggleDivision.ToString());
                EscribirTexto(ini, SeccionTeclas, "Sincronia", TeclaSincronia.ToString());
                EscribirTexto(ini, SeccionTeclas, "CuadrosPorCamara", TeclaCuadrosPorCamara.ToString());
                EscribirTexto(ini, SeccionTeclas, "Proporcion", TeclaProporcion.ToString());
                EscribirTexto(ini, SeccionTeclas, "Menu", TeclaMenu.ToString());

                EscribirTexto(ini, SeccionPantallaDividida, "Modo", ModoInicial.ToString(CultureInfo.InvariantCulture));
                EscribirTexto(ini, SeccionPantallaDividida, "Sincronia", Sincronia.ToString(CultureInfo.InvariantCulture));
                EscribirTexto(ini, SeccionPantallaDividida, "CuadrosPorCamara", CuadrosPorCamara.ToString(CultureInfo.InvariantCulture));
                EscribirTexto(ini, SeccionPantallaDividida, "MantenerProporciones", MantenerProporciones ? "1" : "0");

                EscribirTexto(ini, SeccionMando, "IndiceMandoJ2", IndiceMandoJ2.ToString(CultureInfo.InvariantCulture));
                EscribirTexto(ini, SeccionMando, "ZonaMuerta", ZonaMuerta.ToString(CultureInfo.InvariantCulture));
                EscribirTexto(ini, SeccionMando, "BloquearMandoEnJuego", BloquearMandoEnJuego ? "1" : "0");

                EscribirTexto(ini, SeccionInterfaz, "MostrarMira", MostrarMira ? "1" : "0");
                EscribirTexto(ini, SeccionInterfaz, "MostrarSelectorArmas", MostrarSelectorArmas ? "1" : "0");

                EscribirTexto(ini, SeccionDebug, "LogActivo", LogActivo ? "1" : "0");
            }
            catch (Exception)
            {
            }
        }

        public PedHash ResolverModeloJ2()
        {
            string texto = (ModeloJ2 ?? string.Empty).Trim();
            if (texto.Length == 0)
                return PedHash.Franklin;

            if (string.Equals(texto, "Franklin", StringComparison.OrdinalIgnoreCase))
                return PedHash.Franklin;
            if (string.Equals(texto, "Michael", StringComparison.OrdinalIgnoreCase))
                return PedHash.Michael;
            if (string.Equals(texto, "Trevor", StringComparison.OrdinalIgnoreCase))
                return PedHash.Trevor;

            uint hash;
            if (texto.StartsWith("0x", StringComparison.OrdinalIgnoreCase))
            {
                if (uint.TryParse(texto.Substring(2), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out hash))
                    return (PedHash)hash;
                return PedHash.Franklin;
            }

            if (uint.TryParse(texto, NumberStyles.Integer, CultureInfo.InvariantCulture, out hash))
                return (PedHash)hash;

            return PedHash.Franklin;
        }

        private static int Limitar(int valor, int minimo, int maximo)
        {
            if (valor < minimo) return minimo;
            if (valor > maximo) return maximo;
            return valor;
        }

        private static string LeerTexto(string ini, string seccion, string clave, string porDefecto)
        {
            try
            {
                StringBuilder buffer = new StringBuilder(1024);
                GetPrivateProfileStringW(seccion, clave, porDefecto ?? string.Empty, buffer, (uint)buffer.Capacity, ini);
                string valor = buffer.ToString().Trim();
                return valor.Length == 0 ? porDefecto : valor;
            }
            catch (Exception)
            {
                return porDefecto;
            }
        }

        private static int LeerEntero(string ini, string seccion, string clave, int porDefecto)
        {
            string texto = LeerTexto(ini, seccion, clave, porDefecto.ToString(CultureInfo.InvariantCulture));
            int valor;
            if (int.TryParse(texto, NumberStyles.Integer, CultureInfo.InvariantCulture, out valor))
                return valor;
            return porDefecto;
        }

        private static float LeerFlotante(string ini, string seccion, string clave, float porDefecto)
        {
            string texto = LeerTexto(ini, seccion, clave, porDefecto.ToString(CultureInfo.InvariantCulture));
            float valor;
            if (float.TryParse(texto, NumberStyles.Float, CultureInfo.InvariantCulture, out valor))
                return valor;
            return porDefecto;
        }

        private static Keys LeerTecla(string ini, string seccion, string clave, Keys porDefecto)
        {
            string texto = LeerTexto(ini, seccion, clave, porDefecto.ToString());
            Keys tecla;
            if (Enum.TryParse<Keys>(texto, true, out tecla))
                return tecla;
            return porDefecto;
        }

        private static void EscribirTexto(string ini, string seccion, string clave, string valor)
        {
            try
            {
                WritePrivateProfileStringW(seccion, clave, valor ?? string.Empty, ini);
            }
            catch (Exception)
            {
            }
        }
    }
}

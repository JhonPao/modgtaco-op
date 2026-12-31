using System;
using System.Collections.Generic;
using GTA;

namespace OfflineCoop
{
    public sealed class ArmasSync
    {
        private const uint HashDesarmado = 0xA2719263;
        private const int IntervaloInventarioMs = 500;
        private const int IntervaloMunicionMs = 100;

        private readonly List<uint> _armas = new List<uint>();
        private readonly List<string> _nombres = new List<string>();
        private readonly Dictionary<uint, int> _municionJ1 = new Dictionary<uint, int>();
        private readonly Dictionary<uint, int> _municionJ2 = new Dictionary<uint, int>();
        private int _indiceActual;
        private int _ultimoInventarioMs = int.MinValue;
        private int _ultimaMunicionMs = int.MinValue;
        private int _selectorVisibleHastaMs;

        public int IndiceActual
        {
            get { return _indiceActual; }
        }

        public int TotalArmas
        {
            get { return Math.Max(1, _armas.Count); }
        }

        public uint ArmaActualHash
        {
            get { return _armas.Count == 0 ? HashDesarmado : _armas[NormalizarIndice(_indiceActual)]; }
        }

        public int SelectorVisibleHastaMs
        {
            get { return _selectorVisibleHastaMs; }
        }

        public ArmasSync()
        {
            AgregarAlSelector(HashDesarmado);
        }

        public string ObtenerNombre(int indice)
        {
            if (_nombres.Count == 0)
                return "Desarmado";
            return _nombres[NormalizarIndice(indice)];
        }

        public void SincronizarInicial(Ped j1, Ped j2)
        {
            _armas.Clear();
            _nombres.Clear();
            _municionJ1.Clear();
            _municionJ2.Clear();
            AgregarAlSelector(HashDesarmado);
            _indiceActual = 0;

            if (j1 == null || !j1.Exists() || j2 == null || !j2.Exists())
                return;

            foreach (WeaponHash hash in j1.Weapons.GetAllWeaponHashes())
            {
                uint valor = (uint)hash;
                AgregarAlSelector(valor);
                if (valor == HashDesarmado)
                    continue;

                int municion = Municion(j1, valor);
                if (ArmaTieneMunicion(j1, valor))
                {
                    if (!j2.Weapons.HasWeapon((WeaponHash)valor))
                        j2.Weapons.Give((WeaponHash)valor, municion, false, false);
                    else
                        j2.Weapons[(WeaponHash)valor].Ammo = municion;
                }
            }

            if (j1.Weapons.HasWeapon((WeaponHash)HashDesarmado))
                AgregarAlSelector(HashDesarmado);

            foreach (uint hash in _armas)
            {
                _municionJ1[hash] = Municion(j1, hash);
                _municionJ2[hash] = Municion(j2, hash);
            }

            Equipar(j1, j2, ArmaActualHash);
            _ultimoInventarioMs = int.MinValue;
            _ultimaMunicionMs = int.MinValue;
        }

        public void SincronizarBidireccional(Ped j1, Ped j2, int gameTimeMs)
        {
            if (j1 == null || !j1.Exists() || j1.IsDead ||
                j2 == null || !j2.Exists() || j2.IsDead)
                return;

            if (PasoIntervalo(ref _ultimoInventarioMs, gameTimeMs, IntervaloInventarioMs))
                SincronizarInventarios(j1, j2);

            if (PasoIntervalo(ref _ultimaMunicionMs, gameTimeMs, IntervaloMunicionMs))
                SincronizarMunicionActual(j1, j2);
        }

        public void CambiarArma(Ped j1, Ped j2, int paso, int gameTimeMs)
        {
            if (_armas.Count == 0)
                AgregarAlSelector(HashDesarmado);

            SincronizarMunicionActual(j1, j2);
            _indiceActual = NormalizarIndice(_indiceActual + (paso < 0 ? -1 : 1));
            Equipar(j1, j2, ArmaActualHash);
            _selectorVisibleHastaMs = gameTimeMs + 2500;
        }

        public void EquiparDesarmado(Ped j1, Ped j2)
        {
            _indiceActual = 0;
            Equipar(j1, j2, HashDesarmado);
        }

        public void Limpiar()
        {
            _armas.Clear();
            _nombres.Clear();
            _municionJ1.Clear();
            _municionJ2.Clear();
            AgregarAlSelector(HashDesarmado);
            _indiceActual = 0;
            _selectorVisibleHastaMs = 0;
            _ultimoInventarioMs = int.MinValue;
            _ultimaMunicionMs = int.MinValue;
        }

        private void SincronizarInventarios(Ped j1, Ped j2)
        {
            HashSet<uint> presentes = new HashSet<uint>();
            presentes.Add(HashDesarmado);
            foreach (WeaponHash hash in j1.Weapons.GetAllWeaponHashes())
                presentes.Add((uint)hash);
            foreach (WeaponHash hash in j2.Weapons.GetAllWeaponHashes())
                presentes.Add((uint)hash);

            for (int i = _armas.Count - 1; i >= 0; i--)
            {
                uint hash = _armas[i];
                if (hash != HashDesarmado && !presentes.Contains(hash))
                {
                    if (NormalizarIndice(_indiceActual) == i)
                        _indiceActual = 0;
                    _armas.RemoveAt(i);
                    _nombres.RemoveAt(i);
                    _municionJ1.Remove(hash);
                    _municionJ2.Remove(hash);
                }
            }

            List<uint> recienObtenidasPorJ1 = LeerNuevasArmas(j1);
            List<uint> recienObtenidasPorJ2 = LeerNuevasArmas(j2);

            foreach (uint hash in recienObtenidasPorJ1)
                CompartirArma(hash, j1, j2);
            foreach (uint hash in recienObtenidasPorJ2)
                CompartirArma(hash, j2, j1);
        }

        private List<uint> LeerNuevasArmas(Ped ped)
        {
            List<uint> nuevas = new List<uint>();
            foreach (WeaponHash weaponHash in ped.Weapons.GetAllWeaponHashes())
            {
                uint hash = (uint)weaponHash;
                if (hash == HashDesarmado || _armas.Contains(hash))
                    continue;
                AgregarAlSelector(hash);
                nuevas.Add(hash);
            }
            return nuevas;
        }

        private void CompartirArma(uint hash, Ped origen, Ped destino)
        {
            if (hash == HashDesarmado || !origen.Weapons.HasWeapon((WeaponHash)hash))
                return;
            if (_municionJ1.ContainsKey(hash) && _municionJ2.ContainsKey(hash))
                return;

            int municion = Municion(origen, hash);
            if (ArmaTieneMunicion(origen, hash) && !destino.Weapons.HasWeapon((WeaponHash)hash))
                destino.Weapons.Give((WeaponHash)hash, municion, false, false);
            InicializarSnapshot(hash, origen, destino, municion);
        }

        private void SincronizarMunicionActual(Ped j1, Ped j2)
        {
            if (j1 == null || !j1.Exists() || j2 == null || !j2.Exists())
                return;

            HashSet<uint> actuales = new HashSet<uint>();
            AgregarArmaActual(actuales, j1);
            AgregarArmaActual(actuales, j2);
            foreach (uint hash in actuales)
                SincronizarMunicion(hash, j1, j2);
        }

        private static void AgregarArmaActual(HashSet<uint> actuales, Ped ped)
        {
            Weapon arma = ped.Weapons.Current;
            if (arma != null)
                actuales.Add((uint)arma.Hash);
        }

        private void SincronizarMunicion(uint hash, Ped j1, Ped j2)
        {
            if (hash == HashDesarmado || !_armas.Contains(hash) ||
                !j1.Weapons.HasWeapon((WeaponHash)hash) ||
                !j2.Weapons.HasWeapon((WeaponHash)hash))
                return;
            if (!ArmaTieneMunicion(j1, hash) || !ArmaTieneMunicion(j2, hash))
                return;

            int anterior1;
            int anterior2;
            if (!_municionJ1.TryGetValue(hash, out anterior1) ||
                !_municionJ2.TryGetValue(hash, out anterior2))
                return;

            int actual1 = Municion(j1, hash);
            int actual2 = Municion(j2, hash);
            int delta1 = actual1 - anterior1;
            int delta2 = actual2 - anterior2;
            if (delta1 == 0 && delta2 == 0 && anterior1 == anterior2)
                return;

            int compartida = Math.Max(0, anterior1 + delta1 + delta2);
            if (actual1 != compartida)
                j1.Weapons[(WeaponHash)hash].Ammo = compartida;
            if (actual2 != compartida)
                j2.Weapons[(WeaponHash)hash].Ammo = compartida;
            _municionJ1[hash] = compartida;
            _municionJ2[hash] = compartida;
        }

        private void InicializarSnapshot(uint hash, Ped j1, Ped j2, int municion)
        {
            int ammo1 = Municion(j1, hash);
            int ammo2 = Municion(j2, hash);
            if (ArmaTieneMunicion(j1, hash) && j1.Weapons.HasWeapon((WeaponHash)hash) && ammo1 != municion)
                j1.Weapons[(WeaponHash)hash].Ammo = municion;
            if (ArmaTieneMunicion(j2, hash) && j2.Weapons.HasWeapon((WeaponHash)hash) && ammo2 != municion)
                j2.Weapons[(WeaponHash)hash].Ammo = municion;
            _municionJ1[hash] = municion;
            _municionJ2[hash] = municion;
        }

        private void Equipar(Ped j1, Ped j2, uint hash)
        {
            if (j1 == null || !j1.Exists() || j2 == null || !j2.Exists())
                return;

            WeaponHash weaponHash = (WeaponHash)hash;
            if (hash != HashDesarmado)
            {
                if (ArmaTieneMunicion(j1, hash) || ArmaTieneMunicion(j2, hash))
                {
                    if (!j1.Weapons.HasWeapon(weaponHash))
                        j1.Weapons.Give(weaponHash, Municion(j2, hash), false, false);
                    if (!j2.Weapons.HasWeapon(weaponHash))
                        j2.Weapons.Give(weaponHash, Municion(j1, hash), false, false);
                }
                SincronizarMunicion(hash, j1, j2);
            }

            j1.Weapons.Select(weaponHash, true);
            j2.Weapons.Select(weaponHash, true);
        }

        private static int Municion(Ped ped, uint hash)
        {
            if (ped == null || !ped.Exists() || !ped.Weapons.HasWeapon((WeaponHash)hash))
                return 0;
            if (!ArmaTieneMunicion(ped, hash))
                return 0;
            return Math.Max(0, ped.Weapons[(WeaponHash)hash].Ammo);
        }

        private static bool ArmaTieneMunicion(Ped ped, uint hash)
        {
            if (hash == HashDesarmado || ped == null || !ped.Exists() ||
                !ped.Weapons.HasWeapon((WeaponHash)hash))
                return false;

            Weapon arma = ped.Weapons[(WeaponHash)hash];
            return arma != null && arma.MaxAmmo > 0;
        }

        private void AgregarAlSelector(uint hash)
        {
            if (_armas.Contains(hash))
                return;
            _armas.Add(hash);
            _nombres.Add(NombreArma(hash));
        }

        private int NormalizarIndice(int indice)
        {
            int cantidad = Math.Max(1, _armas.Count);
            int normalizado = indice % cantidad;
            return normalizado < 0 ? normalizado + cantidad : normalizado;
        }

        private static string NombreArma(uint hash)
        {
            if (hash == HashDesarmado)
                return "Desarmado";

            string nombre = Enum.GetName(typeof(WeaponHash), (WeaponHash)hash);
            return string.IsNullOrEmpty(nombre) ? "0x" + hash.ToString("X8") : nombre;
        }

        private static bool PasoIntervalo(ref int ultimo, int ahora, int intervalo)
        {
            if (ultimo == int.MinValue || ahora < ultimo || ahora - ultimo >= intervalo)
            {
                ultimo = ahora;
                return true;
            }
            return false;
        }
    }
}

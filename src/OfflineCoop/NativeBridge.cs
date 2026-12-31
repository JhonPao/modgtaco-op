using System;
using System.Runtime.InteropServices;

namespace OfflineCoop
{
    public static class NativeBridge
    {
        private const uint ErrorDeviceNotConnected = 1167u;

        [StructLayout(LayoutKind.Sequential)]
        public struct XInputGamepad
        {
            public ushort Buttons;
            public byte LeftTrigger, RightTrigger;
            public short LX, LY, RX, RY;
        }

        [StructLayout(LayoutKind.Sequential)]
        public struct XInputState
        {
            public uint PacketNumber;
            public XInputGamepad Gamepad;
        }

        private static bool _modDisponible;
        private static bool _bloqueoDisponible;

        [DllImport("OfflineCoopMod.asi", EntryPoint = "GetApiVersion", CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
        private static extern int NativeModGetApiVersion();

        [DllImport("OfflineCoopMod.asi", EntryPoint = "Ready", CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
        private static extern int NativeModReady();

        [DllImport("OfflineCoopMod.asi", EntryPoint = "SetFrame2", CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
        private static extern void NativeModSetFrame2(int vista, int modo, int retraso, int capturar, int barras);

        [DllImport("OfflineCoopMod.asi", EntryPoint = "Shutdown", CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
        private static extern void NativeModShutdown();

        [DllImport("xinputblock.asi", EntryPoint = "OfflineCoop_GetApiVersion", CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
        private static extern uint NativeBlockGetApiVersion();

        [DllImport("xinputblock.asi", EntryPoint = "OfflineCoop_GetRawXInputState", CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
        private static extern uint NativeBlockGetRawXInputState(uint userIndex, out XInputState state);

        [DllImport("xinputblock.asi", EntryPoint = "OfflineCoop_SetBlockedMask", CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
        private static extern uint NativeBlockSetBlockedMask(uint mask);

        [DllImport("xinputblock.asi", EntryPoint = "OfflineCoop_GetBlockedMask", CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
        private static extern uint NativeBlockGetBlockedMask();

        [DllImport("xinputblock.asi", EntryPoint = "OfflineCoop_SetEnabled", CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
        private static extern int NativeBlockSetEnabled(int enabled);

        [DllImport("xinput1_4.dll", EntryPoint = "XInputGetState", CallingConvention = CallingConvention.Winapi, ExactSpelling = true)]
        private static extern uint NativeXInputGetState(uint userIndex, out XInputState state);

        static NativeBridge()
        {
            ReintentarCarga();
        }

        public static bool ModDisponible
        {
            get { return _modDisponible; }
        }

        public static bool BloqueoDisponible
        {
            get { return _bloqueoDisponible; }
        }

        public static int GetApiVersion()
        {
            if (!_modDisponible)
                return 0;
            try
            {
                return NativeModGetApiVersion();
            }
            catch (DllNotFoundException)
            {
                _modDisponible = false;
                return 0;
            }
            catch (EntryPointNotFoundException)
            {
                _modDisponible = false;
                return 0;
            }
            catch (BadImageFormatException)
            {
                _modDisponible = false;
                return 0;
            }
        }

        public static int Ready()
        {
            if (!_modDisponible)
                return 0;
            try
            {
                return NativeModReady();
            }
            catch (DllNotFoundException)
            {
                _modDisponible = false;
                return 0;
            }
            catch (EntryPointNotFoundException)
            {
                _modDisponible = false;
                return 0;
            }
            catch (BadImageFormatException)
            {
                _modDisponible = false;
                return 0;
            }
        }

        public static void SetFrame2(int vista, int modo, int retraso, int capturar, int barras)
        {
            if (!_modDisponible)
                return;
            try
            {
                NativeModSetFrame2(vista, modo, retraso, capturar, barras);
            }
            catch (DllNotFoundException)
            {
                _modDisponible = false;
            }
            catch (EntryPointNotFoundException)
            {
                _modDisponible = false;
            }
            catch (BadImageFormatException)
            {
                _modDisponible = false;
            }
        }

        public static void Shutdown()
        {
            if (!_modDisponible)
                return;
            try
            {
                NativeModShutdown();
            }
            catch (DllNotFoundException)
            {
                _modDisponible = false;
            }
            catch (EntryPointNotFoundException)
            {
                _modDisponible = false;
            }
            catch (BadImageFormatException)
            {
                _modDisponible = false;
            }
        }

        public static int GetBlockApiVersion()
        {
            if (!_bloqueoDisponible)
                return 0;
            try
            {
                return (int)NativeBlockGetApiVersion();
            }
            catch (DllNotFoundException)
            {
                _bloqueoDisponible = false;
                return 0;
            }
            catch (EntryPointNotFoundException)
            {
                _bloqueoDisponible = false;
                return 0;
            }
            catch (BadImageFormatException)
            {
                _bloqueoDisponible = false;
                return 0;
            }
        }

        public static uint GetRawXInputState(uint userIndex, out XInputState state)
        {
            state = default(XInputState);
            if (!_bloqueoDisponible)
                return ErrorDeviceNotConnected;
            try
            {
                return NativeBlockGetRawXInputState(userIndex, out state);
            }
            catch (DllNotFoundException)
            {
                _bloqueoDisponible = false;
                state = default(XInputState);
                return ErrorDeviceNotConnected;
            }
            catch (EntryPointNotFoundException)
            {
                _bloqueoDisponible = false;
                state = default(XInputState);
                return ErrorDeviceNotConnected;
            }
            catch (BadImageFormatException)
            {
                _bloqueoDisponible = false;
                state = default(XInputState);
                return ErrorDeviceNotConnected;
            }
        }

        public static uint SetBlockedMask(uint mask)
        {
            uint efectiva = mask & 0x0Fu;
            if (!_bloqueoDisponible)
                return 0u;
            try
            {
                return NativeBlockSetBlockedMask(efectiva);
            }
            catch (DllNotFoundException)
            {
                _bloqueoDisponible = false;
                return 0u;
            }
            catch (EntryPointNotFoundException)
            {
                _bloqueoDisponible = false;
                return 0u;
            }
            catch (BadImageFormatException)
            {
                _bloqueoDisponible = false;
                return 0u;
            }
        }

        public static uint GetBlockedMask()
        {
            if (!_bloqueoDisponible)
                return 0u;
            try
            {
                return NativeBlockGetBlockedMask();
            }
            catch (DllNotFoundException)
            {
                _bloqueoDisponible = false;
                return 0u;
            }
            catch (EntryPointNotFoundException)
            {
                _bloqueoDisponible = false;
                return 0u;
            }
            catch (BadImageFormatException)
            {
                _bloqueoDisponible = false;
                return 0u;
            }
        }

        public static int SetBlockEnabled(int enabled)
        {
            if (!_bloqueoDisponible)
                return 0;
            try
            {
                return NativeBlockSetEnabled(enabled);
            }
            catch (DllNotFoundException)
            {
                _bloqueoDisponible = false;
                return 0;
            }
            catch (EntryPointNotFoundException)
            {
                _bloqueoDisponible = false;
                return 0;
            }
            catch (BadImageFormatException)
            {
                _bloqueoDisponible = false;
                return 0;
            }
        }

        public static uint GetXInputStateFallback(uint userIndex, out XInputState state)
        {
            state = default(XInputState);
            try
            {
                return NativeXInputGetState(userIndex, out state);
            }
            catch (DllNotFoundException)
            {
                state = default(XInputState);
                return ErrorDeviceNotConnected;
            }
            catch (EntryPointNotFoundException)
            {
                state = default(XInputState);
                return ErrorDeviceNotConnected;
            }
            catch (BadImageFormatException)
            {
                state = default(XInputState);
                return ErrorDeviceNotConnected;
            }
        }

        public static uint LeerEstadoMando(uint userIndex, out XInputState state, out bool viaBypass)
        {
            state = default(XInputState);
            viaBypass = false;

            if (_bloqueoDisponible)
            {
                uint resultado = GetRawXInputState(userIndex, out state);
                if (_bloqueoDisponible)
                {
                    viaBypass = true;
                    return resultado;
                }
                state = default(XInputState);
            }

            return GetXInputStateFallback(userIndex, out state);
        }

        public static void ReintentarCarga()
        {
            _modDisponible = ProbarMod();
            _bloqueoDisponible = ProbarBloqueo();
        }

        private static bool ProbarMod()
        {
            try
            {
                NativeModGetApiVersion();
                return true;
            }
            catch (DllNotFoundException)
            {
                return false;
            }
            catch (EntryPointNotFoundException)
            {
                return false;
            }
            catch (BadImageFormatException)
            {
                return false;
            }
        }

        private static bool ProbarBloqueo()
        {
            try
            {
                NativeBlockGetApiVersion();
                return true;
            }
            catch (DllNotFoundException)
            {
                return false;
            }
            catch (EntryPointNotFoundException)
            {
                return false;
            }
            catch (BadImageFormatException)
            {
                return false;
            }
        }
    }
}

using System;
using System.Runtime.InteropServices;

namespace BatteryBar
{
    internal static class SystemAudioVolume
    {
        private static readonly Guid EventContext = new Guid("6F4B58D2-4A92-4D5A-9A0E-7C2F5D4E1001");

        [ComImport, Guid("BCDE0395-E52F-467C-8E3D-C4579291692E")]
        private class MMDeviceEnumerator { }

        [Guid("A95664D2-9614-4F35-A746-DE8DB63617E6"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        private interface IMMDeviceEnumerator
        {
            int NotImpl1();
            [PreserveSig] int GetDefaultAudioEndpoint(int dataFlow, int role, out IMMDevice ppDevice);
        }

        [Guid("D666063F-1587-4E43-81F1-B948E807363F"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        private interface IMMDevice
        {
            [PreserveSig] int Activate(ref Guid iid, int dwClsCtx, IntPtr pActivationParams, [MarshalAs(UnmanagedType.IUnknown)] out object ppInterface);
            [PreserveSig] int OpenPropertyStore(int stgmAccess, out IPropertyStore ppProperties);
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct PROPERTYKEY
        {
            internal Guid fmtid;
            internal uint pid;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct PROPVARIANT
        {
            internal ushort vt;
            internal ushort r1, r2, r3;
            internal IntPtr data1;
            internal IntPtr data2;
        }

        [Guid("886d8eeb-8cf2-4446-8d02-cdba1dbdcf99"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        private interface IPropertyStore
        {
            [PreserveSig] int GetCount(out uint c);
            [PreserveSig] int GetAt(uint i, out PROPERTYKEY k);
            [PreserveSig] int GetValue(ref PROPERTYKEY key, out PROPVARIANT pv);
        }

        [DllImport("ole32.dll")]
        private static extern int PropVariantClear(ref PROPVARIANT pvar);

        [Guid("5CDF2C82-841E-4546-9722-0CF74078229A"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        private interface IAudioEndpointVolume
        {
            int NotImpl1(); int NotImpl2(); int NotImpl3(); int NotImpl4();
            [PreserveSig] int SetMasterVolumeLevelScalar(float fLevel, ref Guid pguidEventContext);
            int NotImpl5();
            [PreserveSig] int GetMasterVolumeLevelScalar(out float pfLevel);
            int NotImpl6(); int NotImpl7(); int NotImpl8(); int NotImpl9(); int NotImpl10();
            [PreserveSig] int SetMute([MarshalAs(UnmanagedType.Bool)] bool bMute, ref Guid pguidEventContext);
            [PreserveSig] int GetMute([MarshalAs(UnmanagedType.Bool)] out bool pbMute);
        }

        [Guid("77AA99A0-1BD6-484F-8BC7-2C654C9A9B6F"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        private interface IAudioSessionManager2
        {
            int NotImpl1(); int NotImpl2();
            [PreserveSig] int GetSessionEnumerator(out IAudioSessionEnumerator SessionEnum);
        }

        [Guid("E2F5BB11-0570-40CA-ACDD-3AA01277DEE8"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        private interface IAudioSessionEnumerator
        {
            [PreserveSig] int GetCount(out int SessionCount);
            [PreserveSig] int GetSession(int SessionCount, out IAudioSessionControl2 Session);
        }

        [Guid("bfb7ff88-7239-4fc9-8fa2-07c950be9c6d"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        private interface IAudioSessionControl2
        {
            int GetState(out int pRetVal);
            [PreserveSig] int GetDisplayName([MarshalAs(UnmanagedType.LPWStr)] out string pRetVal);
            int SetDisplayName(); int GetIconPath(); int SetIconPath(); int GetGroupingParam(); int SetGroupingParam();
            int RegisterAudioSessionNotification(); int UnregisterAudioSessionNotification();
            [PreserveSig] int GetSessionIdentifier([MarshalAs(UnmanagedType.LPWStr)] out string pRetVal);
            [PreserveSig] int GetSessionInstanceIdentifier([MarshalAs(UnmanagedType.LPWStr)] out string pRetVal);
            [PreserveSig] int GetProcessId(out uint pRetVal);
        }

        [Guid("87CE5498-68D6-44E5-9215-6DA47EF883D8"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        private interface ISimpleAudioVolume
        {
            [PreserveSig] int SetMasterVolume(float fLevel, ref Guid EventContext);
            [PreserveSig] int GetMasterVolume(out float pfLevel);
            [PreserveSig] int SetMute([MarshalAs(UnmanagedType.Bool)] bool bMute, ref Guid EventContext);
            [PreserveSig] int GetMute([MarshalAs(UnmanagedType.Bool)] out bool pbMute);
        }

        internal static bool IsDefaultOutputHeadset(out string endpointName)
        {
            endpointName = "";
            IMMDevice device = null;
            IPropertyStore store = null;
            PROPVARIANT vName = new PROPVARIANT();
            PROPVARIANT vForm = new PROPVARIANT();
            try
            {
                device = GetDefaultRenderDevice();
                if (device == null) return false;
                if (device.OpenPropertyStore(0, out store) != 0 || store == null) return false;

                var kName = new PROPERTYKEY { fmtid = new Guid("a45c254e-df1c-4efd-8020-67d146a850e0"), pid = 14 };
                var kForm = new PROPERTYKEY { fmtid = new Guid("1da5d803-d492-4edd-8c23-e0c0ffee7f0e"), pid = 0 };
                if (store.GetValue(ref kName, out vName) == 0 && vName.vt == 31 && vName.data1 != IntPtr.Zero)
                    endpointName = Marshal.PtrToStringUni(vName.data1) ?? "";

                uint form = 0;
                if (store.GetValue(ref kForm, out vForm) == 0 && vForm.vt == 19)
                    form = unchecked((uint)vForm.data1.ToInt64());

                if (form == 3 || form == 5) return true; // Headphones or Headset
                string lower = endpointName.ToLowerInvariant();
                return lower.Contains("耳机") || lower.Contains("headphone") || lower.Contains("headset") ||
                    lower.Contains("earphone") || lower.Contains("earbud") || lower.Contains("airpods") ||
                    lower.Contains("buds") || lower.Contains("fitclip");
            }
            catch (Exception) { return false; }
            finally
            {
                try { PropVariantClear(ref vName); } catch (Exception) { }
                try { PropVariantClear(ref vForm); } catch (Exception) { }
                ReleaseCom(store);
                ReleaseCom(device);
            }
        }

        internal static bool TryGetMasterVolume(out int percent, out bool muted)
        {
            percent = 100;
            muted = false;
            IMMDevice device = null;
            IAudioEndpointVolume endpoint = null;
            try
            {
                device = GetDefaultRenderDevice();
                if (device == null) return false;
                Guid iid = typeof(IAudioEndpointVolume).GUID;
                object obj;
                if (device.Activate(ref iid, 23, IntPtr.Zero, out obj) != 0 || obj == null) return false;
                endpoint = (IAudioEndpointVolume)obj;
                float scalar;
                if (endpoint.GetMasterVolumeLevelScalar(out scalar) != 0) return false;
                endpoint.GetMute(out muted);
                percent = ClampPercent((int)Math.Round(scalar * 100f));
                return true;
            }
            catch (Exception) { return false; }
            finally
            {
                ReleaseCom(endpoint);
                ReleaseCom(device);
            }
        }

        internal static bool SetMasterVolume(int percent)
        {
            IMMDevice device = null;
            IAudioEndpointVolume endpoint = null;
            try
            {
                device = GetDefaultRenderDevice();
                if (device == null) return false;
                Guid iid = typeof(IAudioEndpointVolume).GUID;
                object obj;
                if (device.Activate(ref iid, 23, IntPtr.Zero, out obj) != 0 || obj == null) return false;
                endpoint = (IAudioEndpointVolume)obj;
                Guid ctx = EventContext;
                float scalar = ClampPercent(percent) / 100f;
                if (percent > 0) endpoint.SetMute(false, ref ctx);
                return endpoint.SetMasterVolumeLevelScalar(scalar, ref ctx) == 0;
            }
            catch (Exception) { return false; }
            finally
            {
                ReleaseCom(endpoint);
                ReleaseCom(device);
            }
        }

        internal static bool ToggleMasterMute()
        {
            int p;
            bool muted;
            if (!TryGetMasterVolume(out p, out muted)) return false;
            IMMDevice device = null;
            IAudioEndpointVolume endpoint = null;
            try
            {
                device = GetDefaultRenderDevice();
                if (device == null) return false;
                Guid iid = typeof(IAudioEndpointVolume).GUID;
                object obj;
                if (device.Activate(ref iid, 23, IntPtr.Zero, out obj) != 0 || obj == null) return false;
                endpoint = (IAudioEndpointVolume)obj;
                Guid ctx = EventContext;
                return endpoint.SetMute(!muted, ref ctx) == 0;
            }
            catch (Exception) { return false; }
            finally
            {
                ReleaseCom(endpoint);
                ReleaseCom(device);
            }
        }

        internal static bool TryGetPhoneSessionVolume(string deviceName, out int percent, out bool muted)
        {
            int foundPercent = 100;
            bool foundMuted = false;
            bool ok = WithPhoneSession(deviceName, delegate(ISimpleAudioVolume volume)
            {
                float scalar;
                if (volume.GetMasterVolume(out scalar) != 0) return false;
                bool m;
                volume.GetMute(out m);
                foundPercent = ClampPercent((int)Math.Round(scalar * 100f));
                foundMuted = m;
                return true;
            });
            percent = foundPercent;
            muted = foundMuted;
            return ok;
        }

        internal static bool SetPhoneSessionVolume(string deviceName, int percent)
        {
            float scalar = ClampPercent(percent) / 100f;
            return WithPhoneSession(deviceName, delegate(ISimpleAudioVolume volume)
            {
                Guid ctx = EventContext;
                if (percent > 0) volume.SetMute(false, ref ctx);
                return volume.SetMasterVolume(scalar, ref ctx) == 0;
            });
        }

        internal static bool TogglePhoneSessionMute(string deviceName)
        {
            return WithPhoneSession(deviceName, delegate(ISimpleAudioVolume volume)
            {
                bool muted;
                volume.GetMute(out muted);
                Guid ctx = EventContext;
                return volume.SetMute(!muted, ref ctx) == 0;
            });
        }

        private static bool WithPhoneSession(string deviceName, Func<ISimpleAudioVolume, bool> action)
        {
            IMMDevice device = null;
            IAudioSessionManager2 manager = null;
            IAudioSessionEnumerator enumerator = null;
            IAudioSessionControl2 fallback = null;
            IAudioSessionControl2 exact = null;
            try
            {
                device = GetDefaultRenderDevice();
                if (device == null) return false;
                Guid iid = typeof(IAudioSessionManager2).GUID;
                object obj;
                if (device.Activate(ref iid, 23, IntPtr.Zero, out obj) != 0 || obj == null) return false;
                manager = (IAudioSessionManager2)obj;
                if (manager.GetSessionEnumerator(out enumerator) != 0 || enumerator == null) return false;
                int count;
                if (enumerator.GetCount(out count) != 0) return false;
                string hint = (deviceName ?? "").Trim();
                for (int i = 0; i < count; i++)
                {
                    IAudioSessionControl2 session;
                    if (enumerator.GetSession(i, out session) != 0 || session == null) continue;
                    string displayName = "";
                    try { session.GetDisplayName(out displayName); } catch (Exception) { }
                    displayName = displayName ?? "";
                    bool isA2dp = displayName.IndexOf("A2DP", StringComparison.OrdinalIgnoreCase) >= 0;
                    bool matchesHint = hint.Length > 0 && displayName.IndexOf(hint, StringComparison.OrdinalIgnoreCase) >= 0;
                    if (isA2dp && matchesHint)
                    {
                        exact = session;
                        break;
                    }
                    if (isA2dp && fallback == null)
                    {
                        fallback = session;
                        continue;
                    }
                    ReleaseCom(session);
                }

                IAudioSessionControl2 chosen = exact ?? fallback;
                if (chosen == null) return false;
                var volume = chosen as ISimpleAudioVolume;
                return volume != null && action(volume);
            }
            catch (Exception) { return false; }
            finally
            {
                if (fallback != null && fallback != exact) ReleaseCom(fallback);
                ReleaseCom(exact);
                ReleaseCom(enumerator);
                ReleaseCom(manager);
                ReleaseCom(device);
            }
        }

        private static IMMDevice GetDefaultRenderDevice()
        {
            IMMDeviceEnumerator enumerator = null;
            try
            {
                enumerator = (IMMDeviceEnumerator)new MMDeviceEnumerator();
                IMMDevice device;
                return enumerator.GetDefaultAudioEndpoint(0, 1, out device) == 0 ? device : null;
            }
            catch (Exception) { return null; }
            finally { ReleaseCom(enumerator); }
        }

        private static void ReleaseCom(object obj)
        {
            if (obj != null && Marshal.IsComObject(obj))
            {
                try { Marshal.FinalReleaseComObject(obj); } catch (Exception) { }
            }
        }

        private static int ClampPercent(int value)
        {
            if (value < 0) return 0;
            if (value > 100) return 100;
            return value;
        }
    }
}

using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Text;

namespace RouteQuiet
{
    internal sealed class AudioSnapshot
    {
        public readonly List<AudioEndpointInfo> Endpoints = new List<AudioEndpointInfo>();
        public readonly List<AudioSessionInfo> Sessions = new List<AudioSessionInfo>();
        public int SkippedEndpoints;
    }

    internal sealed class AudioEndpointInfo
    {
        public string Id;
        public string Name;
    }

    internal sealed class AudioSessionInfo
    {
        public string EndpointId;
        public string EndpointName;
        public string InstanceId;
        public string Application;
        public int ProcessId;
        public bool Active;
        public bool IsMuted;
    }

    internal sealed class CoreAudio
    {
        private const uint ActiveDevice = 0x00000001;
        private const uint ComServerContexts = 0x00000017;
        private const uint QueryLimitedProcessInformation = 0x00001000;
        private const int InsufficientBuffer = 122;
        private const ushort WideString = 31;
        private const int InvalidArgument = unchecked((int)0x80070057);
        private const int DeviceInvalidated = unchecked((int)0x88890004);
        private const int ResourcesInvalidated = unchecked((int)0x88890026);
        private const int NotFound = unchecked((int)0x80070490);
        private static readonly object AudioLock = new object();

        public AudioSnapshot Scan()
        {
            lock (AudioLock)
            {
                var snapshot = new AudioSnapshot();
                IMMDeviceEnumerator enumerator = null;
                IMMDeviceCollection devices = null;
                try
                {
                    enumerator = (IMMDeviceEnumerator)new MmDeviceEnumerator();
                    Check(enumerator.EnumAudioEndpoints(DataFlow.Render, ActiveDevice, out devices),
                        "Enumerate playback endpoints");
                    uint count;
                    Check(devices.GetCount(out count), "Count playback endpoints");
                    for (uint index = 0; index < count; index++)
                    {
                        ReadEndpoint(devices, index, snapshot);
                    }
                    return snapshot;
                }
                finally
                {
                    Release(devices);
                    Release(enumerator);
                }
            }
        }

        public bool TrySetMute(AudioSessionInfo expected, bool muted)
        {
            if (expected == null || expected.IsMuted == muted || expected.ProcessId <= 0 ||
                string.IsNullOrEmpty(expected.EndpointId) || string.IsNullOrEmpty(expected.InstanceId) ||
                string.IsNullOrEmpty(expected.Application))
            {
                return false;
            }

            lock (AudioLock)
            {
                IMMDeviceEnumerator enumerator = null;
                IMMDevice device = null;
                IAudioSessionEnumerator sessions = null;
                try
                {
                    enumerator = (IMMDeviceEnumerator)new MmDeviceEnumerator();
                    int result = enumerator.GetDevice(expected.EndpointId, out device);
                    if (result == InvalidArgument)
                    {
                        return false;
                    }
                    Check(result, "Open playback endpoint");
                    DataFlow flow;
                    Check(((IMMEndpoint)device).GetDataFlow(out flow), "Read audio endpoint direction");
                    if (flow != DataFlow.Render || !IsActive(device) ||
                        !string.Equals(ReadEndpointId(device), expected.EndpointId, StringComparison.Ordinal))
                    {
                        return false;
                    }

                    OpenSessions(device, out sessions);
                    int count;
                    Check(sessions.GetCount(out count), "Count audio sessions");
                    for (int index = 0; index < count; index++)
                    {
                        IAudioSessionControl session = null;
                        try
                        {
                            Check(sessions.GetSession(index, out session), "Open audio session");
                            var control = session as IAudioSessionControl2;
                            if (control != null && string.Equals(ReadSessionId(control), expected.InstanceId,
                                StringComparison.Ordinal))
                            {
                                return SetMatchingSessionMute(control, expected, muted);
                            }
                        }
                        catch (COMException exception)
                        {
                            if (!IsDisappearance(exception.ErrorCode))
                            {
                                throw;
                            }
                        }
                        finally
                        {
                            Release(session);
                        }
                    }
                    return false;
                }
                catch (COMException exception)
                {
                    if (!IsDisappearance(exception.ErrorCode))
                    {
                        throw;
                    }
                    return false;
                }
                finally
                {
                    Release(sessions);
                    Release(device);
                    Release(enumerator);
                }
            }
        }

        private static void ReadEndpoint(IMMDeviceCollection devices, uint index, AudioSnapshot snapshot)
        {
            IMMDevice device = null;
            IAudioSessionEnumerator sessions = null;
            try
            {
                Check(devices.Item(index, out device), "Open playback endpoint");
                string id = ReadEndpointId(device);
                if (string.IsNullOrEmpty(id) || !IsActive(device))
                {
                    snapshot.SkippedEndpoints++;
                    return;
                }

                var endpoint = new AudioEndpointInfo { Id = id, Name = ReadEndpointName(device) ?? id };
                snapshot.Endpoints.Add(endpoint);
                OpenSessions(device, out sessions);
                if (!ReadSessions(sessions, endpoint, snapshot.Sessions))
                {
                    snapshot.SkippedEndpoints++;
                }
            }
            catch (COMException)
            {
                snapshot.SkippedEndpoints++;
            }
            finally
            {
                Release(sessions);
                Release(device);
            }
        }

        private static bool ReadSessions(IAudioSessionEnumerator sessions, AudioEndpointInfo endpoint,
            List<AudioSessionInfo> results)
        {
            int count;
            Check(sessions.GetCount(out count), "Count audio sessions");
            bool complete = true;
            for (int index = 0; index < count; index++)
            {
                IAudioSessionControl session = null;
                try
                {
                    Check(sessions.GetSession(index, out session), "Open audio session");
                    var control = session as IAudioSessionControl2;
                    if (control == null)
                    {
                        complete = false;
                        continue;
                    }

                    AudioSessionState state;
                    Check(control.GetState(out state), "Read audio session state");
                    if (state != AudioSessionState.Active && state != AudioSessionState.Inactive)
                    {
                        continue;
                    }

                    string instanceId = ReadSessionId(control);
                    var volume = session as ISimpleAudioVolume;
                    if (string.IsNullOrEmpty(instanceId) || volume == null)
                    {
                        complete = false;
                        continue;
                    }

                    uint processId;
                    string application = ReadApplication(control, out processId);
                    bool isMuted;
                    Check(volume.GetMute(out isMuted), "Read audio session mute state");
                    results.Add(new AudioSessionInfo
                    {
                        EndpointId = endpoint.Id,
                        EndpointName = endpoint.Name,
                        InstanceId = instanceId,
                        ProcessId = unchecked((int)processId),
                        Application = application,
                        Active = state == AudioSessionState.Active,
                        IsMuted = isMuted
                    });
                }
                catch (COMException)
                {
                    complete = false;
                }
                finally
                {
                    Release(session);
                }
            }
            return complete;
        }

        private static bool SetMatchingSessionMute(IAudioSessionControl2 control, AudioSessionInfo expected, bool muted)
        {
            AudioSessionState state;
            Check(control.GetState(out state), "Read audio session state");
            if (state != AudioSessionState.Active && state != AudioSessionState.Inactive)
            {
                return false;
            }

            uint processId;
            string application = ReadApplication(control, out processId);
            if (processId != (uint)expected.ProcessId ||
                !string.Equals(application, expected.Application, StringComparison.OrdinalIgnoreCase))
            {
                return false;
            }

            var volume = control as ISimpleAudioVolume;
            if (volume == null)
            {
                return false;
            }

            // Core Audio exposes separate read and write calls for mute state.
            bool current;
            Check(volume.GetMute(out current), "Read audio session mute state");
            if (current != expected.IsMuted || current == muted)
            {
                return false;
            }

            Check(volume.SetMute(muted, IntPtr.Zero), "Set audio session mute state");
            Check(volume.GetMute(out current), "Verify audio session mute state");
            return current == muted;
        }

        private static bool IsActive(IMMDevice device)
        {
            uint state;
            Check(device.GetState(out state), "Read audio endpoint state");
            return state == ActiveDevice;
        }

        private static string ReadEndpointId(IMMDevice device)
        {
            IntPtr value;
            int result = device.GetId(out value);
            return ReadAllocatedString(result, value, "Read audio endpoint identity");
        }

        private static string ReadSessionId(IAudioSessionControl2 control)
        {
            IntPtr value;
            int result = control.GetSessionInstanceIdentifier(out value);
            return ReadAllocatedString(result, value, "Read audio session identity");
        }

        private static string ReadAllocatedString(int result, IntPtr value, string operation)
        {
            try
            {
                Check(result, operation);
                return Marshal.PtrToStringUni(value);
            }
            finally
            {
                Marshal.FreeCoTaskMem(value);
            }
        }

        private static string ReadEndpointName(IMMDevice device)
        {
            IPropertyStore properties = null;
            var value = new PropVariant();
            var key = new PropertyKey
            {
                FormatId = new Guid("A45C254E-DF1C-4EFD-8020-67D146A850E0"),
                PropertyId = 14
            };
            try
            {
                if (device.OpenPropertyStore(0, out properties) < 0 ||
                    properties.GetValue(ref key, out value) < 0 || value.Type != WideString)
                {
                    return null;
                }
                string name = Marshal.PtrToStringUni(value.Pointer);
                return string.IsNullOrWhiteSpace(name) ? null : name;
            }
            finally
            {
                PropVariantClear(ref value);
                Release(properties);
            }
        }

        private static void OpenSessions(IMMDevice device, out IAudioSessionEnumerator sessions)
        {
            sessions = null;
            object manager = null;
            try
            {
                Guid interfaceId = typeof(IAudioSessionManager2).GUID;
                Check(device.Activate(ref interfaceId, ComServerContexts, IntPtr.Zero, out manager),
                    "Open the audio session manager");
                Check(((IAudioSessionManager2)manager).GetSessionEnumerator(out sessions),
                    "Enumerate audio sessions");
            }
            finally
            {
                Release(manager);
            }
        }

        private static string ReadApplication(IAudioSessionControl2 control, out uint processId)
        {
            // A nonzero success code can report the creator of a multi-process session.
            int result = control.GetProcessId(out processId);
            if (result < 0)
            {
                processId = 0;
            }
            if (result != 0 || processId == 0)
            {
                return string.Empty;
            }

            IntPtr process = OpenProcess(QueryLimitedProcessInformation, false, processId);
            if (process == IntPtr.Zero)
            {
                return string.Empty;
            }
            try
            {
                var buffer = new StringBuilder(512);
                uint size = (uint)buffer.Capacity;
                if (!QueryFullProcessImageName(process, 0, buffer, ref size))
                {
                    if (Marshal.GetLastWin32Error() != InsufficientBuffer)
                    {
                        return string.Empty;
                    }
                    buffer = new StringBuilder(32768);
                    size = (uint)buffer.Capacity;
                    if (!QueryFullProcessImageName(process, 0, buffer, ref size))
                    {
                        return string.Empty;
                    }
                }
                string path = buffer.ToString();
                string name = path.Substring(path.LastIndexOf('\\') + 1);
                return name.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) ? name : string.Empty;
            }
            finally
            {
                CloseHandle(process);
            }
        }

        private static bool IsDisappearance(int result)
        {
            return result == NotFound || result == DeviceInvalidated || result == ResourcesInvalidated;
        }

        private static void Check(int result, string operation)
        {
            if (result < 0)
            {
                throw new COMException(operation + " failed (0x" + result.ToString("X8") + ").", result);
            }
        }

        private static void Release(object value)
        {
            if (value != null)
            {
                Marshal.ReleaseComObject(value);
            }
        }

        [DllImport("ole32.dll", ExactSpelling = true)]
        private static extern int PropVariantClear(ref PropVariant value);

        [DllImport("kernel32.dll", ExactSpelling = true)]
        private static extern IntPtr OpenProcess(uint access, [MarshalAs(UnmanagedType.Bool)] bool inheritHandle,
            uint processId);

        [DllImport("kernel32.dll", EntryPoint = "QueryFullProcessImageNameW", ExactSpelling = true,
            CharSet = CharSet.Unicode, SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool QueryFullProcessImageName(IntPtr process, uint flags, StringBuilder path,
            ref uint size);

        [DllImport("kernel32.dll", ExactSpelling = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool CloseHandle(IntPtr handle);

        private enum DataFlow
        {
            Render,
            Capture
        }

        private enum AudioSessionState
        {
            Inactive,
            Active,
            Expired
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct PropertyKey
        {
            public Guid FormatId;
            public uint PropertyId;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct CountedArray
        {
            public uint Count;
            public IntPtr Elements;
        }

        [StructLayout(LayoutKind.Explicit)]
        private struct PropVariant
        {
            [FieldOffset(0)] public ushort Type;
            [FieldOffset(8)] public IntPtr Pointer;
            // Preserve the size of the native union on both 32-bit and 64-bit Windows.
            [FieldOffset(8)] private CountedArray array;
        }

        [ComImport, Guid("BCDE0395-E52F-467C-8E3D-C4579291692E")]
        private class MmDeviceEnumerator { }

        [ComImport, Guid("A95664D2-9614-4F35-A746-DE8DB63617E6"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        private interface IMMDeviceEnumerator
        {
            [PreserveSig] int EnumAudioEndpoints(DataFlow flow, uint stateMask, out IMMDeviceCollection devices);
            [PreserveSig] int GetDefaultAudioEndpoint(DataFlow flow, int role, out IMMDevice device);
            [PreserveSig] int GetDevice([MarshalAs(UnmanagedType.LPWStr)] string id, out IMMDevice device);
        }

        [ComImport, Guid("0BD7A1BE-7A1A-44DB-8397-CC5392387B5E"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        private interface IMMDeviceCollection
        {
            [PreserveSig] int GetCount(out uint count);
            [PreserveSig] int Item(uint index, out IMMDevice device);
        }

        [ComImport, Guid("D666063F-1587-4E43-81F1-B948E807363F"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        private interface IMMDevice
        {
            [PreserveSig] int Activate([In] ref Guid id, uint contexts, IntPtr parameters,
                [MarshalAs(UnmanagedType.IUnknown)] out object value);
            [PreserveSig] int OpenPropertyStore(uint access, out IPropertyStore properties);
            [PreserveSig] int GetId(out IntPtr id);
            [PreserveSig] int GetState(out uint state);
        }

        [ComImport, Guid("1BE09788-6894-4089-8586-9A2A6C265AC5"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        private interface IMMEndpoint
        {
            [PreserveSig] int GetDataFlow(out DataFlow flow);
        }

        [ComImport, Guid("886D8EEB-8CF2-4446-8D02-CDBA1DBDCF99"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        private interface IPropertyStore
        {
            [PreserveSig] int GetCount(out uint count);
            [PreserveSig] int GetAt(uint index, out PropertyKey key);
            [PreserveSig] int GetValue([In] ref PropertyKey key, out PropVariant value);
        }

        [ComImport, Guid("77AA99A0-1BD6-484F-8BC7-2C654C9A9B6F"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        private interface IAudioSessionManager2
        {
            // The first two slots are inherited from IAudioSessionManager.
            [PreserveSig] int GetAudioSessionControl(IntPtr sessionId, uint flags, out IAudioSessionControl control);
            [PreserveSig] int GetSimpleAudioVolume(IntPtr sessionId, uint flags, out ISimpleAudioVolume volume);
            [PreserveSig] int GetSessionEnumerator(out IAudioSessionEnumerator sessions);
        }

        [ComImport, Guid("E2F5BB11-0570-40CA-ACDD-3AA01277DEE8"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        private interface IAudioSessionEnumerator
        {
            [PreserveSig] int GetCount(out int count);
            [PreserveSig] int GetSession(int index, out IAudioSessionControl session);
        }

        [ComImport, Guid("F4B1A599-7266-4319-A8CA-E70ACB11E8CD"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        private interface IAudioSessionControl { }

        [ComImport, Guid("BFB7FF88-7239-4FC9-8FA2-07C950BE9C6D"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        private interface IAudioSessionControl2
        {
            // GetState through UnregisterAudioSessionNotification are inherited native slots.
            [PreserveSig] int GetState(out AudioSessionState state);
            [PreserveSig] int GetDisplayName(out IntPtr name);
            [PreserveSig] int SetDisplayName([MarshalAs(UnmanagedType.LPWStr)] string name, IntPtr context);
            [PreserveSig] int GetIconPath(out IntPtr path);
            [PreserveSig] int SetIconPath([MarshalAs(UnmanagedType.LPWStr)] string path, IntPtr context);
            [PreserveSig] int GetGroupingParam(out Guid group);
            [PreserveSig] int SetGroupingParam([In] ref Guid group, IntPtr context);
            [PreserveSig] int RegisterAudioSessionNotification(IntPtr notifications);
            [PreserveSig] int UnregisterAudioSessionNotification(IntPtr notifications);
            [PreserveSig] int GetSessionIdentifier(out IntPtr id);
            [PreserveSig] int GetSessionInstanceIdentifier(out IntPtr id);
            [PreserveSig] int GetProcessId(out uint processId);
        }

        [ComImport, Guid("87CE5498-68D6-44E5-9215-6DA47EF883D8"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        private interface ISimpleAudioVolume
        {
            [PreserveSig] int SetMasterVolume(float level, IntPtr context);
            [PreserveSig] int GetMasterVolume(out float level);
            [PreserveSig] int SetMute([MarshalAs(UnmanagedType.Bool)] bool muted, IntPtr context);
            [PreserveSig] int GetMute([MarshalAs(UnmanagedType.Bool)] out bool muted);
        }
    }
}

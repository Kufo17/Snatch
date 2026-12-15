# Read only the peak amplitude of Snatch's output session. No microphone or audio recording.
# Dot-source in PowerShell 7, then call [SnatchMeter]::Listen($processId, $milliseconds)
if (-not ('SnatchMeter' -as [type])) {
Add-Type -TypeDefinition @'
using System;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
public static class SnatchMeter {
    const ComInterfaceType I = ComInterfaceType.InterfaceIsIUnknown;
    [ComImport, Guid("BCDE0395-E52F-467C-8E3D-C4579291692E")] class Endpoints {}
    [ComImport, Guid("A95664D2-9614-4F35-A746-DE8DB63617E6"), InterfaceType(I)]
    interface IDevices {
        void EnumEndpoints();
        void GetDefaultAudioEndpoint(int flow, int role, out IDevice endpoint);
    }
    [ComImport, Guid("D666063F-1587-4E43-81F1-B948E807363F"), InterfaceType(I)]
    interface IDevice {
        void Activate(ref Guid id, int context, IntPtr options, out ISessions manager);
    }
    [ComImport, Guid("77AA99A0-1BD6-484F-8BC7-2C654C9A9B6F"), InterfaceType(I)]
    interface ISessions {
        void GetAudioSessionControl(); void GetSimpleAudioVolume();
        void GetSessionEnumerator(out IList list);
    }
    [ComImport, Guid("E2F5BB11-0570-40CA-ACDD-3AA01277DEE8"), InterfaceType(I)]
    interface IList {
        void GetCount(out int count);
        void GetSession(int index, [MarshalAs(UnmanagedType.IUnknown)] out object session);
    }
    [ComImport, Guid("bfb7ff88-7239-4fc9-8fa2-07c950be9c6d"), InterfaceType(I)]
    interface ISession {
        void State(); void GetName(); void SetName(); void GetPath(); void SetPath();
        void GetGroup(); void SetGroup(); void Register(); void Unregister(); void SessionId(); void InstanceId();
        void GetProcessId(out int pid);
    }
    [ComImport, Guid("C02216F6-8C67-4B5B-9D00-D008E73E0064"), InterfaceType(I)]
    interface IMeter { void GetPeakValue(out float peak); }
    public static Task<float> Listen(int pid, int milliseconds) => Task.Run(() => {
        var endpoints = (IDevices)new Endpoints();
        endpoints.GetDefaultAudioEndpoint(0,1,out var device);
        Guid id = typeof(ISessions).GUID;
        device.Activate(ref id,23,IntPtr.Zero,out var manager);
        var clock = Stopwatch.StartNew();
        float peak = 0;
        while(clock.ElapsedMilliseconds < milliseconds) {
            manager.GetSessionEnumerator(out var list);
            list.GetCount(out int count);
            for(int i=0; i<count; i++) {
                list.GetSession(i,out var session);
                ((ISession)session).GetProcessId(out int owner);
                if(owner==pid) {
                    ((IMeter)session).GetPeakValue(out float level);
                    peak=Math.Max(peak,level);
                }
                Marshal.ReleaseComObject(session);
            }
            Marshal.ReleaseComObject(list);
            if(peak > 0.001f) return peak;
            Thread.Sleep(25);
        }
        return peak;
    });
}
'@
}

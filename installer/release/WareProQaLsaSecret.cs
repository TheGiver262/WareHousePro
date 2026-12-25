using System;
using System.ComponentModel;
using System.Runtime.InteropServices;

// QA-only implementation of the documented Winlogon DefaultPassword LSA secret.
// No password string is returned, printed, or written to a file/registry value.
public static class WareProQaLsaSecret
{
    private const uint PolicyGetPrivateInformation = 0x00000004;
    private const uint PolicyCreateSecret = 0x00000020;
    private const uint ObjectNameNotFound = 0xC0000034;
    [StructLayout(LayoutKind.Sequential)]
    private struct LsaUnicodeString { public ushort Length; public ushort MaximumLength; public IntPtr Buffer; }
    [StructLayout(LayoutKind.Sequential)]
    private struct LsaObjectAttributes { public uint Length; public IntPtr RootDirectory; public IntPtr ObjectName; public uint Attributes; public IntPtr SecurityDescriptor; public IntPtr SecurityQualityOfService; }
    [DllImport("advapi32.dll", ExactSpelling=true)] private static extern uint LsaOpenPolicy(IntPtr system, ref LsaObjectAttributes attributes, uint access, out IntPtr handle);
    [DllImport("advapi32.dll", ExactSpelling=true)] private static extern uint LsaStorePrivateData(IntPtr handle, ref LsaUnicodeString name, IntPtr data);
    [DllImport("advapi32.dll", ExactSpelling=true)] private static extern uint LsaRetrievePrivateData(IntPtr handle, ref LsaUnicodeString name, out IntPtr data);
    [DllImport("advapi32.dll", ExactSpelling=true)] private static extern uint LsaNtStatusToWinError(uint status);
    [DllImport("advapi32.dll", ExactSpelling=true)] private static extern uint LsaClose(IntPtr handle);
    [DllImport("advapi32.dll", ExactSpelling=true)] private static extern uint LsaFreeMemory(IntPtr memory);
    private static void Check(uint status) { if (status != 0) throw new Win32Exception((int)LsaNtStatusToWinError(status), "QA LSA operation failed"); }
    private static IntPtr Open(uint access) { var attrs = new LsaObjectAttributes(); attrs.Length=(uint)Marshal.SizeOf(typeof(LsaObjectAttributes)); IntPtr h; Check(LsaOpenPolicy(IntPtr.Zero, ref attrs, access, out h)); return h; }
    private static LsaUnicodeString Name() { return new LsaUnicodeString { Buffer = Marshal.StringToHGlobalUni("DefaultPassword"), Length = 30, MaximumLength = 32 }; }
    private static void Zero(IntPtr p, int count) { if (p != IntPtr.Zero) for (int i=0; i<count; i++) Marshal.WriteByte(p, i, 0); }
    public static bool Exists()
    {
        IntPtr h=IntPtr.Zero, data=IntPtr.Zero; var name=Name();
        try { h=Open(PolicyGetPrivateInformation); uint s=LsaRetrievePrivateData(h,ref name,out data); if(s==ObjectNameNotFound)return false;Check(s);if(data==IntPtr.Zero)throw new InvalidOperationException("QA LSA secret result missing");return true; }
        finally { if(data!=IntPtr.Zero) { var value=(LsaUnicodeString)Marshal.PtrToStructure(data,typeof(LsaUnicodeString)); try { Zero(value.Buffer,value.Length); } finally { LsaFreeMemory(data); } } if(h!=IntPtr.Zero)LsaClose(h);Marshal.FreeHGlobal(name.Buffer); }
    }
    public static void Clear()
    {
        IntPtr h=IntPtr.Zero; var name=Name();
        try { h=Open(PolicyCreateSecret); uint s=LsaStorePrivateData(h,ref name,IntPtr.Zero);if(s!=ObjectNameNotFound)Check(s); }
        finally { if(h!=IntPtr.Zero)LsaClose(h);Marshal.FreeHGlobal(name.Buffer); }
        if(Exists())throw new InvalidOperationException("QA LSA secret remains after cleanup");
    }
    public static void Set(byte[] passwordUtf16)
    {
        if(passwordUtf16==null || passwordUtf16.Length<2 || passwordUtf16.Length>252 || (passwordUtf16.Length%2)!=0)throw new ArgumentException("Invalid synthetic QA credential length");
        for(int i=0;i<passwordUtf16.Length;i+=2)if(passwordUtf16[i]==0 && passwordUtf16[i+1]==0)throw new ArgumentException("Invalid synthetic QA credential");
        if(Exists())throw new InvalidOperationException("Unexpected pre-existing QA LSA secret");
        IntPtr h=IntPtr.Zero, buffer=IntPtr.Zero, value=IntPtr.Zero; var name=Name();
        try {
            h=Open(PolicyCreateSecret); buffer=Marshal.AllocHGlobal(passwordUtf16.Length+2); Zero(buffer,passwordUtf16.Length+2);Marshal.Copy(passwordUtf16,0,buffer,passwordUtf16.Length);
            var data=new LsaUnicodeString { Buffer=buffer, Length=(ushort)passwordUtf16.Length, MaximumLength=(ushort)(passwordUtf16.Length+2) };
            value=Marshal.AllocHGlobal(Marshal.SizeOf(typeof(LsaUnicodeString)));Marshal.StructureToPtr(data,value,false);Check(LsaStorePrivateData(h,ref name,value));
        } finally { if(value!=IntPtr.Zero)Marshal.FreeHGlobal(value); if(buffer!=IntPtr.Zero){Zero(buffer,passwordUtf16.Length+2);Marshal.FreeHGlobal(buffer);} if(h!=IntPtr.Zero)LsaClose(h);Marshal.FreeHGlobal(name.Buffer); Array.Clear(passwordUtf16,0,passwordUtf16.Length); }
        if(!Exists())throw new InvalidOperationException("QA LSA secret not actually stored");
    }
}

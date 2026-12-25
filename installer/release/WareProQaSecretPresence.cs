using System;using System.Runtime.InteropServices;
public static class WareProQaSecretPresence{
[StructLayout(LayoutKind.Sequential)]struct U{public ushort L,M;public IntPtr B;}
[StructLayout(LayoutKind.Sequential)]struct A{public uint L;public IntPtr R,N;public uint F;public IntPtr S,Q;}
[DllImport("advapi32.dll")]static extern uint LsaOpenPolicy(IntPtr x,ref A a,uint r,out IntPtr h);
[DllImport("advapi32.dll")]static extern uint LsaRetrievePrivateData(IntPtr h,ref U n,out IntPtr d);
[DllImport("advapi32.dll")]static extern uint LsaClose(IntPtr h);
[DllImport("advapi32.dll")]static extern uint LsaFreeMemory(IntPtr p);
public static bool Exists(){IntPtr h=IntPtr.Zero,d=IntPtr.Zero;U n=new U{L=30,M=32,B=Marshal.StringToHGlobalUni("DefaultPassword")};try{A a=new A{L=(uint)Marshal.SizeOf(typeof(A))};if(LsaOpenPolicy(IntPtr.Zero,ref a,4,out h)!=0)throw new InvalidOperationException();uint s=LsaRetrievePrivateData(h,ref n,out d);if(s==0xC0000034)return false;if(s!=0||d==IntPtr.Zero)throw new InvalidOperationException();return true;}finally{if(d!=IntPtr.Zero){U v=(U)Marshal.PtrToStructure(d,typeof(U));try{for(int i=0;i<v.L;i++)Marshal.WriteByte(v.B,i,0);}finally{LsaFreeMemory(d);}}if(h!=IntPtr.Zero)LsaClose(h);Marshal.FreeHGlobal(n.B);}}
}

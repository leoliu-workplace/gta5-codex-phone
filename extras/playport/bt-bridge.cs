// Windows RFCOMM adapter for PlayPort's byte-stream helper interface.
// Bluetooth/Winsock layouts follow ChairPlay (NumberOneBot), GPL-3.0.
using System;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading;

class BluetoothBridge {
    [DllImport("BluetoothApis.dll")] static extern IntPtr BluetoothFindFirstRadio(IntPtr p, out IntPtr radio);
    [DllImport("BluetoothApis.dll")] static extern bool BluetoothFindRadioClose(IntPtr p);
    [DllImport("BluetoothApis.dll")] static extern int BluetoothGetRadioInfo(IntPtr radio, IntPtr info);
    [DllImport("BluetoothApis.dll")] static extern IntPtr BluetoothFindFirstDevice(IntPtr p, IntPtr info);
    [DllImport("BluetoothApis.dll")] static extern bool BluetoothFindNextDevice(IntPtr find, IntPtr info);
    [DllImport("BluetoothApis.dll")] static extern bool BluetoothFindDeviceClose(IntPtr find);
    [DllImport("kernel32.dll")] static extern bool CloseHandle(IntPtr h);
    [DllImport("Ws2_32.dll")] static extern int WSAStartup(ushort version, IntPtr data);
    [DllImport("Ws2_32.dll")] static extern int WSAGetLastError();
    [DllImport("Ws2_32.dll")] static extern UIntPtr socket(int af, int type, int protocol);
    [DllImport("Ws2_32.dll")] static extern int connect(UIntPtr s, byte[] address, int length);
    [DllImport("Ws2_32.dll")] static extern int recv(UIntPtr s, byte[] b, int len, int flags);
    [DllImport("Ws2_32.dll")] static extern int send(UIntPtr s, byte[] b, int len, int flags);
    [DllImport("Ws2_32.dll")] static extern int closesocket(UIntPtr s);
    static IntPtr Buffer(int size) { var p=Marshal.AllocHGlobal(size); Marshal.Copy(new byte[size],0,p,size); Marshal.WriteInt32(p,size); return p; }
    static string Address(long n) { return String.Join(":", BitConverter.GetBytes(n).TakeReverseSix()); }
    static void ListDevices() {
        var p=Buffer(40); var info=Buffer(560);
        try {
            Marshal.WriteInt32(p,4,1); Marshal.WriteInt32(p,8,1); Marshal.WriteInt32(p,16,1);
            var find=BluetoothFindFirstDevice(p,info);
            if(find==IntPtr.Zero) return;
            try { do { Console.WriteLine(Address(Marshal.ReadInt64(info,8))+" "+Marshal.PtrToStringUni(IntPtr.Add(info,64))); } while(BluetoothFindNextDevice(find,info)); }
            finally { BluetoothFindDeviceClose(find); }
        } finally { Marshal.FreeHGlobal(p); Marshal.FreeHGlobal(info); }
    }
    static void PrintAddress() {
        var p=Buffer(4); var info=Buffer(520); IntPtr radio;
        var find=BluetoothFindFirstRadio(p,out radio);
        try {
            if(find==IntPtr.Zero) throw new Exception("No Bluetooth radio");
            if(BluetoothGetRadioInfo(radio,info)!=0) throw new Exception("Cannot read Bluetooth radio");
            Console.WriteLine(Address(Marshal.ReadInt64(info,8)));
        } finally { if(find!=IntPtr.Zero) { CloseHandle(radio); BluetoothFindRadioClose(find); } Marshal.FreeHGlobal(p); Marshal.FreeHGlobal(info); }
    }
    static void Relay(string address) {
        var data=Marshal.AllocHGlobal(512);
        try { if(WSAStartup(0x202,data)!=0) throw new Exception("WSAStartup failed"); } finally { Marshal.FreeHGlobal(data); }
        var s=socket(32,1,3);
        if(s==new UIntPtr(ulong.MaxValue)) throw new Exception("RFCOMM socket failed");
        try {
            var sa=new byte[30]; Array.Copy(BitConverter.GetBytes((short)32),0,sa,0,2);
            Array.Copy(BitConverter.GetBytes(Convert.ToUInt64(address.Replace(":",""),16)),0,sa,2,8);
            Array.Copy(new Guid("00000000-deca-fade-deca-deafdecacafe").ToByteArray(),0,sa,10,16);
            if(connect(s,sa,sa.Length)!=0) throw new Exception("RFCOMM connect failed: WSA "+WSAGetLastError());
            Console.Error.WriteLine("Windows RFCOMM connected");
            var input=Console.OpenStandardInput(); var output=Console.OpenStandardOutput();
            var writer=new Thread(delegate() {
                try { var b=new byte[16384]; int n; while((n=input.Read(b,0,b.Length))>0) {
                    int offset=0; while(offset<n) { var chunk=new byte[n-offset]; Array.Copy(b,offset,chunk,0,chunk.Length); var count=send(s,chunk,chunk.Length,0); if(count<=0) return; offset+=count; }
                } } finally { closesocket(s); }
            }); writer.IsBackground=true; writer.Start();
            var receive=new byte[16384]; int got;
            while((got=recv(s,receive,receive.Length,0))>0) { output.Write(receive,0,got); output.Flush(); }
        } finally { closesocket(s); }
    }
    static int Main(string[] args) {
        try {
            if(args.Length==1 && args[0]=="--list") ListDevices();
            else if(args.Length==1 && args[0]=="--print-address") PrintAddress();
            else if(args.Length==2 && args[0]=="--address") Relay(args[1]);
            else throw new Exception("Use --list, --print-address, or --address MAC");
            return 0;
        } catch(Exception e) { Console.Error.WriteLine(e.Message); return 1; }
    }
}
static class Bytes {
    public static string[] TakeReverseSix(this byte[] b) { var a=new string[6]; for(int i=0;i<6;i++) a[i]=b[5-i].ToString("X2"); return a; }
}

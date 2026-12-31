using System;
using System.Runtime.InteropServices;

internal static class Program
{
    [StructLayout(LayoutKind.Sequential)] private struct XState
    {
        public uint Packet;
        public ushort Buttons;
        public byte LT, RT;
        public short LX, LY, RX, RY;
    }
    [DllImport("xinput1_4.dll")] private static extern uint XInputGetState(uint index, out XState state);
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] private static extern IntPtr GetModuleHandle(string name);
    [UnmanagedFunctionPointer(CallingConvention.StdCall)] private delegate int EnumCallback(IntPtr instance, IntPtr context);
    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)] private struct DeviceInstance
    {
        public uint Size;
        public Guid Instance, Product;
        public uint Type;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst=260)] public string InstanceName;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst=260)] public string ProductName;
        public Guid FFDriver;
        public ushort UsagePage, Usage;
    }
    [ComImport, Guid("BF798031-483A-4DA2-AA99-5D64ED369700"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IDirectInput8W
    {
        [PreserveSig] int CreateDevice(ref Guid instance, out IntPtr device, IntPtr outer);
        [PreserveSig] int EnumDevices(uint type, EnumCallback callback, IntPtr context, uint flags);
    }
    [DllImport("dinput8.dll")] private static extern int DirectInput8Create(IntPtr module, uint version, ref Guid iid,
        [MarshalAs(UnmanagedType.Interface)] out IDirectInput8W input, IntPtr outer);
    [STAThread]
    private static int Main()
    {
        try
        {
            int count = 0;
            for (uint i = 0; i < 4; i++)
                if (XInputGetState(i, out _) == 0) count++;
            Console.WriteLine("XINPUT " + count);
            Guid iid = typeof(IDirectInput8W).GUID;
            int result = DirectInput8Create(GetModuleHandle(null), 0x0800, ref iid, out IDirectInput8W input, IntPtr.Zero);
            if (result < 0 || input == null) Marshal.ThrowExceptionForHR(result < 0 ? result : unchecked((int)0x80004005));
            try
            {
                EnumCallback callback = (instance, context) =>
                {
                    var d = Marshal.PtrToStructure<DeviceInstance>(instance);
                    // Product GUID is enough to detect the known Xbox VID/PID without recording device names.
                    Console.WriteLine("DINPUT " + d.Product.ToString("N"));
                    return 1;
                };
                result = input.EnumDevices(4, callback, IntPtr.Zero, 1);
                GC.KeepAlive(callback);
                if (result < 0) Marshal.ThrowExceptionForHR(result);
            }
            finally { Marshal.ReleaseComObject(input); }
            Console.WriteLine("OK");
            return 0;
        }
        catch (Exception e) { Console.Error.WriteLine(e.GetType().Name + ": " + e.Message); return 1; }
    }
}

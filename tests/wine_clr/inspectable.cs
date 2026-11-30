using System;
using System.Runtime.InteropServices;

// Results marshalled as UnmanagedType.IInspectable, as Unity's Store
// UnityEngineProxy declares its engine calls: the desktop CLR unboxes Windows
// Runtime boxed values (IPropertyValue) to .NET values, returns the managed
// object behind its own CCWs, and wraps other objects.
class InspectableProbe
{
    [DllImport("combase.dll")]
    static extern int RoInitialize(int type);
    [DllImport("combase.dll", CharSet = CharSet.Unicode)]
    static extern int WindowsCreateString(string text, int length, out IntPtr value);
    [DllImport("combase.dll")]
    static extern int WindowsDeleteString(IntPtr value);
    [DllImport("combase.dll")]
    static extern int RoGetActivationFactory(IntPtr className, ref Guid iid, out IntPtr factory);
    [DllImport("kernel32.dll")]
    static extern IntPtr EncodePointer(IntPtr value);
    // Returns its argument, so the marshaller converts an IInspectable* the
    // caller passes; the result's reference is the marshaller's to release.
    [DllImport("kernel32.dll", EntryPoint = "DecodePointer")]
    [return: MarshalAs(UnmanagedType.IInspectable)]
    static extern object Inspectable(IntPtr encoded);

    // IPropertyValueStatics, windows.foundation.h: CreateInt32 slot 10,
    // CreateDouble 15, CreateBoolean 17, CreateString 18, CreateGuid 20.
    [UnmanagedFunctionPointer(CallingConvention.StdCall)]
    delegate int CreateInt32(IntPtr self, int value, out IntPtr result);
    [UnmanagedFunctionPointer(CallingConvention.StdCall)]
    delegate int CreateDouble(IntPtr self, double value, out IntPtr result);
    [UnmanagedFunctionPointer(CallingConvention.StdCall)]
    delegate int CreateBoolean(IntPtr self, byte value, out IntPtr result);
    [UnmanagedFunctionPointer(CallingConvention.StdCall)]
    delegate int CreateString(IntPtr self, IntPtr value, out IntPtr result);
    [UnmanagedFunctionPointer(CallingConvention.StdCall)]
    delegate int CreateStringValue(IntPtr self, IntPtr value, [MarshalAs(UnmanagedType.IInspectable)] out object result);
    [UnmanagedFunctionPointer(CallingConvention.StdCall)]
    delegate int CreateGuid(IntPtr self, Guid value, out IntPtr result);

    static IntPtr factory;

    static T Slot<T>(int slot) where T : class
    {
        IntPtr method = Marshal.ReadIntPtr(Marshal.ReadIntPtr(factory), slot * IntPtr.Size);
        return (T)(object)Marshal.GetDelegateForFunctionPointer(method, typeof(T));
    }
    static object Convert(int hr, IntPtr boxed)
    {
        if (hr < 0) throw new Exception("PropertyValue failed: 0x" + hr.ToString("x8"));
        return Inspectable(EncodePointer(boxed));
    }
    static void Require(bool value, string message)
    {
        if (!value) throw new Exception(message);
    }

    static int Main()
    {
        RoInitialize(1);
        IntPtr name;
        WindowsCreateString("Windows.Foundation.PropertyValue", 32, out name);
        var iid = new Guid("629bdbc8-d932-4ff4-96b9-8d96c5c1e858");
        int hr = RoGetActivationFactory(name, ref iid, out factory);
        WindowsDeleteString(name);
        Require(hr >= 0 && factory != IntPtr.Zero, "no PropertyValue factory: 0x" + hr.ToString("x8"));
        IntPtr boxed, text;
        WindowsCreateString("dđá \U0001F48E", 6, out text);
        object value = Convert(Slot<CreateString>(18)(factory, text, out boxed), boxed);
        Require(value is string && (string)value == "dđá \U0001F48E", "string result: " + value);
        value = Convert(Slot<CreateString>(18)(factory, IntPtr.Zero, out boxed), boxed);
        Require(value is string && (string)value == "", "empty string result: " + value);
        value = Convert(Slot<CreateInt32>(10)(factory, -42, out boxed), boxed);
        Require(value is int && (int)value == -42, "Int32 result: " + value);
        value = Convert(Slot<CreateDouble>(15)(factory, 2.5, out boxed), boxed);
        Require(value is double && (double)value == 2.5, "Double result: " + value);
        value = Convert(Slot<CreateBoolean>(17)(factory, 1, out boxed), boxed);
        Require(value is bool && (bool)value, "Boolean result: " + value);
        var guid = new Guid("0f3b8d27-4e61-4c9a-b5d2-7a8e9c1f2d36");
        value = Convert(Slot<CreateGuid>(20)(factory, guid, out boxed), boxed);
        Require(value is Guid && (Guid)value == guid, "Guid result: " + value);
        // An out parameter converts the same way.
        object outValue;
        hr = Slot<CreateStringValue>(18)(factory, text, out outValue);
        Require(hr >= 0 && outValue is string && (string)outValue == "dđá \U0001F48E", "string out parameter: " + outValue);
        WindowsDeleteString(text);
        // One of our own objects comes back as itself.
        var managed = new object();
        value = Inspectable(EncodePointer(Marshal.GetIUnknownForObject(managed)));
        Require(ReferenceEquals(value, managed), "managed object identity");
        // Any other native object is wrapped, not unboxed.
        Marshal.AddRef(factory);
        value = Inspectable(EncodePointer(factory));
        Require(value != null && Marshal.IsComObject(value), "native object wrapper: " + value);
        Console.WriteLine("IInspectable marshalling PASS");
        return 0;
    }
}

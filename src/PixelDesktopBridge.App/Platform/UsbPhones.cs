using System.Runtime.InteropServices;

namespace PixelDesktopBridge.App.Platform;

/// <summary>Asks Windows for phones on USB, whether or not ADB can use them.</summary>
internal static partial class UsbPhones
{
    /// <summary>Google's vendor number, and the product numbers its phones use in Android's various USB modes.</summary>
    private const string PixelPhone = @"USB\VID_18D1&PID_4EE";

    public static bool IsPixelConnected()
    {
        const uint ByEnumerator = 0x1;
        const uint OnlyPresent = 0x100;
        const uint Filter = ByEnumerator | OnlyPresent;
        if (CM_Get_Device_ID_List_SizeW(out uint length, "USB", Filter) != 0 || length == 0)
        {
            return false;
        }

        char[] buffer = new char[length];
        return CM_Get_Device_ID_ListW("USB", buffer, length, Filter) == 0
            && new string(buffer).Split('\0', StringSplitOptions.RemoveEmptyEntries).Any(id => id.StartsWith(PixelPhone, StringComparison.OrdinalIgnoreCase));
    }

    [LibraryImport("cfgmgr32.dll", StringMarshalling = StringMarshalling.Utf16)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static partial uint CM_Get_Device_ID_List_SizeW(out uint length, string filter, uint flags);

    [LibraryImport("cfgmgr32.dll", StringMarshalling = StringMarshalling.Utf16)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static partial uint CM_Get_Device_ID_ListW(string filter, [Out] char[] buffer, uint length, uint flags);
}

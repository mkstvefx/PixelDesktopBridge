# Helpers for tests that need a real Windows desktop: screen resolution and pictures. Dot-source this file.

Add-Type -AssemblyName System.Drawing, System.Windows.Forms
Add-Type @'
using System;
using System.Runtime.InteropServices;
public static class Screen32 {
    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    public struct DEVMODE {
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)] public string dmDeviceName;
        public short dmSpecVersion, dmDriverVersion, dmSize, dmDriverExtra; public int dmFields;
        public int dmPositionX, dmPositionY, dmDisplayOrientation, dmDisplayFixedOutput;
        public short dmColor, dmDuplex, dmYResolution, dmTTOption, dmCollate;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)] public string dmFormName;
        public short dmLogPixels; public int dmBitsPerPel, dmPelsWidth, dmPelsHeight, dmDisplayFlags, dmDisplayFrequency;
        public int dmICMMethod, dmICMIntent, dmMediaType, dmDitherType, dmReserved1, dmReserved2, dmPanningWidth, dmPanningHeight;
    }
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern bool EnumDisplaySettingsW(string device, int mode, ref DEVMODE dm);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern int ChangeDisplaySettingsW(ref DEVMODE dm, int flags);
    [DllImport("user32.dll")] public static extern bool SetProcessDPIAware();
    public static string Set(int width, int height) {
        var dm = new DEVMODE(); dm.dmSize = (short)Marshal.SizeOf(typeof(DEVMODE)); string modes = "";
        for (int i = 0; EnumDisplaySettingsW(null, i, ref dm); i++) {
            string mode = dm.dmPelsWidth + "x" + dm.dmPelsHeight; if (!modes.Contains(mode + " ")) modes += mode + " ";
            if (dm.dmPelsWidth == width && dm.dmPelsHeight == height && dm.dmBitsPerPel == 32) return "result " + ChangeDisplaySettingsW(ref dm, 0);
        }
        return "not available, only " + modes;
    }
}
'@
[void][Screen32]::SetProcessDPIAware()

function Set-ScreenSize([int]$Width, [int]$Height) { "screen ${Width}x${Height}: $([Screen32]::Set($Width, $Height))" }

# Saves what the screen shows. The picture is also printed, because the job log is the most durable evidence.
function Save-Screen([string]$Name, [string]$Folder = 'evidence', [int]$PrintWidth = 1200) {
    New-Item -ItemType Directory -Force $Folder | Out-Null
    $bounds = [System.Windows.Forms.Screen]::PrimaryScreen.Bounds
    $bitmap = [System.Drawing.Bitmap]::new($bounds.Width, $bounds.Height)
    $graphics = [System.Drawing.Graphics]::FromImage($bitmap)
    $graphics.CopyFromScreen($bounds.Location, [System.Drawing.Point]::Empty, $bounds.Size)
    $bitmap.Save("$PWD\$Folder\$Name.png", [System.Drawing.Imaging.ImageFormat]::Png)
    $graphics.Dispose()
    Write-Image $bitmap $Name $PrintWidth
    $bitmap.Dispose()
}

# Puts a picture into the log.
function Write-Image([System.Drawing.Bitmap]$Bitmap, [string]$Name, [int]$PrintWidth = 1200) {
    $small = [System.Drawing.Bitmap]::new($Bitmap, $PrintWidth, [int]($Bitmap.Height * $PrintWidth / $Bitmap.Width))
    $jpeg = [System.Drawing.Imaging.ImageCodecInfo]::GetImageEncoders() | Where-Object MimeType -eq 'image/jpeg'
    $options = [System.Drawing.Imaging.EncoderParameters]::new(1)
    $options.Param[0] = [System.Drawing.Imaging.EncoderParameter]::new([System.Drawing.Imaging.Encoder]::Quality, [long]70)
    $memory = [System.IO.MemoryStream]::new()
    $small.Save($memory, $jpeg, $options)
    $small.Dispose()
    "::group::picture $Name"
    "IMAGE-BEGIN $Name"
    [Convert]::ToBase64String($memory.ToArray()) -replace '(.{200})', "`$1`n"
    "IMAGE-END $Name"
    '::endgroup::'
}

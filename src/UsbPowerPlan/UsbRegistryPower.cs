using System.Runtime.InteropServices;
using System.Text;

namespace UsbPowerPlan;

/// <summary>
/// Sets device <c>Device Parameters</c> and driver <c>PnPCapabilities</c> so USB host controllers / root hubs
/// and the Xbox wireless dongle are less aggressively power-managed (aligns with Device Manager power checkboxes).
/// </summary>
internal static class UsbRegistryPower
{
    private const uint DigcfPresent = 0x00000002;
    private const uint DigcfAllClasses = 0x00000004;
    private const uint DicsFlagGlobal = 0x00000001;
    private const uint DiregDev = 0x00000001;
    private const uint DiregDrv = 0x00000002;
    private const uint SpdrpDevicedesc = 0x00000000;
    private const uint SpdrpHardwareId = 0x00000001;
    private const uint RegDword = 4;
    private const int KeyWrite = 0x20006;
    private const int ErrorInsufficientBuffer = 122;

    /// <summary>Clears “Allow the computer to turn off this device to save power” for many device classes.</summary>
    private const int PnpCapabilitiesDisableOsPowerOff = 24;

    private static readonly IntPtr InvalidHandleValue = new(-1);

    private static readonly string[] DevicePowerDwordZeros =
    [
        "EnhancedPowerManagementEnabled",
        "AllowIdleIrpInD3",
        "SelectiveSuspendEnabled",
    ];

    private const string MicrosoftVid = "VID_045E";

    private static readonly string[] XboxPids =
    [
        "PID_02E6",
        "PID_02FE",
        "PID_0719",
    ];

    internal static void Apply(bool dryRun, bool verbose)
    {
        if (!Program.IsAdministrator() && !dryRun)
        {
            Console.Error.WriteLine(
                "Registry: skipping USB controller/dongle keys (not Administrator). Run elevated to apply them.");
            return;
        }

        var devInfo = SetupDiGetClassDevs(IntPtr.Zero, null, IntPtr.Zero, DigcfPresent | DigcfAllClasses);
        if (devInfo == InvalidHandleValue || devInfo == IntPtr.Zero)
        {
            Console.Error.WriteLine($"Registry: SetupDiGetClassDevs failed ({Marshal.GetLastWin32Error()}).");
            return;
        }

        try
        {
            var matched = 0;
            for (uint index = 0; ; index++)
            {
                var devData = new SpDevinfoData { CbSize = (uint)Marshal.SizeOf<SpDevinfoData>() };
                if (!SetupDiEnumDeviceInfo(devInfo, index, ref devData))
                {
                    break;
                }

                if (!TryGetDeviceStrings(devInfo, ref devData, out var hardwareId, out var deviceDesc) ||
                    !TryGetDeviceInstanceId(devInfo, ref devData, out var instanceId))
                {
                    continue;
                }

                if (!ShouldApply(instanceId, deviceDesc, hardwareId))
                {
                    if (verbose)
                    {
                        Console.WriteLine($"Registry: skip {deviceDesc}");
                    }

                    continue;
                }

                matched++;
                var usbStyle = instanceId.Contains("USB\\", StringComparison.OrdinalIgnoreCase) ||
                               LooksLikeUsbHost(instanceId, deviceDesc, hardwareId);

                if (dryRun)
                {
                    Console.WriteLine(
                        $"[dry-run] Registry: would tune Device Parameters (+ driver PnP) for: {deviceDesc}\n          {instanceId}");
                    continue;
                }

                Console.WriteLine($"Registry: {deviceDesc}");
                Console.WriteLine($"          {instanceId}");
                ApplyDeviceParameters(devInfo, ref devData, instanceId, usbStyle);
                ApplyDriverPnpCapabilities(devInfo, ref devData, instanceId);
            }

            if (matched == 0)
            {
                Console.WriteLine("Registry: no USB host/root hub or Xbox wireless dongle nodes matched (try --verbose).");
            }
        }
        finally
        {
            SetupDiDestroyDeviceInfoList(devInfo);
        }
    }

    private static bool ShouldApply(string instanceId, string deviceDesc, string hardwareId)
    {
        if (IsLikelyXboxWirelessDongle(hardwareId, deviceDesc))
        {
            return true;
        }

        return IsUsbHostControllerOrRootHub(instanceId, deviceDesc, hardwareId);
    }

    private static bool IsLikelyXboxWirelessDongle(string hardwareId, string deviceDesc)
    {
        if (!hardwareId.Contains(MicrosoftVid, StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        if (deviceDesc.Contains("Xbox Wireless Adapter for Windows", StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        if (!hardwareId.Contains("USB\\", StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        foreach (var pid in XboxPids)
        {
            if (hardwareId.Contains(pid, StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
        }

        return deviceDesc.Contains("Xbox", StringComparison.OrdinalIgnoreCase) &&
               deviceDesc.Contains("Wireless", StringComparison.OrdinalIgnoreCase);
    }

    private static bool IsUsbHostControllerOrRootHub(string instanceId, string deviceDesc, string hardwareId)
    {
        if (instanceId.Contains("ROOT_HUB", StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        var d = deviceDesc;
        if (d.Contains("Host Controller", StringComparison.OrdinalIgnoreCase) ||
            d.Contains("xHCI", StringComparison.OrdinalIgnoreCase) ||
            d.Contains("XHCI", StringComparison.OrdinalIgnoreCase) ||
            d.Contains("eXtensible Host", StringComparison.OrdinalIgnoreCase) ||
            d.Contains("Root Hub", StringComparison.OrdinalIgnoreCase) ||
            d.Contains("EHCI", StringComparison.OrdinalIgnoreCase) ||
            d.Contains("Open Host Controller", StringComparison.OrdinalIgnoreCase) ||
            d.Contains("UHCI", StringComparison.OrdinalIgnoreCase))
        {
            return instanceId.Contains("USB\\", StringComparison.OrdinalIgnoreCase) ||
                   instanceId.StartsWith("PCI\\", StringComparison.OrdinalIgnoreCase);
        }

        // PCI USB3 / AMD USB controllers sometimes only say "USB Controller" in the name
        if (instanceId.StartsWith("PCI\\", StringComparison.OrdinalIgnoreCase) &&
            (hardwareId.Contains("USB", StringComparison.OrdinalIgnoreCase) ||
             d.Contains("USB", StringComparison.OrdinalIgnoreCase)) &&
            (d.Contains("Controller", StringComparison.OrdinalIgnoreCase) ||
             d.Contains("Host", StringComparison.OrdinalIgnoreCase)))
        {
            return true;
        }

        return false;
    }

    private static bool LooksLikeUsbHost(string instanceId, string deviceDesc, string hardwareId) =>
        IsUsbHostControllerOrRootHub(instanceId, deviceDesc, hardwareId);

    private static void ApplyDeviceParameters(IntPtr devInfo, ref SpDevinfoData devData, string instanceId, bool usbStyle)
    {
        var key = SetupDiOpenDevRegKey(devInfo, ref devData, DicsFlagGlobal, 0, DiregDev, KeyWrite);
        if (key == InvalidHandleValue || key == IntPtr.Zero)
        {
            Console.Error.WriteLine($"  [{instanceId}] Open Device Parameters failed: {Marshal.GetLastWin32Error()}");
            return;
        }

        try
        {
            var zero = 0;
            foreach (var name in DevicePowerDwordZeros)
            {
                WriteDword(key, name, zero, instanceId);
            }

            if (usbStyle)
            {
                var one = 1;
                WriteDword(key, "DisableSelectiveSuspend", one, instanceId);
                WriteDword(key, "DeviceIdleEnabled", zero, instanceId);
            }
        }
        finally
        {
            RegCloseKey(key);
        }
    }

    private static void ApplyDriverPnpCapabilities(IntPtr devInfo, ref SpDevinfoData devData, string instanceId)
    {
        var key = SetupDiOpenDevRegKey(devInfo, ref devData, DicsFlagGlobal, 0, DiregDrv, KeyWrite);
        if (key == InvalidHandleValue || key == IntPtr.Zero)
        {
            return;
        }

        try
        {
            var v = PnpCapabilitiesDisableOsPowerOff;
            var r = RegSetValueEx(key, "PnPCapabilities", 0, RegDword, ref v, sizeof(int));
            if (r == 0)
            {
                Console.WriteLine($"  [{instanceId}] Set PnPCapabilities = {PnpCapabilitiesDisableOsPowerOff} (driver key)");
            }
        }
        finally
        {
            RegCloseKey(key);
        }
    }

    private static void WriteDword(IntPtr key, string valueName, int value, string instanceId)
    {
        var v = value;
        var r = RegSetValueEx(key, valueName, 0, RegDword, ref v, sizeof(int));
        if (r != 0)
        {
            Console.Error.WriteLine($"  [{instanceId}] {valueName} write failed: {r}");
        }
        else
        {
            Console.WriteLine($"  [{instanceId}] Set {valueName} = {value}");
        }
    }

    private static bool TryGetDeviceStrings(IntPtr devInfo, ref SpDevinfoData devData, out string hardwareId, out string deviceDesc)
    {
        hardwareId = GetStringProperty(devInfo, ref devData, SpdrpHardwareId);
        deviceDesc = GetStringProperty(devInfo, ref devData, SpdrpDevicedesc);
        return hardwareId.Length > 0 || deviceDesc.Length > 0;
    }

    private static string GetStringProperty(IntPtr devInfo, ref SpDevinfoData devData, uint prop)
    {
        if (!SetupDiGetDeviceRegistryProperty(devInfo, ref devData, prop, out _, null, 0, out var required, 0) &&
            Marshal.GetLastWin32Error() != ErrorInsufficientBuffer)
        {
            return string.Empty;
        }

        if (required == 0)
        {
            return string.Empty;
        }

        var buffer = new byte[required];
        if (!SetupDiGetDeviceRegistryProperty(devInfo, ref devData, prop, out _, buffer, (uint)buffer.Length, out _, 0))
        {
            return string.Empty;
        }

        return prop == SpdrpHardwareId
            ? string.Join(";", SplitMultiSz(buffer))
            : Encoding.Unicode.GetString(buffer).TrimEnd('\0');
    }

    private static IEnumerable<string> SplitMultiSz(byte[] buffer)
    {
        var s = Encoding.Unicode.GetString(buffer).TrimEnd('\0');
        foreach (var part in s.Split('\0', StringSplitOptions.RemoveEmptyEntries))
        {
            yield return part;
        }
    }

    private static bool TryGetDeviceInstanceId(IntPtr devInfo, ref SpDevinfoData devData, out string instanceId)
    {
        instanceId = string.Empty;
        if (!SetupDiGetDeviceInstanceId(devInfo, ref devData, null, 0, out var need) &&
            Marshal.GetLastWin32Error() != ErrorInsufficientBuffer)
        {
            return false;
        }

        if (need <= 1)
        {
            return false;
        }

        var sb = new StringBuilder(need);
        return SetupDiGetDeviceInstanceId(devInfo, ref devData, sb, sb.Capacity, out _) && sb.Length > 0 &&
               (instanceId = sb.ToString()).Length > 0;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct SpDevinfoData
    {
        public uint CbSize;
        public Guid ClassGuid;
        public uint DevInst;
        public IntPtr Reserved;
    }

    [DllImport("setupapi.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern IntPtr SetupDiGetClassDevs(IntPtr classGuid, string? enumerator, IntPtr hwndParent, uint flags);

    [DllImport("setupapi.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern bool SetupDiEnumDeviceInfo(IntPtr deviceInfoSet, uint memberIndex, ref SpDevinfoData deviceInfoData);

    [DllImport("setupapi.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern bool SetupDiGetDeviceRegistryProperty(
        IntPtr deviceInfoSet,
        ref SpDevinfoData deviceInfoData,
        uint property,
        out uint propertyRegDataType,
        byte[]? propertyBuffer,
        uint propertyBufferSize,
        out uint requiredSize,
        uint flags);

    [DllImport("setupapi.dll", CharSet = CharSet.Unicode, SetLastError = true, EntryPoint = "SetupDiGetDeviceInstanceIdW")]
    private static extern bool SetupDiGetDeviceInstanceId(
        IntPtr deviceInfoSet,
        ref SpDevinfoData deviceInfoData,
        StringBuilder? deviceInstanceId,
        int deviceInstanceIdSize,
        out int requiredSize);

    [DllImport("setupapi.dll", SetLastError = true)]
    private static extern IntPtr SetupDiOpenDevRegKey(
        IntPtr deviceInfoSet,
        ref SpDevinfoData deviceInfoData,
        uint scope,
        uint hwProfile,
        uint keyType,
        int samDesired);

    [DllImport("setupapi.dll", SetLastError = true)]
    private static extern bool SetupDiDestroyDeviceInfoList(IntPtr deviceInfoSet);

    [DllImport("advapi32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern int RegSetValueEx(IntPtr hKey, string lpValueName, int reserved, uint dwType, ref int lpData, int cbData);

    [DllImport("advapi32.dll", SetLastError = true)]
    private static extern int RegCloseKey(IntPtr hKey);
}

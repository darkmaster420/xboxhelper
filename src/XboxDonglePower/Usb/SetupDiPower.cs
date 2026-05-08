using System.Runtime.InteropServices;
using System.Security.Principal;
using System.Text;

namespace XboxDonglePower.Usb;

/// <summary>
/// Disables USB power-saving for the Xbox Wireless Adapter for Windows:
/// - Device Parameters registry DWORDs (SetupDi) on the dongle and, by default, USB parents (root hub, etc.).
/// - Driver software key (DIREG_DRV) <c>PnPCapabilities = 24</c> on the dongle and on PCI ancestors (USB xHCI host controller).
/// - Machine-wide USB service registry (<c>HKLM\...\Services\USB*</c> <c>DisableSelectiveSuspend</c>), when elevated.
/// </summary>
public static class SetupDiPower
{
    private const uint DigcfPresent = 0x00000002;
    private const uint DigcfAllClasses = 0x00000004;

    private const uint DicsFlagGlobal = 0x00000001;
    private const uint DiregDev = 0x00000001;
    private const uint DiregDrv = 0x00000002;

    private const uint SpdrpDevicedesc = 0x00000000;
    private const uint SpdrpHardwareId = 0x00000001;

    private const uint RegDword = 4;

    // KEY_WRITE — create/set values on the device Parameters key
    private const int KeyWrite = 0x20006;

    private static readonly IntPtr InvalidHandleValue = new(-1);

    [StructLayout(LayoutKind.Sequential)]
    private struct DevPropKey
    {
        public Guid Fmtid;
        public uint Pid;
    }

    public static bool IsAdministrator()
    {
        using var identity = WindowsIdentity.GetCurrent();
        if (identity.IsSystem)
        {
            return true;
        }

        var principal = new WindowsPrincipal(identity);
        return principal.IsInRole(WindowsBuiltInRole.Administrator);
    }

    /// <summary>Microsoft vendor ID used on Xbox wireless USB adapters.</summary>
    private const string MicrosoftVid = "VID_045E";

    /// <summary>
    /// Exact Windows device description for the USB dongle (see Device Manager / Get-PnpDevice FriendlyName).
    /// </summary>
    public const string XboxWirelessAdapterForWindows = "Xbox Wireless Adapter for Windows";

    /// <summary>Common product IDs for the Xbox Wireless Adapter for Windows dongle.</summary>
    private static readonly string[] KnownPids =
    [
        "PID_02E6",
        "PID_02FE",
        "PID_0719",
    ];

    /// <summary>DWORD registry values set to 0 under Device Parameters (disable when possible).</summary>
    private static readonly string[] DevicePowerDwordZeros =
    [
        "EnhancedPowerManagementEnabled",
        "AllowIdleIrpInD3",
        "SelectiveSuspendEnabled",
    ];

    /// <summary>
    /// Microsoft’s documented value to clear “Allow the computer to turn off this device to save power” for
    /// network class bindings (driver key, not Device Parameters).
    /// </summary>
    private const int PnpCapabilitiesDisableOsPowerOff = 24;

    /// <summary>DEVPKEY_Device_Parent — walk from dongle to USB root hub / xHCI.</summary>
    private static readonly DevPropKey DevpkeyDeviceParent = new()
    {
        Fmtid = new Guid(0x4340A6C5, 0x93FA, 0x4706, 0x97, 0x2C, 0x7B, 0x64, 0x80, 0x08, 0xA5, 0xA7),
        Pid = 8,
    };

    private const int ErrorInsufficientBuffer = 122;
    private const uint DevpropTypeString = 0x12;
    private const int MaxAncestorDepth = 16;

    public static int ApplyDisableEnhancedPowerManagement(
        bool dryRun,
        bool verbose,
        bool skipPowerPlan,
        bool skipAncestors,
        bool allPowerPlans,
        bool pciAspmOff,
        bool skipGlobalUsbRegistry)
    {
        if (!dryRun && !IsAdministrator())
        {
            Console.Error.WriteLine("Applying the fix requires Administrator — use an elevated shell or “Run as administrator”.");
            return 2;
        }

        var devInfo = SetupDiGetClassDevs(IntPtr.Zero, null, IntPtr.Zero, DigcfPresent | DigcfAllClasses);
        if (devInfo == InvalidHandleValue || devInfo == IntPtr.Zero)
        {
            Console.Error.WriteLine($"SetupDiGetClassDevs failed: {Marshal.GetLastWin32Error()}");
            return 1;
        }

        try
        {
            var nodesUpdated = 0;
            var devicesMatched = 0;
            var examined = 0;

            for (uint index = 0; ; index++)
            {
                var devData = new SpDevinfoData { CbSize = (uint)Marshal.SizeOf<SpDevinfoData>() };
                if (!SetupDiEnumDeviceInfo(devInfo, index, ref devData))
                {
                    break;
                }

                examined++;
                if (!TryGetDeviceStrings(devInfo, ref devData, out var hardwareId, out var deviceDesc))
                {
                    continue;
                }

                if (!IsLikelyXboxWirelessDongle(hardwareId, deviceDesc))
                {
                    if (verbose)
                    {
                        Console.WriteLine($"Skip (not Xbox wireless USB): {deviceDesc}\n  {hardwareId}");
                    }

                    continue;
                }

                var idLine = FormatUsbVidPidLine(hardwareId);
                Console.WriteLine($"Match: {deviceDesc}");
                if (idLine.Length > 0)
                {
                    Console.WriteLine($"  {idLine}");
                }

                Console.WriteLine($"  HWID: {hardwareId}");

                devicesMatched++;
                if (skipAncestors)
                {
                    Console.WriteLine("  (ancestors skipped: adapter node only)");
                }

                if (!TryGetDeviceInstanceId(devInfo, ref devData, out var leafInstanceId))
                {
                    leafInstanceId = "(unknown instance)";
                }

                nodesUpdated += ApplyDriverKeyPnpCapabilitiesForNic(devInfo, ref devData, leafInstanceId, dryRun, verbose);
                nodesUpdated += ApplyPowerToAdapterAndUsbAncestors(devInfo, ref devData, dryRun, skipAncestors, verbose);
            }

            Console.WriteLine(
                dryRun
                    ? $"Done. Devices examined: {examined}. Matches: {devicesMatched}. (dry-run — no registry or power plan writes.)"
                    : $"Done. Devices examined: {examined}. Matches: {devicesMatched}. Device nodes updated: {nodesUpdated}.");
            if (nodesUpdated == 0 && !dryRun && devicesMatched > 0)
            {
                Console.WriteLine("No registry values were written. Try from an elevated prompt.");
            }

            if (devicesMatched == 0 && !dryRun)
            {
                Console.WriteLine("No matching Xbox wireless USB dongles were found. Try --dry-run --verbose to see devices.");
            }

            if (!skipPowerPlan)
            {
                if (dryRun)
                {
                    var scope = allPowerPlans ? "all power plans" : "active power plan only";
                    Console.WriteLine($"(dry-run) Would set USB selective suspend → Disabled ({scope}) via powercfg.");
                    if (pciAspmOff)
                    {
                        Console.WriteLine($"(dry-run) Would set PCI Express Link State Power Management → Off ({scope}, AC+DC).");
                    }
                }
                else if (IsAdministrator())
                {
                    PowerPlanUsb.ApplyUsbAndOptionalPciTweaks(verbose, allPowerPlans, pciAspmOff);
                }
            }

            if (skipGlobalUsbRegistry)
            {
                if (dryRun)
                {
                    Console.WriteLine("(dry-run) Skipping machine-wide HKLM\\…\\Services\\USB* registry (--skip-global-usb).");
                }
            }
            else if (dryRun)
            {
                UsbGlobalServiceRegistry.Apply(dryRun: true, verbose);
            }
            else if (IsAdministrator())
            {
                UsbGlobalServiceRegistry.Apply(dryRun: false, verbose);
            }

            return 0;
        }
        finally
        {
            SetupDiDestroyDeviceInfoList(devInfo);
        }
    }

    /// <summary>
    /// Enumerates instance IDs of present devices that match the Xbox wireless USB dongle heuristic
    /// (same matching logic as registry application). Use with <c>pnputil /restart-device</c>.
    /// </summary>
    public static List<string> EnumerateMatchedXboxWirelessInstanceIds(bool verbose)
    {
        var result = new List<string>();
        var devInfo = SetupDiGetClassDevs(IntPtr.Zero, null, IntPtr.Zero, DigcfPresent | DigcfAllClasses);
        if (devInfo == InvalidHandleValue || devInfo == IntPtr.Zero)
        {
            if (verbose)
            {
                Console.Error.WriteLine($"SetupDiGetClassDevs failed: {Marshal.GetLastWin32Error()}");
            }

            return result;
        }

        try
        {
            for (uint index = 0; ; index++)
            {
                var devData = new SpDevinfoData { CbSize = (uint)Marshal.SizeOf<SpDevinfoData>() };
                if (!SetupDiEnumDeviceInfo(devInfo, index, ref devData))
                {
                    break;
                }

                if (!TryGetDeviceStrings(devInfo, ref devData, out var hardwareId, out var deviceDesc))
                {
                    continue;
                }

                if (!IsLikelyXboxWirelessDongle(hardwareId, deviceDesc))
                {
                    continue;
                }

                if (TryGetDeviceInstanceId(devInfo, ref devData, out var instanceId) &&
                    !string.IsNullOrEmpty(instanceId))
                {
                    result.Add(instanceId);
                }
            }
        }
        finally
        {
            SetupDiDestroyDeviceInfoList(devInfo);
        }

        return result;
    }

    /// <summary>
    /// Apply registry power tweaks to the matched device, then walk <see cref="DevpkeyDeviceParent"/> and
    /// update USB parents (e.g. USB Root Hub 3.0), which often still suspend the dongle after sleep.
    /// </summary>
    private static int ApplyPowerToAdapterAndUsbAncestors(
        IntPtr devInfo,
        ref SpDevinfoData startDevData,
        bool dryRun,
        bool skipAncestors,
        bool verbose)
    {
        var nodesUpdated = 0;
        var current = startDevData;

        for (var depth = 0; depth < MaxAncestorDepth; depth++)
        {
            if (!TryGetDeviceInstanceId(devInfo, ref current, out var instanceId))
            {
                if (verbose)
                {
                    Console.Error.WriteLine($"  (warn) could not read device instance id at chain depth {depth}.");
                }

                break;
            }

            if (instanceId.StartsWith("HTREE\\", StringComparison.OrdinalIgnoreCase))
            {
                break;
            }

            var role = depth == 0 ? "Adapter" : $"Parent depth {depth}";
            if (verbose || depth > 0)
            {
                Console.WriteLine($"  {role}: {instanceId}");
            }

            var usbNode = instanceId.Contains("USB\\", StringComparison.OrdinalIgnoreCase);
            nodesUpdated += ApplyDeviceParametersPower(devInfo, ref current, instanceId, usbNode, dryRun);
            if (instanceId.StartsWith("PCI\\", StringComparison.OrdinalIgnoreCase))
            {
                // USB xHCI is a PCI device. Match Device Manager: disable OS power-off on the host controller
                // (in addition to USB hubs); helps some AM5/AM4 desktops after S3 resume.
                nodesUpdated += ApplyDriverKeyPnpCapabilitiesForNic(devInfo, ref current, instanceId, dryRun, verbose);
            }

            if (skipAncestors)
            {
                break;
            }

            if (!TryGetDeviceParentInstanceId(devInfo, ref current, out var parentId) ||
                string.IsNullOrEmpty(parentId) ||
                parentId.Equals(instanceId, StringComparison.OrdinalIgnoreCase))
            {
                break;
            }

            var parentData = new SpDevinfoData { CbSize = (uint)Marshal.SizeOf<SpDevinfoData>() };
            if (!SetupDiOpenDeviceInfoW(devInfo, parentId, IntPtr.Zero, 0, ref parentData))
            {
                Console.Error.WriteLine($"  SetupDiOpenDeviceInfoW failed for \"{parentId}\": {Marshal.GetLastWin32Error()}");
                break;
            }

            current = parentData;
        }

        return nodesUpdated;
    }

    /// <summary>
    /// Opens the driver’s software registry key (same as Device Manager → Driver details / Class numbered key)
    /// and sets <c>PnPCapabilities</c> so Windows does not put the NIC through runtime “turn off to save power”.
    /// </summary>
    private static int ApplyDriverKeyPnpCapabilitiesForNic(
        IntPtr devInfo,
        ref SpDevinfoData devData,
        string instanceId,
        bool dryRun,
        bool verbose)
    {
        if (dryRun)
        {
            Console.WriteLine(
                $"  (dry-run) [{instanceId}] would set DIREG_DRV PnPCapabilities = {PnpCapabilitiesDisableOsPowerOff} " +
                "(disable “Allow the computer to turn off this device to save power” for this device’s driver key)");
            return 0;
        }

        var key = SetupDiOpenDevRegKey(devInfo, ref devData, DicsFlagGlobal, 0, DiregDrv, KeyWrite);
        if (key == InvalidHandleValue || key == IntPtr.Zero)
        {
            if (verbose)
            {
                Console.Error.WriteLine(
                    $"  (note) [{instanceId}] no DIREG_DRV key (PnPCapabilities skipped): {Marshal.GetLastWin32Error()}");
            }

            return 0;
        }

        try
        {
            var v = PnpCapabilitiesDisableOsPowerOff;
            var r = RegSetValueEx(key, "PnPCapabilities", 0, RegDword, ref v, sizeof(int));
            if (r != 0)
            {
                Console.Error.WriteLine($"  [{instanceId}] RegSetValueEx PnPCapabilities failed: {r}");
                return 0;
            }

            Console.WriteLine($"  [{instanceId}] Set DIREG_DRV PnPCapabilities = {PnpCapabilitiesDisableOsPowerOff}");
            return 1;
        }
        finally
        {
            RegCloseKey(key);
        }
    }

    private static int ApplyDeviceParametersPower(
        IntPtr devInfo,
        ref SpDevinfoData devData,
        string instanceId,
        bool setDisableSelectiveSuspend,
        bool dryRun)
    {
        var extra = setDisableSelectiveSuspend
            ? ", DisableSelectiveSuspend = 1, DeviceIdleEnabled = 0"
            : string.Empty;
        if (dryRun)
        {
            Console.WriteLine($"  (dry-run) [{instanceId}] would set {string.Join(", ", DevicePowerDwordZeros)} = 0{extra}");
            return 0;
        }

        var key = SetupDiOpenDevRegKey(devInfo, ref devData, DicsFlagGlobal, 0, DiregDev, KeyWrite);
        if (key == InvalidHandleValue || key == IntPtr.Zero)
        {
            Console.Error.WriteLine($"  SetupDiOpenDevRegKey failed for [{instanceId}]: {Marshal.GetLastWin32Error()}");
            return 0;
        }

        try
        {
            var zero = 0;
            var writesOk = 0;

            foreach (var valueName in DevicePowerDwordZeros)
            {
                var result = RegSetValueEx(key, valueName, 0, RegDword, ref zero, sizeof(int));
                if (result != 0)
                {
                    Console.Error.WriteLine($"  [{instanceId}] RegSetValueEx {valueName} failed: {result}");
                }
                else
                {
                    Console.WriteLine($"  [{instanceId}] Set {valueName} = 0");
                    writesOk++;
                }
            }

            if (setDisableSelectiveSuspend)
            {
                var one = 1;
                var ds = RegSetValueEx(key, "DisableSelectiveSuspend", 0, RegDword, ref one, sizeof(int));
                if (ds != 0)
                {
                    Console.Error.WriteLine($"  [{instanceId}] RegSetValueEx DisableSelectiveSuspend failed: {ds}");
                }
                else
                {
                    Console.WriteLine($"  [{instanceId}] Set DisableSelectiveSuspend = 1");
                    writesOk++;
                }

                var idleResult = RegSetValueEx(key, "DeviceIdleEnabled", 0, RegDword, ref zero, sizeof(int));
                if (idleResult != 0)
                {
                    Console.Error.WriteLine($"  [{instanceId}] RegSetValueEx DeviceIdleEnabled failed: {idleResult}");
                }
                else
                {
                    Console.WriteLine($"  [{instanceId}] Set DeviceIdleEnabled = 0");
                    writesOk++;
                }
            }

            return writesOk > 0 ? 1 : 0;
        }
        finally
        {
            RegCloseKey(key);
        }
    }

    private static bool TryGetDeviceInstanceId(IntPtr devInfo, ref SpDevinfoData devData, out string instanceId)
    {
        instanceId = string.Empty;
        if (!SetupDiGetDeviceInstanceIdForSize(devInfo, ref devData, IntPtr.Zero, 0, out var requiredChars) &&
            Marshal.GetLastWin32Error() != ErrorInsufficientBuffer)
        {
            return false;
        }

        if (requiredChars <= 1)
        {
            return false;
        }

        var sb = new StringBuilder(requiredChars);
        if (!SetupDiGetDeviceInstanceIdString(devInfo, ref devData, sb, sb.Capacity, out _))
        {
            return false;
        }

        instanceId = sb.ToString();
        return instanceId.Length > 0;
    }

    private static bool TryGetDeviceParentInstanceId(IntPtr devInfo, ref SpDevinfoData devData, out string parentInstanceId)
    {
        parentInstanceId = string.Empty;
        var key = DevpkeyDeviceParent;
        if (!SetupDiGetDeviceProperty(devInfo, ref devData, ref key, out _, null, 0, out var requiredSize, 0) &&
            Marshal.GetLastWin32Error() != ErrorInsufficientBuffer)
        {
            return false;
        }

        if (requiredSize <= 0)
        {
            return false;
        }

        var buffer = new byte[requiredSize];
        if (!SetupDiGetDeviceProperty(devInfo, ref devData, ref key, out var propertyType, buffer, buffer.Length, out _, 0))
        {
            return false;
        }

        if (propertyType != DevpropTypeString)
        {
            return false;
        }

        parentInstanceId = Encoding.Unicode.GetString(buffer).TrimEnd('\0');
        return parentInstanceId.Length > 0;
    }

    private static bool IsLikelyXboxWirelessDongle(string hardwareId, string deviceDesc)
    {
        var h = hardwareId.AsSpan();
        var d = deviceDesc.AsSpan();

        if (!ContainsOrdinalIgnoreCase(h, MicrosoftVid))
        {
            return false;
        }

        // Official name: match even if HwId list omits the "USB\" prefix on some enumerations.
        if (ContainsOrdinalIgnoreCase(d, XboxWirelessAdapterForWindows))
        {
            return true;
        }

        if (!ContainsOrdinalIgnoreCase(h, "USB\\"))
        {
            return false;
        }

        foreach (var pid in KnownPids)
        {
            if (ContainsOrdinalIgnoreCase(h, pid))
            {
                return true;
            }
        }

        if (ContainsOrdinalIgnoreCase(d, "Xbox") &&
            ContainsOrdinalIgnoreCase(d, "Wireless"))
        {
            return true;
        }

        return false;
    }

    /// <summary>Parses the first USB ID token in a HWID multi-string (e.g. PID 02FE → 0x02FE = 766).</summary>
    public static bool TryParseUsbVidPid(string hardwareId, out string vidToken, out string pidToken, out ushort? vidHex, out ushort? pidHex)
    {
        vidToken = string.Empty;
        pidToken = string.Empty;
        vidHex = null;
        pidHex = null;

        if (string.IsNullOrEmpty(hardwareId))
        {
            return false;
        }

        var first = hardwareId.Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .FirstOrDefault();
        if (string.IsNullOrEmpty(first))
        {
            return false;
        }

        if (!TryParseUsbIdFragment(first, "VID_", out vidToken, out var vid) ||
            !TryParseUsbIdFragment(first, "PID_", out pidToken, out var pid))
        {
            return false;
        }

        vidHex = vid;
        pidHex = pid;
        return true;
    }

    private static bool TryParseUsbIdFragment(string firstId, string prefix, out string token, out ushort value)
    {
        token = string.Empty;
        value = 0;
        var i = firstId.IndexOf(prefix, StringComparison.OrdinalIgnoreCase);
        if (i < 0)
        {
            return false;
        }

        i += prefix.Length;
        var j = i;
        while (j < firstId.Length && IsHexDigit(firstId[j]))
        {
            j++;
        }

        if (j - i is < 4 or > 4)
        {
            return false;
        }

        token = firstId[i..j];
        return ushort.TryParse(token, System.Globalization.NumberStyles.HexNumber, null, out value);
    }

    private static bool IsHexDigit(char c) =>
        c is >= '0' and <= '9' or (>= 'A' and <= 'F') or (>= 'a' and <= 'f');

    private static string FormatUsbVidPidLine(string hardwareId)
    {
        if (!TryParseUsbVidPid(hardwareId, out var vid, out var pid, out var vidNum, out var pidNum))
        {
            return string.Empty;
        }

        var vidDec = vidNum?.ToString() ?? "?";
        var pidDec = pidNum?.ToString() ?? "?";
        return $"USB ID: VID_{vid} (0x{vid}, {vidDec})  PID_{pid} (0x{pid}, {pidDec})";
    }

    private static bool ContainsOrdinalIgnoreCase(ReadOnlySpan<char> haystack, string needle)
    {
        return haystack.Contains(needle, StringComparison.OrdinalIgnoreCase);
    }

    private static bool TryGetDeviceStrings(
        IntPtr devInfo,
        ref SpDevinfoData devData,
        out string hardwareId,
        out string deviceDesc)
    {
        hardwareId = string.Empty;
        deviceDesc = string.Empty;

        if (!TryGetRegistryStringProperty(devInfo, ref devData, SpdrpHardwareId, out hardwareId))
        {
            hardwareId = string.Empty;
        }

        if (!TryGetRegistryStringProperty(devInfo, ref devData, SpdrpDevicedesc, out deviceDesc))
        {
            deviceDesc = string.Empty;
        }

        return hardwareId.Length > 0 || deviceDesc.Length > 0;
    }

    private static bool TryGetRegistryStringProperty(
        IntPtr devInfo,
        ref SpDevinfoData devData,
        uint property,
        out string value)
    {
        value = string.Empty;
        if (!SetupDiGetDeviceRegistryProperty(
                devInfo,
                ref devData,
                property,
                out _,
                null,
                0,
                out var requiredSize) && Marshal.GetLastWin32Error() != 122)
        {
            return false;
        }

        if (requiredSize == 0)
        {
            return false;
        }

        var buffer = new byte[requiredSize];
        if (!SetupDiGetDeviceRegistryProperty(
                devInfo,
                ref devData,
                property,
                out var dataType,
                buffer,
                requiredSize,
                out _))
        {
            return false;
        }

        if (dataType != 1 && dataType != 7)
        {
            return false;
        }

        value = Encoding.Unicode.GetString(buffer).TrimEnd('\0');
        if (property == SpdrpHardwareId)
        {
            value = value.Replace('\0', ';');
        }

        return value.Length > 0;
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
    private static extern IntPtr SetupDiGetClassDevs(
        IntPtr classGuid,
        string? enumerator,
        IntPtr hwndParent,
        uint flags);

    [DllImport("setupapi.dll", SetLastError = true)]
    private static extern bool SetupDiEnumDeviceInfo(IntPtr deviceInfoSet, uint memberIndex, ref SpDevinfoData deviceInfoData);

    [DllImport("setupapi.dll", SetLastError = true)]
    private static extern bool SetupDiDestroyDeviceInfoList(IntPtr deviceInfoSet);

    [DllImport("setupapi.dll", SetLastError = true)]
    private static extern IntPtr SetupDiOpenDevRegKey(
        IntPtr deviceInfoSet,
        ref SpDevinfoData deviceInfoData,
        uint scope,
        uint hwProfile,
        uint keyType,
        int samDesired);

    [DllImport("setupapi.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern bool SetupDiGetDeviceRegistryProperty(
        IntPtr deviceInfoSet,
        ref SpDevinfoData deviceInfoData,
        uint property,
        out uint propertyRegDataType,
        byte[]? propertyBuffer,
        uint propertyBufferSize,
        out uint requiredSize);

    [DllImport("setupapi.dll", CharSet = CharSet.Unicode, EntryPoint = "SetupDiGetDevicePropertyW", SetLastError = true)]
    private static extern bool SetupDiGetDeviceProperty(
        IntPtr deviceInfoSet,
        ref SpDevinfoData deviceInfoData,
        ref DevPropKey propertyKey,
        out uint propertyType,
        byte[]? propertyBuffer,
        int propertyBufferSize,
        out int requiredSize,
        uint flags);

    [DllImport("setupapi.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern bool SetupDiOpenDeviceInfoW(
        IntPtr deviceInfoSet,
        string deviceInstanceId,
        IntPtr hwndParent,
        uint openFlags,
        ref SpDevinfoData deviceInfoData);

    [DllImport("setupapi.dll", CharSet = CharSet.Unicode, EntryPoint = "SetupDiGetDeviceInstanceIdW", SetLastError = true)]
    private static extern bool SetupDiGetDeviceInstanceIdForSize(
        IntPtr deviceInfoSet,
        ref SpDevinfoData deviceInfoData,
        IntPtr deviceInstanceId,
        int deviceInstanceIdSize,
        out int requiredSize);

    [DllImport("setupapi.dll", CharSet = CharSet.Unicode, EntryPoint = "SetupDiGetDeviceInstanceIdW", SetLastError = true)]
    private static extern bool SetupDiGetDeviceInstanceIdString(
        IntPtr deviceInfoSet,
        ref SpDevinfoData deviceInfoData,
        StringBuilder deviceInstanceId,
        int deviceInstanceIdSize,
        out int requiredSize);

    [DllImport("advapi32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern int RegSetValueEx(
        IntPtr hKey,
        string lpValueName,
        int reserved,
        uint dwType,
        ref int lpData,
        uint cbData);

    [DllImport("advapi32.dll", SetLastError = true)]
    private static extern int RegCloseKey(IntPtr hKey);
}

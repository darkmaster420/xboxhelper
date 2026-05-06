using System.Diagnostics;
using System.Runtime.InteropServices;
using XboxHelper.Service.Focus;
using XboxHelper.Service.Options;
using Microsoft.Extensions.Options;

namespace XboxHelper.Service.Keyboard;

public sealed class TabTipKeyboardLauncher(
    ILogger<TabTipKeyboardLauncher> logger,
    IOptionsMonitor<XboxHelperOptions> optionsMonitor) : ITouchKeyboardLauncher
{
    private DateTimeOffset _lastLaunchAt = DateTimeOffset.MinValue;
    private string? _lastFocusSignature;

    public async Task EnsureKeyboardVisibleAsync(
        TextInputFocusState focusState,
        KeyboardTriggerPolicy triggerPolicy,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();

        if (triggerPolicy == KeyboardTriggerPolicy.ConfirmOnly)
        {
            return;
        }

        var focusSignature = $"{focusState.ProcessName}:{focusState.ElementType}";
        var debounceMs = Math.Max(optionsMonitor.CurrentValue.DesktopInputFocus.KeyboardLaunchDebounceMs, 100);
        var now = DateTimeOffset.UtcNow;
        var elapsedMs = (now - _lastLaunchAt).TotalMilliseconds;
        if (string.Equals(_lastFocusSignature, focusSignature, StringComparison.OrdinalIgnoreCase) &&
            elapsedMs < debounceMs)
        {
            return;
        }

        var tabTipPath = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.CommonProgramFiles),
            "microsoft shared",
            "ink",
            "TabTip.exe");

        if (!File.Exists(tabTipPath))
        {
            logger.LogWarning("TabTip executable was not found at {TabTipPath}.", tabTipPath);
            return;
        }

        try
        {
            Process.Start(new ProcessStartInfo
            {
                FileName = tabTipPath,
                UseShellExecute = true,
            });
        }
        catch (Exception ex)
        {
            logger.LogWarning(ex, "Failed to launch TabTip from {TabTipPath}.", tabTipPath);
            return;
        }

        var tabTipVisible = await WaitForTabTipWindowAsync(cancellationToken);
        if (!tabTipVisible && TryToggleTabTipViaCom(logger))
        {
            tabTipVisible = await WaitForTabTipWindowAsync(cancellationToken);
        }

        if (!tabTipVisible)
        {
            TryRestartTabTip(tabTipPath, logger);
            tabTipVisible = await WaitForTabTipWindowAsync(cancellationToken);
        }

        _lastLaunchAt = now;
        _lastFocusSignature = focusSignature;

        logger.LogInformation(
            "Touch keyboard request for process {ProcessName} element {ElementType}; visible={Visible}.",
            focusState.ProcessName ?? "unknown",
            focusState.ElementType ?? "unknown",
            tabTipVisible);

        return;
    }

    private static async Task<bool> WaitForTabTipWindowAsync(CancellationToken cancellationToken)
    {
        const int attempts = 4;
        const int delayMs = 150;

        for (var i = 0; i < attempts; i++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var handle = FindWindow("IPTip_Main_Window", null);
            if (handle != IntPtr.Zero && IsWindowVisible(handle))
            {
                return true;
            }

            await Task.Delay(delayMs, cancellationToken);
        }

        return false;
    }

    private static bool TryToggleTabTipViaCom(ILogger<TabTipKeyboardLauncher> logger)
    {
        try
        {
            var uiHostNoLaunchClsid = new Guid("4CE576FA-83DC-4F88-951C-9D0782B4E376");
            var comType = Type.GetTypeFromCLSID(uiHostNoLaunchClsid, throwOnError: true);
            var instance = Activator.CreateInstance(comType!);
            if (instance is not ITipInvocation tipInvocation)
            {
                return false;
            }

            tipInvocation.Toggle(GetDesktopWindow());
            logger.LogInformation("Attempted TabTip COM toggle.");
            return true;
        }
        catch (Exception ex)
        {
            logger.LogDebug(ex, "TabTip COM toggle failed.");
            return false;
        }
    }

    private static void TryRestartTabTip(string tabTipPath, ILogger<TabTipKeyboardLauncher> logger)
    {
        try
        {
            foreach (var process in Process.GetProcessesByName("TabTip"))
            {
                process.Kill(entireProcessTree: true);
            }
        }
        catch (Exception ex)
        {
            logger.LogDebug(ex, "Failed to kill existing TabTip process.");
        }

        try
        {
            Process.Start(new ProcessStartInfo
            {
                FileName = tabTipPath,
                UseShellExecute = true,
            });
            logger.LogInformation("Restarted TabTip process.");
        }
        catch (Exception ex)
        {
            logger.LogWarning(ex, "Failed to restart TabTip from {TabTipPath}.", tabTipPath);
        }
    }

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern IntPtr FindWindow(string? lpClassName, string? lpWindowName);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool IsWindowVisible(IntPtr hWnd);

    [DllImport("user32.dll")]
    private static extern IntPtr GetDesktopWindow();

    [ComImport]
    [Guid("37C994E7-432B-4834-A2F7-DCE1F13B834B")]
    [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface ITipInvocation
    {
        void Toggle(IntPtr hwnd);
    }
}

using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows.Automation;

namespace XboxHelper.Service.Focus;

/// <summary>
/// Reads the currently focused control from the foreground window thread and classifies common
/// editable controls across native apps and browsers.
/// </summary>
public sealed class DesktopTextInputFocusMonitor : ITextInputFocusMonitor
{
    private static readonly StringComparer ClassComparer = StringComparer.OrdinalIgnoreCase;
    private static volatile bool _uiaUnavailable;

    private static readonly HashSet<string> EditableClassNames = new(ClassComparer)
    {
        "Edit",
        "RichEdit20A",
        "RichEdit20W",
        "RICHEDIT50W",
        "Chrome_RenderWidgetHostHWND",
        "Internet Explorer_Server",
    };

    private static readonly HashSet<string> LockscreenProcessNames = new(ClassComparer)
    {
        "LockApp",
        "LogonUI",
    };

    public ValueTask<TextInputFocusState> GetCurrentAsync(CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();

        var uiaState = TryGetUiaFocusState();
        if (uiaState is not null)
        {
            return ValueTask.FromResult(uiaState);
        }

        var foreground = GetForegroundWindow();
        if (foreground == IntPtr.Zero)
        {
            return ValueTask.FromResult(new TextInputFocusState(false, null, null));
        }

        if (!TryGetFocusedHandle(foreground, out var focusedHandle, out var hasCaret))
        {
            focusedHandle = foreground;
            hasCaret = false;
        }

        var className = GetWindowClassName(focusedHandle);
        var processName = TryGetProcessName(focusedHandle);
        var isEditable = IsEditableField(className, processName, hasCaret);

        var elementType = string.IsNullOrWhiteSpace(className) ? null : className;
        return ValueTask.FromResult(new TextInputFocusState(isEditable, processName, elementType));
    }

    private static TextInputFocusState? TryGetUiaFocusState()
    {
        if (_uiaUnavailable)
        {
            return null;
        }

        try
        {
            var focused = AutomationElement.FocusedElement;
            if (focused is null)
            {
                return null;
            }

            var processId = focused.Current.ProcessId;
            var processName = TryGetProcessNameById(processId);
            var className = focused.Current.ClassName;
            var controlType = focused.Current.ControlType;

            var isEditable = IsUiaEditable(focused, controlType, className, processName);
            var elementType = !string.IsNullOrWhiteSpace(className)
                ? $"UIA:{controlType.ProgrammaticName}:{className}"
                : $"UIA:{controlType.ProgrammaticName}";

            return new TextInputFocusState(isEditable, processName, elementType);
        }
        catch (ElementNotAvailableException)
        {
            return null;
        }
        catch (COMException)
        {
            return null;
        }
        catch (InvalidOperationException)
        {
            return null;
        }
        catch (TypeLoadException)
        {
            _uiaUnavailable = true;
            return null;
        }
        catch (FileLoadException)
        {
            _uiaUnavailable = true;
            return null;
        }
    }

    private static bool IsUiaEditable(
        AutomationElement element,
        ControlType controlType,
        string? className,
        string? processName)
    {
        if (!string.IsNullOrWhiteSpace(processName) && LockscreenProcessNames.Contains(processName))
        {
            return false;
        }

        if (controlType == ControlType.Edit || controlType == ControlType.Document)
        {
            return true;
        }

        if (element.TryGetCurrentPattern(ValuePattern.Pattern, out _))
        {
            return true;
        }

        if (element.TryGetCurrentPattern(TextPattern.Pattern, out _))
        {
            return true;
        }

        if (!string.IsNullOrWhiteSpace(className) && EditableClassNames.Contains(className))
        {
            return true;
        }

        if (ClassComparer.Equals(className, "Chrome_WidgetWin_1") &&
            (ClassComparer.Equals(processName, "firefox") ||
             ClassComparer.Equals(processName, "chrome") ||
             ClassComparer.Equals(processName, "msedge")))
        {
            return true;
        }

        return false;
    }

    private static bool IsEditableField(string? className, string? processName, bool hasCaret)
    {
        if (!string.IsNullOrWhiteSpace(processName) && LockscreenProcessNames.Contains(processName))
        {
            // Avoid desktop heuristics on secure/lock contexts.
            return false;
        }

        if (!string.IsNullOrWhiteSpace(className) &&
            EditableClassNames.Contains(className) &&
            (!IsBrowserProcess(processName) || hasCaret))
        {
            return true;
        }

        // Browser processes commonly focus renderer host windows; treat as editable when class hints match.
        if (ClassComparer.Equals(className, "Chrome_WidgetWin_1") &&
            IsBrowserProcess(processName) &&
            hasCaret)
        {
            return true;
        }

        if (ClassComparer.Equals(className, "MozillaWindowClass") &&
            ClassComparer.Equals(processName, "firefox") &&
            hasCaret)
        {
            return true;
        }

        return false;
    }

    private static bool TryGetFocusedHandle(IntPtr foregroundWindow, out IntPtr focusedHandle, out bool hasCaret)
    {
        focusedHandle = IntPtr.Zero;
        hasCaret = false;

        var threadId = GetWindowThreadProcessId(foregroundWindow, out _);
        if (threadId == 0)
        {
            return false;
        }

        var guiInfo = new GUITHREADINFO
        {
            cbSize = Marshal.SizeOf<GUITHREADINFO>(),
        };

        if (!GetGUIThreadInfo(threadId, ref guiInfo))
        {
            return false;
        }

        if (guiInfo.hwndFocus == IntPtr.Zero)
        {
            return false;
        }

        focusedHandle = guiInfo.hwndFocus;
        hasCaret = guiInfo.hwndCaret != IntPtr.Zero;
        return true;
    }

    private static bool IsBrowserProcess(string? processName)
    {
        return ClassComparer.Equals(processName, "firefox")
            || ClassComparer.Equals(processName, "chrome")
            || ClassComparer.Equals(processName, "msedge");
    }

    private static string? TryGetProcessName(IntPtr windowHandle)
    {
        _ = GetWindowThreadProcessId(windowHandle, out var processId);
        return TryGetProcessNameById((int)processId);
    }

    private static string? TryGetProcessNameById(int processId)
    {
        if (processId <= 0)
        {
            return null;
        }

        try
        {
            using var process = Process.GetProcessById(processId);
            return process.ProcessName;
        }
        catch (ArgumentException)
        {
            return null;
        }
        catch (InvalidOperationException)
        {
            return null;
        }
        catch (Win32Exception)
        {
            return null;
        }
    }

    private static string? GetWindowClassName(IntPtr windowHandle)
    {
        var buffer = new StringBuilder(256);
        var length = GetClassName(windowHandle, buffer, buffer.Capacity);
        return length <= 0 ? null : buffer.ToString();
    }

    [DllImport("user32.dll")]
    private static extern IntPtr GetForegroundWindow();

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool GetGUIThreadInfo(uint idThread, ref GUITHREADINFO lpgui);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern uint GetWindowThreadProcessId(IntPtr hWnd, out uint lpdwProcessId);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern int GetClassName(IntPtr hWnd, StringBuilder lpClassName, int nMaxCount);

    [StructLayout(LayoutKind.Sequential)]
    private struct GUITHREADINFO
    {
        public int cbSize;
        public int flags;
        public IntPtr hwndActive;
        public IntPtr hwndFocus;
        public IntPtr hwndCapture;
        public IntPtr hwndMenuOwner;
        public IntPtr hwndMoveSize;
        public IntPtr hwndCaret;
        public RECT rcCaret;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct RECT
    {
        public int Left;
        public int Top;
        public int Right;
        public int Bottom;
    }
}

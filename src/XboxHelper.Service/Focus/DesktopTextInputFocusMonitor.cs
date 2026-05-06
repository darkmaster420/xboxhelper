using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;

namespace XboxHelper.Service.Focus;

/// <summary>
/// Reads the currently focused control from the foreground window thread and classifies common
/// editable controls across native apps and browsers.
/// </summary>
public sealed class DesktopTextInputFocusMonitor : ITextInputFocusMonitor
{
    private static readonly StringComparer ClassComparer = StringComparer.OrdinalIgnoreCase;

    private static readonly HashSet<string> EditableClassNames = new(ClassComparer)
    {
        "Edit",
        "RichEdit20A",
        "RichEdit20W",
        "RICHEDIT50W",
        "Chrome_RenderWidgetHostHWND",
        "Internet Explorer_Server",
        "MozillaWindowClass",
    };

    private static readonly HashSet<string> LockscreenProcessNames = new(ClassComparer)
    {
        "LockApp",
        "LogonUI",
    };

    public ValueTask<TextInputFocusState> GetCurrentAsync(CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();

        var foreground = GetForegroundWindow();
        if (foreground == IntPtr.Zero)
        {
            return ValueTask.FromResult(new TextInputFocusState(false, null, null));
        }

        if (!TryGetFocusedHandle(foreground, out var focusedHandle))
        {
            focusedHandle = foreground;
        }

        var className = GetWindowClassName(focusedHandle);
        var processName = TryGetProcessName(focusedHandle);
        var isEditable = IsEditableField(className, processName);

        var elementType = string.IsNullOrWhiteSpace(className) ? null : className;
        return ValueTask.FromResult(new TextInputFocusState(isEditable, processName, elementType));
    }

    private static bool IsEditableField(string? className, string? processName)
    {
        if (!string.IsNullOrWhiteSpace(processName) && LockscreenProcessNames.Contains(processName))
        {
            // Avoid desktop heuristics on secure/lock contexts.
            return false;
        }

        if (!string.IsNullOrWhiteSpace(className) && EditableClassNames.Contains(className))
        {
            return true;
        }

        // Browser processes commonly focus renderer host windows; treat as editable when class hints match.
        if (ClassComparer.Equals(className, "Chrome_WidgetWin_1") &&
            (ClassComparer.Equals(processName, "firefox") ||
             ClassComparer.Equals(processName, "chrome") ||
             ClassComparer.Equals(processName, "msedge")))
        {
            return true;
        }

        return false;
    }

    private static bool TryGetFocusedHandle(IntPtr foregroundWindow, out IntPtr focusedHandle)
    {
        focusedHandle = IntPtr.Zero;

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
        return true;
    }

    private static string? TryGetProcessName(IntPtr windowHandle)
    {
        _ = GetWindowThreadProcessId(windowHandle, out var processId);
        if (processId == 0)
        {
            return null;
        }

        try
        {
            using var process = Process.GetProcessById((int)processId);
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

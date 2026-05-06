using System.Runtime.InteropServices;

namespace XboxHelper.Service.Controller;

public sealed class XInputControllerMonitor : IXboxControllerMonitor
{
    public bool IsAnyControllerConnected()
    {
        for (uint userIndex = 0; userIndex < 4; userIndex++)
        {
            var result = XInputGetState(userIndex, out _);
            if (result == 0)
            {
                return true;
            }
        }

        return false;
    }

    [DllImport("xinput1_4.dll", EntryPoint = "XInputGetState")]
    private static extern uint XInputGetState(uint dwUserIndex, out XInputState pState);

    [StructLayout(LayoutKind.Sequential)]
    private struct XInputState
    {
        public uint DwPacketNumber;
        public XInputGamepad Gamepad;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct XInputGamepad
    {
        public ushort WButtons;
        public byte BLeftTrigger;
        public byte BRightTrigger;
        public short SThumbLX;
        public short SThumbLY;
        public short SThumbRX;
        public short SThumbRY;
    }
}

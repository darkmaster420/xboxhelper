using System.Windows.Forms;

namespace XboxDonglePower.Service;

/// <summary>
/// Message-only window on an STA thread so we receive <see cref="PBT"/> resume notifications
/// (reliable in Session 0; <see cref="System.ServiceProcess.ServiceBase.OnPowerEvent"/> is awkward with generic host).
/// </summary>
internal sealed class PowerResumeMessageForm : Form
{
    private readonly Action _onResume;

    public PowerResumeMessageForm(Action onResume)
    {
        _onResume = onResume;
        ShowInTaskbar = false;
        FormBorderStyle = FormBorderStyle.None;
        Size = System.Drawing.Size.Empty;
        Opacity = 0;
    }

    protected override CreateParams CreateParams
    {
        get
        {
            var cp = base.CreateParams;
            cp.Parent = (IntPtr)(-3); // HWND_MESSAGE
            return cp;
        }
    }

    protected override void SetVisibleCore(bool value) => base.SetVisibleCore(false);

    protected override void WndProc(ref Message m)
    {
        const int WM_POWERBROADCAST = 0x0218;
        if (m.Msg == WM_POWERBROADCAST)
        {
            var pbt = m.WParam.ToInt32();
            if (pbt is PBT.APMRESUMEAUTOMATIC or PBT.APMRESUMESUSPEND)
            {
                _onResume();
            }
        }

        base.WndProc(ref m);
    }

    private static class PBT
    {
        public const int APMRESUMESUSPEND = 0x07;
        public const int APMRESUMEAUTOMATIC = 0x12;
    }
}

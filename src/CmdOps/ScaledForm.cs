using System;
using System.Drawing;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace CmdOps;

/// <summary>
/// A window that lays itself out for the scale of the monitor it is on, and again when it is moved to a
/// monitor with another scale. The app declares itself per-monitor DPI aware (app.manifest), so Windows
/// leaves the pixels alone and nothing gets blurry.
/// </summary>
public abstract class ScaledForm : Form
{
    readonly bool fixedScale;

    /// <param name="scale">A fixed scale, for tests and screenshots. Null: follow the monitor.</param>
    protected ScaledForm(float? scale)
    {
        fixedScale = scale.HasValue;
        Ui = new Ui(scale ?? Ui.SystemScale());
        AutoScaleMode = AutoScaleMode.None; // sizes are computed in ApplyUi, not stretched by WinForms
        BackColor = Theme.Window;
        ForeColor = Theme.Text;
        DoubleBuffered = true;
    }

    public Ui Ui { get; private set; }

    /// <summary>Sets every font, position and size from <see cref="Ui"/>.</summary>
    protected abstract void ApplyUi();

    void SetScale(float scale)
    {
        if (Math.Abs(scale - Ui.Scale) < 0.001f) return;
        var old = Ui;
        Ui = new Ui(scale);
        ApplyUi();
        old.Dispose(); // after ApplyUi: by now no control uses the old fonts
    }

    protected override void OnHandleCreated(EventArgs e)
    {
        base.OnHandleCreated(e);
        if (!fixedScale) SetScale(NativeMethods.DpiOf(Handle) / 96f);
    }

    protected override void WndProc(ref Message m)
    {
        if (m.Msg == NativeMethods.WM_DPICHANGED && !fixedScale)
        {
            var dpi = (int)(m.WParam.ToInt64() >> 16) & 0xFFFF;
            var suggested = Marshal.PtrToStructure<NativeMethods.RECT>(m.LParam);
            SetScale(dpi / 96f);
            Location = new Point(suggested.Left, suggested.Top);
            m.Result = IntPtr.Zero;
            return;
        }
        base.WndProc(ref m);
    }

    protected override void Dispose(bool disposing)
    {
        base.Dispose(disposing);
        if (disposing) Ui.Dispose();
    }
}

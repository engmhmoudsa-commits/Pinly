using System;
using System.Collections.Generic;
using System.Drawing;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace Pinly
{
    internal static class KeyboardShortcut
    {
        // Keyboard shortcuts are deferred for the beta.7 release.
        internal static bool Available => false;
        internal const int Alt = 1, Ctrl = 2, Shift = 4, Win = 8;
        internal const int Default = ((Ctrl | Alt) << 8) | (int)Keys.P;

        internal static int Code(int modifiers, Keys key) => (modifiers << 8) | (int)key;

        internal static bool IsValid(int code)
        {
            int modifiers = code >> 8;
            var key = (Keys)(code & 255);
            return modifiers > 0 && modifiers <= 15 &&
                ((key >= Keys.A && key <= Keys.Z) || (key >= Keys.D0 && key <= Keys.D9) ||
                 (key >= Keys.NumPad0 && key <= Keys.NumPad9) || (key >= Keys.F1 && key <= Keys.F24)) &&
                !IsReserved(code);
        }

        internal static bool IsReserved(int code)
        {
            int modifiers = code >> 8;
            var key = (Keys)(code & 255);
            if (key == Keys.F12 || key == Keys.F4 && (modifiers & Alt) != 0) return true;
            if (modifiers == Win)
                return (key >= Keys.D0 && key <= Keys.D9) || (key >= Keys.A && key <= Keys.Z) ||
                    key == Keys.F1;
            if (modifiers == (Win | Shift))
                return key == Keys.S || key == Keys.V || (key >= Keys.D0 && key <= Keys.D9);
            if (modifiers == (Win | Ctrl))
                return key == Keys.D || key == Keys.F || key == Keys.Q || key == Keys.C || key == Keys.N ||
                    (key >= Keys.D0 && key <= Keys.D9);
            if (modifiers == (Win | Alt))
                return key == Keys.B || key == Keys.D || key == Keys.K || key == Keys.R ||
                    (key >= Keys.D0 && key <= Keys.D9);
            return modifiers == (Win | Ctrl | Shift) &&
                (key == Keys.B || (key >= Keys.D0 && key <= Keys.D9));
        }

        internal static string Display(int code)
        {
            var parts = new List<string>(5);
            int modifiers = code >> 8;
            if ((modifiers & Ctrl) != 0) parts.Add("Ctrl");
            if ((modifiers & Alt) != 0) parts.Add("Alt");
            if ((modifiers & Shift) != 0) parts.Add("Shift");
            if ((modifiers & Win) != 0) parts.Add("Win");
            var key = (Keys)(code & 255);
            parts.Add(key >= Keys.D0 && key <= Keys.D9 ? ((int)key - (int)Keys.D0).ToString() :
                key >= Keys.NumPad0 && key <= Keys.NumPad9 ? "Num " + ((int)key - (int)Keys.NumPad0) : key.ToString());
            return string.Join(" + ", parts);
        }
    }

    internal sealed class ShortcutRegistration
    {
        private readonly IntPtr window;
        private int activeId, activeCode, pendingId, pendingCode;

        internal ShortcutRegistration(IntPtr window) { this.window = window; }
        internal bool Registered => activeId != 0;
        internal bool Matches(int id, int messageKeys) => id != 0 && id == activeId &&
            KeyboardShortcut.Code(messageKeys & 15, (Keys)((messageKeys >> 16) & 255)) == activeCode;

        // Hold the old registration until the application commits the settings.
        internal bool Prepare(int code, bool validate)
        {
            if (code == activeCode || !validate) return true;
            if (!KeyboardShortcut.IsValid(code)) return false;
            int id = activeId == 1 ? 2 : 1;
            if (!Native.RegisterHotKey(window, id, (uint)(code >> 8) | 0x4000, (uint)(code & 255))) return false;
            pendingId = id;
            pendingCode = code;
            return true;
        }

        internal void Complete(bool commit, bool enabled)
        {
            if (commit && (!enabled || pendingId != 0))
            {
                if (activeId != 0) Native.UnregisterHotKey(window, activeId);
                activeId = enabled ? pendingId : 0;
                activeCode = enabled ? pendingCode : 0;
            }
            if (pendingId != 0 && pendingId != activeId) Native.UnregisterHotKey(window, pendingId);
            pendingId = pendingCode = 0;
        }
    }

    internal sealed class ShortcutCapture : Form
    {
        private readonly Label status;
        private readonly Func<string, string, string> translate;
        internal int SelectedCode { get; private set; }

        [DllImport("user32.dll")] private static extern short GetAsyncKeyState(int key);

        internal ShortcutCapture(Settings settings, string theme)
        {
            translate = settings.Text;
            Text = translate("Change keyboard shortcut", "تغيير اختصار لوحة المفاتيح");
            AutoScaleDimensions = new SizeF(96, 96);
            AutoScaleMode = AutoScaleMode.Dpi;
            ClientSize = new Size(450, 152);
            Font = SystemFonts.MessageBoxFont;
            FormBorderStyle = FormBorderStyle.FixedDialog;
            MinimizeBox = MaximizeBox = false;
            StartPosition = FormStartPosition.CenterParent;
            RightToLeft = settings.Arabic ? RightToLeft.Yes : RightToLeft.No;
            RightToLeftLayout = settings.Arabic;
            var table = new TableLayoutPanel { Dock = DockStyle.Fill, Padding = new Padding(16), RowCount = 2, ColumnCount = 1 };
            table.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            table.RowStyles.Add(new RowStyle(SizeType.Absolute, 36));
            status = new Label {
                Dock = DockStyle.Fill, TextAlign = ContentAlignment.MiddleLeft, AccessibleRole = AccessibleRole.StaticText,
                Text = translate("Press Ctrl, Alt, Shift or Win with a letter, number or function key.",
                    "اضغط Ctrl أو Alt أو Shift أو Win مع حرف أو رقم أو مفتاح وظيفي.")
            };
            var cancel = new SettingsButton {
                Text = translate("Cancel", "إلغاء"), DialogResult = DialogResult.Cancel,
                AutoSize = true, Anchor = AnchorStyles.Right
            };
            table.Controls.Add(status);
            table.Controls.Add(cancel);
            Controls.Add(table);
            CancelButton = cancel;
            var palette = DesktopPalette.For(theme);
            palette.Apply(this, palette.Canvas);
            Shown += (_, __) => palette.UpdateCaption(this, true);
            Deactivate += (_, __) =>
            {
                if (DialogResult == DialogResult.None)
                    Report(translate("Windows or another app may have intercepted those keys. Try another combination.",
                        "ربما التقط Windows أو تطبيق آخر هذه المفاتيح. جرّب اختصارًا آخر."));
            };
        }

        private void Report(string message)
        {
            status.Text = message;
            status.AccessibleName = message;
        }

        protected override bool ProcessCmdKey(ref Message message, Keys combination)
        {
            Keys key = combination & Keys.KeyCode;
            int modifiers = 0;
            if ((combination & Keys.Control) != 0) modifiers |= KeyboardShortcut.Ctrl;
            if ((combination & Keys.Alt) != 0) modifiers |= KeyboardShortcut.Alt;
            if ((combination & Keys.Shift) != 0) modifiers |= KeyboardShortcut.Shift;
            if (GetAsyncKeyState((int)Keys.LWin) < 0 || GetAsyncKeyState((int)Keys.RWin) < 0) modifiers |= KeyboardShortcut.Win;
            if (key == Keys.ControlKey || key == Keys.ShiftKey || key == Keys.Menu || key == Keys.LWin || key == Keys.RWin)
                return true;
            if ((key == Keys.Escape || key == Keys.Enter || key == Keys.Space) && modifiers == 0 ||
                key == Keys.Tab && (modifiers == 0 || modifiers == KeyboardShortcut.Shift))
                return base.ProcessCmdKey(ref message, combination);

            int code = KeyboardShortcut.Code(modifiers, key);
            if (KeyboardShortcut.IsReserved(code))
                Report(translate("Windows reserves this shortcut. Try another combination.",
                    "هذا الاختصار محجوز لـ Windows. جرّب اختصارًا آخر."));
            else if (!KeyboardShortcut.IsValid(code))
                Report(translate("Use at least one modifier with a letter, number or function key.",
                    "استخدم مفتاح تعديل واحدًا على الأقل مع حرف أو رقم أو مفتاح وظيفي."));
            else
            {
                SelectedCode = code;
                DialogResult = DialogResult.OK;
            }
            return true;
        }
    }
}

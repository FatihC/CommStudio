using System;
using System.Drawing;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace CommStudio
{
    internal sealed class MqttPayloadTextBox : RichTextBox
    {
        private readonly Action<int> scrollHistory;
        private Size contentSize;
        internal Action<MouseButtons, Keys> CardMouseDown;
        internal Action ClearCards;
        private bool cardGesture;
        protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
        {
            if (keyData == Keys.Escape && ClearCards != null) { ClearCards(); return true; }
            return base.ProcessCmdKey(ref msg, keyData);
        }
        [DllImport("user32.dll", CharSet = CharSet.Auto)]
        private static extern IntPtr SendMessage(IntPtr handle, int message, IntPtr wParam, ref Point point);
        [StructLayout(LayoutKind.Sequential)]
        private struct NativeRect { public int Left, Top, Right, Bottom; }
        [StructLayout(LayoutKind.Sequential)]
        private struct FormatRange
        { public IntPtr Hdc, Target; public NativeRect Area, Page; public int Start, End; }
        [DllImport("user32.dll", CharSet = CharSet.Auto)]
        private static extern IntPtr SendMessage(IntPtr handle, int message, IntPtr wParam, ref FormatRange range);
        [DllImport("user32.dll", CharSet = CharSet.Auto)]
        private static extern IntPtr SendMessage(IntPtr handle, int message, IntPtr wParam, IntPtr lParam);
        public MqttPayloadTextBox(Action<int> scroll)
        {
            scrollHistory = scroll;
            ReadOnly = true; BorderStyle = BorderStyle.None; DetectUrls = false;
            HideSelection = false; ScrollBars = RichTextBoxScrollBars.None;
            Multiline = true; MaxLength = int.MaxValue; TabStop = true;
        }
        public int HorizontalPosition
        {
            get { Point point = Point.Empty; SendMessage(Handle, 0x04DD, IntPtr.Zero, ref point); return point.X; }
            set { Point point = new Point(value, 0); SendMessage(Handle, 0x04DE, IntPtr.Zero, ref point); }
        }
        internal Size MeasureContent(string text, Font font, int width, bool wrap)
        {
            Font = font; WordWrap = wrap; Width = Math.Max(1, width); Text = text;
            // Ask RichEdit itself: GDI text metrics can add several pixels per line
            // and use different wrapping, leaving a large gap on long messages.
            SendMessage(Handle, 0x0441, IntPtr.Zero, IntPtr.Zero); // EM_REQUESTRESIZE
            return contentSize;
        }
        protected override void OnContentsResized(ContentsResizedEventArgs e)
        { contentSize = e.NewRectangle.Size; base.OnContentsResized(e); }
        protected override void OnMouseWheel(MouseEventArgs e) { scrollHistory(e.Delta); }
        protected override void WndProc(ref Message message)
        {
            if (message.Msg == 0x0201 || message.Msg == 0x0204) // Mouse down, before RichEdit changes text selection.
            {
                bool left = message.Msg == 0x0201;
                cardGesture = left && (ModifierKeys & (Keys.Control | Keys.Shift)) != 0;
                if (CardMouseDown != null) CardMouseDown(left ? MouseButtons.Left : MouseButtons.Right, ModifierKeys);
                if (cardGesture) { Focus(); message.Result = IntPtr.Zero; return; }
            }
            if (cardGesture && (message.Msg == 0x0200 || message.Msg == 0x0202))
            {
                if (message.Msg == 0x0202) cardGesture = false;
                message.Result = IntPtr.Zero; return;
            }
            // RichEdit omits its text in the usual WinForms DrawToBitmap path.
            // Use its native formatter for print/preview, leaving interactive painting native.
            if ((message.Msg == 0x0317 || message.Msg == 0x0318) && message.WParam != IntPtr.Zero)
            {
                using (Graphics graphics = Graphics.FromHdc(message.WParam))
                {
                    graphics.Clear(BackColor);
                    int width = WordWrap ? ClientSize.Width : Math.Max(ClientSize.Width,
                        TextRenderer.MeasureText(Text, Font, new Size(1000000, int.MaxValue), TextFormatFlags.NoPrefix | TextFormatFlags.ExpandTabs).Width);
                    float x = 1440F / graphics.DpiX, y = 1440F / graphics.DpiY;
                    NativeRect rectangle = new NativeRect { Left = (int)(-HorizontalPosition * x), Top = 0,
                        Right = (int)((width - HorizontalPosition) * x), Bottom = (int)(ClientSize.Height * y) };
                    FormatRange range = new FormatRange { Hdc = message.WParam, Target = message.WParam, Area = rectangle, Page = rectangle, Start = 0, End = TextLength };
                    SendMessage(Handle, 0x0439, new IntPtr(1), ref range);
                    SendMessage(Handle, 0x0439, IntPtr.Zero, IntPtr.Zero);
                }
                message.Result = IntPtr.Zero; return;
            }
            base.WndProc(ref message);
        }
    }
}

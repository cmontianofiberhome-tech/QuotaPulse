using System;
using System.Drawing;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace QuotaPulse
{
    // Own the native icon so per-notification sound can be configured without
    // changing Windows-wide notification preferences or reflecting private fields.
    internal sealed class QuotaTrayIcon : NativeWindow, IDisposable
    {
        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        internal struct Data
        {
            public int Size;
            public IntPtr Window;
            public uint Id, Flags, Callback;
            public IntPtr Icon;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)] public string Tip;
            public uint State, StateMask;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 256)] public string Info;
            public uint Timeout;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 64)] public string Title;
            public uint InfoFlags;
            public Guid Guid;
            public IntPtr BalloonIcon;
        }
        [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
        private static extern bool Shell_NotifyIconW(uint command, ref Data data);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        private static extern uint RegisterWindowMessage(string name);
        [DllImport("user32.dll")]
        private static extern bool PostMessage(IntPtr window, uint message, IntPtr wParam, IntPtr lParam);
        [StructLayout(LayoutKind.Sequential)]
        private struct IconIdentifier
        {
            public uint Size;
            public IntPtr Window;
            public uint Id;
            public Guid Guid;
        }
        [DllImport("shell32.dll")]
        private static extern int Shell_NotifyIconGetRect(ref IconIdentifier identifier, out NativeMethods.RECT rectangle);
        internal delegate bool NotifyOperation(uint command, ref Data data);
        private readonly uint taskbarCreated = RegisterWindowMessage("TaskbarCreated");
        private readonly NotifyOperation notifyOperation;
        private bool visible, added, version4, disposed;
        private string text = "QuotaPulse";
        private Icon icon;
        public Icon Icon { get { return icon; } set { if (icon == value) return; icon = value; Update(); } }
        public ContextMenuStrip ContextMenuStrip { get; set; }
        public event MouseEventHandler MouseClick;
        public QuotaTrayIcon() : this(Shell_NotifyIconW, true) { }
        // The native-call seam lets recovery be tested without registering a real tray icon.
        internal QuotaTrayIcon(NotifyOperation operation, bool createHandle)
        {
            notifyOperation = operation;
            if (createHandle) CreateHandle(new CreateParams());
        }
        public string Text { get { return text; } set { string next = value ?? ""; if (text == next) return; text = next; Update(); } }
        public bool Visible
        {
            get { return visible; }
            set
            {
                if (disposed) return;
                visible = value;
                if (visible) Update();
                else if (added)
                {
                    var data = CreateData();
                    notifyOperation(2, ref data);
                    added = false;
                    version4 = false;
                }
            }
        }
        private Data CreateData()
        {
            return new Data { Size = Marshal.SizeOf(typeof(Data)), Window = Handle, Id = 1,
                Flags = 7 | 0x80, Callback = 0x8001, Icon = Icon == null ? IntPtr.Zero : Icon.Handle,
                Tip = text.Length > 127 ? text.Substring(0, 127) : text, Info = "", Title = "" };
        }
        private void Update()
        {
            if (!visible || disposed) return;
            var data = CreateData();
            if (added && notifyOperation(1, ref data)) return;
            added = notifyOperation(0, ref data);
            version4 = false;
            if (added)
            {
                data.Timeout = 4; // NOTIFYICONDATA's uTimeout/uVersion union.
                version4 = notifyOperation(4, ref data);
            }
        }
        public void EnsureVisible()
        {
            if (!added) Update();
        }
        internal void RecoverAfterExplorerRestart()
        {
            added = false;
            version4 = false;
            Update();
        }
        public void ShowBalloonTip(int timeout, string title, string message, ToolTipIcon icon, bool sound)
        {
            Update();
            if (disposed || !visible || !added)
                throw new InvalidOperationException("The QuotaPulse notification icon is unavailable.");
            var data = CreateData();
            data.Flags = 16; data.Timeout = (uint)timeout;
            title = title ?? "";
            message = message ?? "";
            data.Title = title.Length > 63 ? title.Substring(0, 63) : title;
            data.Info = message.Length > 255 ? message.Substring(0, 255) : message;
            uint iconFlags = icon == ToolTipIcon.Error ? 3u : icon == ToolTipIcon.Warning ? 2u : icon == ToolTipIcon.Info ? 1u : 0u;
            data.InfoFlags = iconFlags | 0x80u | (sound ? 0u : 0x10u);
            if (!notifyOperation(1, ref data)) throw new InvalidOperationException("Windows could not accept the reset notification.");
        }
        protected override void WndProc(ref Message message)
        {
            if ((uint)message.Msg == taskbarCreated) RecoverAfterExplorerRestart();
            if (message.Msg == 0x8001) HandleCallback(message.LParam);
            base.WndProc(ref message);
        }
        internal void HandleCallback(IntPtr callbackData)
        {
            if (disposed || !visible || !added) return;
            long packed = callbackData.ToInt64();
            if (version4 && ((packed >> 16) & 0xffff) != 1) return;
            int action = version4 ? (int)(packed & 0xffff) : (int)packed;
            if ((action == 0x7b || (!version4 && action == 0x205)) && ContextMenuStrip != null)
            {
                NativeMethods.SetForegroundWindow(Handle);
                var identifier = new IconIdentifier { Size = (uint)Marshal.SizeOf(typeof(IconIdentifier)), Window = Handle, Id = 1 };
                NativeMethods.RECT bounds;
                Point anchor = Shell_NotifyIconGetRect(ref identifier, out bounds) == 0 ? new Point(bounds.Left, bounds.Bottom) : Cursor.Position;
                ContextMenuStrip.Show(anchor);
                PostMessage(Handle, 0, IntPtr.Zero, IntPtr.Zero);
            }
            else if ((action == 0x400 || action == 0x401 || (!version4 && action == 0x202)) && MouseClick != null)
                MouseClick(this, new MouseEventArgs(MouseButtons.Left, 1, 0, 0, 0));
        }
        public void Dispose()
        {
            if (disposed) return;
            Visible = false;
            disposed = true;
            DestroyHandle();
        }
    }
}

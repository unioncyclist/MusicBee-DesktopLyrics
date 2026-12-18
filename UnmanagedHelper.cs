using System;
using System.Runtime.InteropServices;
using System.Runtime.Serialization;
using System.Text;
using System.Windows.Forms;

namespace Unmanaged
{
    public static class UnmanagedHelper
    {
        public static void SetTopMost(Form form)
        {
            // new IntPtr(-1) = HWND_TOPMOST
            if (!Unmanaged.SetWindowPos(form.Handle, new IntPtr(-1), 0, 0, 0, 0,
                Unmanaged.SetWindowPosFlags.IgnoreMove | Unmanaged.SetWindowPosFlags.IgnoreResize))
                throw new UnmanagedException($"Failed executing SetWindowPos, last error {Marshal.GetLastWin32Error()}");
        }

        /// <summary>
        /// 不抛异常的置顶（供每秒一次的"保持置顶"定时器调用）。
        /// 定时器里窗口可能已经被销毁/隐藏，异常会直接掀掉 UI 线程，所以这里必须静默失败。
        /// </summary>
        public static bool TrySetTopMost(Form form)
        {
            if (form == null || form.IsDisposed || !form.IsHandleCreated)
                return false;

            // SWP_NOMOVE | SWP_NOSIZE | SWP_NOACTIVATE | SWP_NOOWNERZORDER
            // 只调整 Z 序：不移动、不缩放、不抢焦点、不动 owner 关系。
            // 因此每秒调用一次也不会干扰 UpdateLayeredWindow 画上去的歌词位图。
            return Unmanaged.SetWindowPos(form.Handle, new IntPtr(-1), 0, 0, 0, 0,
                Unmanaged.SetWindowPosFlags.IgnoreMove
                | Unmanaged.SetWindowPosFlags.IgnoreResize
                | Unmanaged.SetWindowPosFlags.DoNotActivate
                | Unmanaged.SetWindowPosFlags.DoNotChangeOwnerZOrder);
        }
    }

    public static class Unmanaged
    {
        /// <summary>GW_HWNDPREV：取 Z 序中位于指定窗口"上方"的窗口。</summary>
        public const uint GW_HWNDPREV = 3;

        [DllImport("user32.dll")]
        public static extern bool ReleaseCapture();

        [DllImport("user32.dll", CharSet = CharSet.Auto)]
        public static extern IntPtr SendMessage(IntPtr hWnd, int msg, IntPtr wParam, StringBuilder lParam);

        [DllImport("user32.dll", SetLastError=true)]
        public static extern bool SetWindowPos(IntPtr hWnd, IntPtr hWndInsertAfter, int x, int y, int cx, int cy, SetWindowPosFlags uFlags);

        [DllImport("user32.dll", SetLastError = true)]
        public static extern IntPtr GetWindow(IntPtr hWnd, uint uCmd);

        [DllImport("user32.dll")]
        public static extern bool IsWindowVisible(IntPtr hWnd);

        [DllImport("user32.dll", SetLastError = true)]
        public static extern bool GetWindowRect(IntPtr hWnd, out WindowRect lpRect);

        [DllImport("user32.dll")]
        internal static extern bool GetClientRect(IntPtr hwnd, ref RECT lpRect);

        [Flags]
        public enum SetWindowPosFlags : uint
        {
            AsynchronousWindowPosition = 0x4000,
            DeferErase = 0x2000,
            DrawFrame = 0x0020,
            FrameChanged = 0x0020,
            HideWindow = 0x0080,
            DoNotActivate = 0x0010,
            DoNotCopyBits = 0x0100,
            IgnoreMove = 0x0002,
            DoNotChangeOwnerZOrder = 0x0200,
            DoNotRedraw = 0x0008,
            DoNotReposition = 0x0200,
            DoNotSendChangingEvent = 0x0400,
            IgnoreResize = 0x0001,
            IgnoreZOrder = 0x0004,
            ShowWindow = 0x0040,
        }
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct WindowRect
    {
        public int Left;
        public int Top;
        public int Right;
        public int Bottom;
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct RECT
    {
        internal int left;
        internal int top;
        internal int right;
        internal int bottom;
    }

    public enum Bool
    {
        False = 0,
        True
    };

    public class UnmanagedException : Exception
    {
        public UnmanagedException()
        {
        }

        public UnmanagedException(string message) : base(message)
        {
        }

        public UnmanagedException(string message, Exception innerException) : base(message, innerException)
        {
        }

        protected UnmanagedException(SerializationInfo info, StreamingContext context) : base(info, context)
        {
        }
    }
}

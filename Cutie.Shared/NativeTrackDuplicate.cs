using ScriptPortal.Vegas;
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;

namespace Cutie.Shared
{
    internal sealed class NativeTrackDuplicate
    {
        [UnmanagedFunctionPointer(CallingConvention.Winapi)]
        private delegate int DuplicateSelected(IntPtr view, IntPtr sourceOrNull);
        private readonly NativeTrackView _view;
        private readonly DuplicateSelected _duplicate;
        private readonly int _projectOffset;
        private NativeTrackDuplicate(NativeTrackView view, IntPtr entry, int projectOffset)
        {
            _view = view; _projectOffset = projectOffset;
            _duplicate = (DuplicateSelected)Marshal.GetDelegateForFunctionPointer(entry, typeof(DuplicateSelected));
        }
        internal static NativeTrackDuplicate Resolve(Track source)
        {
            var view = NativeTrackView.Resolve(source);
            using (var process = Process.GetCurrentProcess())
            {
                var image = new NativeImage(process.MainModule);
                var locator = new NativeDuplicateLocator(image);
                locator.Resolve(ReadCommand(image.Address(0)));
                return new NativeTrackDuplicate(view, image.Address(locator.Handler), locator.ProjectOffset);
            }
        }
        internal void Duplicate()
        {
            var view = _view.Current;
            NativeImage.RequireReadable(IntPtr.Add(view, _projectOffset), IntPtr.Size);
            NativeImage.RequireReadable(Marshal.ReadIntPtr(view, _projectOffset), 64);
            // 按当前选择执行完整处理及后处理；内部事务不能替代调用方的 UndoBlock。
            Marshal.ThrowExceptionForHR(_duplicate(view, IntPtr.Zero));
        }

        internal static int ReadCommand(IntPtr module)
        {
            // 这是经校验的资源标识，不是写死的命令号或函数地址。
            var title = new StringBuilder(256);
            if (LoadString(module, 16194, title, title.Capacity) == 0) throw Unsupported();
            var menu = LoadMenu(module, new IntPtr(1007));
            if (menu == IntPtr.Zero) throw Unsupported();
            try
            {
                var ids = new HashSet<int>(); FindMenu(menu, Normalize(title.ToString()), ids);
                if (ids.Count != 1) throw Unsupported();
                return ids.Single();
            }
            finally { DestroyMenu(menu); }
        }
        private static void FindMenu(IntPtr menu, string title, HashSet<int> ids)
        {
            for (int i = 0; i < GetMenuItemCount(menu); i++)
            {
                var label = new StringBuilder(512); GetMenuString(menu, (uint)i, label, label.Capacity, 0x400);
                var child = GetSubMenu(menu, i);
                if (child != IntPtr.Zero) FindMenu(child, title, ids);
                else if (Normalize(label.ToString()) == title) ids.Add(unchecked((int)GetMenuItemID(menu, i)));
            }
        }
        private static string Normalize(string text) => Regex.Replace(text, @"\(&.\)", "").Replace("&", "").Trim();
        private static NotSupportedException Unsupported() => new NotSupportedException("Cannot identify the native duplicate-track command in this VEGAS version.");
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern int LoadString(IntPtr module, uint id, StringBuilder text, int count);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern IntPtr LoadMenu(IntPtr module, IntPtr id);
        [DllImport("user32.dll")] private static extern bool DestroyMenu(IntPtr menu);
        [DllImport("user32.dll")] private static extern int GetMenuItemCount(IntPtr menu);
        [DllImport("user32.dll")] private static extern IntPtr GetSubMenu(IntPtr menu, int position);
        [DllImport("user32.dll")] private static extern uint GetMenuItemID(IntPtr menu, int position);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern int GetMenuString(IntPtr menu, uint item, StringBuilder text, int count, uint flags);
    }
}

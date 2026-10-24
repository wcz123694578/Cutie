using ScriptPortal.Vegas;
using System;
using System.Runtime.InteropServices;

namespace Cutie.Shared
{
    internal sealed class NativeTrackMove
    {
        [UnmanagedFunctionPointer(CallingConvention.Winapi)]
        private delegate int Reorder(IntPtr view, int insertionGap, int mode);
        private readonly NativeTrackView _view;
        private readonly Reorder _move;
        private NativeTrackMove(NativeTrackView view)
        {
            _view = view;
            _move = (Reorder)Marshal.GetDelegateForFunctionPointer(view.MoveEntry, typeof(Reorder));
        }
        internal static NativeTrackMove Resolve(Track track) => new NativeTrackMove(NativeTrackView.Resolve(track));
        internal void Move(int gap) => Marshal.ThrowExceptionForHR(_move(_view.Current, gap, 1));
    }
}
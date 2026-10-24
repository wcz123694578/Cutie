using ScriptPortal.Vegas;
using System;
using System.Linq;

namespace Cutie.Shared
{
    public static class TrackDuplicator
    {
        private delegate Track DuplicateCall(Project project, Track source, int index);
        private static readonly DuplicateCall Copy = ApiCompatibility.Resolve<DuplicateCall>(
            "DuplicateTrack", DuplicateLegacy);
        private static NativeTrackDuplicate _native;

        /// <summary>复制单条平铺轨道到源轨道后面，保留原轨道及事件的选择。</summary>
        /// <remarks>在 VEGAS UI 线程、调用方的 UndoBlock 内调用，与移动轨道一致。</remarks>
        public static Track Duplicate(Project project, int trackIndex)
        {
            if (project == null) throw new ArgumentNullException(nameof(project));
            if (trackIndex < 0 || trackIndex >= project.Tracks.Count) throw new ArgumentOutOfRangeException(nameof(trackIndex));
            // 首版沿用 demo 的已限定范围，不把复杂分组或嵌套的未验证行为暴露为成功。
            if (project.TrackGroups.Count != 0 || project.Tracks.OfType<VideoTrack>().Any(t => t.CompositeNestingLevel != 0))
                throw new NotSupportedException("Track duplication currently requires flat tracks without track groups.");
            var tracks = project.Tracks.ToArray();
            var selected = tracks.Select(t => t.Selected).ToArray();
            var events = tracks.SelectMany(t => t.Events).ToArray();
            var eventSelection = events.Select(e => e.Selected).ToArray();
            var source = tracks[trackIndex];
            try
            {
                var result = Copy(project, source, trackIndex + 1);
                var expected = tracks.ToList();
                if (result == null || tracks.Contains(result)) throw new InvalidOperationException("VEGAS did not return an independent track copy.");
                expected.Insert(trackIndex + 1, result);
                if (!expected.SequenceEqual(project.Tracks)) throw new InvalidOperationException("VEGAS returned an unexpected track order after duplication.");
                return result;
            }
            finally
            {
                foreach (var added in project.Tracks.Except(tracks))
                {
                    added.Selected = false;
                    foreach (TrackEvent e in added.Events) e.Selected = false;
                }
                for (int i = 0; i < tracks.Length; i++) tracks[i].Selected = selected[i];
                for (int i = 0; i < events.Length; i++) events[i].Selected = eventSelection[i];
            }
        }

        private static Track DuplicateLegacy(Project project, Track source, int index)
        {
            // 先完成解析，随后才临时改变选择并进入宿主完整复制流程。
            var native = _native ?? (_native = NativeTrackDuplicate.Resolve(source));
            foreach (Track track in project.Tracks) track.Selected = track.Equals(source);
            if (!source.Selected || project.Tracks.Count(t => t.Selected) != 1)
                throw new InvalidOperationException("Cannot isolate the source track selection.");
            native.Duplicate();
            if (project.Tracks.Count <= index) throw new InvalidOperationException("VEGAS did not create a track copy.");
            return project.Tracks[index];
        }
    }
}

using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using Gi.Entities.Presentation;

namespace Gi.Entities.Editor
{
    public sealed class GiRecorderModel : IDisposable
    {
        private readonly List<GiTileDiff> _diff = new List<GiTileDiff>();
        private GiReplay _replay;
        private GiRecorder _recorder;
        private int _replayTick;

        public string EcsWorld { get; private set; }

        public byte GiWorldId { get; private set; }

        public bool HasWorld { get; private set; }

        public string Message { get; internal set; } = string.Empty;

        public GiReplay Replay => _replay;

        public int ReplayTick => _replayTick;

        public IReadOnlyList<GiTileDiff> Diff => _diff;

        public bool Recording => HasWorld && GiRecorderGate.IsRecording(GiWorldId);

        public void Select(string ecsWorld)
        {
            DropReplay();
            _recorder = null;
            EcsWorld = ecsWorld;
            var info = ecsWorld == null ? null : GiInspectorBoard.Find(ecsWorld);
            HasWorld = info != null && info.Alive;
            GiWorldId = HasWorld ? info.GiWorld : (byte)0;
            Message = HasWorld ? string.Empty : "No Gi world is running.";
        }

        public void SetRecording(bool on)
        {
            GiDebugConfig.Record.Data = on;
        }

        public bool TryStatus(out int ticks, out int first, out int last, out long bytes)
        {
            ticks = 0;
            first = 0;
            last = 0;
            bytes = 0;
            if (!HasWorld) return false;

            GiRuntime.CompleteAll();
            _recorder = GiRecorderGate.Find(GiWorldId);
            if (_recorder == null || !_recorder.TryWindow(out first, out last)) return false;

            ticks = _recorder.Count;
            bytes = _recorder.Bytes;
            return true;
        }

        public bool ReplayTo(int tick)
        {
            DropReplay();
            if (!HasWorld) return false;

            GiRuntime.CompleteAll();
            _recorder = GiRecorderGate.Find(GiWorldId);
            if (_recorder == null || !_recorder.TryWindow(out var first, out var last))
            {
                Message = "Nothing is recorded.";
                return false;
            }

            tick = Math.Max(first, Math.Min(last, tick));
            if (!_recorder.TryPlan(tick, tick, out var keyframe, out var ticks))
            {
                Message = "The tick is outside the recorded window.";
                return false;
            }

            if (!GiReplay.TryCreate(_recorder.Profile, out _replay, out var status))
            {
                Message = "The profile does not build: " + status + ".";
                return false;
            }

            var restored = _replay.Restore(keyframe);
            var matched = restored;
            foreach (var record in ticks) matched &= _replay.Step(record);
            _replayTick = ticks.Count == 0 ? keyframe.Tick : ticks[ticks.Count - 1].Tick;
            Message = !restored
                ? "The keyframe at tick " + keyframe.Tick + " does not rebuild the field it was taken from."
                : matched ? "Replayed to tick " + _replayTick + "; every hash matches." : "The replay diverges from the recorded hashes.";
            return matched;
        }

        public int CompareWithLive()
        {
            _diff.Clear();
            if (!HasWorld) return 0;

            GiRuntime.CompleteAll();
            _recorder = GiRecorderGate.Find(GiWorldId);
            if (_recorder == null)
            {
                Message = "Nothing is recorded.";
                return 0;
            }

            if (!_recorder.TryWindow(out _, out var last))
            {
                Message = "Nothing is recorded.";
                return 0;
            }

            if (_replay == null || _replayTick != last)
                if (!ReplayTo(last))
                    if (_replay == null)
                        return 0;

            GiRuntime.CompleteAll();
            _replay.Diff(_recorder.Hashes, _diff);
            if (_diff.Count > 0) Message = _diff.Count + " tiles differ from the recording at tick " + last + ".";
            else if (_replay.Status == GiReplayStatus.Matching || _replay.Status == GiReplayStatus.Ready)
                Message = "Replay matches the recording at tick " + last + ".";
            else Message = "The replay diverged while verifying the recording through tick " + last + ".";
            return _diff.Count;
        }

        public GiExportStatus Export(string folder, int fromTick, int toTick, out string path)
        {
            return WriteExport(folder, null, false, fromTick, toTick, out path);
        }

        internal void ExportTo(string path, bool replace, int fromTick, int toTick)
        {
            WriteExport(null, path, replace, fromTick, toTick, out _);
        }

        private GiExportStatus WriteExport(string folder, string destination, bool replace, int fromTick, int toTick, out string path)
        {
            path = null;
            if (!TryStatus(out _, out var first, out var last, out _))
            {
                Message = "Nothing is recorded.";
                return GiExportStatus.EmptyRange;
            }

            if (fromTick < first || toTick > last || fromTick > toTick)
            {
                Message = "Choose ticks from " + first + " to " + last + ".";
                return GiExportStatus.EmptyRange;
            }

            if (!_recorder.TryPlan(fromTick, toTick, out var keyframe, out var ticks))
            {
                Message = "Cannot export the chosen ticks.";
                return GiExportStatus.EmptyRange;
            }

            if (ticks.Count == 0)
            {
                Message = "Choose an end tick after keyframe tick " + keyframe.Tick + ", or record more ticks.";
                return GiExportStatus.EmptyRange;
            }

            if (destination == null)
            {
                var suggestedName = "Recorded_Range_" + keyframe.Tick.ToString(CultureInfo.InvariantCulture) + "_" +
                                    toTick.ToString(CultureInfo.InvariantCulture);
                destination = Path.GetFullPath(Path.Combine(folder, AvailableName(folder, suggestedName, "cs") + ".cs"));
            }

            var name = Path.GetFileNameWithoutExtension(destination);
            if (name.StartsWith("Recorded_", StringComparison.Ordinal)) name = name.Substring("Recorded_".Length);
            var status = GiStreamExport.Write(name, _recorder.Profile, keyframe, ticks, out var text);
            if (status != GiExportStatus.Exported)
            {
                Message = "Cannot export: " + status + ".";
                return status;
            }

            if (folder != null) Directory.CreateDirectory(folder);
            WriteFile(destination, new UTF8Encoding(false).GetBytes(text), replace);
            path = destination;
            Message = "Exported test to " + path + ".";
            return status;
        }

        public bool Save(string path)
        {
            return Save(path, false);
        }

        internal bool Save(string path, bool replace)
        {
            if (!TryStatus(out _, out _, out _, out _))
            {
                Message = "Nothing is recorded.";
                return false;
            }

            if (!replace && File.Exists(path))
            {
                Message = "A file already exists at " + Path.GetFullPath(path) + ".";
                return false;
            }

            WriteFile(path, GiRecordingCodec.Encode(_recorder.Export()), replace);
            Message = "Saved recording to " + Path.GetFullPath(path) + ".";
            return true;
        }

        internal static string AvailableName(string folder, string name, string extension)
        {
            var available = name;
            for (var suffix = 2; File.Exists(Path.Combine(folder, available + "." + extension)); suffix++)
                available = name + "_" + suffix.ToString(CultureInfo.InvariantCulture);
            return available;
        }

        internal static void WriteFile(string path, byte[] contents, bool replace)
        {
            var folder = Path.GetDirectoryName(Path.GetFullPath(path));
            var temporary = Path.Combine(folder, "." + Guid.NewGuid().ToString("N") + ".tmp");
            try
            {
                using (var stream = new FileStream(temporary, FileMode.CreateNew, FileAccess.Write))
                    stream.Write(contents, 0, contents.Length);

                if (replace && File.Exists(path)) File.Replace(temporary, path, null);
                else File.Move(temporary, path);
            }
            finally
            {
                if (File.Exists(temporary)) File.Delete(temporary);
            }
        }

        public static bool TryLoad(string path, out GiRecordingData data)
        {
            data = null;
            return File.Exists(path) && GiRecordingCodec.TryDecode(File.ReadAllBytes(path), out data);
        }

        public bool ReplayFile(GiRecordingData data)
        {
            DropReplay();
            if (data.Keyframes.Count == 0 || data.Ticks.Count == 0 || !GiReplay.TryCreate(data.Profile, out _replay, out _)) return false;

            var keyframe = data.Keyframes[0];
            var matched = _replay.Restore(keyframe);
            foreach (var record in data.Ticks)
            {
                if (record.Tick <= keyframe.Tick) continue;

                matched &= _replay.Step(record);
                _replayTick = record.Tick;
            }

            Message = matched ? "The file replays to tick " + _replayTick + "; every hash matches." : "The file diverges when replayed.";
            return matched;
        }

        public void Dispose()
        {
            DropReplay();
        }

        private void DropReplay()
        {
            _replay?.Dispose();
            _replay = null;
            _diff.Clear();
            _replayTick = 0;
        }
    }
}

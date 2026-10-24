using Cutie.Shared;
using System;
using System.IO;
using System.Linq;
using System.Linq.Expressions;
using System.Reflection;
using System.Runtime.InteropServices;

internal static class NativeCompatibilityTests
{
    internal static void Run(string[] hosts)
    {
        int fallbackCalls = 0;
        Func<FakeApi, int, string> fallback = (host, n) => { fallbackCalls++; return "legacy"; };
        var modern = ApiCompatibility.Resolve<Func<FakeApi, int, string>>("Query", fallback);
        Equal("value:4", modern(new FakeApi(), 4)); Equal(0, fallbackCalls);
        var missing = ApiCompatibility.Resolve<Func<FakeApi, int, string>>("Missing", fallback);
        Equal("legacy", missing(new FakeApi(), 1)); Equal(1, fallbackCalls);
        var hidden = ApiCompatibility.Resolve<Func<FakeApi, int, string>>("Hidden", fallback);
        Equal(true, ReferenceEquals(hidden, fallback));
        var wrong = ApiCompatibility.Resolve<Func<FakeApi, int, long>>("Query", (host, n) => -1);
        Equal(-1L, wrong(new FakeApi(), 0));
        var failing = ApiCompatibility.Resolve<Func<FakeApi, int, string>>("Fail", fallback);
        Throws<InvalidOperationException>(() => failing(new FakeApi(), 0)); Equal(1, fallbackCalls);
        Throws<ArgumentException>(() => ApiCompatibility.Resolve<Func<int>>("Query", () => 0));
        Throws<ArgumentNullException>(() => TrackMover.Move(null, 0, 1, 0));
        Throws<ArgumentNullException>(() => TrackDuplicator.Duplicate(null, 0));
        Console.WriteLine("PASS generic API dispatch: public/missing/hidden/signature mismatch/exception without retry");

        if (hosts.Length == 0)
        {
            Console.WriteLine("SKIP native image checks: pass VEGAS 18 and 2026 executable paths to enable them."); return;
        }
        if (hosts.Length != 2) throw new ArgumentException("Expected executable paths for VEGAS 18 and 2026.");
        CheckHost(hosts[0], false, 0x6C6170, 0x3576A0, 0x1172F20);
        CheckHost(hosts[1], true, 0x48BF30, 0x3A0680, 0xCDD9B0);
    }

    private static void CheckHost(string executable, bool hasPublicApi, uint wrapper, uint move, uint slot)
    {
        var sdk = Assembly.LoadFile(Path.Combine(Path.GetDirectoryName(executable), "ScriptPortal.Vegas.dll"));
        var project = sdk.GetType("ScriptPortal.Vegas.Project", true);
        var track = sdk.GetType("ScriptPortal.Vegas.Track", true);
        var signature = typeof(Func<,,,>).MakeGenericType(project, track, typeof(int), track);
        var inputs = new[] { Expression.Parameter(project), Expression.Parameter(track), Expression.Parameter(typeof(int)) };
        var fallback = Expression.Lambda(signature, Expression.Default(track), inputs).Compile();
        var method = typeof(ApiCompatibility).GetMethod("Resolve").MakeGenericMethod(signature);
        var selected = (Delegate)method.Invoke(null, new object[] { "DuplicateTrack", fallback });
        Equal(hasPublicApi, !ReferenceEquals(selected, fallback));

        var resource = LoadLibraryEx(executable, IntPtr.Zero, 0x22);
        if (resource == IntPtr.Zero) throw new Exception("Cannot open native resources.");
        int command;
        try { command = NativeTrackDuplicate.ReadCommand(resource); Equal(32378, command); }
        finally { FreeLibrary(resource); }

        using (var mapped = new MappedImage(executable))
        {
            var image = mapped.Image;
            var anchor = NativeTrackView.FindCall(image.ReadFunction(wrapper), wrapper);
            Equal(move, anchor.Function); Equal(slot, anchor.ViewSlot);
            var truncated = new byte[] { 0x0f };
            Throws<NotSupportedException>(() => NativeTrackView.FindCall(truncated, 0));
            var locator = new NativeDuplicateLocator(image);
            if (hasPublicApi) Throws<NotSupportedException>(() => locator.Resolve(command));
            else
            {
                locator.Resolve(command);
                Equal(0x2985E0u, locator.Handler); Equal(0x82BCE0u, locator.CloneCore);
                Equal(0x34F480u, locator.Dispatcher); Equal(0x1958, locator.ProjectOffset);
                Throws<NotSupportedException>(() => new NativeDuplicateLocator(image).Resolve(command + 1));
                var bytes = image.ReadLogicalFunction(locator.CloneCore);
                int changed = 0;
                for (int i = 0; i + 5 <= bytes.Length; i++)
                    if (bytes[i] == 0xBA && bytes[i + 1] == 0xA3 && bytes[i + 2] == 0x42 && bytes[i + 3] == 0 && bytes[i + 4] == 0)
                    { Marshal.WriteByte(image.Address(locator.CloneCore + (uint)i + 1), 0xA4); changed++; }
                Equal(2, changed);
                Throws<NotSupportedException>(() => new NativeDuplicateLocator(image).Resolve(command));
            }
        }
        Console.WriteLine("PASS " + Path.GetFileName(executable) + ": API dispatch, menu lookup, move anchor, duplicate locator/rejection; no native call executed");
    }

    // 将磁盘 PE 映射成只供解析的内存图像，不加载或启动 VEGAS，不执行其中的代码。
    private sealed class MappedImage : IDisposable
    {
        private IntPtr _memory;
        internal NativeImage Image { get; }
        internal MappedImage(string path)
        {
            var file = File.ReadAllBytes(path); int pe = BitConverter.ToInt32(file, 0x3c), optional = pe + 24;
            var mapped = new byte[BitConverter.ToInt32(file, optional + 56)];
            Buffer.BlockCopy(file, 0, mapped, 0, BitConverter.ToInt32(file, optional + 60));
            int sections = optional + BitConverter.ToUInt16(file, pe + 20);
            for (int i = 0; i < BitConverter.ToUInt16(file, pe + 6); i++)
            {
                int p = sections + i * 40;
                Buffer.BlockCopy(file, BitConverter.ToInt32(file, p + 20), mapped,
                    BitConverter.ToInt32(file, p + 12), BitConverter.ToInt32(file, p + 16));
            }
            _memory = Marshal.AllocHGlobal(mapped.Length);
            try { Marshal.Copy(mapped, 0, _memory, mapped.Length); Image = new NativeImage(_memory, mapped.Length); }
            catch { Dispose(); throw; }
        }
        public void Dispose() { if (_memory != IntPtr.Zero) { Marshal.FreeHGlobal(_memory); _memory = IntPtr.Zero; } }
    }

    public sealed class FakeApi
    {
        public string Query(int n) => "value:" + n;
        public string Query(string n) => n;
        private string Hidden(int n) => "hidden";
        public string Fail(int n) => throw new InvalidOperationException("Public API failed");
    }
    private static void Equal<T>(T expected, T actual) { if (!Equals(expected, actual)) throw new Exception("Expected " + expected + ", got " + actual); }
    private static void Throws<T>(Action action) where T : Exception { try { action(); } catch (T) { return; } throw new Exception("Expected " + typeof(T).Name); }
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] private static extern IntPtr LoadLibraryEx(string file, IntPtr reserved, uint flags);
    [DllImport("kernel32.dll")] private static extern bool FreeLibrary(IntPtr module);
}

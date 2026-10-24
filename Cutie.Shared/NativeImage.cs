using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Runtime.InteropServices;

namespace Cutie.Shared
{
    /// <summary>共享的 x64 PE 读取器：校验节区、函数边界及 unwind 链，不执行代码。</summary>
    internal sealed class NativeImage
    {
        private readonly IntPtr _base;
        private readonly int _size;
        private readonly List<Section> _sections = new List<Section>();
        private readonly List<Function> _functions = new List<Function>();
        private readonly Dictionary<uint, Function> _byStart = new Dictionary<uint, Function>();
        private readonly Dictionary<uint, uint> _roots = new Dictionary<uint, uint>();
        private readonly Dictionary<Section, byte[]> _unwindSections = new Dictionary<Section, byte[]>();
        private Dictionary<uint, uint> _logicalEnds;

        internal NativeImage(ProcessModule module) : this(module.BaseAddress, module.ModuleMemorySize) { }

        internal NativeImage(IntPtr imageBase, int imageSize)
        {
            _base = imageBase; _size = imageSize;
            var pe = checked((uint)ReadInt32(0x3c));
            if ((ReadInt32(0) & 0xffff) != 0x5a4d || ReadInt32(pe) != 0x4550 ||
                (ReadInt32(pe + 4) & 0xffff) != 0x8664 || (ReadInt32(pe + 24) & 0xffff) != 0x20b)
                throw Unsupported();
            var count = (ReadInt32(pe + 4) >> 16) & 0xffff;
            var table = pe + 24 + (uint)(ReadInt32(pe + 20) & 0xffff);
            for (int i = 0; i < count; i++)
            {
                var p = table + (uint)(i * 40);
                _sections.Add(new Section { Start = U32(p + 12), Size = U32(p + 8), Flags = U32(p + 36) });
            }
            var pdata = U32(pe + 24 + 136);
            var bytes = ReadInt32(pe + 24 + 140);
            if (bytes <= 0 || bytes % 12 != 0) throw Unsupported();
            var entries = Read(pdata, bytes);
            for (uint i = 0; i < bytes; i += 12)
            {
                var f = new Function { Begin = BitConverter.ToUInt32(entries, (int)i),
                    End = BitConverter.ToUInt32(entries, (int)i + 4), Unwind = BitConverter.ToUInt32(entries, (int)i + 8) };
                if (f.End <= f.Begin || (_functions.Count > 0 && _functions[_functions.Count - 1].End > f.Begin)) throw Unsupported();
                _functions.Add(f); _byStart.Add(f.Begin, f);
            }
        }

        internal IEnumerable<Section> CodeSections => _sections.Where(s => (s.Flags & 0xA0000000) == 0x20000000);

        internal uint Rva(IntPtr pointer)
        {
            var value = pointer.ToInt64() - _base.ToInt64();
            if (value < 0 || value >= _size) throw Unsupported();
            return (uint)value;
        }

        internal IntPtr Address(uint rva, int length = 1)
        {
            if (length < 1 || (ulong)rva + (uint)length > (ulong)_size) throw Unsupported();
            return IntPtr.Add(_base, checked((int)rva));
        }

        private int ReadInt32(uint rva)
        {
            var pointer = Address(rva, 4); RequireReadable(pointer, 4); return Marshal.ReadInt32(pointer);
        }
        private uint U32(uint rva) => unchecked((uint)ReadInt32(rva));

        internal byte[] Read(uint rva, int length)
        {
            var pointer = Address(rva, length); RequireReadable(pointer, length);
            var bytes = new byte[length]; Marshal.Copy(pointer, bytes, 0, length); return bytes;
        }

        internal byte[] ReadFunction(uint start)
        {
            var end = FunctionEnd(start);
            if (end - start > 8192) throw Unsupported();
            return ReadCode(start, end);
        }

        internal uint FunctionEnd(uint start)
        {
            if (!_byStart.TryGetValue(start, out var f)) throw Unsupported();
            Address(start, checked((int)(f.End - start))); return f.End;
        }

        internal uint? ContainingRoot(uint rva)
        {
            int lo = 0, hi = _functions.Count - 1;
            while (lo <= hi)
            {
                int mid = lo + (hi - lo) / 2; var f = _functions[mid];
                if (rva < f.Begin) hi = mid - 1;
                else if (rva >= f.End) lo = mid + 1;
                else return Root(f);
            }
            return null;
        }

        internal byte[] ReadLogicalFunction(uint start)
        {
            if (_logicalEnds == null)
            {
                _logicalEnds = new Dictionary<uint, uint>();
                foreach (var group in _functions.GroupBy(Root))
                {
                    uint end = group.Key;
                    bool contiguous = true;
                    foreach (var f in group) { if (f.Begin != end) contiguous = false; end = f.End; }
                    if (contiguous) _logicalEnds.Add(group.Key, end);
                }
            }
            if (!_logicalEnds.TryGetValue(start, out var last) || last - start > 65536) throw Unsupported();
            return ReadCode(start, last);
        }

        private byte[] ReadCode(uint start, uint end)
        {
            int length = checked((int)(end - start));
            RequireSection(start, length, 0x20000000, 0x80000000); return Read(start, length);
        }

        private uint Root(Function f)
        {
            if (_roots.TryGetValue(f.Begin, out var root)) return root;
            var visited = new HashSet<uint>();
            while (true)
            {
                if (!visited.Add(f.Begin) || visited.Count > 16) throw Unsupported();
                var header = Unwind32(f.Unwind);
                if ((header & 7) != 1) throw Unsupported();
                if ((header & 0x20) == 0) { foreach (var begin in visited) _roots[begin] = f.Begin; return f.Begin; }
                var extra = (4u + 2u * ((header >> 16) & 0xff) + 3u) & ~3u;
                if (!_byStart.TryGetValue(Unwind32(f.Unwind + extra), out f)) throw Unsupported();
            }
        }

        private uint Unwind32(uint rva)
        {
            // unwind 元数据所在只读节可整段读取，避免逐字段重复查询内存页。
            // 轨道视图和工程指针不走此缓存，执行时仍然重新读取。
            var section = _sections.FirstOrDefault(s => rva >= s.Start && (ulong)rva + 4 <= (ulong)s.Start + s.Size && (s.Flags & 0xA0000000) == 0);
            if (section == null) throw Unsupported();
            if (!_unwindSections.TryGetValue(section, out var bytes))
                _unwindSections.Add(section, bytes = Read(section.Start, checked((int)section.Size)));
            return BitConverter.ToUInt32(bytes, checked((int)(rva - section.Start)));
        }

        internal void RequireSection(uint rva, int length, uint required, uint forbidden)
        {
            Address(rva, length);
            if (!_sections.Any(s => rva >= s.Start && (ulong)rva + (uint)length <= (ulong)s.Start + s.Size &&
                (s.Flags & required) == required && (s.Flags & forbidden) == 0)) throw Unsupported();
        }

        internal static void RequireReadable(IntPtr pointer, int length)
        {
            if (pointer == IntPtr.Zero || length < 1) throw Unsupported();
            while (length > 0)
            {
                if (VirtualQuery(pointer, out var memory, (UIntPtr)Marshal.SizeOf(typeof(MemoryInfo))) == UIntPtr.Zero ||
                    memory.State != 0x1000 || (memory.Protect & 0x101) != 0 || (memory.Protect & 0xEE) == 0) throw Unsupported();
                var offset = (ulong)(pointer.ToInt64() - memory.BaseAddress.ToInt64());
                if (offset >= memory.RegionSize.ToUInt64()) throw Unsupported();
                var part = (int)Math.Min((ulong)length, memory.RegionSize.ToUInt64() - offset);
                pointer = IntPtr.Add(pointer, part); length -= part;
            }
        }

        internal sealed class Section { internal uint Start, Size, Flags; }
        private sealed class Function { internal uint Begin, End, Unwind; }
        [StructLayout(LayoutKind.Sequential)]
        private struct MemoryInfo
        {
            internal IntPtr BaseAddress, AllocationBase;
            internal uint AllocationProtect;
            internal UIntPtr RegionSize;
            internal uint State, Protect, Type;
        }
        [DllImport("kernel32.dll")] private static extern UIntPtr VirtualQuery(IntPtr address, out MemoryInfo info, UIntPtr length);
        private static NotSupportedException Unsupported() => new NotSupportedException("Unsupported VEGAS native image or memory layout.");
    }
}

using Iced.Intel;
using System;
using System.Collections.Generic;
using System.Linq;

namespace Cutie.Shared
{
    /// <summary>解析旧版复制命令的完整处理入口，不调用底层流克隆函数。</summary>
    internal sealed class NativeDuplicateLocator
    {
        private readonly NativeImage _image;
        internal uint Handler { get; private set; }
        internal uint Dispatcher { get; private set; }
        internal uint CloneCore { get; private set; }
        internal int ProjectOffset { get; private set; }
        internal NativeDuplicateLocator(NativeImage image) { _image = image; }

        internal void Resolve(int commandId)
        {
            var roots = new HashSet<uint>();
            foreach (var section in _image.CodeSections)
            {
                var bytes = _image.Read(section.Start, checked((int)section.Size));
                for (int i = 0; i + 4 <= bytes.Length; i++)
                    if (BitConverter.ToUInt32(bytes, i) == (uint)commandId)
                    {
                        var root = _image.ContainingRoot(section.Start + (uint)i);
                        if (root.HasValue) roots.Add(root.Value);
                    }
            }
            var matches = new List<Tuple<uint, uint, uint, int>>();
            foreach (var root in roots)
            {
                List<Instruction> code;
                try { code = Decode(root); }
                catch (NotSupportedException) { continue; }
                for (int i = 0; i + 1 < code.Count; i++)
                {
                    var sub = code[i]; var jump = code[i + 1];
                    if (sub.Mnemonic != Mnemonic.Sub || sub.Op0Kind != OpKind.Register || !Immediate(sub, (uint)commandId) ||
                        jump.Mnemonic != Mnemonic.Je || jump.Op0Kind != OpKind.NearBranch64) continue;
                    var branch = code.FindIndex(x => x.IP == jump.NearBranchTarget);
                    if (branch < 0 || branch + 2 >= code.Count) continue;
                    var source = code[branch]; var context = code[branch + 1]; var call = code[branch + 2];
                    if (!RegisterMove(source, Register.RDX) || !RegisterMove(context, Register.RCX) || !DirectCall(call)) continue;
                    if (!code.Take(80).Any(x => RegisterMove(x, context.Op1Register) && x.Op1Register == Register.RCX) ||
                        !code.Take(80).Any(x => RegisterMove(x, sub.Op0Register) && x.Op1Register == Register.R8D)) continue;
                    if (ValidateHandler((uint)call.NearBranchTarget, out var clone, out var offset))
                        matches.Add(Tuple.Create(root, (uint)call.NearBranchTarget, clone, offset));
                }
            }
            var unique = matches.Distinct().ToArray();
            if (unique.Length != 1) throw Unsupported();
            Dispatcher = unique[0].Item1; Handler = unique[0].Item2; CloneCore = unique[0].Item3; ProjectOffset = unique[0].Item4;
        }

        private bool ValidateHandler(uint start, out uint clone, out int offset)
        {
            clone = 0; offset = 0;
            List<Instruction> code;
            try { code = Decode(start); }
            catch (NotSupportedException) { return false; }
            var view = code.Take(30).Where(x => x.Mnemonic == Mnemonic.Mov && x.Op0Kind == OpKind.Register &&
                x.Op1Kind == OpKind.Register && x.Op1Register == Register.RCX).ToArray();
            if (view.Length != 1) return false;
            var project = code.Take(45).Where(x => x.Mnemonic == Mnemonic.Mov && x.Op0Kind == OpKind.Register &&
                x.Op1Kind == OpKind.Memory && x.MemoryBase == view[0].Op0Register && x.MemoryIndex == Register.None &&
                x.MemoryDisplacement64 >= 0x100 && x.MemoryDisplacement64 < 0x4000 && x.MemoryDisplacement64 % 8 == 0).ToArray();
            if (project.Length != 1 || !code.Take(45).Any(x => RegisterMove(x, Register.RBX) && x.Op1Register == Register.RDX) ||
                !code.Any(x => x.Mnemonic == Mnemonic.Test && x.Op0Register == Register.RBX && x.Op1Register == Register.RBX)) return false;
            var calls = new List<uint>();
            for (int i = 0; i < code.Count; i++)
            {
                if (!DirectCall(code[i])) continue;
                var before = code.Skip(Math.Max(0, i - 12)).Take(Math.Min(i, 12)).ToArray();
                if (before.Any(x => x.Mnemonic == Mnemonic.Lea && x.Op0Register == Register.R8 && x.MemoryBase == Register.RSP) &&
                    before.Any(x => RegisterMove(x, Register.RCX) && x.Op1Register == project[0].Op0Register) &&
                    before.Any(x => RegisterMove(x, Register.RDX))) calls.Add((uint)code[i].NearBranchTarget);
            }
            var clones = calls.GroupBy(x => x).Where(g => g.Count() == 2).Select(g => g.Key).Where(ValidateClone).ToArray();
            if (clones.Length != 1) return false;
            clone = clones[0]; offset = checked((int)project[0].MemoryDisplacement64); return true;
        }

        private bool ValidateClone(uint start)
        {
            List<Instruction> code;
            try { code = Decode(start); }
            catch (NotSupportedException) { return false; }
            // 同时验证名称资源、流虚调用和输出对象写回，拒绝仅凭单条指令命中的候选。
            return code.Any(x => x.Mnemonic == Mnemonic.Mov && Immediate(x, 0x42a3)) &&
                code.Any(x => x.FlowControl == FlowControl.IndirectCall && x.Op0Kind == OpKind.Memory && x.MemoryDisplacement64 == 0x28) &&
                code.Any(x => x.Mnemonic == Mnemonic.Mov && x.Op0Kind == OpKind.Memory && x.MemoryBase == Register.R15 &&
                    x.MemoryDisplacement64 == 0 && x.Op1Register == Register.RAX) &&
                code.Count(DirectCall) >= 7 && code.Last().FlowControl == FlowControl.Return;
        }

        private List<Instruction> Decode(uint start)
        {
            var bytes = _image.ReadLogicalFunction(start);
            var decoder = Decoder.Create(64, bytes, start);
            var code = new List<Instruction>();
            while (decoder.IP < (ulong)start + (uint)bytes.Length)
            {
                var instruction = decoder.Decode();
                if (instruction.IsInvalid || instruction.NextIP > (ulong)start + (uint)bytes.Length) throw Unsupported();
                code.Add(instruction);
                // 当前支持布局只有一个共享返回；后面的内联 switch 表不能作为指令解码。
                if (instruction.FlowControl == FlowControl.Return) break;
            }
            return code;
        }
        private static bool DirectCall(Instruction i) => i.FlowControl == FlowControl.Call && i.Op0Kind == OpKind.NearBranch64;
        private static bool RegisterMove(Instruction i, Register dest) => i.Mnemonic == Mnemonic.Mov && i.Op0Kind == OpKind.Register && i.Op0Register == dest && i.Op1Kind == OpKind.Register;
        private static bool Immediate(Instruction i, uint n) => (i.Op1Kind == OpKind.Immediate32 && i.Immediate32 == n) || (i.Op1Kind == OpKind.Immediate8to32 && i.Immediate8to32 == n);
        private static NotSupportedException Unsupported() => new NotSupportedException("Cannot uniquely resolve the complete native track duplicate entry for this VEGAS version.");
    }
}

using Iced.Intel;
using ScriptPortal.Vegas;
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Reflection;
using System.Runtime.InteropServices;

namespace Cutie.Shared
{
    // 移动与复制共用的 COM 槽位锚点；只保存代码和全局指针槽，不缓存工程对象。
    internal sealed class NativeTrackView
    {
        internal readonly IntPtr MoveEntry;
        private readonly IntPtr _slot;
        private NativeTrackView(IntPtr moveEntry, IntPtr slot) { MoveEntry = moveEntry; _slot = slot; }
        internal IntPtr Current
        {
            get { var view = Marshal.ReadIntPtr(_slot); NativeImage.RequireReadable(view, 64); return view; }
        }
        internal static NativeTrackView Resolve(Track track)
        {
            if (IntPtr.Size != 8) throw Unsupported();
            var assembly = typeof(Track).Assembly;
            var contract = assembly.GetType("ScriptPortal.Vegas.ITrackCOM");
            var getter = typeof(Track).GetMethod("GetCOM", BindingFlags.Instance | BindingFlags.NonPublic);
            var method = contract?.GetMethod("InsertTrackIntoGroup");
            if (getter == null || method == null || method.ReturnType != typeof(int) ||
                !method.GetParameters().Select(p => p.ParameterType).SequenceEqual(
                    new[] { typeof(uint), typeof(uint), typeof(int) }))
                throw Unsupported();

            var slot = Marshal.GetComSlotForMethodInfo(method);
            if (slot < 3 || slot > 4096) throw Unsupported();
            var com = getter.Invoke(track, null);
            var pointer = Marshal.GetComInterfaceForObject(com, contract);
            IntPtr entry;
            try
            {
                var table = Marshal.ReadIntPtr(pointer);
                NativeImage.RequireReadable(table, checked((slot + 1) * IntPtr.Size));
                entry = Marshal.ReadIntPtr(table, slot * IntPtr.Size);
            }
            finally
            {
                Marshal.Release(pointer);
            }

            using (var process = Process.GetCurrentProcess())
            {
                var image = new NativeImage(process.MainModule);
                var wrapper = image.Rva(entry);
                var visited = new HashSet<uint>();
                for (var hop = 0; ; hop++)
                {
                    if (hop == 5 || !visited.Add(wrapper)) throw Unsupported();
                    var first = Decoder.Create(64, image.Read(wrapper, 15), wrapper).Decode();
                    if (first.FlowControl != FlowControl.UnconditionalBranch) break;
                    if (first.Op0Kind != OpKind.NearBranch64) throw Unsupported();
                    wrapper = checked((uint)first.NearBranchTarget);
                }

                var code = image.ReadFunction(wrapper);
                var call = FindCall(code, wrapper);
                image.FunctionEnd(call.Function);
                image.RequireSection(call.Function, 1, 0x20000000, 0x80000000);
                image.RequireSection(call.ViewSlot, 8, 0x80000000, 0x20000000);
                if (call.ViewSlot % 8 != 0) throw Unsupported();
                return new NativeTrackView(image.Address(call.Function), image.Address(call.ViewSlot));
            }
        }

        internal struct CallSite
        {
            internal uint Function;
            internal uint ViewSlot;
        }

        internal static CallSite FindCall(byte[] bytes, uint address)
        {
            var decoder = Decoder.Create(64, bytes, address);
            var code = new List<Instruction>();
            var end = (ulong)address + (uint)bytes.Length;
            while (decoder.IP < end)
            {
                var instruction = decoder.Decode();
                if (instruction.IsInvalid || instruction.NextIP > end) throw Unsupported();
                code.Add(instruction);
            }

            var boundaries = new HashSet<ulong>(code.Select(i => i.IP));
            foreach (var instruction in code)
            {
                if ((instruction.FlowControl == FlowControl.ConditionalBranch ||
                    instruction.FlowControl == FlowControl.UnconditionalBranch) &&
                    (instruction.Op0Kind != OpKind.NearBranch64 || !boundaries.Contains(instruction.NearBranchTarget)))
                    throw Unsupported();
                if (instruction.FlowControl == FlowControl.IndirectBranch ||
                    instruction.FlowControl == FlowControl.Exception || instruction.FlowControl == FlowControl.Interrupt)
                    throw Unsupported();
            }
            if (code.Count == 0 || code[code.Count - 1].FlowControl != FlowControl.Return ||
                code.Count(i => i.FlowControl == FlowControl.Return) != 1)
                throw Unsupported();

            var matches = new List<CallSite>();
            for (var i = 3; i < code.Count; i++)
            {
                var view = code[i - 3];
                var mode = code[i - 2];
                var gap = code[i - 1];
                var call = code[i];
                if (view.Mnemonic != Mnemonic.Mov || view.Op0Register != Register.RCX || !view.IsIPRelativeMemoryOperand ||
                    !RegisterMove(mode, Register.R8D) || !RegisterMove(gap, Register.EDX) ||
                    call.FlowControl != FlowControl.Call || call.Op0Kind != OpKind.NearBranch64)
                    continue;

                var source = mode.Op1Register;
                var before = code.Take(i - 3).ToArray();
                if (!before.Any(p => p.Mnemonic == Mnemonic.Xor && p.Op0Register == source && p.Op1Register == source) ||
                    !before.Any(p => p.Mnemonic == Mnemonic.Setne && p.Op0Kind == OpKind.Register &&
                        p.Op0Register.GetFullRegister() == source.GetFullRegister()) ||
                    !before.Any(p => p.Mnemonic == Mnemonic.Add && p.Op0Register == source && Immediate(p, 3)) ||
                    !before.Any(p => p.Mnemonic == Mnemonic.Mov && p.Op0Register == source && Immediate(p, 2)))
                    continue;

                matches.Add(new CallSite
                {
                    Function = checked((uint)call.NearBranchTarget),
                    ViewSlot = checked((uint)view.IPRelativeMemoryAddress)
                });
            }
            if (matches.Count != 1) throw Unsupported();
            return matches[0];
        }

        private static bool RegisterMove(Instruction instruction, Register destination)
        {
            return instruction.Mnemonic == Mnemonic.Mov && instruction.Op0Kind == OpKind.Register &&
                instruction.Op0Register == destination && instruction.Op1Kind == OpKind.Register &&
                instruction.Op1Register.GetSize() == 4;
        }

        private static bool Immediate(Instruction instruction, uint value)
        {
            return (instruction.Op1Kind == OpKind.Immediate32 && instruction.Immediate32 == value) ||
                (instruction.Op1Kind == OpKind.Immediate8to32 && instruction.Immediate8to32 == value);
        }

        private static NotSupportedException Unsupported()
            => new NotSupportedException("Cannot resolve the native track-view entry for this VEGAS version.");
    }
}
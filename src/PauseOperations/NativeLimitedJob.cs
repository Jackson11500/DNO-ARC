using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Reflection.Emit;
using System.Runtime.ExceptionServices;
using Unity.Collections;
using Unity.Entities;
using Unity.Jobs;

namespace DnoCoop.GameAdapter
{
    // Copies only a native job's preparation method. Its job algorithm remains
    // native; the sole scheduling call gains Unity's explicit entity limit.
    // No system Update, query modification, fallback or global patch is used.
    public static class NativeLimitedJob
    {
        sealed class Instruction
        {
            public int Offset;
            public OpCode Code;
            public object Value;
        }
        static readonly Dictionary<short, OpCode> codes = typeof(OpCodes).GetFields(BindingFlags.Public | BindingFlags.Static)
            .Where(f => f.FieldType == typeof(OpCode)).Select(f => (OpCode)f.GetValue(null)).ToDictionary(o => o.Value);

        public static Func<object[], NativeArray<Entity>, object> Bind(MethodInfo original)
        {
            var body = Read(original);
            var calls = body.Where(i => i.Code == OpCodes.Call && i.Value is MethodInfo)
                .Select(i => (MethodInfo)i.Value).Where(IsSchedule).ToArray();
            if (calls.Length != 1) throw new InvalidOperationException("Expected exactly one native batch schedule: " + original);
            var source = calls[0];
            if (source.GetParameters().Length != 3 || source.GetParameters()[1].ParameterType != typeof(EntityQuery) ||
                source.GetParameters()[2].ParameterType != typeof(JobHandle) || source.ReturnType != typeof(JobHandle))
                throw new InvalidOperationException("Unexpected native schedule signature: " + source);
            var replacement = source.DeclaringType.GetMethods(BindingFlags.Public | BindingFlags.Static)
                .Single(m => m.Name == "Schedule" && m.IsGenericMethodDefinition && m.GetGenericArguments().Length == 1 &&
                    m.GetParameters().Length == 4 && m.GetParameters()[1].ParameterType == typeof(EntityQuery) &&
                    m.GetParameters()[2].ParameterType == typeof(NativeArray<Entity>) && m.GetParameters()[3].ParameterType == typeof(JobHandle))
                .MakeGenericMethod(source.GetGenericArguments());
            var clone = Clone(original, source, replacement, typeof(NativeArray<Entity>));
            return (args, limit) => {
                if (args == null || args.Length != original.GetParameters().Length + (original.IsStatic ? 0 : 1))
                    throw new ArgumentException("Native job argument count mismatch: " + original);
                var all = new object[args.Length + 1]; Array.Copy(args, all, args.Length); all[args.Length] = limit;
                try { return clone.Invoke(null, all); }
                catch (TargetInvocationException e) {
                    if (e.InnerException != null) ExceptionDispatchInfo.Capture(e.InnerException).Throw();
                    throw;
                }
            };
        }

        static bool IsSchedule(MethodInfo method)
        {
            return method.IsGenericMethod && (method.Name == "Schedule" || method.Name == "ScheduleParallel") &&
                (method.DeclaringType == typeof(JobEntityBatchExtensions) || method.DeclaringType == typeof(JobEntityBatchIndexExtensions));
        }

        // Kept independent of native execution so the IL transformation itself
        // can be tested with pure managed fixture scheduling calls.
        static DynamicMethod Clone(MethodInfo original, MethodInfo from, MethodInfo to, Type limitType)
        {
            var body = Read(original);
            if (body.Count(i => i.Code == OpCodes.Call && Object.Equals(i.Value, from)) != 1)
                throw new InvalidOperationException("Schedule replacement must be unique");
            var oldArgs = from.GetParameters().Select(p => p.ParameterType).ToArray();
            var newArgs = to.GetParameters().Select(p => p.ParameterType).ToArray();
            if (!from.IsStatic || !to.IsStatic || oldArgs.Length != 3 || newArgs.Length != 4 ||
                from.ReturnType != to.ReturnType || !oldArgs.Take(2).SequenceEqual(newArgs.Take(2)) ||
                newArgs[2] != limitType || oldArgs[2] != newArgs[3]) throw new InvalidOperationException("Invalid limited schedule overload");
            var parameters = original.GetParameters().Select(p => p.ParameterType).ToList();
            if (!original.IsStatic) parameters.Insert(0, original.DeclaringType);
            int limitIndex = parameters.Count; parameters.Add(limitType);
            var result = new DynamicMethod("DnoLimited_" + original.Name, original.ReturnType, parameters.ToArray(), original.Module, true);
            result.InitLocals = original.GetMethodBody().InitLocals;
            var il = result.GetILGenerator();
            foreach (var local in original.GetMethodBody().LocalVariables) il.DeclareLocal(local.LocalType, local.IsPinned);
            var dependency = il.DeclareLocal(oldArgs[2]);
            var labels = body.ToDictionary(i => i.Offset, i => il.DefineLabel());
            foreach (var instruction in body)
            {
                il.MarkLabel(labels[instruction.Offset]);
                if (instruction.Code == OpCodes.Call && Object.Equals(instruction.Value, from))
                {
                    il.Emit(OpCodes.Stloc, dependency); il.Emit(OpCodes.Ldarg, (short)limitIndex); il.Emit(OpCodes.Ldloc, dependency);
                    il.Emit(OpCodes.Call, to); continue;
                }
                Emit(il, instruction, labels);
            }
            return result;
        }

        static List<Instruction> Read(MethodInfo method)
        {
            if (method == null || method.ContainsGenericParameters || (!method.IsStatic && method.DeclaringType.IsValueType))
                throw new ArgumentException("Expected a closed native preparation method");
            var body = method.GetMethodBody();
            if (body == null || body.ExceptionHandlingClauses.Count != 0)
                throw new InvalidOperationException("Native job preparation has unsupported exception regions");
            var bytes = body.GetILAsByteArray(); var result = new List<Instruction>(); int at = 0;
            Type[] typeArgs = method.DeclaringType.IsGenericType ? method.DeclaringType.GetGenericArguments() : null;
            Type[] methodArgs = method.IsGenericMethod ? method.GetGenericArguments() : null;
            while (at < bytes.Length)
            {
                int offset = at; short code = bytes[at++];
                if (code == 0xfe) code = (short)(0xfe00 | bytes[at++]);
                OpCode op; if (!codes.TryGetValue(code, out op)) throw new InvalidOperationException("Unknown native IL opcode");
                object value = null; int token;
                switch (op.OperandType)
                {
                    case OperandType.InlineNone: break;
                    case OperandType.ShortInlineI: value = (sbyte)bytes[at++]; break;
                    case OperandType.InlineI: value = BitConverter.ToInt32(bytes, at); at += 4; break;
                    case OperandType.InlineI8: value = BitConverter.ToInt64(bytes, at); at += 8; break;
                    case OperandType.ShortInlineR: value = BitConverter.ToSingle(bytes, at); at += 4; break;
                    case OperandType.InlineR: value = BitConverter.ToDouble(bytes, at); at += 8; break;
                    case OperandType.ShortInlineVar: value = (int)bytes[at++]; break;
                    case OperandType.InlineVar: value = (int)BitConverter.ToUInt16(bytes, at); at += 2; break;
                    case OperandType.ShortInlineBrTarget: value = at + 1 + (sbyte)bytes[at]; at++; break;
                    case OperandType.InlineBrTarget: value = at + 4 + BitConverter.ToInt32(bytes, at); at += 4; break;
                    case OperandType.InlineSwitch:
                        int count = BitConverter.ToInt32(bytes, at); at += 4;
                        int end = checked(at + count * 4); var targets = new int[count];
                        for (int i = 0; i < count; i++) { targets[i] = end + BitConverter.ToInt32(bytes, at); at += 4; }
                        value = targets; break;
                    case OperandType.InlineString:
                        token = BitConverter.ToInt32(bytes, at); at += 4; value = method.Module.ResolveString(token); break;
                    case OperandType.InlineMethod:
                    case OperandType.InlineField:
                    case OperandType.InlineType:
                    case OperandType.InlineTok:
                        token = BitConverter.ToInt32(bytes, at); at += 4; value = method.Module.ResolveMember(token, typeArgs, methodArgs); break;
                    default: throw new InvalidOperationException("Unsupported native preparation operand: " + op.OperandType);
                }
                result.Add(new Instruction { Offset = offset, Code = op, Value = value });
            }
            return result;
        }

        static void Emit(ILGenerator il, Instruction instruction, Dictionary<int, Label> labels)
        {
            var op = instruction.Code; var value = instruction.Value;
            switch (op.OperandType)
            {
                case OperandType.InlineNone: il.Emit(op); break;
                case OperandType.ShortInlineI: il.Emit(op, (sbyte)value); break;
                case OperandType.InlineI: il.Emit(op, (int)value); break;
                case OperandType.InlineI8: il.Emit(op, (long)value); break;
                case OperandType.ShortInlineR: il.Emit(op, (float)value); break;
                case OperandType.InlineR: il.Emit(op, (double)value); break;
                case OperandType.ShortInlineVar: il.Emit(op, (byte)(int)value); break;
                case OperandType.InlineVar: il.Emit(op, (short)(int)value); break;
                case OperandType.ShortInlineBrTarget:
                    op = codes.Values.Single(o => o.Name == op.Name.Substring(0, op.Name.Length - 2));
                    il.Emit(op, labels[(int)value]); break;
                case OperandType.InlineBrTarget: il.Emit(op, labels[(int)value]); break;
                case OperandType.InlineSwitch: il.Emit(op, ((int[])value).Select(t => labels[t]).ToArray()); break;
                case OperandType.InlineString: il.Emit(op, (string)value); break;
                default:
                    if (value is MethodInfo) il.Emit(op, (MethodInfo)value);
                    else if (value is ConstructorInfo) il.Emit(op, (ConstructorInfo)value);
                    else if (value is FieldInfo) il.Emit(op, (FieldInfo)value);
                    else if (value is Type) il.Emit(op, (Type)value);
                    else throw new InvalidOperationException("Unsupported native preparation token");
                    break;
            }
        }
    }
}

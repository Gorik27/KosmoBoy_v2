using System.Reflection;
using System.Reflection.Emit;

namespace KosmoBoy.Sim.Tests;

/// <summary>
/// Читает ссылки на члены из IL методов сборки: так архитектурный тест видит,
/// к каким типам обращается расчёт, не запуская его.
/// </summary>
internal static class IlReferences
{
    private static readonly Dictionary<byte, OpCode> SingleByteOpcodes = [];
    private static readonly Dictionary<byte, OpCode> TwoByteOpcodes = [];

    static IlReferences()
    {
        foreach (var field in typeof(OpCodes).GetFields(BindingFlags.Public | BindingFlags.Static))
        {
            if (field.GetValue(null) is not OpCode opcode)
            {
                continue;
            }

            if (opcode.Size == 1)
            {
                SingleByteOpcodes[(byte)opcode.Value] = opcode;
            }
            else
            {
                TwoByteOpcodes[(byte)(opcode.Value & 0xFF)] = opcode;
            }
        }
    }

    public static IEnumerable<MemberInfo> Members(MethodBase method)
    {
        var il = method.GetMethodBody()?.GetILAsByteArray();
        if (il is null || il.Length == 0)
        {
            yield break;
        }

        var typeArguments = method.DeclaringType?.GetGenericArguments();
        var methodArguments = method.IsGenericMethod ? method.GetGenericArguments() : null;
        var offset = 0;

        while (offset < il.Length)
        {
            var opcode = ReadOpcode(il, ref offset);
            switch (opcode.OperandType)
            {
                case OperandType.InlineNone:
                    break;

                case OperandType.ShortInlineBrTarget:
                case OperandType.ShortInlineI:
                case OperandType.ShortInlineVar:
                    offset += 1;
                    break;

                case OperandType.InlineVar:
                    offset += 2;
                    break;

                case OperandType.ShortInlineR:
                case OperandType.InlineBrTarget:
                case OperandType.InlineI:
                case OperandType.InlineSig:
                case OperandType.InlineString:
                    offset += 4;
                    break;

                case OperandType.InlineI8:
                case OperandType.InlineR:
                    offset += 8;
                    break;

                case OperandType.InlineSwitch:
                    offset += 4 + (4 * BitConverter.ToInt32(il, offset));
                    break;

                case OperandType.InlineField:
                case OperandType.InlineMethod:
                case OperandType.InlineTok:
                case OperandType.InlineType:
                {
                    var token = BitConverter.ToInt32(il, offset);
                    offset += 4;
                    var member = TryResolve(method.Module, token, typeArguments, methodArguments);
                    if (member is not null)
                    {
                        yield return member;
                    }

                    break;
                }

                default:
                    throw new NotSupportedException($"Неизвестный тип операнда IL: {opcode.OperandType}.");
            }
        }
    }

    private static OpCode ReadOpcode(byte[] il, ref int offset)
    {
        var first = il[offset++];
        if (first != 0xFE)
        {
            return SingleByteOpcodes[first];
        }

        var second = il[offset++];
        return TwoByteOpcodes[second];
    }

    private static MemberInfo? TryResolve(Module module, int token, Type[]? typeArguments, Type[]? methodArguments)
    {
        try
        {
            return module.ResolveMember(token, typeArguments, methodArguments);
        }
        catch (ArgumentException)
        {
            return null;
        }
    }
}

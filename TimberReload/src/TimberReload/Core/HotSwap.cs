using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Reflection.Emit;
using HarmonyLib;

namespace TimberReload.Core
{
    /// <summary>A new build differs from the running one by more than method bodies can carry.</summary>
    public sealed class HotSwapRefusedException : Exception
    {
        public HotSwapRefusedException(string reason) : base(reason)
        {
        }
    }

    /// <summary>
    /// Hot reload: puts the method bodies of a new build into the running methods, so the running types, their objects
    /// and their static fields stay. Only possible while both builds declare exactly the same things.
    /// </summary>
    public static class HotSwap
    {
        private const BindingFlags Declared = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance
            | BindingFlags.Static | BindingFlags.DeclaredOnly;

        private static readonly Harmony Harmony = new Harmony("TimberReload.hot");
        private static readonly Dictionary<short, OpCode> Opcodes = typeof(OpCodes).GetFields()
            .Where(field => field.FieldType == typeof(OpCode)).Select(field => (OpCode)field.GetValue(null))
            .ToDictionary(opcode => opcode.Value);

        // The build whose code each running assembly has now.
        private static readonly Dictionary<Assembly, Assembly> Current = new Dictionary<Assembly, Assembly>();

        // The body each swapped method runs now.
        private static readonly Dictionary<MethodBase, MethodBase> Bodies = new Dictionary<MethodBase, MethodBase>();

        /// <summary>
        /// Swaps every method that differs; all of them or, with a <see cref="HotSwapRefusedException"/>, none.
        /// Returns how many.
        /// </summary>
        public static int Apply(IReadOnlyList<(Assembly running, Assembly next)> pairs)
        {
            var swaps = Plan(pairs);
            var before = swaps.Select(s => Bodies.TryGetValue(s.target, out var body) ? body : s.target).ToList();
            var done = 0;
            try
            {
                for (; done < swaps.Count; done++)
                {
                    Use(swaps[done].target, swaps[done].body);
                }
            }
            catch (Exception e)
            {
                for (var i = done; i >= 0; i--)
                {
                    Use(swaps[i].target, before[i]);
                }

                var reason = e.InnerException ?? e;
                throw new HotSwapRefusedException($"{Describe(swaps[done].target)} couldn't be replaced: {reason.Message}");
            }

            foreach (var (running, next) in pairs)
            {
                Current[running] = next;
            }

            return swaps.Count;
        }

        /// <summary>Checks a build against the running code without replacing any methods.</summary>
        public static int Check(IReadOnlyList<(Assembly running, Assembly next)> pairs) => Plan(pairs).Count;

        private static List<(MethodBase target, MethodBase body)> Plan(IReadOnlyList<(Assembly running, Assembly next)> pairs)
        {
            var swaps = pairs.SelectMany(pair => Plan(pair.running, pair.next)).ToList();
            foreach (var (target, _) in swaps)
            {
                var conflict = HarmonyLib.Harmony.GetPatchInfo(target)?.Transpilers.FirstOrDefault(p => p.owner != Harmony.Id);
                if (conflict != null)
                {
                    throw new HotSwapRefusedException($"{Describe(target)} already has a Harmony transpiler from {conflict.owner}");
                }
            }

            return swaps;
        }

        private static List<(MethodBase target, MethodBase body)> Plan(Assembly running, Assembly next)
        {
            var current = Current.TryGetValue(running, out var copy) ? copy : running;
            var declared = new HashSet<string>(Shape(current));
            var wanted = new HashSet<string>(Shape(next));
            if (!declared.SetEquals(wanted))
            {
                var added = wanted.Except(declared).OrderBy(l => l, StringComparer.Ordinal).FirstOrDefault();
                var line = added ?? declared.Except(wanted).OrderBy(l => l, StringComparer.Ordinal).First();
                throw new HotSwapRefusedException((added != null ? "new or changed " : "removed ") + line.Split('\t')[0]);
            }

            var now = Methods(current);
            var later = Methods(next);
            var targets = Methods(running);
            var swaps = new List<(MethodBase, MethodBase)>();
            // Compared against the code running now, but swapped on the method that was first loaded.
            foreach (var method in now)
            {
                if (Code(method.Value) == Code(later[method.Key]))
                {
                    continue;
                }

                var target = targets[method.Key];
                if (target is ConstructorInfo && target.IsStatic)
                {
                    throw new HotSwapRefusedException(
                        $"static setup of {target.DeclaringType.Name} changed, and it has already run");
                }

                if (target.IsGenericMethodDefinition || target.DeclaringType.ContainsGenericParameters)
                {
                    throw new HotSwapRefusedException($"generic code changed: {Describe(target)}");
                }

                // Back to what it was built with: no patch needed.
                var body = Code(target) == Code(later[method.Key]) ? target : later[method.Key];
                swaps.Add((target, body));
            }

            return swaps;
        }

        private static void Use(MethodBase target, MethodBase body)
        {
            Harmony.Unpatch(target, HarmonyPatchType.Transpiler, Harmony.Id);
            Bodies.Remove(target);
            if (body != target)
            {
                Bodies[target] = body;
                Harmony.Patch(target, transpiler: new HarmonyMethod(typeof(HotSwap), nameof(Replace)));
            }
        }

        // Harmony asks for the method's code: give it the new build's, speaking of the running assembly's members.
        private static IEnumerable<CodeInstruction> Replace(IEnumerable<CodeInstruction> instructions,
            ILGenerator generator, MethodBase original)
        {
            var body = Bodies[original];
            var from = body.Module.Assembly;
            var to = original.Module.Assembly;
            var code = PatchProcessor.GetOriginalInstructions(body, out _);
            var locals = body.GetMethodBody().LocalVariables
                .Select(v => generator.DeclareLocal(Map(v.LocalType, from, to), v.IsPinned)).ToArray();
            var labels = code.SelectMany(i => i.labels).Distinct()
                .ToDictionary(label => label, _ => generator.DefineLabel());
            var result = new List<CodeInstruction>();
            foreach (var instruction in code)
            {
                var opcode = instruction.opcode;
                var operand = instruction.operand;
                // Locals are declared anew above, so every way of naming one becomes the long form on the new local.
                var local = LocalIndex(opcode);
                if (local >= 0)
                {
                    opcode = opcode.Name.StartsWith("ldloc", StringComparison.Ordinal) ? OpCodes.Ldloc : OpCodes.Stloc;
                    operand = locals[local];
                }
                else if (operand is LocalVariableInfo variable)
                {
                    opcode = opcode == OpCodes.Ldloc_S ? OpCodes.Ldloc
                        : opcode == OpCodes.Stloc_S ? OpCodes.Stloc
                        : opcode == OpCodes.Ldloca_S ? OpCodes.Ldloca
                        : opcode;
                    operand = locals[variable.LocalIndex];
                }
                else
                {
                    switch (operand)
                    {
                        case Label label:
                            operand = labels[label];
                            break;
                        case Label[] many:
                            operand = many.Select(label => labels[label]).ToArray();
                            break;
                        case ParameterInfo parameter:
                            // As an argument number: in an instance method "this" is argument 0.
                            operand = parameter.Position + (original.IsStatic ? 0 : 1);
                            break;
                        case Type type:
                            operand = Map(type, from, to);
                            break;
                        case FieldInfo field:
                            operand = Map(field, from, to);
                            break;
                        case MethodBase method:
                            operand = Map(method, from, to);
                            break;
                    }
                }

                var mapped = new CodeInstruction(opcode, operand)
                {
                    labels = instruction.labels.Select(label => labels[label]).ToList(),
                    blocks = instruction.blocks.Select(block => new ExceptionBlock(block.blockType,
                        block.catchType == null ? null : Map(block.catchType, from, to))).ToList()
                };
                result.Add(mapped);
            }

            return result;
        }

        private static int LocalIndex(OpCode opcode) =>
            opcode == OpCodes.Ldloc_0 || opcode == OpCodes.Stloc_0 ? 0
            : opcode == OpCodes.Ldloc_1 || opcode == OpCodes.Stloc_1 ? 1
            : opcode == OpCodes.Ldloc_2 || opcode == OpCodes.Stloc_2 ? 2
            : opcode == OpCodes.Ldloc_3 || opcode == OpCodes.Stloc_3 ? 3
            : -1;

        // The three Map methods turn a type or member of the new build into its twin in the running assembly; anything
        // from elsewhere stays as it is.
        private static Type Map(Type type, Assembly from, Assembly to)
        {
            if (type.IsGenericParameter)
            {
                return type;
            }

            if (type.IsArray)
            {
                var element = Map(type.GetElementType(), from, to);
                return type == type.GetElementType().MakeArrayType()
                    ? element.MakeArrayType()
                    : element.MakeArrayType(type.GetArrayRank());
            }

            if (type.IsByRef)
            {
                return Map(type.GetElementType(), from, to).MakeByRefType();
            }

            if (type.IsPointer)
            {
                return Map(type.GetElementType(), from, to).MakePointerType();
            }

            if (type.IsGenericType && !type.IsGenericTypeDefinition)
            {
                return Map(type.GetGenericTypeDefinition(), from, to)
                    .MakeGenericType(type.GetGenericArguments().Select(a => Map(a, from, to)).ToArray());
            }

            return type.Assembly == from ? to.GetType(type.FullName, true) : type;
        }

        private static FieldInfo Map(FieldInfo field, Assembly from, Assembly to)
        {
            var declaring = Map(field.DeclaringType, from, to);
            if (declaring == field.DeclaringType)
            {
                return field;
            }

            if (!declaring.IsGenericType)
            {
                return declaring.GetField(field.Name, Declared);
            }

            var definition = declaring.GetGenericTypeDefinition().GetField(field.Name, Declared);
            return FieldInfo.GetFieldFromHandle(definition.FieldHandle, declaring.TypeHandle);
        }

        private static MethodBase Map(MethodBase method, Assembly from, Assembly to)
        {
            if (method is MethodInfo generic && generic.IsGenericMethod && !generic.IsGenericMethodDefinition)
            {
                var definition = (MethodInfo)Map((MethodBase)generic.GetGenericMethodDefinition(), from, to);
                return definition.MakeGenericMethod(generic.GetGenericArguments().Select(a => Map(a, from, to)).ToArray());
            }

            var type = method.DeclaringType;
            var declaring = Map(type, from, to);
            if (declaring == type)
            {
                return method;
            }

            if (type.IsArray)
            {
                var parameters = method.GetParameters().Select(p => Map(p.ParameterType, from, to)).ToArray();
                return method.IsConstructor
                    ? (MethodBase)declaring.GetConstructor(parameters)
                    : declaring.GetMethod(method.Name, parameters);
            }

            // Found on the generic definition, where both builds spell the parameters the same way.
            var open = type.IsGenericType ? type.GetGenericTypeDefinition() : type;
            var openTo = Map(open, from, to);
            var found = Members(open).Single(m => m.MetadataToken == method.MetadataToken);
            if (openTo != open)
            {
                var signature = Signature(found);
                found = Members(openTo).Single(m => Signature(m) == signature);
            }

            return declaring.IsGenericType
                ? MethodBase.GetMethodFromHandle(found.MethodHandle, declaring.TypeHandle)
                : found;
        }

        private static IEnumerable<MethodBase> Members(Type type) =>
            type.GetMethods(Declared).Cast<MethodBase>().Concat(type.GetConstructors(Declared));

        private static Dictionary<string, MethodBase> Methods(Assembly assembly) =>
            assembly.GetTypes().SelectMany(Members).ToDictionary(Describe);

        private static string Describe(MethodBase method) => Name(method.DeclaringType) + "." + Signature(method);

        private static string Signature(MethodBase method)
        {
            var generics = !method.IsGenericMethod ? ""
                : method.IsGenericMethodDefinition ? "`" + method.GetGenericArguments().Length
                : "<" + string.Join(",", method.GetGenericArguments().Select(Name)) + ">";
            var returns = method is MethodInfo info ? ":" + Name(info.ReturnType) : "";
            return $"{method.Name}{generics}({string.Join(",", method.GetParameters().Select(p => Name(p.ParameterType)))})"
                + returns;
        }

        // A type's name without its assembly, so that two builds spell it alike.
        private static string Name(Type type)
        {
            if (type.IsGenericParameter)
            {
                return (type.DeclaringMethod != null ? "!!" : "!") + type.GenericParameterPosition;
            }

            if (type.HasElementType)
            {
                var suffix = type.IsByRef ? "&" : type.IsPointer ? "*" : "[" + new string(',', type.GetArrayRank() - 1) + "]";
                return Name(type.GetElementType()) + suffix;
            }

            if (type.IsGenericType && !type.IsGenericTypeDefinition)
            {
                return Name(type.GetGenericTypeDefinition()) + "<"
                    + string.Join(",", type.GetGenericArguments().Select(Name)) + ">";
            }

            return type.FullName ?? type.Name;
        }

        // Everything a build declares, one line each: what it is, a tab, and the rest of what has to match.
        private static IEnumerable<string> Shape(Assembly assembly)
        {
            foreach (var type in assembly.GetTypes())
            {
                var name = Name(type);
                var bases = new[] { type.BaseType }.Concat(type.GetInterfaces().OrderBy(Name, StringComparer.Ordinal))
                    .Where(t => t != null).Select(Name);
                yield return $"type {name}{Marks(type.CustomAttributes)}\t{string.Join(",", bases)} {type.Attributes}";
                foreach (var field in type.GetFields(Declared))
                {
                    var constant = field.IsLiteral ? " = " + Value(field.GetRawConstantValue()) : "";
                    yield return $"field {name}.{field.Name}\t{Name(field.FieldType)} {field.Attributes}{constant}"
                        + Marks(field.CustomAttributes);
                }

                foreach (var property in type.GetProperties(Declared))
                {
                    yield return $"property {name}.{property.Name}\t{Name(property.PropertyType)}"
                        + Marks(property.CustomAttributes);
                }

                // Parameter names too: Harmony passes a patch method its arguments by them.
                foreach (var method in Members(type))
                {
                    var parameters = method.GetParameters()
                        .Select(p => $"{p.Name} {p.Attributes}{Marks(p.CustomAttributes)}");
                    yield return $"method {name}.{Signature(method)}\t[{string.Join(",", parameters)}] {method.Attributes} "
                        + method.GetMethodImplementationFlags() + Marks(method.CustomAttributes);
                }
            }
        }

        private static string Marks(IEnumerable<CustomAttributeData> attributes) =>
            string.Concat(attributes.Select(a => " @" + Name(a.AttributeType) + "("
                + string.Join(",", a.ConstructorArguments.Select(c => Value(c.Value))
                    .Concat(a.NamedArguments.Select(n => n.MemberName + "=" + Value(n.TypedValue.Value))))
                + ")"));

        private static string Value(object value)
        {
            switch (value)
            {
                case null:
                    return "null";
                case Type type:
                    return Name(type);
                case IEnumerable<CustomAttributeTypedArgument> many:
                    return "{" + string.Join(",", many.Select(a => Value(a.Value))) + "}";
                case float single:
                    return BitConverter.SingleToInt32Bits(single).ToString(CultureInfo.InvariantCulture);
                case double number:
                    return BitConverter.DoubleToInt64Bits(number).ToString(CultureInfo.InvariantCulture);
                default:
                    return Convert.ToString(value, CultureInfo.InvariantCulture);
            }
        }

        // A method's code as text, the same for two builds that do the same.
        private static string Code(MethodBase method)
        {
            var body = method.GetMethodBody();
            if (body == null)
            {
                return "";
            }

            if (method.ContainsGenericParameters)
            {
                return OpenGenericCode(method, body);
            }

            var code = PatchProcessor.GetOriginalInstructions(method, out _);
            var places = new Dictionary<Label, int>();
            for (var i = 0; i < code.Count; i++)
            {
                foreach (var label in code[i].labels)
                {
                    places[label] = i;
                }
            }

            var locals = body.LocalVariables.Select(v => Name(v.LocalType) + (v.IsPinned ? "!" : ""));
            var lines = code.Select(i =>
            {
                var operand = i.operand switch
                {
                    Label label => "@" + places[label],
                    Label[] many => string.Join(",", many.Select(label => "@" + places[label])),
                    LocalVariableInfo variable => "L" + variable.LocalIndex,
                    ParameterInfo parameter => "A" + parameter.Position,
                    FieldInfo field => $"{Name(field.DeclaringType)}.{field.Name} {Name(field.FieldType)}",
                    MethodBase called => Describe(called),
                    string text => "\"" + text,
                    var other => Value(other)
                };
                var blocks = i.blocks.Select(b => $"{b.blockType} {(b.catchType == null ? "" : Name(b.catchType))}");
                return $"{string.Join(";", blocks)} {i.opcode.Name} {operand}";
            });
            return string.Join(",", locals) + "\n" + string.Join("\n", lines);
        }

        // Harmony's IL generator needs a closed signature and closed local types. Read open generic IL
        // directly for comparison, resolving metadata operands because tokens can move between builds.
        private static string OpenGenericCode(MethodBase method, MethodBody body)
        {
            var il = body.GetILAsByteArray();
            using var reader = new BinaryReader(new MemoryStream(il));
            var typeArguments = method.DeclaringType.GetGenericArguments();
            var methodArguments = method.IsGenericMethod ? method.GetGenericArguments() : Type.EmptyTypes;
            var lines = new List<string> { body.InitLocals.ToString() };
            lines.AddRange(body.LocalVariables.Select(v => Name(v.LocalType) + (v.IsPinned ? "!" : "")));
            while (reader.BaseStream.Position < il.Length)
            {
                var first = reader.ReadByte();
                var opcode = Opcodes[first == 0xfe ? unchecked((short)(0xfe00 | reader.ReadByte())) : first];
                var operandStart = (int)reader.BaseStream.Position;
                string operand;
                switch (opcode.OperandType)
                {
                    case OperandType.InlineField:
                    case OperandType.InlineMethod:
                    case OperandType.InlineTok:
                    case OperandType.InlineType:
                        var member = method.Module.ResolveMember(reader.ReadInt32(), typeArguments, methodArguments);
                        operand = member switch
                        {
                            MethodBase called => Describe(called),
                            FieldInfo field => $"{Name(field.DeclaringType)}.{field.Name} {Name(field.FieldType)}",
                            Type type => Name(type),
                            _ => throw new HotSwapRefusedException($"unsupported IL operand in {Describe(method)}")
                        };
                        break;
                    case OperandType.InlineString:
                        var literal = method.Module.ResolveString(reader.ReadInt32());
                        operand = literal.Length + ":" + literal;
                        break;
                    case OperandType.InlineSig:
                        throw new HotSwapRefusedException($"indirect call in generic code: {Describe(method)}");
                    default:
                        var size = opcode.OperandType switch
                        {
                            OperandType.InlineNone => 0,
                            OperandType.ShortInlineBrTarget or OperandType.ShortInlineI or OperandType.ShortInlineVar => 1,
                            OperandType.InlineVar => 2,
                            OperandType.InlineBrTarget or OperandType.InlineI or OperandType.ShortInlineR => 4,
                            OperandType.InlineI8 or OperandType.InlineR => 8,
                            OperandType.InlineSwitch => 4 + 4 * reader.ReadInt32(),
                            _ => throw new HotSwapRefusedException($"unsupported IL operand in {Describe(method)}")
                        };
                        operand = Convert.ToBase64String(il, operandStart, size);
                        reader.BaseStream.Position = operandStart + size;
                        break;
                }

                lines.Add($"{opcode.Name} {operand}");
            }

            foreach (var clause in body.ExceptionHandlingClauses)
            {
                var detail = clause.Flags switch
                {
                    ExceptionHandlingClauseOptions.Clause => Name(clause.CatchType),
                    ExceptionHandlingClauseOptions.Filter => clause.FilterOffset.ToString(CultureInfo.InvariantCulture),
                    _ => ""
                };
                lines.Add($"{clause.Flags} {clause.TryOffset} {clause.TryLength} {clause.HandlerOffset} {clause.HandlerLength} {detail}");
            }

            return string.Join("\n", lines);
        }
    }
}

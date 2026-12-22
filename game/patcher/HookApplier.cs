using Mono.Cecil;
using Mono.Cecil.Cil;

namespace HmmReborn.Patcher;

/// <summary>Applies hook table rows to a game module.</summary>
sealed class HookApplier
{
    readonly PatchContext cx;
    readonly Action<string> log;

    public HookApplier(PatchContext context, Action<string> log)
    {
        cx = context;
        this.log = log;
    }

    public void Apply(HookRow row)
    {
        try
        {
            ApplyRow(row);
        }
        catch (PatchException e) when (!e.Message.StartsWith("#", StringComparison.Ordinal))
        {
            throw new PatchException($"#{row.No}: {e.Message}");
        }
    }

    void ApplyRow(HookRow row)
    {
        switch (row.Kind)
        {
            case Kind.BindReal: BindReal(row); return;
            case Kind.BindToMod: BindToMod(row); return;
        }
        if (row.Site == Site.CombatPush) { RedirectCombatPush(row); return; }
        if (row.AllGenericOverloads)
        {
            var type = cx.GameType(row.Type);
            var all = type.Methods.Where(m => m.Name == row.Method && m.HasBody && m.IsStatic && m.HasGenericParameters
                                              && m.Parameters.Count == row.ParamCount).ToList();
            if (all.Count == 0) throw new PatchException($"method not found: {row.Type}::{row.Method}");
            foreach (var m in all) ApplyTo(row, m);
            return;
        }
        ApplyTo(row, FindMethod(row));
    }

    void ApplyTo(HookRow row, MethodDefinition m)
    {
        cx.Touch(m);
        switch (row.Kind)
        {
            case Kind.Start: Start(row, m); break;
            case Kind.Arg: ReplaceArg(row, m); break;
            case Kind.Skip: Skip(row, m); break;
            case Kind.ReturnIfNotNull: ReturnIfNotNull(row, m); break;
            case Kind.ReturnIfDecided: ReturnIfDecided(row, m); break;
            case Kind.ReturnIf: ReturnIf(row, m); break;
            case Kind.Transform: Transform(row, m); break;
            case Kind.Redirect: Redirect(row, m); break;
            case Kind.Constant: Constant(row, m); break;
            case Kind.Nop: Nop(m); break;
            default: throw new PatchException("unsupported kind " + row.Kind);
        }
    }

    // ---------------- lookup ----------------

    TypeDefinition RowType(HookRow row)
    {
        var type = cx.GameType(row.Type);
        if (row.NestedContains == null) return type;
        var nested = type.NestedTypes.Where(n => n.Name.Contains(row.NestedContains, StringComparison.Ordinal)).ToList();
        if (nested.Count != 1)
            throw new PatchException(nested.Count == 0
                ? $"type not found: nested type of {row.Type} containing {row.NestedContains}"
                : $"ambiguous nested type of {row.Type} containing {row.NestedContains} ({nested.Count})");
        return nested[0];
    }

    MethodDefinition FindMethod(HookRow row)
    {
        var type = RowType(row);
        var found = type.Methods.Where(m => m.Name == row.Method && m.HasBody).ToList();
        if (row.Params != null)
            found = found.Where(m => m.Parameters.Select(p => p.ParameterType.FullName).SequenceEqual(row.Params)).ToList();
        if (found.Count == 0) throw new PatchException($"method not found: {type.FullName}::{row.Method}");
        if (found.Count > 1) throw new PatchException($"ambiguous method: {type.FullName}::{row.Method} ({found.Count} overloads)");
        return found[0];
    }

    MethodDefinition Hook(HookRow row) => cx.ModMethod(row.HookType, row.Hook);

    static string Where(MethodDefinition m) => $"{m.DeclaringType.Name}::{m.Name}";

    static string HookName(HookRow row, string hook) =>
        row.HookType == "HmmReborn.Hooks" ? hook : row.HookType.Substring(row.HookType.LastIndexOf('.') + 1) + "." + hook;

    // ---------------- argument handling ----------------

    static ParameterDefinition IlParameter(MethodDefinition m, int index)
    {
        if (m.HasThis)
        {
            if (index == 0) return m.Body.ThisParameter;
            index--;
        }
        if (index < 0 || index >= m.Parameters.Count)
            throw new PatchException($"argument index out of range for {Where(m)}");
        return m.Parameters[index];
    }

    static TypeReference ArgType(MethodDefinition m, Arg a)
    {
        if (a.IsConstant) return m.Module.TypeSystem.Int32;
        if (m.HasThis && a.Value == 0) return m.DeclaringType;
        return IlParameter(m, a.Value).ParameterType;
    }

    /// <summary>Checks that a value of game type <paramref name="given"/> fits hook parameter <paramref name="wanted"/>;
    /// returns the type to box, or null if no conversion is needed.</summary>
    static TypeReference CheckParam(TypeReference given, TypeReference wanted, MethodDefinition hook, int index)
    {
        if (wanted.MetadataType == MetadataType.Object && PatchContext.IsValueType(given)) return given;
        if (!PatchContext.IsAssignable(given, wanted))
            throw new PatchException($"{hook.DeclaringType.FullName}::{hook.Name} parameter {index + 1} is {wanted.FullName}, the game passes {given.FullName}");
        return null;
    }

    static void CheckParamCount(MethodDefinition hook, int count)
    {
        if (hook.Parameters.Count != count)
            throw new PatchException($"{hook.DeclaringType.FullName}::{hook.Name} must take {count} parameter(s), it takes {hook.Parameters.Count}");
    }

    static void CheckReturn(MethodDefinition hook, TypeReference expected, string what)
    {
        bool ok = PatchContext.IsVoid(expected) ? PatchContext.IsVoid(hook.ReturnType) : PatchContext.IsAssignable(hook.ReturnType, expected);
        if (!ok)
            throw new PatchException($"{hook.DeclaringType.FullName}::{hook.Name} must return {expected.FullName} ({what}), it returns {hook.ReturnType.FullName}");
    }

    /// <summary>Instructions that push <paramref name="args"/> of method <paramref name="m"/> as hook parameters
    /// starting at <paramref name="firstParam"/>.</summary>
    List<Instruction> PushArgs(MethodDefinition m, Arg[] args, MethodDefinition hook, int firstParam)
    {
        var list = new List<Instruction>();
        for (int i = 0; i < args.Length; i++)
        {
            var a = args[i];
            var given = ArgType(m, a);
            var box = CheckParam(given, hook.Parameters[firstParam + i].ParameterType, hook, firstParam + i);
            list.Add(a.IsConstant ? Instruction.Create(OpCodes.Ldc_I4, a.Value) : Instruction.Create(OpCodes.Ldarg, IlParameter(m, a.Value)));
            if (box != null) list.Add(Instruction.Create(OpCodes.Box, box));
        }
        return list;
    }

    List<Instruction> CallHook(MethodDefinition m, Arg[] args, MethodDefinition hook)
    {
        CheckParamCount(hook, args.Length);
        var list = PushArgs(m, args, hook, 0);
        list.Add(Instruction.Create(OpCodes.Call, cx.Import(hook)));
        return list;
    }

    /// <summary>Inserts a block before the current first instruction. The builder receives that instruction
    /// (the jump target for "run the original").</summary>
    static void Prepend(MethodDefinition m, Func<Instruction, IEnumerable<Instruction>> build)
    {
        var il = m.Body.GetILProcessor();
        var first = m.Body.Instructions[0];
        foreach (var ins in build(first).ToList()) il.InsertBefore(first, ins);
    }

    static void InsertAfter(MethodDefinition m, Instruction anchor, IEnumerable<Instruction> block)
    {
        var il = m.Body.GetILProcessor();
        var at = anchor;
        foreach (var ins in block) { il.InsertAfter(at, ins); at = ins; }
    }

    static void InsertBefore(MethodDefinition m, Instruction anchor, IEnumerable<Instruction> block)
    {
        var il = m.Body.GetILProcessor();
        foreach (var ins in block) il.InsertBefore(anchor, ins);
    }

    static Instruction LoadConstant(TypeReference returnType, int value, MethodDefinition m)
    {
        var t = returnType;
        var def = t.IsPrimitive ? null : t.Resolve();
        if (def != null && def.IsEnum) t = def.Fields.First(f => !f.IsStatic).FieldType;
        switch (t.MetadataType)
        {
            case MetadataType.Boolean: case MetadataType.Int32: case MetadataType.UInt32: case MetadataType.Int16:
            case MetadataType.UInt16: case MetadataType.Byte: case MetadataType.SByte: case MetadataType.Char:
                return Instruction.Create(OpCodes.Ldc_I4, value);
        }
        throw new PatchException($"cannot return a constant from {Where(m)} (returns {returnType.FullName})");
    }

    // ---------------- start-of-method kinds ----------------

    void Start(HookRow row, MethodDefinition m)
    {
        var hook = Hook(row);
        CheckReturn(hook, m.Module.TypeSystem.Void, "call at start");
        var block = CallHook(m, row.Args, hook);
        Prepend(m, _ => block);
        log($"  prologue -> {Where(m)}");
    }

    void ReplaceArg(HookRow row, MethodDefinition m)
    {
        var hook = Hook(row);
        if (m.HasThis && row.TargetArg == 0) throw new PatchException("cannot replace this");
        var target = IlParameter(m, row.TargetArg);
        CheckReturn(hook, target.ParameterType, "replaces " + target.Name);
        var block = CallHook(m, row.Args, hook);
        block.Add(Instruction.Create(OpCodes.Starg, target));
        Prepend(m, _ => block);
        log($"  replace-arg {target.Name} = {HookName(row, row.Hook)} -> {Where(m)}");
    }

    void Skip(HookRow row, MethodDefinition m)
    {
        var hook = Hook(row);
        CheckReturn(hook, m.Module.TypeSystem.Boolean, "skip-if");
        bool isVoid = PatchContext.IsVoid(m.ReturnType);
        if (!isVoid && row.SkipReturn == null) throw new PatchException($"{Where(m)} returns {m.ReturnType.FullName}: the row needs a skip value");
        if (isVoid && row.SkipReturn != null) throw new PatchException($"{Where(m)} returns void but the row has a skip value");
        var block = CallHook(m, row.Args, hook);
        var ret = isVoid ? null : LoadConstant(m.ReturnType, row.SkipReturn.Value, m);
        Prepend(m, first =>
        {
            var l = new List<Instruction>(block) { Instruction.Create(OpCodes.Brfalse, first) };
            if (ret != null) l.Add(ret);
            l.Add(Instruction.Create(OpCodes.Ret));
            return l;
        });
        log($"  skip-if {HookName(row, row.Hook)} -> {Where(m)}");
    }

    void ReturnIfNotNull(HookRow row, MethodDefinition m)
    {
        var hook = Hook(row);
        if (PatchContext.IsVoid(m.ReturnType) || PatchContext.IsValueType(m.ReturnType))
            throw new PatchException($"{Where(m)} must return a reference type for return-if-not-null");
        CheckReturn(hook, m.ReturnType, "return-if-not-null");
        var block = CallHook(m, row.Args, hook);
        Prepend(m, first =>
        {
            var pop = Instruction.Create(OpCodes.Pop);
            var l = new List<Instruction>(block)
            {
                Instruction.Create(OpCodes.Dup),
                Instruction.Create(OpCodes.Brfalse, pop),
                Instruction.Create(OpCodes.Ret),
                pop,
            };
            return l;
        });
        log($"  return-if-not-null {HookName(row, row.Hook)} -> {Where(m)}");
    }

    void ReturnIfDecided(HookRow row, MethodDefinition m)
    {
        var hook = Hook(row);
        if (m.ReturnType.MetadataType != MetadataType.Boolean || m.Parameters.Count != 1)
            throw new PatchException($"{Where(m)} must be a bool method with one parameter for return-if-decided");
        CheckReturn(hook, m.Module.TypeSystem.Int32, "return-if-decided");
        var block = CallHook(m, row.Args, hook);
        Prepend(m, first =>
        {
            var pop = Instruction.Create(OpCodes.Pop);
            return new List<Instruction>(block)
            {
                Instruction.Create(OpCodes.Dup),
                Instruction.Create(OpCodes.Ldc_I4, -1),
                Instruction.Create(OpCodes.Beq, pop),
                Instruction.Create(OpCodes.Ldc_I4, 0),
                Instruction.Create(OpCodes.Cgt_Un),
                Instruction.Create(OpCodes.Ret),
                pop,
            };
        });
        log($"  return-if-decided {HookName(row, row.Hook)} -> {Where(m)}");
    }

    void ReturnIf(HookRow row, MethodDefinition m)
    {
        var cond = cx.ModMethod(row.HookType, row.CondHook);
        var repl = Hook(row);
        CheckReturn(cond, m.Module.TypeSystem.Boolean, "condition");
        if (PatchContext.IsVoid(m.ReturnType)) throw new PatchException($"{Where(m)} returns void: return-if needs a value");
        CheckReturn(repl, m.ReturnType, "replacement value");
        var condBlock = CallHook(m, row.CondArgs, cond);
        var replBlock = CallHook(m, row.Args, repl);
        Prepend(m, first =>
        {
            var l = new List<Instruction>(condBlock) { Instruction.Create(OpCodes.Brfalse, first) };
            l.AddRange(replBlock);
            l.Add(Instruction.Create(OpCodes.Ret));
            return l;
        });
        log($"  return-if {HookName(row, row.CondHook)} -> {Where(m)} = {HookName(row, row.Hook)}");
    }

    void Nop(MethodDefinition m)
    {
        if (!PatchContext.IsVoid(m.ReturnType)) throw new PatchException($"{Where(m)} must return void to be emptied");
        Prepend(m, _ => new[] { Instruction.Create(OpCodes.Ret) });
        log($"  nop -> {Where(m)}");
    }

    // ---------------- instruction sites ----------------

    static bool IsCall(Instruction i) => i.OpCode.Code is Code.Call or Code.Callvirt;

    static List<Instruction> Calls(MethodDefinition m, Func<MethodReference, bool> match) =>
        m.Body.Instructions.Where(i => IsCall(i) && i.Operand is MethodReference r && match(r)).ToList();

    static Instruction Single(List<Instruction> found, string what)
    {
        if (found.Count != 1) throw new PatchException($"expected 1 {what}, found {found.Count}");
        return found[0];
    }

    static bool IsLdloc(Instruction i) => i.OpCode.Code == Code.Ldloc; // macros are expanded: every ldloc form is Ldloc

    static bool IsBranchTarget(MethodDefinition m, Instruction target) =>
        m.Body.Instructions.Any(i => i.Operand == target || (i.Operand is Instruction[] many && many.Contains(target)))
        || m.Body.ExceptionHandlers.Any(h => h.TryStart == target || h.HandlerStart == target || h.FilterStart == target);

    /// <summary>Hook for a value on the stack: (value, extras...) -> same type as value.</summary>
    List<Instruction> ValueHook(HookRow row, MethodDefinition m, TypeReference valueType, MethodDefinition hook)
    {
        CheckParamCount(hook, 1 + row.Args.Length);
        if (!PatchContext.IsAssignable(valueType, hook.Parameters[0].ParameterType))
            throw new PatchException($"{hook.DeclaringType.FullName}::{hook.Name} parameter 1 is {hook.Parameters[0].ParameterType.FullName}, the value is {valueType.FullName}");
        if (hook.ReturnType.FullName != valueType.FullName)
            throw new PatchException($"{hook.DeclaringType.FullName}::{hook.Name} must return {valueType.FullName}, it returns {hook.ReturnType.FullName}");
        var list = PushArgs(m, row.Args, hook, 1);
        list.Add(Instruction.Create(OpCodes.Call, cx.Import(hook)));
        return list;
    }

    void Transform(HookRow row, MethodDefinition m)
    {
        var hook = Hook(row);
        string name = HookName(row, row.Hook);
        switch (row.Site)
        {
            case Site.ModifierAmount:
            {
                var at = Calls(m, r => r.Name == "get_Amount" && r.DeclaringType.Name == "ModifierInstance").FirstOrDefault()
                         ?? throw new PatchException($"{Where(m)}: no ModifierInstance.get_Amount call");
                InsertAfter(m, at, ValueHook(row, m, ((MethodReference)at.Operand).ReturnType, hook));
                log($"  transform -> {Where(m)} ModifierInstance.get_Amount through {name}");
                break;
            }
            case Site.LevelHpMax:
            {
                var at = Single(m.Body.Instructions.Where(i => i.OpCode.Code == Code.Ldfld && i.Operand is FieldReference f && f.Name == "_levelHPMax").ToList(),
                                "ldfld _levelHPMax in " + Where(m));
                InsertAfter(m, at, ValueHook(row, m, ((FieldReference)at.Operand).FieldType, hook));
                log($"  transform -> {Where(m)} _levelHPMax through {name}");
                break;
            }
            case Site.GetDrag:
            {
                var at = Single(Calls(m, r => r.Name == "GetDrag" && !r.HasThis), "static GetDrag call in " + Where(m));
                InsertAfter(m, at, ValueHook(row, m, ((MethodReference)at.Operand).ReturnType, hook));
                log($"  transform -> {Where(m)} GetDrag through {name}");
                break;
            }
            case Site.LoginName:
            {
                var at = Calls(m, r => r.Name == "Write" && r.Parameters.Count == 1 && r.Parameters[0].ParameterType.MetadataType == MetadataType.String).FirstOrDefault()
                         ?? throw new PatchException($"{Where(m)}: no Write(string) call");
                InsertBefore(m, at, ValueHook(row, m, m.Module.TypeSystem.String, hook));
                log($"  transform -> {Where(m)} first Write(string) through {name}");
                break;
            }
            case Site.LastAccel: LastAccel(row, m, hook, name); break;
            case Site.HardPrice: Price(row, m, hook, "set_HardPrice", name); break;
            case Site.SoftPrice: Price(row, m, hook, "set_SoftPrice", name); break;
            default: throw new PatchException("no transform site " + row.Site);
        }
    }

    void LastAccel(HookRow row, MethodDefinition m, MethodDefinition hook, string name)
    {
        var stores = m.Body.Instructions.Where(i => i.OpCode.Code == Code.Stfld && i.Operand is FieldReference f && f.Name == "_lastAccel").ToList();
        if (stores.Count != 1 || stores[0].Previous == null || stores[0].Previous.Previous == null)
            throw new PatchException("CarMovement.MovementFixedUpdate: unexpected _lastAccel store");
        var load = stores[0].Previous;
        if (!IsLdloc(load)) throw new PatchException("CarMovement.MovementFixedUpdate: _lastAccel isn't stored from a local");
        var self = load.Previous;
        if (self.OpCode.Code != Code.Ldarg || self.Operand != m.Body.ThisParameter || IsBranchTarget(m, load))
            throw new PatchException("CarMovement.MovementFixedUpdate: unexpected _lastAccel store");
        var local = (VariableDefinition)load.Operand;
        var block = new List<Instruction> { Instruction.Create(OpCodes.Ldloc, local) };
        block.AddRange(ValueHook(row, m, local.VariableType, hook));
        block.Add(Instruction.Create(OpCodes.Stloc, local));
        // Between the ldarg.0 (a branch target) and the local load, so every path runs it.
        InsertBefore(m, load, block);
        log($"  transform -> {Where(m)} acceleration before _lastAccel through {name}");
    }

    void Price(HookRow row, MethodDefinition m, MethodDefinition hook, string setter, string name)
    {
        var calls = Calls(m, r => r.Name == setter);
        if (calls.Count != 1) throw new PatchException($"GetAllStoreItems: unexpected {setter}");
        var conv = calls[0].Previous;
        var constant = conv?.Previous;
        if (conv == null || conv.OpCode.Code != Code.Conv_I8 || constant == null || constant.OpCode.Code != Code.Ldc_I4)
            throw new PatchException($"GetAllStoreItems: unexpected {setter}");
        var target = constant.Previous;
        if (target == null || !IsLdloc(target)) throw new PatchException($"GetAllStoreItems: unexpected target of {setter}");
        var local = (VariableDefinition)target.Operand;
        CheckParamCount(hook, 2);
        if (hook.Parameters[0].ParameterType.MetadataType != MetadataType.Int32 || hook.ReturnType.MetadataType != MetadataType.Int32)
            throw new PatchException($"{hook.DeclaringType.FullName}::{hook.Name} must be (int, StoreItem) : int");
        CheckParam(local.VariableType, hook.Parameters[1].ParameterType, hook, 1);
        InsertAfter(m, constant, new[]
        {
            Instruction.Create(OpCodes.Ldloc, local),
            Instruction.Create(OpCodes.Call, cx.Import(hook)),
        });
        log($"  transform -> {Where(m)} constant before {setter} through {name}");
    }

    /// <summary>Turns a call into a plain call of a static hook with the same stack shape (receiver first),
    /// optionally pushing extra arguments right before it.</summary>
    void RedirectCall(MethodDefinition m, Instruction call, MethodDefinition hook, Arg[] extras)
    {
        var callee = (MethodReference)call.Operand;
        if (call.Previous != null && call.Previous.OpCode.Code is Code.Constrained or Code.Tail)
            throw new PatchException($"{Where(m)}: prefixed call to {callee.Name}");
        var stack = new List<TypeReference>();
        if (callee.HasThis) stack.Add(callee.DeclaringType);
        stack.AddRange(callee.Parameters.Select(p => p.ParameterType));
        CheckParamCount(hook, stack.Count + extras.Length);
        for (int i = 0; i < stack.Count; i++)
            if (CheckParam(stack[i], hook.Parameters[i].ParameterType, hook, i) != null)
                throw new PatchException($"{hook.DeclaringType.FullName}::{hook.Name} parameter {i + 1} would need boxing a stack value; use {stack[i].FullName}");
        if (hook.ReturnType.FullName != callee.ReturnType.FullName)
            throw new PatchException($"{hook.DeclaringType.FullName}::{hook.Name} must return {callee.ReturnType.FullName}, it returns {hook.ReturnType.FullName}");
        if (extras.Length > 0) InsertBefore(m, call, PushArgs(m, extras, hook, stack.Count));
        call.OpCode = OpCodes.Call;
        call.Operand = cx.Import(hook);
    }

    void Redirect(HookRow row, MethodDefinition m)
    {
        var hook = Hook(row);
        string name = HookName(row, row.Hook);
        switch (row.Site)
        {
            case Site.CarPreCache:
            {
                var calls = Calls(m, r => r.Name == "CarPreCache");
                if (calls.Count == 0) throw new PatchException($"{m.DeclaringType.FullName}::{m.Name}: no CarPreCache call");
                foreach (var c in calls) RedirectCall(m, c, hook, Array.Empty<Arg>());
                log($"  redirect -> LoadingState::LoadAssetsAsync CarPreCache x{calls.Count} -> {name}");
                break;
            }
            case Site.LazyInject:
            {
                var c = Single(Calls(m, r => r.Name == "Inject" && r.DeclaringType.Name == "DiContainer"), "DiContainer.Inject call in " + Where(m));
                RedirectCall(m, c, hook, Array.Empty<Arg>());
                log($"  redirect -> {Where(m)} DiContainer.Inject -> {name}");
                break;
            }
            case Site.IsSpectating:
            {
                var c = Single(Calls(m, r => r.Name == "get_IsSpectating"), "get_IsSpectating call in " + Where(m));
                if (((MethodReference)c.Operand).HasThis) throw new PatchException($"{Where(m)}: get_IsSpectating is not static");
                RedirectCall(m, c, hook, Array.Empty<Arg>());
                log($"  redirect -> {Where(m)} SpectatorController.get_IsSpectating -> {name}");
                break;
            }
            case Site.CharacterIndex:
            {
                var c = Single(Calls(m, r => r.Name == "GetIntValue"), "GetIntValue call in " + Where(m));
                RedirectCall(m, c, hook, new[] { Arg.Il(1), Arg.Il(0) });
                log($"  redirect -> {Where(m)} GetIntValue -> {name}");
                break;
            }
            case Site.SkinItemName:
            {
                var c = Single(Calls(m, r => r.Name == "GetValue"), "GetValue call in " + Where(m));
                RedirectCall(m, c, hook, new[] { Arg.Il(1), Arg.Il(2) });
                log($"  redirect -> {Where(m)} GetValue -> {name}");
                break;
            }
            default: throw new PatchException("no redirect site " + row.Site);
        }
    }

    void RedirectCombatPush(HookRow row)
    {
        var type = cx.GameType(row.Type);
        var found = new List<(MethodDefinition, Instruction)>();
        foreach (var m in type.Methods.Where(m => m.HasBody))
            foreach (var i in m.Body.Instructions)
                if (IsCall(i) && i.Operand is MethodReference r && r.Name == "Push" && r.DeclaringType.FullName == "HeavyMetalMachines.Combat.CombatMovement")
                    found.Add((m, i));
        if (found.Count != 1) throw new PatchException($"CombatController: expected 1 Movement.Push, found {found.Count}");
        var (method, call) = found[0];
        cx.Touch(method);
        RedirectCall(method, call, Hook(row), Array.Empty<Arg>());
        log($"  redirect -> {Where(method)} CombatMovement.Push -> {HookName(row, row.Hook)}");
    }

    void Constant(HookRow row, MethodDefinition m)
    {
        var hook = Hook(row);
        if (row.Site != Site.LocalPort) throw new PatchException("no constant site " + row.Site);
        var at = Single(m.Body.Instructions.Where(i => i.OpCode.Code == Code.Ldc_I4 && (int)i.Operand == 33000).ToList(), "ldc.i4 33000 in " + Where(m));
        CheckParamCount(hook, 0);
        CheckReturn(hook, m.Module.TypeSystem.Int32, "replaces a constant");
        if (hook.ReturnType.MetadataType != MetadataType.Int32) throw new PatchException($"{hook.Name} must return int");
        at.OpCode = OpCodes.Call;
        at.Operand = cx.Import(hook);
        log($"  constant 33000 -> {Where(m)} = {HookName(row, row.Hook)}");
    }

    // ---------------- rebinds ----------------

    void BindReal(HookRow row)
    {
        var m = FindMethod(row);
        var calls = m.Body.Instructions.Where(i => IsCall(i) && i.Operand is GenericInstanceMethod g
                                                   && g.Name == "BindWithSkipSwordfishAlternative" && g.GenericArguments.Count == 3
                                                   && g.GenericArguments[0].Name == row.Contract).ToList();
        var call = Single(calls, $"BindWithSkipSwordfishAlternative<{row.Contract}, ...> in {Where(m)}");
        var old = (GenericInstanceMethod)call.Operand;
        var real = old.GenericArguments[1];
        var bound = new GenericInstanceMethod(old.ElementMethod);
        bound.GenericArguments.Add(old.GenericArguments[0]);
        bound.GenericArguments.Add(real);
        bound.GenericArguments.Add(real);
        call.Operand = bound;
        log($"  bind -> {m.DeclaringType.Name}: {row.Contract} = {real.Name}");
    }

    void BindToMod(HookRow row)
    {
        var m = FindMethod(row);
        var calls = m.Body.Instructions.Where(i => IsCall(i) && i.Operand is GenericInstanceMethod g && g.Name == "To"
                                                   && g.GenericArguments.Count == 1
                                                   && g.DeclaringType is GenericInstanceType d && d.GenericArguments.Count > 0
                                                   && d.GenericArguments[0].FullName == row.Contract).ToList();
        var call = Single(calls, $"Bind<{row.Contract}>().To<X>() in {Where(m)}");
        var modType = cx.ModType(row.BindTo);
        var contract = ((GenericInstanceType)((GenericInstanceMethod)call.Operand).DeclaringType).GenericArguments[0];
        if (!PatchContext.IsAssignable(modType, contract))
            throw new PatchException($"{row.BindTo} does not implement {row.Contract}");
        var old = (GenericInstanceMethod)call.Operand;
        var bound = new GenericInstanceMethod(old.ElementMethod);
        bound.GenericArguments.Add(cx.Import(modType));
        call.Operand = bound;
        log($"  bind -> {m.DeclaringType.Name}: {contract.Name} = {row.BindTo}");
    }
}

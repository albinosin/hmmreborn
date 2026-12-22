using Mono.Cecil;
using Mono.Cecil.Rocks;

namespace HmmReborn.Patcher;

/// <summary>A patch site or mod method could not be found or does not have the expected shape.</summary>
sealed class PatchException : Exception
{
    public PatchException(string message) : base(message) { }
}

/// <summary>
/// One game module being patched plus the mod module whose static methods it will call.
/// Handles type lookup, importing mod members into the game module and the macro bookkeeping of edited bodies.
/// </summary>
sealed class PatchContext
{
    public readonly ModuleDefinition Game;
    public readonly ModuleDefinition Mod;
    readonly Dictionary<string, TypeDefinition> gameTypes = new(StringComparer.Ordinal);
    readonly HashSet<MethodDefinition> touched = new();
    readonly string ownAssembly;

    public PatchContext(ModuleDefinition game, ModuleDefinition mod)
    {
        Game = game;
        Mod = mod;
        ownAssembly = game.Assembly.Name.Name;
        foreach (var t in AllTypes(game.Types)) gameTypes[t.FullName] = t;
    }

    public static IEnumerable<TypeDefinition> AllTypes(IEnumerable<TypeDefinition> types)
    {
        foreach (var t in types)
        {
            yield return t;
            if (t.HasNestedTypes)
                foreach (var n in AllTypes(t.NestedTypes)) yield return n;
        }
    }

    public IEnumerable<TypeDefinition> GameTypes => gameTypes.Values;

    public TypeDefinition GameType(string fullName) =>
        gameTypes.TryGetValue(fullName, out var t) ? t : throw new PatchException("type not found: " + fullName);

    public TypeDefinition FindGameType(string fullName) => gameTypes.TryGetValue(fullName, out var t) ? t : null;

    /// <summary>Marks a body as edited: macros are expanded now (so inserted code can't overflow short branches)
    /// and re-optimised in <see cref="Finish"/>.</summary>
    public void Touch(MethodDefinition method)
    {
        if (touched.Add(method)) method.Body.SimplifyMacros();
    }

    public void Finish()
    {
        foreach (var m in touched) m.Body.OptimizeMacros();
    }

    // ---------------- mod lookup ----------------

    public TypeDefinition ModType(string fullName)
    {
        var t = Mod.GetType(fullName) ?? throw new PatchException("mod type not found: " + fullName);
        for (var v = t; v != null; v = v.DeclaringType)
            if (!(v.IsPublic || v.IsNestedPublic))
                throw new PatchException("mod type is not public: " + fullName);
        return t;
    }

    public MethodDefinition ModMethod(string typeName, string name)
    {
        var t = ModType(typeName);
        var found = t.Methods.Where(m => m.Name == name).ToList();
        if (found.Count == 0) throw new PatchException($"mod method not found: {typeName}::{name}");
        if (found.Count > 1) throw new PatchException($"mod method is overloaded (hook names must be unique): {typeName}::{name}");
        var method = found[0];
        if (!method.IsStatic || !method.IsPublic)
            throw new PatchException($"mod method must be public static: {typeName}::{name}");
        if (method.HasGenericParameters)
            throw new PatchException($"mod method must not be generic: {typeName}::{name}");
        return method;
    }

    // ---------------- importing ----------------

    /// <summary>Imports a mod method as a reference usable from the game module. Types that live in the game module
    /// itself resolve to its own definitions (no self assembly reference is created).</summary>
    public MethodReference Import(MethodDefinition method)
    {
        var r = new MethodReference(method.Name, Import(method.ReturnType), Import(method.DeclaringType))
        {
            HasThis = method.HasThis,
            ExplicitThis = method.ExplicitThis,
            CallingConvention = method.CallingConvention,
        };
        foreach (var p in method.Parameters) r.Parameters.Add(new ParameterDefinition(Import(p.ParameterType)));
        return r;
    }

    public TypeReference Import(TypeReference type)
    {
        switch (type)
        {
            case GenericInstanceType git:
            {
                var r = new GenericInstanceType(Import(git.ElementType));
                foreach (var a in git.GenericArguments) r.GenericArguments.Add(Import(a));
                return r;
            }
            case ArrayType at:
                return at.IsVector ? new ArrayType(Import(at.ElementType)) : new ArrayType(Import(at.ElementType), at.Rank);
            case ByReferenceType br:
                return new ByReferenceType(Import(br.ElementType));
            case GenericParameter:
                throw new PatchException("generic parameter in a hook signature: " + type.FullName);
        }
        if (IsOwn(type))
        {
            var own = FindGameType(type.FullName);
            if (own != null) return own;
        }
        return Game.ImportReference(type);
    }

    bool IsOwn(TypeReference type)
    {
        if (type is TypeDefinition def) return def.Module == Game;
        var scope = type.Scope;
        return scope switch
        {
            AssemblyNameReference a => a.Name == ownAssembly,
            ModuleDefinition m => m == Game || m.Assembly?.Name.Name == ownAssembly,
            _ => false,
        };
    }

    // ---------------- type checks ----------------

    public static bool IsVoid(TypeReference t) => t.MetadataType == MetadataType.Void;

    public static string Short(TypeReference t) => t.Name;

    static TypeDefinition TryResolve(TypeReference t)
    {
        try { return t.Resolve(); } catch { return null; }
    }

    public static bool IsValueType(TypeReference t)
    {
        if (t is GenericParameter) return true; // treat as "needs box" when passed as object
        if (t.IsValueType || t.IsPrimitive) return true;
        if (t is ArrayType || t is ByReferenceType || t is GenericInstanceType) return t.IsValueType;
        return TryResolve(t)?.IsValueType ?? false;
    }

    static TypeReference EnumUnderlying(TypeReference t)
    {
        var def = TryResolve(t);
        if (def == null || !def.IsEnum) return null;
        return def.Fields.FirstOrDefault(f => !f.IsStatic)?.FieldType;
    }

    /// <summary>True if a value of static type <paramref name="from"/> can be used where <paramref name="to"/> is expected
    /// without conversion (reference assignability, identical value types, or an int-based enum as int).</summary>
    public static bool IsAssignable(TypeReference from, TypeReference to)
    {
        if (from.FullName == to.FullName) return true;
        bool fromValue = IsValueType(from);
        if (to.MetadataType == MetadataType.Object) return !fromValue;
        if (fromValue)
        {
            var under = EnumUnderlying(from);
            return under != null && under.FullName == to.FullName;
        }
        if (IsValueType(to)) return false;
        return Derives(from, to.FullName, 0);
    }

    static bool Derives(TypeReference from, string target, int depth)
    {
        if (depth > 32) return false;
        if (from.FullName == target) return true;
        var def = TryResolve(from);
        if (def == null) return false;
        if (def.FullName == target) return true;
        foreach (var i in def.Interfaces)
            if (Derives(i.InterfaceType, target, depth + 1)) return true;
        return def.BaseType != null && Derives(def.BaseType, target, depth + 1);
    }
}

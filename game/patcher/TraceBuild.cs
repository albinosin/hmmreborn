using Mono.Cecil;
using Mono.Cecil.Cil;

namespace HmmReborn.Patcher;

/// <summary>
/// Optional diagnostic build (HMM_TRACE=1): every method of the firstpass module calls HmmReborn.Hooks.Trace
/// with "Type::Method" on entry, so the mod's watchdog can show what ran last before a freeze. Never for releases.
/// </summary>
static class TraceBuild
{
    public static bool Enabled => Environment.GetEnvironmentVariable("HMM_TRACE") == "1";

    public static int Apply(PatchContext cx)
    {
        var trace = cx.ModMethod("HmmReborn.Hooks", "Trace");
        if (trace.Parameters.Count != 1 || trace.Parameters[0].ParameterType.MetadataType != MetadataType.String || !PatchContext.IsVoid(trace.ReturnType))
            throw new PatchException("HmmReborn.Hooks::Trace must be (string) : void");
        var traceRef = cx.Import(trace);

        var prefixes = (Environment.GetEnvironmentVariable("HMM_TRACE_PREFIXES") ?? "")
            .Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);

        int count = 0;
        foreach (var type in cx.GameTypes.ToList())
        {
            var name = type.FullName;
            if (name.StartsWith("Pocketverse.BitLogger", StringComparison.Ordinal) || name.StartsWith("<", StringComparison.Ordinal)) continue;
            if (prefixes.Length > 0 && !prefixes.Any(p => name.StartsWith(p, StringComparison.Ordinal))) continue;
            foreach (var m in type.Methods)
            {
                if (!m.HasBody || m.Body.Instructions.Count == 0 || m.IsConstructor || m.IsGetter || m.IsSetter) continue;
                cx.Touch(m);
                var il = m.Body.GetILProcessor();
                var first = m.Body.Instructions[0];
                il.InsertBefore(first, Instruction.Create(OpCodes.Ldstr, type.Name + "::" + m.Name));
                il.InsertBefore(first, Instruction.Create(OpCodes.Call, traceRef));
                count++;
            }
        }
        return count;
    }
}

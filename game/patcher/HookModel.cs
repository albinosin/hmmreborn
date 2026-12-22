namespace HmmReborn.Patcher;

/// <summary>Which hook list a row belongs to.</summary>
enum Side { Common, Client, Server }

/// <summary>How a row changes the game method (see the hook table specification).</summary>
enum Kind
{
    /// <summary>Call the hook at the start; the original body then runs.</summary>
    Start,
    /// <summary>Call the hook at the start and store its result into a parameter.</summary>
    Arg,
    /// <summary>Call a bool hook at the start; when true, return immediately (with a constant for non-void methods).</summary>
    Skip,
    /// <summary>Call the hook at the start; a non-null result is returned.</summary>
    ReturnIfNotNull,
    /// <summary>Bool method: call an int hook with the parameter; anything but -1 is returned as the bool.</summary>
    ReturnIfDecided,
    /// <summary>Call a bool condition hook; when true, return the value of the replacement hook.</summary>
    ReturnIf,
    /// <summary>Pass a value on the stack (found by a site rule) through the hook.</summary>
    Transform,
    /// <summary>Redirect a call (found by a site rule) to a static hook.</summary>
    Redirect,
    /// <summary>Replace an integer constant (found by a site rule) by a parameterless hook.</summary>
    Constant,
    /// <summary>Make the method return immediately.</summary>
    Nop,
    /// <summary>Bind the real implementation in offline mode (BindWithSkipSwordfishAlternative).</summary>
    BindReal,
    /// <summary>Replace the To&lt;X&gt; target of a Bind&lt;Contract&gt;() chain with a mod type.</summary>
    BindToMod,
}

/// <summary>Instruction-level patch sites used by Transform / Redirect / Constant rows.</summary>
enum Site
{
    None,
    ModifierAmount,      // CombatController.ApplyInstant: after first ModifierInstance.get_Amount
    LevelHpMax,          // CombatData.get_HPMax: after ldfld _levelHPMax
    LastAccel,           // CarMovement.MovementFixedUpdate: acceleration local stored into _lastAccel
    GetDrag,             // CombatMovement.ApplyDrag: after the static GetDrag call
    CombatPush,          // CombatController (any method): the single CombatMovement.Push call
    CarPreCache,         // LoadingState LoadAssetsAsync iterator: every CarPreCache call
    LazyInject,          // LazyInstanceInjector.LazyInjectAll: the single DiContainer.Inject call
    LocalPort,           // NetworkClient.OpenConnection: ldc.i4 33000
    LoginName,           // AuthenticationSerializer: before the first Write(string)
    IsSpectating,        // ChatService.ClientSendMessage: static SpectatorController.get_IsSpectating
    HardPrice,           // SkipSwordfishStoreItemProvider.GetAllStoreItems: constant before set_HardPrice
    SoftPrice,           // same, before set_SoftPrice
    CharacterIndex,      // GetCharacterId: the single GetIntValue call (+ arg1, this)
    SkinItemName,        // GetSkinId: the single GetValue call (+ arg1, arg2)
}

/// <summary>An argument pushed for a hook: an IL argument index (0 = this on instance methods) or an int constant.</summary>
readonly struct Arg
{
    public readonly bool IsConstant;
    public readonly int Value;
    Arg(bool constant, int value) { IsConstant = constant; Value = value; }
    public static Arg Il(int index) => new(false, index);
    public static Arg Int(int value) => new(true, value);
    public override string ToString() => IsConstant ? "const " + Value : "arg" + Value;
}

/// <summary>One row of the hook table, as data.</summary>
sealed class HookRow
{
    public int No;
    public Side Side;
    public Kind Kind;

    /// <summary>Game type full name (Cecil form, nested types with '/').</summary>
    public string Type;
    /// <summary>Optional: the game method lives in the single nested type of <see cref="Type"/> whose name contains this.</summary>
    public string NestedContains;
    /// <summary>Game method name; null for rows that scan every method of the type (CombatPush).</summary>
    public string Method;
    /// <summary>Parameter type full names used to pick an overload; null = the name must be unique.</summary>
    public string[] Params;
    /// <summary>Apply to every static generic method of that name with <see cref="ParamCount"/> parameters (at least one).</summary>
    public bool AllGenericOverloads;
    public int ParamCount = -1;

    public string HookType = "HmmReborn.Hooks";
    public string Hook;
    public Arg[] Args = Array.Empty<Arg>();

    /// <summary>ReturnIf: the condition hook (same mod type) and its arguments.</summary>
    public string CondHook;
    public Arg[] CondArgs = Array.Empty<Arg>();

    /// <summary>Skip on non-void methods: the constant returned when the hook says skip.</summary>
    public int? SkipReturn;

    /// <summary>Arg: the IL argument index that receives the hook's result.</summary>
    public int TargetArg = -1;

    public Site Site;

    /// <summary>BindReal: contract short name. BindToMod: contract full name.</summary>
    public string Contract;
    /// <summary>BindToMod: mod type full name.</summary>
    public string BindTo;

    public override string ToString() => $"#{No} {Type}{(NestedContains != null ? "/*" + NestedContains + "*" : "")}::{Method ?? "*"}";
}

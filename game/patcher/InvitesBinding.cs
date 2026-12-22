using Mono.Cecil;
using Mono.Cecil.Cil;

namespace HmmReborn.Patcher;

/// <summary>
/// Row #118 (Assembly-CSharp.dll, client side): offline mode binds the friend-invite service to the editor fake;
/// bind the real Swordfish service instead (its IFriend / custom WS calls are answered by the mod).
/// </summary>
static class InvitesBinding
{
    const string Installer = "Assets.HeavyMetalMachines.Social.SwordfishSocialInstaller";
    const string Fake = "Assets.HeavyMetalMachines.Social.Friends.Fake.EditorInvitesService";
    const string Real = "HeavyMetalMachines.Social.Friends.Infra.SwordfishInvitesService";

    public static void Apply(ModuleDefinition module, Action<string> log)
    {
        var installer = module.GetType(Installer) ?? throw new PatchException("type not found: " + Installer);
        var methods = installer.Methods.Where(m => m.Name == "InstallBindings" && m.HasBody).ToList();
        if (methods.Count != 1) throw new PatchException($"method not found: {Installer}::InstallBindings");
        var method = methods[0];

        var fake = module.GetType(Fake);
        var real = module.GetType(Real);
        if (fake == null || real == null) throw new PatchException("invites binding: types not found");

        var calls = method.Body.Instructions.Where(i => i.OpCode.Code is Code.Call or Code.Callvirt
                                                        && i.Operand is GenericInstanceMethod g && g.GenericArguments.Count == 2
                                                        && g.GenericArguments[1].FullName == Fake).ToList();
        if (calls.Count != 1)
            throw new PatchException($"invites binding: expected 1 EditorInvitesService binding, found {calls.Count}");

        var old = (GenericInstanceMethod)calls[0].Operand;
        var bound = new GenericInstanceMethod(old.ElementMethod);
        bound.GenericArguments.Add(old.GenericArguments[0]);
        bound.GenericArguments.Add(real);
        calls[0].Operand = bound;
        log("  binding -> SwordfishSocialInstaller: IInvitesService = SwordfishInvitesService (was EditorInvitesService)");
    }
}

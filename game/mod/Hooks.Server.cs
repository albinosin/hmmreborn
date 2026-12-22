using System;

namespace HmmReborn
{
    /// <summary>Hooks the patcher applies only to the match server (game/patcher/Hooks.Server.cs).</summary>
    public static partial class Hooks
    {
        // Start of ChatService.IsValidChatSender (server): if (AnyoneMayChat()) return true;
        public static bool AnyoneMayChat() => true;

        // The game's pick screen (PickSkins.cs): skins of every car per player, and garage items when the picks arrive.
        public static System.Collections.Generic.List<HeavyMetalMachines.CharacterSelection.Server.Skins.MatchClientEquippedSkins> ArenaEquippedSkins(object self) => PickSkins.Equipped();
        public static bool ArenaPicksArrived(Standard_Assets.Scripts.HMM.Match.PlayerMatchPick[] picks) => PickSkins.PicksArrived(picks);

        // Start of GetBotDifficulty.Get(TeamKind): if (HasBotDifficulty(team)) return BotDifficulty(team);
        // The game picks the level from the other team's MMR (config RedMMR/BlueMMR, 500 without Swordfish); the arena tables
        // map 400+ to Hard, so "auto" is Hard. The launcher can set each team instead.
        public static bool HasBotDifficulty(HeavyMetalMachines.Match.TeamKind team)
        {
            var d = BotDifficulty(team);
            Log.Info($"bot difficulty {team}: {(d == HeavyMetalMachines.BotAI.BotAIGoal.BotDifficulty.Invalid ? "auto" : d.ToString())}");
            return d != HeavyMetalMachines.BotAI.BotAIGoal.BotDifficulty.Invalid;
        }

        public static HeavyMetalMachines.BotAI.BotAIGoal.BotDifficulty BotDifficulty(HeavyMetalMachines.Match.TeamKind team) =>
            team == HeavyMetalMachines.Match.TeamKind.Red ? Entry.RedBotDifficulty
            : team == HeavyMetalMachines.Match.TeamKind.Blue ? Entry.BluBotDifficulty
            : HeavyMetalMachines.BotAI.BotAIGoal.BotDifficulty.Invalid;
    }
}

using System;
using HeavyMetalMachines;
using Pocketverse;

namespace HmmReborn
{
    /// <summary>
    /// The game drops a connection after [SfNetwork] ConnectionTimeout seconds without packets (default 10). A short
    /// stall (the PC busy with game, server and bots, a hiccup in the UDP gatekeeper) then ended the match for the player.
    /// Set before the client opens its connection and before the server starts listening, on both sides.
    /// </summary>
    public static class NetTimeout
    {
        public const int Seconds = 30;

        /// <summary>Start of NetworkClient.OpenConnection / NetworkServer.StartServer. False = the game's own runs.</summary>
        public static bool Apply()
        {
            try
            {
                IConfigLoader config = GameHubBehaviour.Hub?.Config;
                if (config == null) return false;
                if (config.GetIntValue(ConfigAccess.SfNetConnectionTimeout) < Seconds)
                {
                    config.SetValue(ConfigAccess.SfNetConnectionTimeout, Seconds.ToString());
                    Log.Info($"network: connection timeout {Seconds} s");
                }
            }
            catch (Exception e) { Log.Error("network: setting the timeout failed: " + e.Message); }
            return false;
        }
    }
}

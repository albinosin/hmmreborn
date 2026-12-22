using System;
using HeavyMetalMachines.Frontend;
using Pocketverse;

namespace HmmReborn
{
    /// <summary>
    /// The Esc menu's "Sair do jogo" closed the whole game even in a match: the game shows its "leave match" button only
    /// to spectators and tutorials. In a match or in the car pick the same button now asks to leave the match and goes
    /// back to the main menu (the game's own TryDisconnect flow: confirm, Game.EndMatch, back to main). In the menus it
    /// still closes the game.
    /// </summary>
    public static class EscQuit
    {
        private static readonly System.Reflection.FieldInfo PickActive = typeof(EscMenuGui).GetField("_isCharacterSelectionActive",
            System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic);

        public static bool Quit(EscMenuGui gui)
        {
            try
            {
                if (gui == null || Entry.ServerMode) return false;
                var hud = HudWindowManager.Instance;
                GuiGameState state = hud != null ? hud.State : GuiGameState.MainMenu;
                if (PickActive?.GetValue(gui) is bool pick && pick) state = GuiGameState.PickScreen; // as EscMenuGui.GetMenuLayout
                if (state != GuiGameState.Game && state != GuiGameState.PickScreen) return false;
                Log.Info("esc menu: leave match instead of quitting (state " + state + ")");
                var match = GameHubBehaviour.Hub?.Match;
                if (match != null && match.LevelIsTutorial()) gui.TryDisconnectFromTutorial();
                else gui.TryDisconnectFromGame();
                return true;
            }
            catch (Exception e)
            {
                Log.Error("esc menu quit: " + e);
                return false;
            }
        }
    }
}

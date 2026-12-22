namespace HmmReborn.Patcher;

/// <summary>
/// The complete hook table (134 rows), in application order. Row numbers match the specification.
/// Mod methods default to type HmmReborn.Hooks; "Type::Method" names another mod type.
/// Arguments follow IL numbering: on instance methods A0 is this, on static methods A0 is the first parameter.
/// </summary>
static class HookTable
{
    const Side C = Side.Common, Cl = Side.Client, S = Side.Server;

    static readonly Arg A0 = Arg.Il(0), A1 = Arg.Il(1), A2 = Arg.Il(2), A3 = Arg.Il(3), A4 = Arg.Il(4), A5 = Arg.Il(5);
    static readonly Arg[] None = Array.Empty<Arg>();

    const string Friend = "HeavyMetalMachines.SkipSwordfish.SkipSwordfishFriendService";
    const string Ranking = "HeavyMetalMachines.CompetitiveMode.View.Ranking.CompetitiveRankingListPresenter";
    const string PassWs = "HeavyMetalMachines.Swordfish.BattlepassCustomWS";
    const string MainMenu = "HeavyMetalMachines.Frontend.MainMenu";
    const string CashGui = "HeavyMetalMachines.Frontend.ShopCashGUI";
    const string Chat = "HeavyMetalMachines.HMMChat.ChatService";
    const string Lobby = "CustomMatchLobby_Modal_UI";
    const string Auth = "Pocketverse.AuthenticationManager";
    const string ServerPick = "HeavyMetalMachines.CharacterSelection.Server.Swordfish.SkipSwordfishServerExecuteCharacterSelection";
    const string Purchase = "HeavyMetalMachines.Store.Business.PurchaseStoreItem.PurchaseStoreItem";
    const string Prefs = "HeavyMetalMachines.HMMPlayerPrefs";
    const string ApproxPath = "HeavyMetalMachines.Utils.Bezier.ApproximatedPathDistance";
    const string Fmod = "FMod.FMODAudioManager";

    public static readonly HookRow[] Rows =
    {
        // ---------------- 6.1 Common ----------------
        Start(1, C, "Infra.PreStart", "Awake", "HmmReborn.Entry::Init"),
        Skip(2, C, "Pocketverse.NetworkClient", "OpenConnection", "NetTimeoutApply", 0),
        Skip(3, C, "Pocketverse.NetworkServer", "StartServer", "NetTimeoutApply", null),
        ArgAt(4, C, "HeavyMetalMachines.Infra.DependencyInjection.RedirectProjectContext", "FindProjectContext", 1, "MapProjectContextScene", A1),
        Start(5, C, "Zenject.SceneContext", "Awake", "BeforeAwake", A0),
        Start(6, C, "HeavyMetalMachines.HMMHub", "Awake", "BeforeAwake", A0),
        Start(7, C, "Pocketverse.StateMachine", "Awake", "BeforeAwake", A0),
        Start(8, C, "Pocketverse.GameState", "EnableState", "StateEnabled", A0),
        Start(9, C, "HeavyMetalMachines.HMMHub", "Start", "HubStart", A0),
        Val(10, C, "HeavyMetalMachines.Combat.CombatController", "ApplyInstant", Site.ModifierAmount, "ScaleDamage", A1, A2),
        Val(11, C, "HeavyMetalMachines.Combat.CombatData", "get_HPMax", Site.LevelHpMax, "LevelHpMax", A0),
        Val(12, C, "HeavyMetalMachines.Car.CarMovement", "MovementFixedUpdate", Site.LastAccel, "ScaleAcceleration", A0),
        Skip(13, C, "HeavyMetalMachines.Windows.WindowsPlatform", "CheckSingleApplicationInstance", "SkipSingleInstanceCheck", 1),
        Skip(14, C, "HeavyMetalMachines.Frontend.ScreenResolutionController", "Awake", "SkipWhenHeadless", null),
        Skip(15, C, "NativePlugins.UnityInterface", "GetDedicatedVideoMemorySize", "SkipWhenHeadless", 0),
        Start(16, C, "HeavyMetalMachines.Windows.WindowsGameQuitHandler", "Quit", "LogQuit", A1),
        Start(17, C, "HeavyMetalMachines.ServerEmergencyQuit", "Quit", "LogQuit", Arg.Int(-1)),
        Start(18, C, "StudioSystemExtensions", "Initialize", "BeforeFmodInit", A0),
        Start(19, C, Prefs, "Save", "HmmReborn.LocalPrefs::Save", A0),
        Start(20, C, Prefs, "SaveNow", "HmmReborn.LocalPrefs::Save", A0),
        Start(21, C, Prefs, "SkipSwordfishLoad", "HmmReborn.LocalPrefs::Load", A0),
        Skip(22, C, Prefs, "ExecOnPrefsWrongVersion", "HmmReborn.LocalPrefs::SkipWrongVersionPopup", null),
        Start(23, C, "HeavyMetalMachines.BotAI.BotAIPathFind", "Acquire", "CleanPathNodes", A0),
        Start(24, C, ApproxPath, "Load", "CleanPathNodes", A1),
        Start(25, C, ApproxPath, "Load", "FixBombPath", A0, A1, A2), // applied after #24, so it runs before it
        new HookRow { No = 26, Side = C, Kind = Kind.Redirect, Site = Site.CarPreCache,
            Type = "HeavyMetalMachines.Frontend.LoadingState", NestedContains = "LoadAssetsAsync", Method = "MoveNext",
            HookType = "HmmReborn.CarSwap", Hook = "CarPreCache" },
        Val(27, C, "HeavyMetalMachines.Combat.CombatMovement", "ApplyDrag", Site.GetDrag, "HmmReborn.BallSpeed::Drag", A0),
        Start(28, C, "HeavyMetalMachines.Combat.BombMovement", "MovementFixedUpdate", "HmmReborn.BallSpeed::BombFixedUpdate", A0),
        Call(29, C, "HeavyMetalMachines.Combat.CombatController", null, Site.CombatPush, "HmmReborn.BallSpeed::Push"),
        ArgAt(30, C, "HeavyMetalMachines.Combat.GadgetScript.Block.StartCooldownBlock", "GetCooldown", 0, "ScriptCooldown", A0, A1),
        Call(31, C, "Zenject.LazyInstanceInjector", "LazyInjectAll", Site.LazyInject, "SafeInject"),

        // ---------------- 6.2 Client ----------------
        Skip(32, Cl, "Infra.PreStart", "Start", "ArenaLoginBeforeLoad", null, A0),
        Skip(33, Cl, "HeavyMetalMachines.Frontend.Starter", "ContinueToNextState", "ArenaLoginAtStarter", null, A0),
        BindReal(34, Cl, "HeavyMetalMachines.CharacterSelection.Client.CharacterSelectionRuntimeClientInstaller", "IExecuteLocalClientCharacterSelection"),
        new HookRow { No = 35, Side = Cl, Kind = Kind.BindToMod, Type = "ClientHubMonoInstaller", Method = "Bind",
            Contract = "ClientAPI.Service.Interfaces.IGroup", BindTo = "HmmReborn.PartyGroup" },
        Skip(36, Cl, "HeavymetalMachines.ReportSystem.ReportSystemPresenter", "Show", "ReportShow", null, A0, A1),
        Rnn(37, Cl, "HeavyMetalMachines.SkipSwordfish.SkipSwordfishReportCreator", "CreateReport", "ReportCreate", A0, A1),
        Rnn(38, Cl, "HeavyMetalMachines.News.Business.NewsGetRecommendation", "GetRecommendationItems", "NewsBannersGet", A0),
        Rnn(39, Cl, "HeavyMetalMachines.News.Business.NewsGetRecommendationMocked", "GetRecommendationItems", "NewsBannersGet", A0),
        Rnn(40, Cl, "HeavyMetalMachines.Spectator.GetSpectatorQueueFilter", "Get", "SpectatorQueueFilter", A0),
        Rnn(41, Cl, "HeavyMetalMachines.Storyteller.Presenting.StorytellerPresenter", "CreateMatchesInfo", "SpectatorMatches", A0, A1),
        Rnn(42, Cl, "HeavyMetalMachines.CompetitiveMode.View.Matchmaking.CompetitiveQueuePeriodsPresenter", "UpdateQueueDays", "RankedQueueDays", A0, A1),
        Skip(43, Cl, "Assets.Standard_Assets.Scripts.HMM.PlotKids.Social.GroupManager", "LeaveGroup", "GroupLeaveSkip", null, A0, A1),
        Skip(44, Cl, "Assets.Standard_Assets.Scripts.HMM.PlotKids.Social.ChatManager", "SendMessageToUser", "ChatSendUser", null, A1, A2, A3),
        Skip(45, Cl, "Assets.Standard_Assets.Scripts.HMM.PlotKids.Social.ChatManager", "SendMessageToPlayer", "ChatSendPlayer", null, A1, A2, A3),
        Skip(46, Cl, "HeavyMetalMachines.Frontend.EscMenuGui", "QuitApplication", "EscMenuQuit", null, A0),
        Skip(47, Cl, "RegionController", "CreateDummyRegions", "RegionsCreate", null, A0),
        Skip(48, Cl, "RegionController", "TryRequestRegionsPing", "RegionsPing", 1, A0),
        Start(49, Cl, "RegionGUI", "SetupSelectedRegion", "RegionsHideOthers", A0),
        Skip(50, Cl, CashGui, "Awake", "CashShopAwake", null, A0),
        Skip(51, Cl, CashGui, "LoadItens", "CashShopLoad", null, A0),
        Skip(52, Cl, CashGui, "OnClickCashItem", "CashShopClick", null, A0, A1),
        Skip(53, Cl, Friend, "ClientAPI.Service.Interfaces.IFriend.add_InviteReceived", "FriendsInviteReceivedAdd", null, A0, A1),
        Skip(54, Cl, Friend, "ClientAPI.Service.Interfaces.IFriend.remove_InviteReceived", "FriendsInviteReceivedRemove", null, A0, A1),
        Skip(55, Cl, Friend, "GetAllFriends", "FriendsGetAll", null, A0, A1, A2, A3, A4),
        With(Skip(56, Cl, Friend, "SendInvite", "FriendsSendInvite", null, A0, A1, A2, A3, A4),
            "System.Object", "System.Int64", "ClientAPI.SwordfishClientApi/Callback", "ClientAPI.SwordfishClientApi/ErrorCallback"),
        Skip(57, Cl, Friend, "AcceptInvite", "FriendsAccept", null, A0, A1, A2, A3, A4),
        Skip(58, Cl, Friend, "DeclineInvite", "FriendsDecline", null, A0, A1, A2, A3, A4),
        Skip(59, Cl, Friend, "CancelInvite", "FriendsCancel", null, A0, A1, A2, A3, A4),
        Skip(60, Cl, Friend, "RemoveFriend", "FriendsRemove", null, A0, A1, A2, A3, A4),
        Skip(61, Cl, "HeavyMetalMachines.SkipSwordfish.CustomWS.SkipSwordfishCustomWS", "ExecuteCustomWSWithReturn", "FriendsCustomWS", null, A0, A1, A2, A3, A4, A5),
        Rnn(62, Cl, "HeavyMetalMachines.CompetitiveMode.View.Matches.FakeCompetitiveSeasonsProvider", "CreateSeason", "RankedSeason", A0),
        Rnn(63, Cl, "HeavyMetalMachines.MatchMakingQueue.Infra.SwordfishQueueConfigurationProvider", "Get", "RankedQueueConfig", A0, A1, A2),
        Rnn(64, Cl, "HeavyMetalMachines.CompetitiveMode.Matchmaking.GetThenObservePlayerCompetitiveJoinability", "IsPlayerNotInQueue", "RankedJoinable", A0),
        Rnn(65, Cl, Ranking, "UpdateNicknames", "RankingSkipNicknames", A0, A1),
        Skip(66, Cl, Ranking, "AddRankingsToScroller", "RankingBeforeScroller", null, A0, A1),
        Rnn(67, Cl, "HeavyMetalMachines.CompetitiveMode.Ranking.GetCompetitiveGlobalRanking", "FilterRankingForCrossplay", "RankingKeepAll", A0, A1),
        Rnn(68, Cl, "HeavyMetalMachines.CompetitiveMode.Ranking.GetCompetitiveFriendsRanking", "FilterRankingForCrossplay", "RankingKeepAll", A0, A1),
        Start(69, Cl, Ranking, "SetupAfterRefreshRanking", "RankingShown"),
        new HookRow { No = 70, Side = Cl, Kind = Kind.Start, Type = "HeavyMetalMachines.Swordfish.CustomWSExtensions",
            Method = "ExecuteAsObservable", AllGenericOverloads = true, ParamCount = 3, Hook = "FriendsWsTrace", Args = new[] { A1 } },
        Start(71, Cl, "HeavyMetalMachines.Frontend.HudWindowManager", "GameState_ListenToStateChanged", "HudStateChanged", A0),
        Const(72, Cl, "Pocketverse.NetworkClient", "OpenConnection", Site.LocalPort, "ClientLocalPort"),
        Val(73, Cl, "Pocketverse.AuthenticationSerializer", "SerializeAuthenticationRequest", Site.LoginName, "HmmReborn.CarChoice::LoginName"),
        ArgAt(74, Cl, "HeavyMetalMachines.UserInfo", "InternalConnectToServer", 1, "HmmReborn.CarChoice::Narrator", A1),
        Skip(75, Cl, Chat, "ClientReceiveMessage", "HmmReborn.CarSwap::ClientChat", null, A0, A2),
        Call(76, Cl, Chat, "ClientSendMessage", Site.IsSpectating, "SpectatorChatBlocked"),
        Rdec(77, Cl, "HeavyMetalMachines.PlayerInventory", "HasItemOfType", "ArenaOwns"),
        Rdec(78, Cl, "HeavyMetalMachines.Customizations.Skins.GetLocalPlayerAvailableSkins", "IsSkinBought", "ArenaOwns"),
        Val(79, Cl, "HeavyMetalMachines.Store.Infrastructure.SkipSwordfishStoreItemProvider", "GetAllStoreItems", Site.HardPrice, "ArenaHardPrice"),
        Val(80, Cl, "HeavyMetalMachines.Store.Infrastructure.SkipSwordfishStoreItemProvider", "GetAllStoreItems", Site.SoftPrice, "ArenaSoftPrice"),
        RIf(81, Cl, Purchase, "PurchaseWithSoftCurrency", "ArenaActive", None, "ArenaBuySoft", A1),
        RIf(82, Cl, Purchase, "PurchaseWithHardCurrency", "ArenaActive", None, "ArenaBuyHard", A1),
        Skip(83, Cl, "SwordfishStore", "GetBalance", "ArenaGetBalance", null, A0, A1),
        Rnn(84, Cl, "HeavyMetalMachines.PlayerInventory", "GetInventoryAdapterByKind", "OfflineInventoryAdapter", A0, A1),
        Skip(85, Cl, "HeavyMetalMachines.Store.Presenter.LegacyNGuiStorePresenter", "InitializeDlcObservation", "SkipOfflineDlcObservation", null),
        Skip(86, Cl, "HeavyMetalMachines.Inventory.Presenter.LegacyInventoryPresenter", "InitializeDlcObservation", "SkipOfflineDlcObservation", null),
        Skip(87, Cl, PassWs, "SaveCustomizationsSelected", "ArenaSaveEquipped", null, A0, A1, A2, A3),
        Skip(88, Cl, "HeavyMetalMachines.Battlepass.BattlepassPremiumShopComponent", "OnBuyPremiumRequested", "ArenaPassPremiumRequested", null),
        Skip(89, Cl, "HeavyMetalMachines.Battlepass.BattlepassComponent", "MetalpassBuyLevelRequest", "ArenaPassLevelsRequested", null, A1),
        Skip(90, Cl, "HeavyMetalMachines.Battlepass.BattlepassRewardComponent", "MetalpassBuyLevelRequest", "ArenaPassLevelsRequested", null, A1),
        Skip(91, Cl, "HeavyMetalMachines.Frontend.ItemBuyWindow", "ShowBuyWindow", "ArenaBuyWindowShown", null, A1, A5),
        Skip(92, Cl, PassWs, "ClaimRewards", "ArenaPassClaim", null, A0, A1, A2, A3, A4, A5),
        Skip(93, Cl, PassWs, "ClaimAllRewards", "ArenaPassClaimAll", null, A0, A1, A2, A3, A4),
        Rnn(94, Cl, "HeavyMetaMachines.SkipSwordfish.SkipSwordfishGetBattlepassSeasonProvider", "GetSeason", "ArenaPassSeason", A0),
        Skip(95, Cl, PassWs, "MarkMissionsAsSeen", "ArenaPassMissionsSeen", null, A0, A1, A2, A3),
        Rnn(96, Cl, "HeavyMetalMachines.Matchmaking.Queue.MatchmakingCustomTrainingQueueJoin", "JoinTraining", "ArenaJoinTraining", A0, A1),
        Rnn(97, Cl, MainMenu, "SkipSwordfishStartMatch", "ArenaStartMatch", A0),
        Skip(98, Cl, MainMenu, "CancelMatchMaking", "ArenaCancelMatch", null),
        Skip(99, Cl, "HeavyMetalMachines.Matchmaking.Queue.LegacyCancelMatchmakingMatchSearch", "Cancel", "ArenaCancelMatch", null),
        Skip(100, Cl, "HeavyMetalMachines.Matchmaking.Queue.CancelMatchmakingMatchSearch", "Cancel", "ArenaCancelMatch", null),
        Skip(101, Cl, "Pocketverse.NetworkClient", "ShowDisconnectionWindow", "ArenaConnectionLost", null, A0, A1, A2, A3),
        Rnn(102, Cl, "HeavyMetalMachines.Frontend.ArenaSelector.LegacyArenaSelectorCardsProvider", "Get", "ArenaSelectorCards", A0, A1),
        Skip(103, Cl, MainMenu, "SendMatchAccepted", "ArenaAcceptMatch", null),
        Skip(104, Cl, MainMenu, "SendRejectMatch", "ArenaRefuseMatch", null),
        Rnn(105, Cl, "FakeMatchmakingService", "GetCurrentQueueName", "ArenaQueueName", A0),
        Rnn(106, Cl, "HeavyMetalMachines.MatchMakingQueue.Infra.MatchmakingService", "GetCurrentQueueName", "ArenaQueueName", A0),
        Rnn(107, Cl, "SwordfishMatchRecordProvider", "Get", "ArenaMatchRecords", A0, A1),
        Skip(108, Cl, "HeavyMetalMachines.Frontend.MainMenuProfileMatches", "LoadHistoryData", "ArenaLoadHistory", null, A0),
        Skip(109, Cl, "HeavyMetalMachines.VFX.PlotKids.CustomMatchController", "CreateLobby", "ArenaCustomCreate", null),
        Skip(110, Cl, "HeavyMetalMachines.VFX.PlotKids.CustomMatchController", "JoinLobby", "ArenaCustomJoin", null, A1),
        Skip(111, Cl, Lobby, "LeaveLobby", "ArenaCustomLeave", null, A0),
        Skip(112, Cl, Lobby, "ChangeLobbyMemberTeam", "ArenaCustomTeam", null, A0, A1, A2),
        Skip(113, Cl, Lobby, "SwitchPlayerPosition", "ArenaCustomSwitch", null, A0),
        Skip(114, Cl, Lobby, "TrySendMatchConfiguration", "ArenaCustomArena", null, A0, A1),
        Skip(115, Cl, Lobby, "StartCustomMatch", "ArenaCustomStart", null, A0),
        // Compiler-generated closure: located by the nested type name containing <OnButtonClick_BanPlayer>.
        new HookRow { No = 116, Side = Cl, Kind = Kind.Skip, Type = "LobbyMemberGUIItem", NestedContains = "<OnButtonClick_BanPlayer>",
            Method = "<>m__0", Hook = "ArenaCustomKick", Args = new[] { A0 } },
        RIf(117, Cl, "HeavymetalMachines.ReportSystem.FeedbackWindowPresenter", "Initialize", "SkipFeedbackWindow", None, "NoFeedbackWindow", A1),
        // #118 (Assembly-CSharp.dll, invites binding) is applied by InvitesBinding, not from this table.

        // Cosmetic mods (docs/mods/especificacao.md): local chat commands and sound replacement.
        Skip(131, Cl, Chat, "ClientSendMessage", "HmmReborn.CarSwap::ClientCommand", null, A0, A2),
        With(ArgAt(132, Cl, Fmod, "PlayAtVolume", 2, "HmmReborn.CosmeticSounds::PlayOnTransform", A0, A1, A2),
            "AudioEventAsset", "UnityEngine.Transform", "System.Single", "System.Boolean"),
        With(Skip(133, Cl, Fmod, "PlayAtVolume", "HmmReborn.CosmeticSounds::PlayAtPoint", null, A0, A1, A2),
            "AudioEventAsset", "UnityEngine.Vector3", "System.Single"),
        Skip(134, Cl, Fmod, "PlayOneShotAt", "HmmReborn.CosmeticSounds::PlayOneShot", null, A0, A1, A2),

        // ---------------- 6.3 Server ----------------
        ArgAt(119, S, Auth, "FakeAuthentication", 1, "HmmReborn.CarChoice::TakeFromLogin", A1),
        Start(120, S, Auth, "FakeRequest", "HmmReborn.CarChoice::ChooseTeam", A0, A1),
        Start(121, S, Auth, "FakeNarrator", "HmmReborn.CarChoice::FreeNarratorSeats", A0),
        Call(122, S, ServerPick, "GetCharacterId", Site.CharacterIndex, "HmmReborn.CarChoice::CharacterIndex"),
        Call(123, S, ServerPick, "GetSkinId", Site.SkinItemName, "HmmReborn.CarChoice::SkinItemName"),
        BindReal(124, S, "HeavyMetalMachines.CharacterSelection.Server.CharacterSelectionServerInstaller", "IExecuteCharacterSelection"),
        Rnn(125, S, "HeavyMetalMachines.CharacterSelection.Server.Swordfish.SkipSwordfishEquippedSkinsProvider", "Get", "ArenaEquippedSkins", A0),
        Skip(126, S, "Standard_Assets.Scripts.HMM.Match.LegacySetMatchPlayersPicks", "Set", "ArenaPicksArrived", null, A1),
        Skip(127, S, Chat, "ReceiveMessage", "HmmReborn.CarSwap::ServerChat", null, A0, A2),
        Skip(128, S, Chat, "IsValidChatSender", "AnyoneMayChat", 1),
        RIf(129, S, "HeavyMetalMachines.BotAI.GetBotDifficulty", "Get", "HasBotDifficulty", new[] { A1 }, "BotDifficulty", A1),
        new HookRow { No = 130, Side = S, Kind = Kind.Nop, Type = "Infra.PreStart", Method = "TryPreAllocateMemory" },
    };

    /// <summary>Row number of the Assembly-CSharp.dll invites rebind (client side).</summary>
    public const int InvitesRow = 118;

    // ---- row builders ----

    static HookRow Row(int no, Side side, Kind kind, string type, string method, string hook, Arg[] args)
    {
        var row = new HookRow { No = no, Side = side, Kind = kind, Type = type, Method = method, Args = args ?? None };
        if (hook != null)
        {
            int sep = hook.IndexOf("::", StringComparison.Ordinal);
            if (sep >= 0) { row.HookType = hook.Substring(0, sep); row.Hook = hook.Substring(sep + 2); }
            else row.Hook = hook;
        }
        return row;
    }

    static HookRow Start(int no, Side s, string type, string method, string hook, params Arg[] args) =>
        Row(no, s, Kind.Start, type, method, hook, args);

    static HookRow Skip(int no, Side s, string type, string method, string hook, int? ret, params Arg[] args)
    {
        var row = Row(no, s, Kind.Skip, type, method, hook, args);
        row.SkipReturn = ret;
        return row;
    }

    static HookRow Rnn(int no, Side s, string type, string method, string hook, params Arg[] args) =>
        Row(no, s, Kind.ReturnIfNotNull, type, method, hook, args);

    static HookRow Rdec(int no, Side s, string type, string method, string hook) =>
        Row(no, s, Kind.ReturnIfDecided, type, method, hook, new[] { A1 });

    static HookRow RIf(int no, Side s, string type, string method, string cond, Arg[] condArgs, string hook, params Arg[] args)
    {
        var row = Row(no, s, Kind.ReturnIf, type, method, hook, args);
        row.CondHook = cond;
        row.CondArgs = condArgs;
        return row;
    }

    static HookRow ArgAt(int no, Side s, string type, string method, int target, string hook, params Arg[] args)
    {
        var row = Row(no, s, Kind.Arg, type, method, hook, args);
        row.TargetArg = target;
        return row;
    }

    static HookRow Val(int no, Side s, string type, string method, Site site, string hook, params Arg[] extra)
    {
        var row = Row(no, s, Kind.Transform, type, method, hook, extra);
        row.Site = site;
        return row;
    }

    static HookRow Call(int no, Side s, string type, string method, Site site, string hook)
    {
        var row = Row(no, s, Kind.Redirect, type, method, hook, None);
        row.Site = site;
        return row;
    }

    static HookRow Const(int no, Side s, string type, string method, Site site, string hook)
    {
        var row = Row(no, s, Kind.Constant, type, method, hook, None);
        row.Site = site;
        return row;
    }

    static HookRow BindReal(int no, Side s, string installer, string contract) =>
        new() { No = no, Side = s, Kind = Kind.BindReal, Type = installer, Method = "InstallBindings", Contract = contract };

    static HookRow With(HookRow row, params string[] paramTypes)
    {
        row.Params = paramTypes;
        return row;
    }
}

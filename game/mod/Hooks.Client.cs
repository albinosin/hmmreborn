using System;
using System.Reflection;

namespace HmmReborn
{
    /// <summary>Hooks the patcher applies only to the players' game (game/patcher/Hooks.Client.cs).</summary>
    public static partial class Hooks
    {
        // The in-game login (GameLogin.cs). Start of Infra.PreStart.Start: if (ArenaLoginBeforeLoad(this)) return; the game
        // loads only after the login. Start of Starter.ContinueToNextState: the account name becomes PlayerName (never skips).
        public static bool ArenaLoginBeforeLoad(object preStart) => GameLogin.BeforeLoad(preStart);
        public static bool ArenaLoginAtStarter(object starter) => GameLogin.AtStarter(starter);
        public static UniRx.IObservable<System.Collections.Generic.List<HeavyMetalMachines.News.Business.NewsRecommendationItem>> NewsBannersGet(object self) => NewsBanners.Get();
        public static HeavyMetalMachines.Spectator.CrossplayPlatformQueueSettings SpectatorQueueFilter(object self) => SpectatorScreen.QueueFilter(self);
        public static UniRx.IObservable<UniRx.Unit> RankedQueueDays(object presenter, string regionName) => RankedSchedule.QueueDays(presenter, regionName);
        public static System.Collections.Generic.List<HeavyMetalMachines.Storyteller.Presenting.IStorytellerMatchInfo> SpectatorMatches(object presenter, object servers) => RankedSchedule.SpectatorMatches(presenter, servers);
        // GroupManager.LeaveGroup(shuttingDown): closing the game outside any group threw in ClearGroup (offline services
        // missing). Nothing to leave then: skip.
        public static bool GroupLeaveSkip(Assets.Standard_Assets.Scripts.HMM.PlotKids.Social.GroupManager gm, bool shuttingDown)
        {
            try { return shuttingDown && (gm == null || !gm.IsUserInGroupOrPendingInvite); }
            catch { return shuttingDown; }
        }
        // Friends' private chat through the API (FriendChat.cs): ChatManager.SendMessageToUser / SendMessageToPlayer.
        public static bool ChatSendUser(ClientAPI.Objects.IUser user, string message, string bag) => user != null && FriendChat.Send(user.UniversalID, message, bag);
        public static bool ChatSendPlayer(HeavyMetalMachines.IPlayer player, string message, string bag) => player != null && FriendChat.Send(player.UniversalId, message, bag);
        // Esc menu "Sair do jogo" (EscMenuGui.QuitApplication): during a match it leaves the match instead of closing the game.
        public static bool EscMenuQuit(HeavyMetalMachines.Frontend.EscMenuGui gui) => EscQuit.Quit(gui);
        // Region window (Regions.cs): only "Brasil", ping = round trip to the API.
        public static bool RegionsCreate(RegionController rc) => Regions.Create(rc);
        public static bool RegionsPing(RegionController rc) => Regions.RequestPing(rc);
        public static void RegionsHideOthers(RegionGUI gui) => Regions.HideOthers(gui);
        public static bool CashShopAwake(HeavyMetalMachines.Frontend.ShopCashGUI gui) => CashShop.Awake(gui);
        public static bool CashShopLoad(HeavyMetalMachines.Frontend.ShopCashGUI gui) => CashShop.Load(gui);
        public static bool CashShopClick(HeavyMetalMachines.Frontend.ShopCashGUI gui, int index) => CashShop.Click(gui, index);

        // "Denunciar" window (Reports.cs): who it is about, and the report itself to the API.
        public static bool ReportShow(object presenter, HeavyMetalMachines.Match.PlayerData player) => Reports.Show(player);
        public static UniRx.IObservable<bool> ReportCreate(object creator, HeavyMetalMachines.ReportSystem.DataTransferObjects.ReportRequestBag bag) => Reports.Create(bag);

        // Spectators chat with everyone like in the game's custom matches (only there did Hoplon allow it).
        // ChatService.ClientSendMessage: replaces SpectatorController.IsSpectating in "spectators may not chat".
        public static bool SpectatorChatBlocked() => false;

        // ---- ArenaHub store (ArenaHubStore.cs); every hook is a no-op unless the ArenaHub launcher set ARENAHUB_API/TOKEN ----

        // Start of PlayerInventory.HasItemOfType(id) and GetLocalPlayerAvailableSkins.IsSkinBought(id):
        // r = ArenaOwns(id); if (r != -1) return r != 0;
        public static int ArenaOwns(Guid itemTypeId) => ArenaHubStore.Owns(itemTypeId);

        // SkipSwordfishStoreItemProvider.GetAllStoreItems: the offline prices (999 soft, 99 hard) -> the ArenaHub prices.
        /// <summary>
        /// The player-feedback window ("Aviso! ... reportado por comportamento inadequado"): offline it shows a fake
        /// warning; the client never opens it (the empty observable ends the watcher's chain before Show).
        /// </summary>
        public static bool ArenaSaveEquipped(HeavyMetalMachines.Items.DataTransferObjects.CustomizationBagAdapter bag, object state,
            ClientAPI.SwordfishClientApi.ParameterizedCallback<string> ok, ClientAPI.SwordfishClientApi.ErrorCallback error) =>
            ArenaHubStore.SaveEquipped(bag, state, ok, error);

        // Metal Pass (MetalPass.cs). The "requested" ones are prologues: they always let the game's method run.
        public static bool ArenaPassPremiumRequested() { if (ArenaHubStore.Active) MetalPass.PremiumRequested(); return false; }
        public static bool ArenaPassLevelsRequested(int levels) { if (ArenaHubStore.Active) MetalPass.LevelsRequested(levels); return false; }
        public static bool ArenaBuyWindowShown(Assets.ClientApiObjects.IItemType item, int quantity) { if (ArenaHubStore.Active) MetalPass.BuyWindowShown(item, quantity); return false; }
        public static bool ArenaPassClaim(object state, long playerId, int level, bool premium,
            ClientAPI.SwordfishClientApi.ParameterizedCallback<string> ok, ClientAPI.SwordfishClientApi.ErrorCallback error) =>
            MetalPass.Claim(state, level, premium, ok, error);
        public static bool ArenaPassClaimAll(object state, long playerId, System.Collections.Generic.List<HeavyMetalMachines.DataTransferObjects.Progression.ClaimRewardInfo> infos,
            ClientAPI.SwordfishClientApi.ParameterizedCallback<string> ok, ClientAPI.SwordfishClientApi.ErrorCallback error) =>
            MetalPass.ClaimAll(state, infos, ok, error);

        public static HeavyMetalMachines.Battlepass.BattlepassSeason ArenaPassSeason(object self) => MetalPass.Season();
        public static bool ArenaPassMissionsSeen(object state, string playerId,
            ClientAPI.SwordfishClientApi.ParameterizedCallback<string> ok, ClientAPI.SwordfishClientApi.ErrorCallback error) =>
            MetalPass.MissionsSeen(state, ok, error);

        public static UniRx.IObservable<UniRx.Unit> ArenaJoinTraining(object queueJoin, string config) => Training.Join(queueJoin, config);
        public static System.Collections.IEnumerator ArenaStartMatch(object mainMenu) => Casual.Search(mainMenu);
        public static bool ArenaCancelMatch() => Casual.Cancel();
        public static bool ArenaConnectionLost(object client, string message, string okText, System.Action onOk) => Rejoin.Lost(client, message, okText, onOk);
        public static HeavyMetalMachines.Frontend.ArenaSelector.ArenaCardInfo[] ArenaSelectorCards(object provider, UnityEngine.Sprite[] sprites) => ArenaCards.Get(provider, sprites);
        public static bool ArenaAcceptMatch() => Casual.Accept();
        public static bool ArenaRefuseMatch() => Casual.Refuse();
        public static string ArenaQueueName(object service) => Casual.QueueName();

        public static bool ArenaLoadHistory(object window) => Profile.LoadHistoryWindow(window);

        // "Partida Customizada" on ArenaHub rooms (CustomLobby).
        public static bool ArenaCustomCreate() => CustomLobby.Create();
        public static bool ArenaCustomJoin(string accessCode) => CustomLobby.Join(accessCode);
        public static bool ArenaCustomLeave(object ui) => CustomLobby.Leave(ui);
        public static bool ArenaCustomTeam(object ui, ClientAPI.Objects.Partial.LobbyMember member, ClientAPI.Objects.Partial.LobbyTeam team) => CustomLobby.ChangeTeam(ui, member, team);
        public static bool ArenaCustomSwitch(object ui) => CustomLobby.Switch(ui);
        public static bool ArenaCustomKick(object confirm) => CustomLobby.Kick(confirm);
        public static bool ArenaCustomArena(object ui, HeavyMetalMachines.CustomMatch.CustomMatchConfiguration cfg) => CustomLobby.Arena(ui, cfg);
        public static bool ArenaCustomStart(object ui) => CustomLobby.Start(ui);

        public static UniRx.IObservable<HeavyMetalMachines.Matches.Models.MatchRecord[]> ArenaMatchRecords(object provider, int count) => Profile.MatchRecords(count);

        public static bool SkipFeedbackWindow() => !Entry.ServerMode;
        public static UniRx.IObservable<UniRx.Unit> NoFeedbackWindow(object info) => UniRx.Observable.Empty<UniRx.Unit>();

        public static int ArenaSoftPrice(int offline, HeavyMetalMachines.Store.Business.StoreItem item) => ArenaHubStore.SoftPrice(offline, item);
        public static int ArenaHardPrice(int offline, HeavyMetalMachines.Store.Business.StoreItem item) => ArenaHubStore.HardPrice(offline, item);

        // Start of PurchaseStoreItem.PurchaseWithSoftCurrency / PurchaseWithHardCurrency: if (ArenaActive()) return ArenaBuy...(purchase);
        public static bool ArenaActive() => ArenaHubStore.Active;
        public static UniRx.IObservable<HeavyMetalMachines.Store.Business.PurchaseStoreItem.PurchaseResult> ArenaBuySoft(
            HeavyMetalMachines.Store.Business.PurchaseStoreItem.SoftCurrencyPurchase purchase) => ArenaHubStore.Buy(purchase, "fame");
        public static UniRx.IObservable<HeavyMetalMachines.Store.Business.PurchaseStoreItem.PurchaseResult> ArenaBuyHard(
            HeavyMetalMachines.Store.Business.PurchaseStoreItem.HardCurrencyPurchase purchase) => ArenaHubStore.Buy(purchase, "hc");

        // Start of LegacyNGuiStorePresenter / LegacyInventoryPresenter.InitializeDlcObservation: skip it on the client.
        // Offline, the fake DLC service reports "DLC changed" right away, and both screens answer by going back to the
        // main menu: the store and the inventory closed half a second after opening.
        public static bool SkipOfflineDlcObservation() => !Entry.ServerMode;

        // Start of PlayerInventory.GetInventoryAdapterByKind(kind): r = OfflineInventoryAdapter(this, kind); if (r != null) return r;
        public static HeavyMetalMachines.InventoryAdapter OfflineInventoryAdapter(HeavyMetalMachines.PlayerInventory inventory,
            InventoryBag.InventoryKind kind) => OfflineInventory.AdapterByKind(inventory, kind);

        // Start of SwordfishStore.GetBalance(action, type): if (ArenaGetBalance(this, action)) return;
        public static bool ArenaGetBalance(SwordfishStore store, Action action) => ArenaHubStore.GetBalance(store, action);

        // Start of HudWindowManager.GameState_ListenToStateChanged. The HUD only learns it is in a match (State=Game,
        // which the ESC/options menu requires) through listeners that InstallListeners() adds when the client passes the
        // Welcome/login state. DirectMatch skips Welcome, so install them on the first state change instead.
        public static void HudStateChanged(object hudWindowManager)
        {
            if (Entry.ServerMode) return;
            const BindingFlags Private = BindingFlags.Instance | BindingFlags.NonPublic;
            Type t = hudWindowManager.GetType();
            FieldInfo installed = t.GetField("_stateListenersInstalled", Private);
            if ((bool)installed.GetValue(hudWindowManager)) return;
            try
            {
                t.GetMethod("InstallListeners", Private).Invoke(hudWindowManager, null);
                Log.Info("HUD state listeners installed");
            }
            catch (Exception e)
            {
                // InstallListeners sets its flag first, so a partial failure is not retried. The one listener that
                // matters for ESC is the bomb phase change; make sure it is there.
                Log.Error("HUD InstallListeners failed, subscribing bomb phase only: " + (e.InnerException ?? e));
                var bombManager = Pocketverse.GameHubBehaviour.Hub.BombManager;
                EventInfo ev = bombManager.GetType().GetEvent("ListenToPhaseChange");
                ev.AddEventHandler(bombManager, Delegate.CreateDelegate(ev.EventHandlerType, hudWindowManager,
                    t.GetMethod("BombManager_ListenToPhaseChange", Private)));
            }
        }

        // Replaces the constant local UDP port 33000 in NetworkClient.OpenConnection. A fixed port means a second
        // client on the same PC fails to bind; 0 lets the OS pick a free one (the server never connects back to it).
        public static int ClientLocalPort() => 0;

        // Friends through the HmmReborn API (Friends.cs). IFriend = SkipSwordfishFriendService, custom WS = SkipSwordfishCustomWS.
        public static bool FriendsInviteReceivedAdd(object self, System.EventHandler<ClientAPI.Social.Friend.FriendEventArgs.UserFriendEventArgs> h) => Friends.InviteReceivedAdd(self, h);
        public static bool FriendsInviteReceivedRemove(object self, System.EventHandler<ClientAPI.Social.Friend.FriendEventArgs.UserFriendEventArgs> h) => Friends.InviteReceivedRemove(self, h);
        public static bool FriendsGetAll(object self, object state, System.Guid userId, ClientAPI.SwordfishClientApi.ParameterizedCallback<ClientAPI.Objects.UserFriend[]> cb, ClientAPI.SwordfishClientApi.ErrorCallback err) => Friends.GetAll(self, state, userId, cb, err);
        public static bool FriendsSendInvite(object self, object state, long id, ClientAPI.SwordfishClientApi.Callback cb, ClientAPI.SwordfishClientApi.ErrorCallback err) => Friends.SendInvite(self, state, id, cb, err);
        public static bool FriendsAccept(object self, object state, long id, ClientAPI.SwordfishClientApi.Callback cb, ClientAPI.SwordfishClientApi.ErrorCallback err) => Friends.Accept(self, state, id, cb, err);
        public static bool FriendsDecline(object self, object state, long id, ClientAPI.SwordfishClientApi.Callback cb, ClientAPI.SwordfishClientApi.ErrorCallback err) => Friends.Decline(self, state, id, cb, err);
        public static bool FriendsCancel(object self, object state, long id, ClientAPI.SwordfishClientApi.Callback cb, ClientAPI.SwordfishClientApi.ErrorCallback err) => Friends.Cancel(self, state, id, cb, err);
        public static bool FriendsRemove(object self, object state, long id, ClientAPI.SwordfishClientApi.Callback cb, ClientAPI.SwordfishClientApi.ErrorCallback err) => Friends.Remove(self, state, id, cb, err);
        public static UniRx.IObservable<HeavyMetalMachines.CompetitiveMode.Players.PlayerCompetitiveRankingPosition[]> RankingSkipNicknames(object self, HeavyMetalMachines.CompetitiveMode.Players.PlayerCompetitiveRankingPosition[] ranks) => Ranking.SkipNicknames(self, ranks);
        public static bool RankingBeforeScroller(object self, HeavyMetalMachines.CompetitiveMode.Players.PlayerCompetitiveRankingPosition[] ranks) => Ranking.BeforeScroller(self, ranks);
        public static HeavyMetalMachines.CompetitiveMode.Players.PlayerCompetitiveRankingPosition[] RankingKeepAll(object self, HeavyMetalMachines.CompetitiveMode.Players.PlayerCompetitiveRankingPosition[] list) => Ranking.KeepAll(self, list);
        public static void RankingShown() => Ranking.Trace("lista pronta");
        public static HeavyMetalMachines.CompetitiveMode.Seasons.CompetitiveSeason RankedSeason(long id) => RankedSchedule.Season(null, id);
        public static UniRx.IObservable<HeavyMetalMachines.Matchmaking.Configuration.QueueConfiguration> RankedQueueConfig(object self, string queueName, string regionName) => RankedSchedule.QueueConfig(self, queueName, regionName);
        public static UniRx.IObservable<HeavyMetalMachines.CompetitiveMode.Matchmaking.CompetitiveQueueJoinabilityResult> RankedJoinable(object self) => RankedSchedule.Joinable(self);
        public static void FriendsWsTrace(string method) => Log.Info("friends: jogo pede ws " + method);
        public static bool FriendsCustomWS(object self, object state, string method, string args, ClientAPI.SwordfishClientApi.ParameterizedCallback<string> cb, ClientAPI.SwordfishClientApi.ErrorCallback err) => Friends.CustomWS(self, state, method, args, cb, err);
    }
}

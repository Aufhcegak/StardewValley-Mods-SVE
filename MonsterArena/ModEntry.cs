using System;
using System.Collections.Generic;
using System.Linq;
using HarmonyLib;
using Microsoft.Xna.Framework;
using StardewModdingAPI;
using StardewModdingAPI.Events;
using StardewValley;
using StardewValley.Menus;
using StardewValley.Monsters;

namespace MonsterArena;

public class ModEntry : Mod
{
    internal static ModEntry Instance = null!;
    internal ArenaManager Arena = null!;
    private IModHelper Helper = null!;

    public override void Entry(IModHelper helper)
    {
        Instance = this;
        this.Arena = new ArenaManager(helper, this.Monitor);
        this.Helper = helper;
        ArenaManager.SessionEndBroadcast = this.BroadcastSessionEnd;
        ArenaManager.GuestLeaveRequested = this.RequestGuestLeave;
        ArenaManager.PayRefund = this.PayRefund;

        var harmony = new Harmony(this.ModManifest.UniqueID);
        harmony.Patch(
            original: AccessTools.Method(typeof(GameLocation), nameof(GameLocation.performAction), new[] { typeof(string[]), typeof(Farmer), typeof(xTile.Dimensions.Location) }),
            prefix: new HarmonyMethod(typeof(ModEntry), nameof(ModEntry.BeforePerformAction))
        );
        harmony.Patch(
            original: AccessTools.Method(typeof(GameLocation), nameof(GameLocation.monsterDrop), new[] { typeof(Monster), typeof(int), typeof(int), typeof(Farmer) }),
            prefix: new HarmonyMethod(typeof(ModEntry), nameof(ModEntry.BeforeMonsterDrop))
        );

        helper.Events.Content.AssetRequested += new ArenaMapAsset().OnAssetRequested;
        helper.Events.Content.AssetRequested += this.OnAssetRequested;
        helper.Events.GameLoop.UpdateTicked += this.OnUpdateTicked;
        helper.Events.Player.Warped += this.OnWarped;
        // 联机消息:访客购买/请求进竞技场 → 主机
        helper.Events.Multiplayer.ModMessageReceived += this.OnModMessageReceived;
        helper.Events.GameLoop.SaveLoaded += this.OnSaveLoaded;
        helper.Events.GameLoop.ReturnedToTitle += this.OnReturnedToTitle;
        helper.Events.GameLoop.DayStarted += this.OnDayStarted;
        helper.ConsoleCommands.Add("ma_arena", "Open the monster arena shop (debug).", (_, __) => this.OpenShop());
        helper.ConsoleCommands.Add("ma_test", "Queue 2 test monsters and enter the arena (debug).", (_, __) =>
        {
            this.Arena.QueuePurchase(MonsterCatalog.All[0], 2);
            this.Arena.QueuePurchase(MonsterCatalog.All[11], 1);
            this.Arena.BeginSession();
        });
        helper.ConsoleCommands.Add("ma_selftest", "Construct every catalog monster and hit-test it (debug).", (_, __) => this.RunSelfTest());
        helper.ConsoleCommands.Add("ma_f1debug", "Check every live arena monster against Data/Monsters the way Lookup Anything does (debug).", (_, __) => this.RunF1Debug());
        helper.ConsoleCommands.Add("ma_spawnall", "Queue every catalog monster and enter the arena (debug).", (_, __) =>
        {
            for (int i = 0; i < MonsterCatalog.All.Count; i++)
                this.Arena.QueuePurchase(MonsterCatalog.All[i], 1);
            this.Arena.BeginSession();
            this.Monitor.Log($"[ma_spawnall] 已进竞技场: 全部 {MonsterCatalog.All.Count} 种怪物各 1 只。", LogLevel.Info);
        });

        // automated test hook: if autotest.txt sits next to the DLL, run the self-test
        // automatically right after a save loads (used for headless regression runs)
        this.autotestPending = System.IO.File.Exists(System.IO.Path.Combine(helper.DirectoryPath, "autotest.txt"));
    }

    /// <summary>Expose a tiny API so an automated self-test mod can drive the arena.</summary>
    public override object? GetApi(IModInfo mod) => new MonsterArenaApi(this.Arena);

    public class MonsterArenaApi
    {
        private readonly ArenaManager arena;
        public MonsterArenaApi(ArenaManager arena) => this.arena = arena;
        public void QueueFirst(int count) => this.arena.QueuePurchase(MonsterCatalog.All[0], count);
        public void QueueIndex(int index, int count) => this.arena.QueuePurchase(MonsterCatalog.All[index], count);
        public void Begin() => this.arena.BeginSession();
        public int Remaining() => this.arena.RemainingMonsters();
        public bool Active => this.arena.SessionActive;
    }

    /// <summary>联机消息类型与载荷(访客 → 主机)。</summary>
    private const string MsgBuy = "ma_buy";
    private const string MsgEnter = "ma_enter";
    private const string MsgEnterAck = "ma_enter_ack";
    private const string MsgSessionEnd = "ma_session_end";
    /// <summary>访客离场 → 主机结算其存活怪份额并收回其怪。</summary>
    private const string MsgLeave = "ma_leave";
    /// <summary>主机 → 访客:退款到账通知(钱已由主机改 team 钱包自动同步)。</summary>
    private const string MsgRefund = "ma_refund";

    /// <summary>主机:广播竞技场会话结束(访客清 SessionActive,防"再点开打进空场")。</summary>
    public void BroadcastSessionEnd()
    {
        if (!Game1.IsMasterGame) return;
        Helper.Multiplayer.SendMessage(new object(), MsgSessionEnd, new[] { ModManifest.UniqueID });
    }

    /// <summary>客机:通知主机结算自己的离场退款(主机按存活怪的买家标记清算并收回该客机买的怪)。</summary>
    private void RequestGuestLeave()
    {
        this.Helper.Multiplayer.SendMessage(new object(), MsgLeave, new[] { ModManifest.UniqueID });
    }

    /// <summary>退款出口:本机玩家直接加钱;联机玩家由主机改 team 钱包(原版
    /// ManorHouse.sendMoney 同款机制,离线玩家也会记账到其个人钱包)再发 MsgRefund 通知显示。</summary>
    private void PayRefund(long buyerId, int amount)
    {
        if (buyerId == Game1.player.UniqueMultiplayerID)
        {
            Game1.player.Money += amount;
            return;
        }
        var who = Game1.GetPlayer(buyerId);   // 含离线玩家(记账到其个人钱包,回归联机时到账)
        if (who == null)
        {
            this.Monitor.Log($"[ma] 退款 {amount} 金无法送达玩家 {buyerId}(查无此人)。", LogLevel.Warn);
            return;
        }
        Game1.player.team.AddIndividualMoney(who, amount);
        this.Helper.Multiplayer.SendMessage(
            new RefundPayload { Amount = amount }, MsgRefund, new[] { ModManifest.UniqueID }, new[] { buyerId });
        this.Monitor.Log($"[ma] 已退款 {amount} 金给玩家 {buyerId}。", LogLevel.Info);
    }

    private class BuyPayload
    {
        public string MonsterName = "";
        public int Count;
    }

    /// <summary>主机回给访客的进场确认:Ok=false 表示主机侧没有可打的怪(拒绝进,防打空场)。</summary>
    private class EnterAckPayload
    {
        public bool Ok;
        public int MonsterCount;
    }

    /// <summary>主机发给访客的退款到账通知载荷。</summary>
    private class RefundPayload
    {
        public int Amount;
    }

    /// <summary>主机对"购买池为空的进场请求"的延迟重试窗口(ticks,60/s)。
    /// 吸收 MsgBuy 与 MsgEnter 的网络乱序:客机刚买完立刻点开打时,两条消息可能不同批到达。</summary>
    private const int EnterRetryTicks = 40;

    /// <summary>主机:等待重试的进场请求(playerId → 到期 tick)。</summary>
    private readonly Dictionary<long, int> enterRetryUntil = new();
    /// <summary>客机:已发出进场请求的时间(超时无 ack 时提示重试)。</summary>
    private int enterRequestSentTick = -1;

    /// <summary>主机收到访客消息:买怪(加入共享池) / 请求进竞技场(刷怪)。
    /// ⚠️ 不能在最上面拦 !Game1.IsMasterGame —— 那样访客端永远收不到 MsgEnterAck/MsgSessionEnd,
    /// 这就是"访客无论如何都进不了竞技场,只能房主进"的根因(用户实测)。各分支内部自行判断。</summary>
    private void OnModMessageReceived(object? sender, ModMessageReceivedEventArgs e)
    {
        if (e.FromModID != ModManifest.UniqueID)
            return;
        if (!Context.IsWorldReady)
            return;
        try
        {
            switch (e.Type)
            {
                case MsgBuy:
                {
                    // 只主机入池:MsgBuy 是广播消息,其他客机也会收到;客机本地没有共享池,入池会造成误导提示
                    if (!Game1.IsMasterGame)
                        break;
                    var payload = e.ReadAs<BuyPayload>();
                    var cat = MonsterCatalog.All.FirstOrDefault(c => c.Name == payload.MonsterName);
                    if (cat != null && payload.Count > 0)
                    {
                        this.Arena.QueuePurchase(cat, payload.Count, e.FromPlayerID);
                        // 会话进行中(可能是别的玩家在打):新买的怪【立即】刷进竞技场,
                        // 修复"会话开着时买怪 → 怪卡在共享池永远不出现"的丢怪 bug。
                        int spawned = this.Arena.SpawnPendingIntoSession();
                        this.Monitor.Log($"[ma] 联机: 玩家 {e.FromPlayerID} 购买 {payload.Count} 只 {cat.Name}(已入共享池{(spawned > 0 ? $";会话中,已立即刷入 {spawned} 只" : "")})。", LogLevel.Info);
                    }
                    break;
                }
                case MsgEnter:
                    // 访客请求进竞技场:主机建场+刷怪(若未开),回 ack 让【发起者】进去。
                    // ⚠️ 不能调 BeginSession(那会 warp 主机)——开打者是谁,谁进。
                    if (Game1.IsMasterGame)
                        this.HandleEnterRequest(e.FromPlayerID);
                    break;
                case MsgEnterAck:
                    // 访客收到 ack:主机已建场刷怪(或会话已开)→ 访客自己 warp 进竞技场。
                    // ack 带 Ok 标志:主机购买池为空时拒绝进场(否则会打进空场,怪永远不出现)。
                    if (!Game1.IsMasterGame)
                    {
                        this.enterRequestSentTick = -1;
                        var payload = e.ReadAs<EnterAckPayload>();
                        if (payload.Ok)
                            this.Arena.BeginSessionRemote();
                        else
                            Game1.drawObjectDialogue("房主说竞技场里还没怪物。先点“挑选怪物”买几只，再回来说开打。");
                    }
                    break;
                case MsgSessionEnd:
                    // 主机结束会话:客机退场清标记。主机已清场清算,客机【不再动怪物】——
                    // 客机的竞技场是主机 NetCollection 的镜像,乱删会把删除同步回主机污染共享世界。
                    if (!Game1.IsMasterGame)
                        this.Arena.EndSessionAsGuest();
                    break;
                case MsgLeave:
                    // 客机离场:主机结算其存活怪退款并收回那些怪(会话与其他玩家不受影响)。
                    if (Game1.IsMasterGame)
                    {
                        int settled = this.Arena.SettleBuyer(e.FromPlayerID);
                        this.Monitor.Log($"[ma] 联机: 玩家 {e.FromPlayerID} 离开竞技场,结算退款 {settled} 金。", LogLevel.Info);
                    }
                    break;
                case MsgRefund:
                    // 客机收到退款:钱已由主机改 team 钱包自动同步,这里只通知显示。
                    if (!Game1.IsMasterGame)
                    {
                        var refund = e.ReadAs<RefundPayload>();
                        if (refund.Amount > 0)
                        {
                            Game1.playSound("purchase");
                            Game1.addHUDMessage(new HUDMessage($"马龙退回了 {refund.Amount} 金。"));
                        }
                    }
                    break;
            }
        }
        catch (Exception ex)
        {
            this.Monitor.Log($"[ma] 联机消息处理失败: {ex}", LogLevel.Error);
        }
    }

    /// <summary>主机:处理访客的进场请求。能开/已开立即回 ack;
    /// 购买池为空时短延迟重试一次(吸收 MsgBuy/MsgEnter 乱序),再失败才拒绝。</summary>
    private void HandleEnterRequest(long fromPlayerId)
    {
        if (this.TryOpenArenaForEnter())
        {
            this.SendEnterAck(fromPlayerId, ok: true);
            return;
        }
        this.enterRetryUntil[fromPlayerId] = Game1.ticks + EnterRetryTicks;
        this.Monitor.Log($"[ma] 联机: 玩家 {fromPlayerId} 请求进竞技场但购买池为空,{EnterRetryTicks} tick 后重试。", LogLevel.Info);
    }

    /// <summary>主机:尽量让竞技场处于"可进"状态。已开会话 → 有新购买的怪就立即刷入,放行;
    /// 未开会话 → 刷满购买池开一场,返回是否成功。</summary>
    private bool TryOpenArenaForEnter()
    {
        if (this.Arena.SessionActive)
        {
            this.Arena.SpawnPendingIntoSession();
            return true;
        }
        return this.Arena.HostOpenArena();
    }

    private void SendEnterAck(long toPlayerId, bool ok)
    {
        this.Helper.Multiplayer.SendMessage(
            new EnterAckPayload { Ok = ok, MonsterCount = this.Arena.RemainingMonsters() },
            MsgEnterAck, new[] { ModManifest.UniqueID }, new[] { toPlayerId });
        this.Monitor.Log($"[ma] 联机: 已回 {toPlayerId} 进场确认(ok={ok}, 剩余 {this.Arena.RemainingMonsters()} 只)。", LogLevel.Info);
    }

    /// <summary>竞技场地点必须常驻主机(访客 warp 到主机 RequireLocation 失败 = 黑屏)。
    /// 读档后若竞技场不存在则重建(玩家第一次进时也已由 BeginSession 保证)。</summary>
    private void OnSaveLoaded(object? sender, SaveLoadedEventArgs e)
    {
        if (!Game1.IsMasterGame)
            return;
        try
        {
            var existing = Game1.getLocationFromName(ArenaManager.ArenaLocationName);
            if (existing == null)
            {
                var arena = new GameLocation(ArenaManager.ArenaMapAsset, ArenaManager.ArenaLocationName);
                arena.map.LoadTileSheets(Game1.mapDisplayDevice);
                Game1.locations.Add(arena);
            }

            // SVE 兼容:检测到 SVE 时收编它的内容(幂等,详见 TryAddSveContent)。
            this.TryAddSveContent();
        }
        catch (Exception ex)
        {
            this.Monitor.Log($"[ma] 读档重建竞技场失败: {ex}", LogLevel.Error);
        }
    }

    /// <summary>SVE 内容收录(幂等):检测 SVE → 活体刷新目录数值 → 追加 SVE 条目。
    /// 内容管线在 SaveLoaded 已就绪,Data/Monsters 含 SVE 的 CP 编辑合并结果。
    /// 1) 活体构造刷新目录数值(SVE StrongerMonsters 强化原版怪时商店显示跟上实际);
    /// 2) 动态收录 SVE 新增数据行(SVE 1.15.11 无新增行,通常为 0);
    /// 3) SVE 换皮变体(Corrupt Mummy/Spirit/Serpent = 原版数据 + SVE 贴图)。
    /// 正常路径在 SaveLoaded 调用;无头测试(autotest.txt)在标题画面也调用,
    /// 让 SVE 收录路径无需读档即可回归验证。</summary>
    private void TryAddSveContent()
    {
        if (!this.Helper.ModRegistry.IsLoaded(SveMonsterCatalog.SveUniqueId))
            return;
        try
        {
            var monsters = Game1.content.Load<Dictionary<string, string>>("Data/Monsters");
            SveMonsterCatalog.RefreshStatsFromLiveData();
            var entries = SveMonsterCatalog.BuildEntries(monsters);
            entries.AddRange(SveMonsterCatalog.BuildVariantEntries(monsters));
            int added = SveMonsterCatalog.AppendToCatalog(entries);
            this.Monitor.Log(added > 0
                ? $"[ma] 已检测到 SVE,竞技场商店新增 {added} 种怪物(区域:星露谷扩展;含 SVE 换皮变体),并已同步原版怪数值到 SVE 数据。"
                : "[ma] 已检测到 SVE,Data/Monsters 无额外怪物条目可收录(SVE 的怪均为原版怪换皮,已由目录覆盖)。", LogLevel.Info);
        }
        catch (Exception ex)
        {
            this.Monitor.Log($"[ma] SVE 内容收录失败: {ex}", LogLevel.Error);
        }
    }

    private void OnReturnedToTitle(object? sender, ReturnedToTitleEventArgs e)
    {
        this.Arena.Pending.Clear();
        this.Arena.ClearSession();
        // 清跨会话残留:主机进场重试队列、客机进场等待标记(否则下次进档会误触发重试/超时提示)
        this.enterRetryUntil.Clear();
        this.enterRequestSentTick = -1;
    }

    private void OnDayStarted(object? sender, DayStartedEventArgs e)
    {
        // 每天清空未使用的购买池:钱不能白吞 —— 按买家【原价全额】退还
        // (本地买家直接加钱,远程买家走退款消息;客机池恒空,只清调试残留)
        this.Arena.RefundPendingPool();
    }

    // --- Marlon dialogue injection ---
    // The counter tile in front of Marlon has the tile action "AdventureShop", which routes to
    // GameLocation.adventureShop() (opens the shop, or a Shop/Recovery/Leave question if you have
    // lost items). We intercept that tile action so we always show our own menu instead.
    private static bool BeforePerformAction(string[] action, Farmer who, GameLocation __instance)
    {
        try
        {
            if (!Context.IsWorldReady || action == null || action.Length == 0)
                return true;
            // only hijack Marlon's counter tile, nothing else
            if (!string.Equals(action[0], "AdventureShop", StringComparison.OrdinalIgnoreCase))
                return true;
            if (__instance == null || !who.IsLocalPlayer)
                return true;
            Instance.OfferArenaDialogue(__instance);
            return false; // skip vanilla adventureShop()
        }
        catch (Exception ex)
        {
            Instance.Monitor.Log($"Arena dialogue hook failed: {ex}", LogLevel.Error);
            return true;
        }
    }

    private void OfferArenaDialogue(GameLocation location)
    {
        var responses = new List<Response>
        {
            new Response("Arena_Browse", "挑选怪物（可一次选多只）。"),
            new Response("Shop", "买武器装备。"),
            new Response("Arena_Enter", "直接开打（已选好的怪）。"),
            new Response("Arena_No", "今天不了。")
        };
        // include item-recovery only when the player actually has items to recover
        if (Game1.player.itemsLostLastDeath.Count > 0)
            responses.Insert(2, new Response("Recovery", "找回丢失的物品。"));

        location.createQuestionDialogue(
            "想练练手？我驯了一批怪，关在围栏里，跑不掉也伤不了你。砍死照样掉东西、长经验，打完从南门出去。来几只？",
            responses.ToArray(),
            new GameLocation.afterQuestionBehavior(this.OnArenaAnswer),
            Game1.getCharacterFromName("Marlon")
        );
    }

    private void OnArenaAnswer(Farmer who, string whichAnswer)
    {
        switch (whichAnswer)
        {
            case "Arena_Browse":
                this.OpenShop();
                break;
            case "Shop":
                Game1.player.forceCanMove();
                Utility.TryOpenShopMenu("AdventureShop", "Marlon");
                break;
            case "Recovery":
                Game1.player.forceCanMove();
                Utility.TryOpenShopMenu("AdventureGuildRecovery", "Marlon");
                break;
            case "Arena_Enter":
                if (!Game1.IsMasterGame)
                {
                    // 访客:请主机准备竞技场(未开则建场刷怪;已开则直接放行),然后【访客自己】warp 进。
                    // 记录发出时间,超时收不到 ack 时提示重试(消息在网络里丢了的兜底)。
                    this.enterRequestSentTick = Game1.ticks;
                    this.Helper.Multiplayer.SendMessage(new object(), MsgEnter, new[] { ModManifest.UniqueID });
                    Game1.drawObjectDialogue("已通知房主准备竞技场，怪物马上进场。");
                    return;
                }
                if (this.Arena.HasPending || this.Arena.SessionActive)
                {
                    // 主机自己进:未开会话先开场上怪;已开会话(可能是访客开的)直接进。
                    if (!this.Arena.SessionActive)
                        this.Arena.HostOpenArena();
                    this.Arena.BeginSession();
                }
                else
                    Game1.drawObjectDialogue("你还没选怪物。先点“挑选怪物”加几只，关掉清单后再来。");
                break;
            default:
                break;
        }
    }

    // --- shop menu ---
    private void OpenShop()
    {
        var stock = new Dictionary<ISalable, ItemStockInformation>();
        foreach (var e in MonsterCatalog.All)
        {
            var entry = new MonsterEntry(e.Name, e.Price, e.Hp, e.Dmg, e.Exp, e.Factory);
            // stock 999 so the row stays after buying; price from catalog
            stock[entry] = new ItemStockInformation(e.Price, 999);
        }
        var menu = new ShopMenu("xiepe.MonsterArena.Shop", stock, 0, "Marlon", this.OnPurchased, null, true);
        Game1.activeClickableMenu = menu;
    }

    private bool OnPurchased(ISalable salable, Farmer who, int count, ItemStockInformation stockInfo)
    {
        if (salable is MonsterEntry entry)
        {
            var cat = MonsterCatalog.All.FirstOrDefault(c => c.Name == entry.MonsterName);
            if (cat != null)
            {
                if (Game1.IsMasterGame)
                {
                    this.Arena.QueuePurchase(cat, count);
                    // 会话进行中(可能是访客在打):立即刷进竞技场,买了就打,不用等下一场
                    int spawned = this.Arena.SpawnPendingIntoSession();
                    if (spawned > 0)
                        this.Monitor.Log($"[ma] 主机在会话中购买 {count} 只 {cat.Name},已立即刷入竞技场。", LogLevel.Info);
                }
                else
                {
                    // 访客购买 → 发给主机进共享池(购买已扣访客的钱,池子里标记买家)。
                    // 注意:ShopMenu 在访客端会真实扣钱(原版多人同步 Money),这里只同步"买了什么"。
                    this.Helper.Multiplayer.SendMessage(new BuyPayload { MonsterName = cat.Name, Count = count }, MsgBuy, new[] { ModManifest.UniqueID });
                    this.Monitor.Log($"[ma] 联机: 访客购买 {count} 只 {cat.Name},已请求主机加入共享池。", LogLevel.Info);
                }
            }
        }
        return false; // keep the shop open so you can pick several before submitting
    }

    // --- Adventure Guild open time: 2 PM -> 9 AM ---
    // The mountain door tile action is "LockedDoorWarp 6 19 AdventureGuild 1400 2600".
    // Rewrite the map asset so it opens at 9 AM instead, to match the arena being available early.
    // SVE rebuilds Mountain and may move the door off the vanilla (76,8) tile, so we scan the
    // whole Buildings layer for the guild-door action instead of assuming a fixed tile.
    private void OnAssetRequested(object? sender, AssetRequestedEventArgs e)
    {
        if (e.NameWithoutLocale.IsEquivalentTo("Maps/Mountain"))
        {
            e.Edit(asset =>
            {
                int rewritten = ArenaCompat.RewriteGuildDoorTiles(asset.AsMap().Data);
                if (rewritten > 0)
                {
                    this.Monitor.Log($"冒险者公会开门时间已改为早上 9:00(扫描命中 {rewritten} 扇门)。", LogLevel.Info);
                }
                else
                {
                    this.Monitor.Log("Maps/Mountain 上没找到冒险者公会门 action(地图可能被其他 mod 大改)——开门时间保持原样,竞技场功能不受影响。", LogLevel.Warn);
                }
            }, AssetEditPriority.Default);
            return;
        }

        // --- LookupAnything 兼容:Data/Monsters 兜底注册 ---
        // LookupAnything 用 monster.Name 匹配 Data/Monsters 的字典 key 显示掉落清单及概率,
        // 血量/经验/防御/攻击读怪物实例(竞技场怪构造时已从数据行读入,天然一致)。
        // 46 种竞技场怪全是原版怪名,原版行都存在,这里只补"被其他 mod 删掉的行"——原版行绝不动。
        if (e.NameWithoutLocale.IsEquivalentTo("Data/Monsters"))
        {
            e.Edit(asset =>
            {
                var data = asset.AsDictionary<string, string>().Data;
                foreach (var entry in MonsterDataRegistry.MissingEntries(data))
                {
                    data[entry.Name] = MonsterDataRegistry.BuildRow(entry);
                    this.Monitor.Log($"[ma] Data/Monsters 缺失行已按目录重建: {entry.Name}(可能被其他 mod 删除)。", LogLevel.Warn);
                }
            }, AssetEditPriority.Default);
            return;
        }
    }

    // --- drop rate halving ---
    // Arena monsters drop at half the vanilla rate. The original roll happens at spawn time
    // (parseMonsterInfo) so it can't be re-rolled here; instead we remove each queued drop with
    // 50% probability, which halves every drop line's effective rate without touching the
    // guaranteed-100% lines' drop category (they just drop half as often).
    private static bool BeforeMonsterDrop(GameLocation __instance, Monster monster)
    {
        try
        {
            if (__instance.Name != ArenaManager.ArenaLocationName || monster == null)
                return true;
            ArenaCompat.HalveArenaDrops(monster, Game1.random);
            return true;
        }
        catch (Exception ex)
        {
            Instance.Monitor.Log($"Arena drop halving hook failed: {ex}", LogLevel.Error);
            return true;
        }
    }

    // --- session flow ---
    private bool wasShopOpen;
    private bool wasAtExit;
    private bool autotestPending;
    private bool autotestSpawnPending;

    /// <summary>Autotest part 3: in a live save, queue every catalog monster, warp into the
    /// arena, and verify all of them spawned alive at the pen.</summary>
    private void RunArenaIntegrationTest()
    {
        try
        {
            for (int i = 0; i < MonsterCatalog.All.Count; i++)
                this.Arena.QueuePurchase(MonsterCatalog.All[i], 1);
            this.Arena.BeginSession();

            var arena = Game1.getLocationFromName(ArenaManager.ArenaLocationName);
            int alive = this.Arena.RemainingMonsters();
            var names = arena?.characters
                .OfType<StardewValley.Monsters.Monster>()
                .Where(m => m.Health > 0)
                .Select(m => m.Name)
                .ToList();

            this.Monitor.Log($"[ma_selftest] 实机集成测试: 排队 {MonsterCatalog.All.Count} 只, 竞技场存活 {alive} 只. {string.Join("、", names ?? new List<string>())}", LogLevel.Info);
        }
        catch (Exception ex)
        {
            this.Monitor.Log($"[ma_selftest] 实机集成测试失败: {ex}", LogLevel.Error);
        }
    }

    private void OnUpdateTicked(object? sender, UpdateTickedEventArgs e)
    {
        // automated test hook: run the self-test once as soon as the game is up.
        // Works on the title screen — monster construction only needs the content
        // pipeline, and takeDamage only needs a location + a farmer reference.
        if (this.autotestPending && Context.IsGameLaunched && !Context.IsWorldReady)
        {
            this.autotestPending = false;
            this.RunSelfTest();
            // F1/LookupAnything 兼容回归:RunSelfTest 第 2 步已把 46 种怪刷进真实竞技场,
            // 紧接着按 LookupAnything 同款逻辑逐只验证(缺行/无掉落会在此暴露)。
            this.RunF1Debug();
            // SVE 兼容回归(无头):标题画面内容管线已就绪,直接验证 SVE 收录路径(不碰存档)
            if (this.Helper.ModRegistry.IsLoaded(SveMonsterCatalog.SveUniqueId))
            {
                this.TryAddSveContent();
                int sveCount = MonsterCatalog.All.Count(e => e.Region == SveMonsterCatalog.RegionName);
                this.Monitor.Log(sveCount > 0
                    ? $"[ma] SVE 收录自检: 目录现有 {sveCount} 种星露谷扩展怪。"
                    : "[ma] SVE 收录自检: 无星露谷扩展怪。", LogLevel.Info);
            }
            this.autotestSpawnPending = true; // arm the arena spawn for the next save load
            return;
        }

        // integration test part 2: once the player is free in a real save, queue ALL
        // monsters and warp in so the full arena flow can be exercised live
        if (this.autotestSpawnPending && Context.IsWorldReady && Context.IsPlayerFree)
        {
            this.autotestSpawnPending = false;
            this.RunArenaIntegrationTest();
        }

        if (!Context.IsWorldReady)
            return;

        // 联机进场:主机对"购买池为空的进场请求"延迟重试(吸收 MsgBuy/MsgEnter 网络乱序),
        // 重试后仍无怪 → 拒绝并明确告知(原来静默放行 → 客机打进空场,怪永远不出现)。
        if (Game1.IsMasterGame && this.enterRetryUntil.Count > 0)
        {
            var due = this.enterRetryUntil.Where(kv => kv.Value <= Game1.ticks).Select(kv => kv.Key).ToList();
            foreach (long playerId in due)
            {
                this.enterRetryUntil.Remove(playerId);
                if (this.TryOpenArenaForEnter())
                    this.SendEnterAck(playerId, ok: true);
                else
                {
                    this.SendEnterAck(playerId, ok: false);
                    this.Monitor.Log($"[ma] 联机: 玩家 {playerId} 进场请求重试后仍无怪物,已拒绝。", LogLevel.Warn);
                }
            }
        }
        // 客机:发出进场请求后一直没收到 ack(消息丢失)→ 提示重试,不留无提示的假死
        if (!Game1.IsMasterGame && this.enterRequestSentTick >= 0)
        {
            if (this.Arena.SessionActive)
                this.enterRequestSentTick = -1; // 已进(可能走了别的路径),清除等待
            else if (Game1.ticks - this.enterRequestSentTick > 120) // 2 秒
            {
                this.enterRequestSentTick = -1;
                Game1.drawObjectDialogue("房主没有回应，可能掉线了。稍等再试一次。");
            }
        }

        // when the pick-list closes, show one summary of everything you queued
        bool shopOpen = Game1.activeClickableMenu is ShopMenu sm && sm.ShopId == "xiepe.MonsterArena.Shop";
        if (this.wasShopOpen && !shopOpen && this.Arena.HasPending && !this.Arena.SessionActive)
        {
            var lines = this.Arena.PendingSummary()
                .Select(kv => $"{kv.Key.Factory(Microsoft.Xna.Framework.Vector2.Zero).displayName} x{kv.Value}")
                .ToList();
            Game1.drawObjectDialogue($"已选好 {this.Arena.Pending.Count} 只怪物：{string.Join("、", lines)}。跟马龙说“直接开打”就能进围栏了。");
        }
        this.wasShopOpen = shopOpen;

        if (!this.Arena.SessionActive)
            return;

        // exit: stepping onto the south door. Edge-triggered, and not while a menu is up.
        bool atExit = this.Arena.IsPlayerAtExit();
        if (atExit && !this.wasAtExit && Game1.activeClickableMenu == null)
        {
            this.wasAtExit = true;
            int alive = this.Arena.RemainingMonsters();
            if (alive <= 0)
            {
                // cleared everything: no refund, just walk out
                this.Arena.LeaveArena();
                return;
            }
            // still monsters left: confirm + offer a refund. The host shows its own share;
            // a guest's share lives on the host and is settled when they actually leave.
            Game1.currentLocation.createQuestionDialogue(
                Game1.IsMasterGame
                    ? $"还有 {alive} 只怪没打完。现在走的话我收回来，退你 {this.Arena.LocalRefundShare()} 金。走吗？"
                    : $"还有 {alive} 只怪没打完。现在走的话我收回你买的怪，按比例退钱。走吗？",
                new[] { new Response("Arena_LeaveYes", "走，退钱收工。"), new Response("Arena_LeaveNo", "不走，接着砍。") },
                new GameLocation.afterQuestionBehavior(this.OnExitAnswer)
            );
            return;
        }
        this.wasAtExit = atExit;

        // keep monsters pinned to the pen (knockback can't push them through Marlon's wall)
        // 联机:只主机做(怪物实体只在主机;访客镜像会被主机同步覆盖,重复操作无意义)
        if (Game1.currentLocation?.Name == ArenaManager.ArenaLocationName && Game1.IsMasterGame && e.IsMultipleOf(4))
            this.Arena.RepinMonsters();
    }

    private void OnExitAnswer(Farmer who, string whichAnswer)
    {
        if (whichAnswer == "Arena_LeaveYes")
        {
            this.Arena.LeaveArena();
        }
        // "Arena_LeaveNo": do nothing; wasAtExit resets once they step off the door tile
    }

    private void OnWarped(object? sender, WarpedEventArgs e)
    {
        // safety: if the player somehow leaves the arena without the door (passing out at 2 AM,
        // another mod warping them away, ...), end the session WITHOUT warping them back — they
        // have already been moved, and a re-warp would fight the vanilla pass-out flow (no refund).
        if (e.OldLocation?.Name == ArenaManager.ArenaLocationName && this.Arena.SessionActive)
            this.Arena.AbandonSession();
    }

    /// <summary>诊断:按 LookupAnything 的匹配逻辑逐只验证竞技场活怪(monster.Name → Data/Monsters key,
    /// 掉落解析 index 6)。数据行缺失/掉落解析失败会在这里直接暴露,用于定位 F1 查不到的原因。</summary>
    private void RunF1Debug()
    {
        var arena = Game1.getLocationFromName(ArenaManager.ArenaLocationName);
        if (arena == null)
        {
            this.Monitor.Log("[ma_f1debug] 竞技场地点不存在。先用 ma_test / ma_spawnall 建场刷怪。", LogLevel.Info);
            return;
        }
        var monsters = arena.characters
            .OfType<StardewValley.Monsters.Monster>()
            .Where(m => m.Health > 0)
            .ToList();
        if (monsters.Count == 0)
        {
            this.Monitor.Log("[ma_f1debug] 竞技场里没有存活怪物。先用 ma_test / ma_spawnall 刷怪。", LogLevel.Info);
            return;
        }

        var data = DataLoader.Monsters(Game1.content);
        int miss = 0, dropless = 0;
        foreach (var m in monsters)
        {
            bool hasRow = data.TryGetValue(m.Name, out string? raw);
            if (!hasRow) miss++;
            string drops = "—";
            if (raw != null)
            {
                string[] fields = raw.Split('/');
                if (fields.Length > MonsterDataRegistry.IndexDrops)
                {
                    string[] dropFields = ArgUtility.SplitBySpace(fields[MonsterDataRegistry.IndexDrops]);
                    drops = dropFields.Length / 2 + " 条掉落";
                    if (dropFields.Length == 0) dropless++;
                }
            }
            this.Monitor.Log(
                $"[ma_f1debug] {m.Name} (display='{m.displayName}', HP {m.Health}/{m.MaxHealth}, 经验 {m.ExperienceGained}) → 数据行 {(hasRow ? "OK" : "缺失!")}, 掉落 {drops}",
                hasRow ? LogLevel.Info : LogLevel.Warn);
        }
        this.Monitor.Log($"[ma_f1debug] 共 {monsters.Count} 只活怪: 缺数据行 {miss} 只, 无掉落 {dropless} 只。", miss == 0 && dropless == 0 ? LogLevel.Info : LogLevel.Warn);

        // 商店掉落摘要样例(验证 MonsterDrops.BuildSummary 的物品名解析 + 概率格式化)
        foreach (var m in monsters.Take(3))
            this.Monitor.Log($"[ma_f1debug] 掉落样例 {m.Name}: {MonsterDrops.BuildSummary(m.Name) ?? "(无掉落/无数据)"}", LogLevel.Info);
    }

    /// <summary>Construct every catalog monster and verify it (a) spawns with a visible
    /// texture, (b) takes damage when hit, and (c) dies when hit enough. Prints a per-monster
    /// report. Used for regression-testing the monster factories.</summary>
    private void RunSelfTest()
    {
        int pass = 0, fail = 0;
        var failures = new List<string>();

        // one shared location so sounds/drops have somewhere to go; never registered in
        // Game1.locations, just a scratch object
        var scratch = new GameLocation("Maps\\Town", "ma_selftest_scratch");
        var who = Game1.player; // non-null even on the title screen

        foreach (var entry in MonsterCatalog.All)
        {
            string result;
            try
            {
                result = this.TestOneMonster(entry, scratch, who);
            }
            catch (Exception ex)
            {
                result = $"构造/受击异常: {ex.GetType().Name}: {ex.Message}";
            }

            bool ok = result == "OK";
            if (ok) pass++; else fail++;
            if (!ok) failures.Add($"{entry.Name}: {result}");
            this.Monitor.Log($"[ma_selftest] {(ok ? "PASS" : "FAIL")} {entry.Name} — {result}", ok ? LogLevel.Info : LogLevel.Error);
        }

        this.Monitor.Log($"[ma_selftest] 完成: {pass} 通过, {fail} 失败. {string.Join("; ", failures)}", fail == 0 ? LogLevel.Info : LogLevel.Warn);

        // part 2: spawn all 46 monsters into the REAL arena through the production code path
        try
        {
            int alive = this.Arena.TestSpawnAllInArena();
            var arena = Game1.getLocationFromName(ArenaManager.ArenaLocationName);
            var bad = arena?.characters
                .OfType<StardewValley.Monsters.Monster>()
                .Where(m => m.Health > 0 && m.Sprite?.Texture == null)
                .Select(m => m.Name)
                .ToList();
            this.Monitor.Log($"[ma_selftest] 竞技场实机刷怪: 已刷 {MonsterCatalog.All.Count} 种, 存活 {alive} 只. 无贴图: {(bad != null && bad.Count > 0 ? string.Join("、", bad) : "无")}", alive == MonsterCatalog.All.Count && (bad == null || bad.Count == 0) ? LogLevel.Info : LogLevel.Warn);
        }
        catch (Exception ex)
        {
            this.Monitor.Log($"[ma_selftest] 竞技场实机刷怪失败: {ex}", LogLevel.Error);
        }
    }

    private string TestOneMonster(MonsterCatalog.Entry entry, GameLocation scratch, Farmer who)
    {
        // 1. construct
        var m = entry.Factory(Vector2.Zero);
        if (m == null) return "工厂返回 null";
        if (m.Health <= 0) return $"血量异常 ({m.Health})";

        // 1b. 目录数值必须等于工厂产出(商店描述/F1 兜底行才与实际怪物一致)。防回归:
        //     Frost Jelly/Sludge 随机 cute(+25%血/+1伤)、Royal Serpent 随机 segment(+50/节)、
        //     Wilderness Golem 难度缩放(+8/+2/+2)、Skeleton Mage 名字非"Skeleton Mage"。
        if (m.Health != entry.Hp || m.MaxHealth != entry.Hp
            || m.DamageToFarmer != entry.Dmg || m.ExperienceGained != entry.Exp)
            return $"数值与目录不符 (实际 {m.Health}/{m.MaxHealth} HP, {m.DamageToFarmer} 伤, {m.ExperienceGained} 经验; 目录 {entry.Hp}/{entry.Dmg}/{entry.Exp})";

        // 2. visible sprite?
        if (m.Sprite?.Texture == null) return "无贴图 (Sprite.Texture 为 null)";
        if (m.Sprite.SourceRect.Width <= 0 || m.Sprite.SourceRect.Height <= 0) return "精灵尺寸异常";

        // 3. put it in a location so takeDamage works (needs currentLocation for sounds)
        scratch.characters.Clear();
        scratch.characters.Add(m);
        m.currentLocation = scratch;
        m.Position = new Vector2(64f, 64f);

        // 4. freeze it exactly like the arena does (ArenaManager.Freeze), then hit it:
        //    3 hits of maxHealth each — the monster must take damage every hit and die by
        //    the third. Damage 99999 bypasses resilience/armor checks.
        m.stunTime.Value = int.MaxValue;
        m.DamageToFarmer = 0;
        m.focusedOnFarmers = false;

        for (int i = 0; i < 3; i++)
        {
            int dealt = m.takeDamage(99999, 0, 0, false, 1.0, who);
            if (dealt <= 0)
                return $"第{i + 1}次受击无效 (takeDamage 返回 {dealt}) — 被格挡/免疫";
            if (m.Health <= 0)
            {
                if (m.ShouldMonsterBeRemoved())
                    return "OK";
                return $"血量归零但 ShouldMonsterBeRemoved()=false — 死亡后不被移除";
            }
        }

        return "3次重击后仍未死亡 (HP残留: " + m.Health + ")";
    }
}

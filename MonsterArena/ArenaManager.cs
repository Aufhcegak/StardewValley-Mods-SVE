using System.Collections.Generic;
using System.Linq;
using Microsoft.Xna.Framework;
using StardewModdingAPI;
using StardewValley;
using StardewValley.Monsters;

namespace MonsterArena;

/// <summary>Owns the arena GameLocation: builds it, warps the player in, spawns purchased
/// monsters clustered in the pen, refunds the un-killed share if the player leaves early,
/// and warps the player back out.</summary>
public class ArenaManager
{
    public const string ArenaLocationName = "xiepe.MonsterArena.Arena";
    public const string ArenaMapAsset = "Maps/" + ArenaLocationName;

    /// <summary>Fraction of the surviving monsters' price refunded when the player leaves early.</summary>
    public const double RefundRatio = 0.6;

    private readonly IModHelper helper;
    private readonly IMonitor monitor;

    /// <summary>一次购买(含买家)。联机共享池:谁买的都能被"直接开打"消耗。</summary>
    public class PendingPurchase
    {
        public MonsterCatalog.Entry Entry;
        public long BuyerId;
        public PendingPurchase(MonsterCatalog.Entry entry, long buyerId)
        {
            Entry = entry;
            BuyerId = buyerId;
        }
    }

    /// <summary>The monsters the players have bought but not yet been warped in to fight (host-authoritative shared pool).</summary>
    public readonly List<PendingPurchase> Pending = new();

    /// <summary>modData 标记键:每只竞技场怪记"谁买的/花多少钱" —— 退款按存活怪的标记价
    /// ×RefundRatio 精确归位到买家(修复"主机把客机买的怪也一起退给自己"的漏洞)。</summary>
    public const string BuyTagKey = "xiepe.MonsterArena/BuyerId";
    public const string PriceTagKey = "xiepe.MonsterArena/Price";

    private string returnLocation = "AdventureGuild";
    private Vector2 returnTile = new Vector2(4, 7);

    public bool SessionActive { get; private set; }

    public ArenaManager(IModHelper helper, IMonitor monitor)
    {
        this.helper = helper;
        this.monitor = monitor;
    }

    // map-constant shortcuts
    private static int PenX => MonsterArena.ArenaMapAsset.PenX;
    private static int PenY => MonsterArena.ArenaMapAsset.PenY;
    private static int SpawnX => MonsterArena.ArenaMapAsset.SpawnX;
    private static int SpawnY => MonsterArena.ArenaMapAsset.SpawnY;

    /// <summary>True when the local player is standing on the south exit door tiles.</summary>
    public bool IsPlayerAtExit()
    {
        if (Game1.currentLocation?.Name != ArenaLocationName)
            return false;
        var t = Game1.player.Tile;
        int tx = (int)t.X, ty = (int)t.Y;
        int dx0 = MonsterArena.ArenaMapAsset.DoorX0, dx1 = MonsterArena.ArenaMapAsset.DoorX1;
        int dy = MonsterArena.ArenaMapAsset.DoorY;
        return ty >= dy && (tx == dx0 || tx == dx1);
    }

    public void QueuePurchase(MonsterCatalog.Entry entry, int count, long buyerId = 0)
    {
        if (buyerId == 0)
            buyerId = Game1.player.UniqueMultiplayerID;
        for (int i = 0; i < count; i++)
            this.Pending.Add(new PendingPurchase(entry, buyerId));
    }

    /// <summary>按目录条目分组统计(联机共享池:合计所有买家的数量)。</summary>
    public IEnumerable<KeyValuePair<MonsterCatalog.Entry, int>> PendingSummary()
        => this.Pending.GroupBy(p => p.Entry).ToDictionary(g => g.Key, g => g.Count());

    public bool HasPending => this.Pending.Count > 0;

    /// <summary>把共享池 Pending 整体转入本次会话并返回待刷条目(带买家标记)。
    /// 纯状态迁移,不触任何游戏对象 —— HostOpenArena / SpawnPendingIntoSession 共用,
    /// 也让无头测试能覆盖"会话进行中购买 → 怪立刻离开共享池"的丢怪修复。</summary>
    internal List<PendingPurchase> TakePendingForSession()
    {
        var taken = new List<PendingPurchase>(this.Pending);
        this.Pending.Clear();
        return taken;
    }

    /// <summary>Warp the player into the arena and spawn all pending monsters clustered in the pen.
    /// 联机:主机权威。谁点"直接开打"谁进(发起者),其他玩家可跟着进(见 ModEntry 的
    /// 广播/ack 消息链)。</summary>
    public void BeginSession()
    {
        if (!Game1.IsMasterGame)
        {
            this.monitor.Log("[ma] 联机: 竞技场会话仅主机可发起(购买池由主机持有)。", LogLevel.Info);
            return;
        }
        if (this.Pending.Count == 0 && !this.SessionActive)
            return;

        // 会话已开(可能是访客开的):不重刷怪,直接进
        if (!this.SessionActive)
            this.HostOpenArena();

        if (Game1.currentLocation != null)
        {
            this.returnLocation = Game1.currentLocation.Name;
            this.returnTile = Game1.player.Tile;
        }
        if (Game1.activeClickableMenu is StardewValley.Menus.DialogueBox)
            Game1.activeClickableMenu.exitThisMenu();
        Game1.warpFarmer(ArenaLocationName, SpawnX, SpawnY, 0); // by the south door, facing the pen
        this.monitor.Log("Arena session joined (host).", LogLevel.Info);
    }

    /// <summary>主机:建场 + 刷满共享池怪物 + 开会话(不 warp 任何人)。
    /// 访客请求进竞技场时由 ModEntry 调用;主机自己开打时由 BeginSession 调用。
    /// 已开过会话则不重刷(怪物已在,防止重复刷怪/怪物翻倍)。
    /// 返回"是否可进入":true=已开会话或刚开好;false=未开会话且购买池为空(拒绝进,防打空场)。</summary>
    public bool HostOpenArena()
    {
        if (!Game1.IsMasterGame)
            return false;
        if (this.SessionActive)
            return true;
        if (this.Pending.Count == 0)
            return false;

        GameLocation arena = this.GetOrCreateArena();
        this.SessionActive = true;
        var toSpawn = this.TakePendingForSession();
        this.SpawnMonsters(arena, toSpawn);
        this.monitor.Log($"Arena session opened with {toSpawn.Count} monsters.", LogLevel.Info);
        return true;
    }

    /// <summary>会话进行中:把共享池里新买的怪【立即】刷进竞技场,不用等下一场。
    /// 联机:主机权威,刷怪走 NetCollection 自动同步给在场访客。
    /// 修复"会话开着时买怪 → 怪卡在共享池永远不出现"的丢怪 bug。返回刷了几只。</summary>
    public int SpawnPendingIntoSession()
    {
        if (!Game1.IsMasterGame || !this.SessionActive || this.Pending.Count == 0)
            return 0;
        GameLocation arena = this.GetOrCreateArena();
        var toSpawn = this.TakePendingForSession();
        this.SpawnMonsters(arena, toSpawn);
        this.monitor.Log($"Arena session: {toSpawn.Count} more monsters spawned into the active session.", LogLevel.Info);
        return toSpawn.Count;
    }

    /// <summary>访客侧会话标记:主机已开竞技场,访客 warp 进去即可看到刷好的怪。
    /// 访客不刷怪(怪物实体只在主机,由主机同步给访客),只标记会话中供退出/出口判断。
    /// 不做 SessionActive 去重:残留会话(如主机断线导致收不到结束广播)会把 ack 吞掉、
    /// 怪刷了人进不去 → 无条件重置归位点并进入。</summary>
    public void BeginSessionRemote()
    {
        if (Game1.IsMasterGame)
            return;
        if (Game1.currentLocation != null)
        {
            this.returnLocation = Game1.currentLocation.Name;
            this.returnTile = Game1.player.Tile;
        }
        this.SessionActive = true;
        Game1.warpFarmer(ArenaLocationName, SpawnX, SpawnY, 0);
        this.monitor.Log("Arena session joined (remote, host has the monsters).", LogLevel.Info);
    }

    private GameLocation GetOrCreateArena()
    {
        // Reuse the arena if it already exists and is intact. Rebuilding it every session caused the
        // "works the first time, broken the second" bug: SMAPI caches the injected map asset, so the
        // re-created location could get a stale/empty map (no walls, no monsters, walkable void).
        var existing = Game1.getLocationFromName(ArenaLocationName);
        if (existing != null && existing.map != null && existing.map.Layers.Count > 0)
            return existing;

        if (existing != null)
            Game1.locations.Remove(existing);
        var arena = new GameLocation(ArenaMapAsset, ArenaLocationName);
        arena.map.LoadTileSheets(Game1.mapDisplayDevice);
        Game1.locations.Add(arena);
        return arena;
    }

    private void SpawnMonsters(GameLocation arena, List<PendingPurchase> purchases)
    {
        // pack every monster onto ONE tile against the north wall. They take knockback but are
        // pinned by Marlon's special wall on three sides, so you can keep juggling them forever.
        int i = 0;
        foreach (var purchase in purchases)
        {
            float jx = (i % 3 - 1) * 4f;
            float jy = (i % 2) * 4f;
            Vector2 pixel = new Vector2(PenX * 64f + jx, PenY * 64f + jy);
            Monster m = purchase.Entry.Factory(pixel);
            TagPurchase(m, purchase);
            this.Freeze(m);
            m.currentLocation = arena;
            arena.characters.Add(m);
            i++;
        }
    }

    /// <summary>给竞技场怪打买家/价格标记(纯函数,无头测试直接断言)。
    /// 退款按存活怪的标记归属买家 —— 共享池里谁买的怪混在一起,只按均价整锅端给主机不公平。</summary>
    internal static void TagPurchase(Monster m, PendingPurchase purchase)
    {
        m.modData[BuyTagKey] = purchase.BuyerId.ToString();
        m.modData[PriceTagKey] = purchase.Entry.Price.ToString();
    }

    /// <summary>单只存活怪的退款额 = 标记价 × 3/5(RefundRatio=0.6)。
    /// 刻意用整数 3/5 而不是 (int)(price * 0.6):0.6 不是二进制精确数,浮点截断会差 1 元。</summary>
    internal static int RefundForPrice(int price) => price * 3 / 5;

    /// <summary>Monster takes knockback (so hits feel good) but never moves on its own, never
    /// attacks, and never leaves the pen — Marlon's wall stops even ghosts/serpents.</summary>
    private void Freeze(Monster m)
    {
        m.stunTime.Value = int.MaxValue;   // no self-movement / attacks
        m.DamageToFarmer = 0;              // contact deals no damage
        m.focusedOnFarmers = false;
    }

    /// <summary>Re-pin any monster that a hit knocked off the pen tile (safety net for the wall).</summary>
    public void RepinMonsters()
    {
        var arena = Game1.getLocationFromName(ArenaLocationName);
        if (arena == null)
            return;
        int i = 0;
        foreach (var c in arena.characters)
        {
            if (c is not Monster m || m.Health <= 0)
                continue;
            m.stunTime.Value = int.MaxValue;
            m.DamageToFarmer = 0;
            if (m.Tile.X < PenX - 2 || m.Tile.X > PenX + 2 || m.Tile.Y > PenY + 2)
            {
                float jx = (i % 3 - 1) * 4f;
                m.Position = new Vector2(PenX * 64f + jx, PenY * 64f);
                m.xVelocity = 0; m.yVelocity = 0;
            }
            i++;
        }
    }

    /// <summary>Count of live monsters left in the pen.</summary>
    public int RemainingMonsters()
    {
        if (!this.SessionActive)
            return 0;
        var arena = Game1.getLocationFromName(ArenaLocationName);
        if (arena == null)
            return 0;
        return arena.characters.Count(c => c is Monster m && m.Health > 0);
    }

    /// <summary>按买家统计退款:每只存活怪退 标记价×RefundRatio,归标记买家。
    /// 死怪不退、未标记怪不退(宁可少退不误退)。仅会话进行中有意义。</summary>
    public Dictionary<long, int> ComputeRefunds()
    {
        var refunds = new Dictionary<long, int>();
        if (!this.SessionActive)
            return refunds;
        var arena = Game1.getLocationFromName(ArenaLocationName);
        if (arena == null)
            return refunds;
        foreach (var c in arena.characters)
        {
            if (c is not Monster m || m.Health <= 0)
                continue;
            if (m.modData.TryGetValue(BuyTagKey, out var b) && long.TryParse(b, out long buyer)
                && m.modData.TryGetValue(PriceTagKey, out var p) && int.TryParse(p, out int price))
            {
                refunds.TryGetValue(buyer, out int cur);
                refunds[buyer] = cur + RefundForPrice(price);
            }
        }
        return refunds;
    }

    /// <summary>退出确认框里显示的本机玩家份额(自己买的存活怪退款)。</summary>
    public int LocalRefundShare()
    {
        var refunds = this.ComputeRefunds();
        return refunds.TryGetValue(Game1.player?.UniqueMultiplayerID ?? 0, out int v) ? v : 0;
    }

    /// <summary>退款支付出口(静态钩子):ModEntry 接成"本机玩家直接加钱,联机玩家由主机改
    /// team 钱包(原版 ManorHouse.sendMoney 同款机制)再发 MsgRefund 通知";logic_test 接成
    /// 捕获器。保持静态 + 纯金额入参,让无头测试能断言"谁该拿多少钱"。</summary>
    internal static Action<long, int>? PayRefund;

    /// <summary>把退款表逐买家发出去。返回总支付额。</summary>
    internal int PayRefunds(Dictionary<long, int> refunds)
    {
        int total = 0;
        foreach (var kv in refunds)
        {
            if (kv.Value <= 0)
                continue;
            PayRefund?.Invoke(kv.Key, kv.Value);
            total += kv.Value;
        }
        return total;
    }

    /// <summary>主机:结算某买家离场 —— 退其存活怪的份额并收回那些怪(马龙"收回来")。
    /// 会话和其他买家的怪保持原样。返回退款额。</summary>
    public int SettleBuyer(long buyerId)
    {
        if (!this.SessionActive)
            return 0;
        var arena = Game1.getLocationFromName(ArenaLocationName);
        if (arena == null)
            return 0;
        var toRemove = new List<NPC>();
        int refund = 0;
        foreach (var c in arena.characters)
        {
            if (c is not Monster m || m.Health <= 0)
                continue;
            if (m.modData.TryGetValue(BuyTagKey, out var b) && long.TryParse(b, out long buyer) && buyer == buyerId)
            {
                if (m.modData.TryGetValue(PriceTagKey, out var p) && int.TryParse(p, out int price))
                    refund += RefundForPrice(price);
                toRemove.Add(m);
            }
        }
        foreach (var m in toRemove)
            arena.characters.Remove(m);
        if (refund > 0)
            PayRefund?.Invoke(buyerId, refund);
        return refund;
    }

    /// <summary>每天清空未使用的购买池:钱不能白吞 —— 按买家【原价全额】退还。
    /// 客机池恒空(购买都发主机),这里只清调试残留、不动钱。</summary>
    public int RefundPendingPool()
    {
        if (!Game1.IsMasterGame)
        {
            this.Pending.Clear();
            return 0;
        }
        var byBuyer = new Dictionary<long, int>();
        foreach (var p in this.Pending)
        {
            byBuyer.TryGetValue(p.BuyerId, out int cur);
            byBuyer[p.BuyerId] = cur + p.Entry.Price;
        }
        this.Pending.Clear();
        return this.PayRefunds(byBuyer);
    }

    /// <summary>清除会话状态(回标题画面用)。</summary>
    public void ClearSession()
    {
        this.SessionActive = false;
        this.Pending.Clear();
    }

    /// <summary>联机:主机结束会话时广播访客(由 ModEntry 接线;logic_test 无 ModEntry 时跳过)。</summary>
    internal static Action? SessionEndBroadcast;
    /// <summary>联机:客机离场请求(由 ModEntry 接线,发 MsgLeave 让主机结算其份额)。</summary>
    internal static Action? GuestLeaveRequested;

    /// <summary>本机玩家从南门离开竞技场。结算由 EndSession 完成(退款按买家标记精确归属),
    /// 这里只补 UI/音效/warp。幂等:会话已结束时不再 warp(避免兜底已清场后又被反向 warp)。</summary>
    public void LeaveArena()
    {
        if (!this.SessionActive)
            return;
        int paid = this.EndSession();
        if (Game1.activeClickableMenu != null)
            Game1.exitActiveMenu();
        if (paid > 0)
            Game1.playSound("purchase");
        Game1.warpFarmer(this.returnLocation, (int)this.returnTile.X, (int)this.returnTile.Y, 2);
        this.monitor.Log($"Arena session left (refunds {paid}g total).", LogLevel.Info);
    }

    /// <summary>结算并结束会话(无 UI/音效/warp 副作用,无头可测)。
    /// 主机:先按存活怪标记算账退款 → 清场 → 广播结束(访客各自退出);
    /// 客机:【不清怪】—— 客机的竞技场是主机 NetCollection 的镜像,乱删会把删除同步回
    /// 主机、污染共享世界(客机先走全队怪消失的 bug)→ 发离场请求让主机收回其怪并结算份额。</summary>
    public int EndSession()
    {
        if (!this.SessionActive)
            return 0;

        if (Game1.IsMasterGame)
        {
            var refunds = this.ComputeRefunds();   // 必须先算账(依赖 SessionActive 与存活怪)
            this.SessionActive = false;
            int paid = this.PayRefunds(refunds);
            var arena = Game1.getLocationFromName(ArenaLocationName);
            if (arena != null)
                arena.characters.RemoveWhere(c => c is Monster);
            SessionEndBroadcast?.Invoke();
            this.monitor.Log($"Arena session ended (refunds {paid}g total).", LogLevel.Info);
            return paid;
        }
        else
        {
            this.SessionActive = false;
            this.Pending.Clear();   // 客机池理论上恒空(购买都发主机),这里清调试残留防泄漏
            GuestLeaveRequested?.Invoke();
            this.monitor.Log("Arena session left (remote, host settles the refund).", LogLevel.Info);
            return 0;
        }
    }

    /// <summary>意外离开竞技场(昏倒/其他 mod 传送):结束会话但【不反向 warp】—— 玩家已经
    /// 被传走了,再 warp 回归位点会跟原版昏倒流程抢位置。不退款(非自愿离场,原设计如此)。
    /// 主机清场+广播;客机只清标记。</summary>
    public void AbandonSession()
    {
        if (!this.SessionActive)
            return;
        this.SessionActive = false;
        if (Game1.activeClickableMenu != null)
            Game1.exitActiveMenu();   // 关掉可能残留的离场问题框(否则之后点"走"会反向 warp)
        if (Game1.IsMasterGame)
        {
            var arena = Game1.getLocationFromName(ArenaLocationName);
            if (arena != null)
                arena.characters.RemoveWhere(c => c is Monster);
            SessionEndBroadcast?.Invoke();
        }
        this.monitor.Log("Arena session abandoned (unexpected exit, no refund).", LogLevel.Info);
    }

    /// <summary>客机:主机已结束会话(收到结束广播)。只退场清标记 —— 主机已清场清算,
    /// 这里不再动怪物、不再请求结算。</summary>
    public void EndSessionAsGuest()
    {
        if (!this.SessionActive)
            return;
        this.SessionActive = false;
        this.Pending.Clear();
        if (Game1.activeClickableMenu != null)
            Game1.exitActiveMenu();
        if (Game1.currentLocation?.Name == ArenaLocationName)
            Game1.warpFarmer(this.returnLocation, (int)this.returnTile.X, (int)this.returnTile.Y, 2);
    }

    /// <summary>Automated test: build the real arena location and spawn every catalog monster
    /// into it through the exact production code path (no farmer needed). Returns the count
    /// of alive monsters in the pen afterwards.</summary>
    public int TestSpawnAllInArena()
    {
        var arena = this.GetOrCreateArena();
        arena.characters.RemoveWhere(c => c is Monster);
        long localId = Game1.player?.UniqueMultiplayerID ?? 0;
        this.SpawnMonsters(arena, MonsterCatalog.All.Select(e => new PendingPurchase(e, localId)).ToList());
        return arena.characters.Count(c => c is Monster m && m.Health > 0);
    }
}

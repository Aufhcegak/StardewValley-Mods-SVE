using System;
using System.Collections.Generic;
using System.Linq;
using Microsoft.Xna.Framework;
using StardewModdingAPI;
using StardewValley;
using StardewValley.Buildings;
using StardewValley.Characters;
using StardewValley.Objects;
using StardewValley.TerrainFeatures;
using Object = StardewValley.Object;
#nullable enable

namespace BetterJunimos.Utils;

/// <summary>
/// 幽灵小屋自动机(合并自 JunimoTaskScheduler 的 GhostHut.cs):没有实体祝尼魔,
/// 小屋自己完成所有农活——收割/摘果/浇水/施肥/播种。
///
/// 为什么:实体祝尼魔要寻路(A*)、要动画、要碰撞,30 只同时跑就是卡顿源。
/// 幽灵模式:小屋周期性扫描"小屋所在农场 + 小屋半径内温室建筑室内"的活,
/// 用一个"幽灵祝尼魔代理"直接执行——不加入地点、不渲染、不更新。
///
/// 收割原理:原版 Crop.harvest(x, y, soil, junimoHarvester) 传非 null 祝尼魔时,
/// 产物走 junimoHarvester.tryToAddItemToHut() 直接进小屋箱子(反编译确认)。
/// 所以我们 new 一个 JunimoHarvester 对象(不加入世界),只当 API 代理用,
/// 收割完丢弃——零实体开销。
///
/// 出工规则(天气/季节/时间/温室/工资/收割偏好)与实体祝尼魔一致,见 GhostWorkRules;
/// 施肥/播种直接调用 FertilizeAbility.TryFertilizeFromChest / PlantCropsAbility.TryPlantFromChest
/// (合并后同程序集,规则单一来源)。
///
/// 由 BetterJunimos.Entry 注册的 UpdateTicked(60 tick 节流)驱动;开关 = Config.Ghost.Enabled。
/// </summary>
internal static class GhostHut
{
    /// <summary>每 60 tick(1 秒)扫描一次;每 5 次(5 秒)全量,其余增量。</summary>
    private const int ScanEveryTicks = 60;
    private const int FullScanEvery = 5;

    private static int tickCounter;

    /// <summary>幽灵代理祝尼魔(全游戏唯一,跨小屋复用;避免 N 只祝尼魔重复收割)。</summary>
    private static JunimoHarvester? sharedGhost;

    /// <summary>主线程节流调用(BJ Entry 的 UpdateTicked 每 60 tick 传 true)。</summary>
    public static void OnUpdateTicked(bool isMultipleOf60)
    {
        if (!BetterJunimos.Config.Ghost.Enabled)
            return;
        if (!Context.IsWorldReady || !Context.IsMainPlayer)
            return;

        if (!isMultipleOf60)
            return;
        tickCounter++;
        bool fullScan = tickCounter % FullScanEvery == 1;
        if (!fullScan)
            return;

        // 工资制:开了工资制但今天还没付工资 → 罢工(与实体祝尼魔一致)
        if (!GhostWorkRules.WorkAllowed())
            return;

        try
        {
            List<JunimoHut> huts = Game1.locations
                .SelectMany(loc => loc.buildings)
                .OfType<JunimoHut>()
                .ToList();
            if (huts.Count == 0)
                return;

            sharedGhost ??= CreateGhost();
            if (sharedGhost == null)
                return;

            int totalHarvested = 0, totalWatered = 0, totalFertilized = 0, totalPlanted = 0;
            foreach (JunimoHut hut in huts)
            {
                var result = ProcessHut(hut, sharedGhost);
                totalHarvested += result.harvested;
                totalWatered += result.watered;
                totalFertilized += result.fertilized;
                totalPlanted += result.planted;
            }
            if (totalHarvested > 0 || totalWatered > 0 || totalFertilized > 0 || totalPlanted > 0)
                BetterJunimos.SMonitor.Log(
                    $"[ghost] 全游戏: 收割 {totalHarvested}, 浇水 {totalWatered}, 施肥 {totalFertilized}, 播种 {totalPlanted}({huts.Count} 个小屋)",
                    LogLevel.Info);
        }
        catch (Exception ex)
        {
            BetterJunimos.SMonitor.Log($"[ghost] 扫描异常: {ex.Message}", LogLevel.Error);
        }
    }

    /// <summary>建造幽灵代理祝尼魔:无参构造(空对象,不触发寻路/动画),只当 API 代理。
    /// 反射设置 currentLocation(后续每次收割前会重设到作物所在地点)。</summary>
    private static JunimoHarvester? CreateGhost()
    {
        try
        {
            var ghost = new JunimoHarvester();
            typeof(Character).GetProperty("currentLocation")?.SetValue(ghost, null);
            return ghost;
        }
        catch (Exception ex)
        {
            BetterJunimos.SMonitor.Log($"[ghost] 幽灵代理创建失败: {ex.Message}", LogLevel.Error);
            return null;
        }
    }

    /// <summary>把幽灵代理的小屋指向指定小屋(每轮收割前重设,保证产物进对的小屋)。</summary>
    private static void AttachToHut(JunimoHarvester ghost, JunimoHut hut, GameLocation loc)
    {
        try
        {
            typeof(Character).GetProperty("currentLocation")?.SetValue(ghost, loc);
            // home 的 setter 走 netHome GUID 解析(需要 currentLocation.buildings)——直接设 NetField
            var netHomeField = typeof(JunimoHarvester).GetField("netHome",
                System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic);
            if (netHomeField != null)
            {
                var netGuid = new Netcode.NetGuid { Value = hut.id.Value };
                netHomeField.SetValue(ghost, netGuid);
            }
        }
        catch (Exception)
        {
            // 收割会因 home 解析失败回退(不丢产物)
        }
    }

    /// <summary>处理一个小屋:扫自身半径 + 半径内温室室内,收割/浇水/施肥/播种。
    /// 返回 (收割次数, 浇水次数, 铲除作物数, 施肥次数, 播种次数)。</summary>
    public static (int harvested, int watered, int destroyed, int fertilized, int planted) ProcessHut(JunimoHut hut, JunimoHarvester? ghost = null)
    {
        GameLocation? parent = hut.GetParentLocation();
        if (parent == null)
            return (0, 0, 0, 0, 0);

        ghost ??= CreateGhost();
        if (ghost == null)
            return (0, 0, 0, 0, 0);

        AttachToHut(ghost, hut, parent);

        int harvested = 0, watered = 0, destroyed = 0, fertilized = 0, planted = 0;

        // 1. 小屋自身半径(农场/姜岛户外) —— 受天气/季节/时间配置门
        if (GhostWorkRules.LocationWorkAllowed(parent))
        {
            var r = hut.cropHarvestRadius;
            var (h1, w1, d1, f1, p1) = ScanLocation(parent, hut, ghost, hut.tileX.Value + 1 - r, hut.tileY.Value + 1 - r,
                hut.tileX.Value + 2 + r, hut.tileY.Value + 2 + r);
            harvested += h1;
            watered += w1;
            destroyed += d1;
            fertilized += f1;
            planted += p1;
        }

        // 2. 半径内温室建筑室内(照 GreenhouseBuildingAtPos 扫半径内占据格)。
        //    温室内作物不在小屋半径的户外网格上,原实现永远扫不到——必须进室内扫。
        //    温室只受 CanWorkInGreenhouse 门(室内无天气/季节限制)。
        foreach (GameLocation indoor in GreenhousesNearHut(hut))
        {
            if (!GhostWorkRules.LocationWorkAllowed(indoor))
                continue;
            AttachToHut(ghost, hut, indoor);
            var (h2, w2, d2, f2, p2) = ScanLocation(indoor, hut, ghost, 0, 0, indoor.Map.DisplayWidth / 64, indoor.Map.DisplayHeight / 64);
            harvested += h2;
            watered += w2;
            destroyed += d2;
            fertilized += f2;
            planted += p2;
        }

        return (harvested, watered, destroyed, fertilized, planted);
    }

    /// <summary>单次扫描的收割/浇水预算:大农场(如姜岛 531 棵)一次收完会单帧打爆
    /// (每次收割都有音效+DelayedAction+广播贴图)。分批推进,避免进出地图时卡死。</summary>
    private const int HarvestBudgetPerScan = 30;
    private const int WaterBudgetPerScan = 100;
    private const int FertilizeBudgetPerScan = 20;
    private const int PlantBudgetPerScan = 20;
    private const int ClearDeadBudgetPerScan = 20;

    /// <summary>扫一个地点的矩形区域:成熟作物收割、带果果树摘果、干地浇水、
    /// 可施肥地施肥、空地播种。
    /// 坐标裁剪到地图边界(xTile 的 isTilePassable 无越界检查,越界=可走=踩空)。
    /// 返回 (收割次数, 浇水次数, 铲除作物数, 施肥次数, 播种次数)。
    /// **收割后必须 destroyCrop(照原版 JunimoHarvester):非再生作物 harvest() 不改状态,
    /// 不 destroy 就会每 5 秒重复收割同一批(用户实测:江岛 531 棵反复收割 18 分钟)。**</summary>
    private static (int harvested, int watered, int destroyed, int fertilized, int planted) ScanLocation(
        GameLocation loc, JunimoHut hut, JunimoHarvester ghost,
        int x0, int y0, int x1, int y1)
    {
        int harvested = 0, watered = 0, destroyed = 0, fertilized = 0, planted = 0;
        int mapW = loc.map?.DisplayWidth / 64 ?? 0;
        int mapH = loc.map?.DisplayHeight / 64 ?? 0;
        x0 = Math.Max(x0, 0);
        y0 = Math.Max(y0, 0);
        x1 = Math.Min(x1, mapW);
        y1 = Math.Min(y1, mapH);
        if (x0 >= x1 || y0 >= y1)
            return (0, 0, 0, 0, 0);
        // 施肥分支的条件(空地/未施肥)在"箱子没肥料"时也会匹配——else-if 链里一旦进入
        // 施肥分支,播种分支就不执行,空地永远种不上(只放种子不放肥料的场景)。
        // 所以提前判定"箱子有肥料",没肥料时条件不匹配,自然落到播种分支。
        bool chestHasFertilizer = HutHasFertilizer(hut);
        for (int x = x0; x < x1 && (harvested < HarvestBudgetPerScan || watered < WaterBudgetPerScan || fertilized < FertilizeBudgetPerScan || planted < PlantBudgetPerScan || destroyed < ClearDeadBudgetPerScan); x++)
        {
            for (int y = y0; y < y1; y++)
            {
                if (harvested >= HarvestBudgetPerScan && watered >= WaterBudgetPerScan
                    && fertilized >= FertilizeBudgetPerScan && planted >= PlantBudgetPerScan
                    && destroyed >= ClearDeadBudgetPerScan)
                    return (harvested, watered, destroyed, fertilized, planted);
                var tile = new Vector2(x, y);
                if (!loc.terrainFeatures.TryGetValue(tile, out var tf))
                    continue;

                // 1. 成熟作物 → 幽灵收割进小屋(照原版 JunimoHarvester:
                //    harvest() 成功后 destroyCrop() 移除——非再生作物 harvest() 返回 true
                //    但不改状态,不 destroy 则 readyForHarvest() 恒为 true → 重复收割)
                //    照配置跳过花/巨人作物(28 号全收例外,见 GhostWorkRules)
                if (tf is HoeDirt dirt && dirt.crop != null && dirt.readyForHarvest()
                    && !GhostWorkRules.ShouldSkipHarvest(dirt.crop)
                    && harvested < HarvestBudgetPerScan)
                {
                    if (TryHarvestCrop(loc, x, y, dirt, ghost))
                    {
                        harvested++;
                        // 收割成功 → 移除作物(铲除后田留着,可再种)。
                        // 再生作物 harvest() 返回 false 时 destroyCrop 会被跳过,
                        // 但 destroyCrop 只清 crop 字段,不影响再生逻辑(和原版一致)。
                        dirt.destroyCrop(loc.farmers.Any());
                        destroyed++;
                    }
                }
                // 2. 带果果树 → 摘果进小屋
                else if (tf is FruitTree ft && ft.growthStage.Value >= 4 && ft.fruit.Count > 0
                    && harvested < HarvestBudgetPerScan)
                {
                    if (TryHarvestFruitTree(ft, ghost))
                        harvested++;
                }
                // 2.5 死作物 → 铲除(照实体祝尼魔的 ClearDeadCropsAbility)。
                //     dead 的作物 readyForHarvest() 恒 false,永远进不了收割分支;
                //     不铲除就永远占着田,播种分支(crop==null)也不命中——幽灵模式
                //     (默认开)下未成熟就死的作物(换季枯萎)会把田永久报废。
                else if (tf is HoeDirt deadDirt && deadDirt.crop is { dead.Value: true }
                    && destroyed < ClearDeadBudgetPerScan)
                {
                    deadDirt.destroyCrop(showAnimation: false);
                    destroyed++;
                }
                // 3. 可浇水地块(有作物且未浇水)→ 浇水(今天只浇一次)
                else if (tf is HoeDirt dryDirt && dryDirt.crop != null && !dryDirt.isWatered() && dryDirt.needsWatering()
                    && watered < WaterBudgetPerScan)
                {
                    if (TryWater(loc, x, y, dryDirt))
                        watered++;
                }
                // 4. 可施肥地块(未施肥、无成熟/死作物、箱子有肥料)→ 幽灵施肥。
                //    规则全在 FertilizeAbility.TryFertilizeFromChest(已施肥跳过/阶段限制/优先级配置/无限库存)
                else if (tf is HoeDirt fertDirt && !fertDirt.HasFertilizer()
                    && fertDirt.crop is not { dead.Value: true } && !fertDirt.readyForHarvest()
                    && chestHasFertilizer
                    && fertilized < FertilizeBudgetPerScan)
                {
                    if (TryFertilize(loc, x, y, hut))
                        fertilized++;
                }
                // 5. 空地(无作物无物体)→ 幽灵播种。
                //    规则全在 PlantCropsAbility.TryPlantFromChest(季节/温室/棚架 CropMap/避季/咖啡)
                else if (tf is HoeDirt emptyDirt && emptyDirt.crop == null && !loc.objects.ContainsKey(tile)
                    && planted < PlantBudgetPerScan)
                {
                    if (TryPlant(loc, x, y, hut))
                        planted++;
                }
            }
        }
        return (harvested, watered, destroyed, fertilized, planted);
    }

    // ------------------------------------------------------------------
    // 施肥/播种:直接调用同程序集能力入口(合并后无需反射桥)。
    // 规则单一来源在 FertilizeAbility/PlantCropsAbility,这里只做调度。
    // ------------------------------------------------------------------

    /// <summary>箱子是否有可用的肥料(任意 -19 类、非树肥 805、非金坷垃)——决定扫描时空地进施肥分支还是播种分支。
    /// 金坷垃必须排除:它 Category 也是 -19,但 BJ 从不取用(见 FertilizeAbility.JinKeLaItemId),
    /// 若不排除,箱子只有金坷垃+种子时施肥分支恒命中恒失败,else-if 链会把播种分支挡死,
    /// 空地永远种不上(金坷垃集成只 patch 实体祝尼魔路径,幽灵路径不走它)。</summary>
    private static bool HutHasFertilizer(JunimoHut hut)
    {
        var chest = hut.GetOutputChest();
        if (chest == null) return false;
        foreach (var item in chest.Items)
        {
            if (item is Object o && o.Category == Object.fertilizerCategory && o.ItemId != "805"
                && o.ItemId != Abilities.FertilizeAbility.JinKeLaItemId)
                return true;
        }
        return false;
    }

    private static bool TryFertilize(GameLocation loc, int x, int y, JunimoHut hut)
    {
        var chest = hut.GetOutputChest();
        if (chest == null) return false;
        try
        {
            return Abilities.FertilizeAbility.TryFertilizeFromChest(loc, new Vector2(x, y), chest);
        }
        catch (Exception ex)
        {
            BetterJunimos.SMonitor.Log($"[ghost] 施肥异常(跳过本格): {ex.Message}", LogLevel.Error);
            return false;
        }
    }

    private static bool TryPlant(GameLocation loc, int x, int y, JunimoHut hut)
    {
        var chest = hut.GetOutputChest();
        if (chest == null) return false;
        try
        {
            return Abilities.PlantCropsAbility.TryPlantFromChest(loc, new Vector2(x, y), chest, hut);
        }
        catch (Exception ex)
        {
            BetterJunimos.SMonitor.Log($"[ghost] 播种异常(跳过本格): {ex.Message}", LogLevel.Error);
            return false;
        }
    }

    /// <summary>小屋半径内的温室室内地点(原版 Greenhouse / 姜岛温室 / mod 温室建筑)。</summary>
    private static IEnumerable<GameLocation> GreenhousesNearHut(JunimoHut hut)
    {
        var parent = hut.GetParentLocation();
        if (parent == null || !parent.IsBuildableLocation())
            yield break;

        int r = hut.cropHarvestRadius;
        int x0 = hut.tileX.Value + 1 - r, y0 = hut.tileY.Value + 1 - r;
        var found = new HashSet<GameLocation>();
        for (int x = x0; x < hut.tileX.Value + 2 + r; x++)
        {
            for (int y = y0; y < hut.tileY.Value + 2 + r; y++)
            {
                var tile = new Vector2(x, y);
                if (!parent.isTilePassable(tile))
                    continue;
                foreach (var building in parent.buildings)
                {
                    if (!building.occupiesTile(tile))
                        continue;
                    GameLocation? indoor = building.GetIndoors();
                    if (indoor != null && indoor.IsGreenhouse && found.Add(indoor))
                        yield return indoor;
                }
            }
        }
    }

    /// <summary>调 crop.harvest() 收割进小屋。返回 harvest() 的真实返回值:
    /// 非再生作物(杨桃/蓝莓等)收割后返回 true → 调用方 destroyCrop() 移除;
    /// 再生作物返回 false → 不铲除(dayOfCurrentPhase 已重置,继续再生)。</summary>
    private static bool TryHarvestCrop(GameLocation loc, int x, int y, HoeDirt dirt, JunimoHarvester ghost)
    {
        try
        {
            if (dirt.crop == null)
                return false;
            return dirt.crop.harvest(x, y, dirt, ghost);
        }
        catch (Exception)
        {
            // 单个作物失败不影响其他
            return false;
        }
    }

    /// <summary>集测注入的小屋(标题画面 home 解析不可用时兜底;生产环境恒为 null)。</summary>
    internal static JunimoHut? TestHutOverride;

    /// <summary>摘果 = 直接把树上果子 getOne() 副本放进小屋输出箱 + 从树上移除原件。
    /// 不用摇树(FruitTree.shake 依赖 Game1.player,且摇树是掉 debris 给玩家捡,
    /// 祝尼魔不会捡 debris——原版收作物也是直接进小屋)。</summary>
    private static bool TryHarvestFruitTree(FruitTree ft, JunimoHarvester ghost)
    {
        try
        {
            foreach (Item fruitItem in ft.fruit.ToList())
            {
                if (fruitItem == null)
                    continue;
                Item? copy = fruitItem.getOne();
                if (copy == null)
                    continue;
                copy.Stack = fruitItem.Stack;
                // 直接进小屋输出箱(和摘果补丁同一逻辑)
                var output = (ghost.home ?? TestHutOverride)?.GetOutputChest();
                if (output == null)
                    return false;
                Item leftover = output.addItem(copy);
                if (leftover == null)
                    ft.fruit.Remove(fruitItem);
            }
            return true;
        }
        catch (Exception)
        {
            return false;
        }
    }

    /// <summary>浇水,带"今天只浇一次"去重:每格每天只浇一次(防小屋半径重叠反复浇)。</summary>
    private static readonly HashSet<(string loc, int x, int y)> wateredToday = new();

    /// <summary>换天清空"已浇水"记录(每天新一批干地)。</summary>
    public static void OnNewDay()
    {
        wateredToday.Clear();
    }

    private static bool TryWater(GameLocation loc, int x, int y, HoeDirt dirt)
    {
        var key = (loc.NameOrUniqueName, x, y);
        if (!wateredToday.Add(key))
            return false; // 今天已经浇过
        try
        {
            dirt.state.Value = HoeDirt.watered;
            return true;
        }
        catch (Exception)
        {
            wateredToday.Remove(key);
            return false;
        }
    }
}

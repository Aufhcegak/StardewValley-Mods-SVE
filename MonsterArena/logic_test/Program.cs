using MonsterArena;
using StardewValley;
using xTile;
using xTile.Dimensions;
using xTile.Layers;
using System.Globalization;
using System.Runtime.Serialization;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Content;
using StardewModdingAPI;
using StardewValley.Monsters;
using StardewValley.Network;
using Netcode;

// ============================================================
// MonsterArena 纯逻辑测试
// 链接 MonsterCatalog.cs（目录/工厂元数据）、ArenaMapAsset.cs（地图几何）、
// MonsterEntry.cs（ISalable 非渲染行为）。
// 怪物实体构造（依赖 content 管线）和 ArenaManager 运行时由无头 SMAPI
// 集成测试（ma_selftest）覆盖。
// 跑法：cd logic_test && dotnet run -c Release
// ============================================================

int fails = 0, pass = 0;
void Check(string name, bool ok, string? detail = null)
{
    Console.WriteLine((ok ? "PASS " : "FAIL ") + name + (ok || detail == null ? "" : "  << " + detail));
    if (ok) pass++; else fails++;
}
void CheckEq<T>(string name, T got, T expected)
{
    bool ok = Equals(got, expected);
    Console.WriteLine((ok ? "PASS " : "FAIL ") + name + (ok ? "" : $"  << got={got} expected={expected}"));
    if (ok) pass++; else fails++;
}

// ============================================================
// 第一组：目录完整性 —— 46 种怪物、元数据非零、名称唯一
// ============================================================
{
    Check("catalog: 46 种怪物", MonsterCatalog.All.Count == 46, $"count={MonsterCatalog.All.Count}");

    // 名称唯一
    var names = MonsterCatalog.All.Select(e => e.Name).ToList();
    Check("catalog: 名称唯一", names.Distinct().Count() == names.Count);

    // 全部条目:HP/伤害/经验/价格都 > 0,区域非空
    bool allPositive = MonsterCatalog.All.All(e => e.Hp > 0 && e.Dmg > 0 && e.Exp > 0 && e.Price > 0);
    Check("catalog: 全部元数据正数", allPositive);
    bool allRegions = MonsterCatalog.All.All(e => !string.IsNullOrEmpty(e.Region));
    Check("catalog: 全部有区域", allRegions);

    // 工厂非 null
    bool allFactories = MonsterCatalog.All.All(e => e.Factory != null);
    Check("catalog: 全部有工厂", allFactories);

    // 价格:所有价格在合理范围(≥100 且 < 10000,避免填错位数)
    bool priceRange = MonsterCatalog.All.All(e => e.Price >= 100 && e.Price < 10000);
    Check("catalog: 价格范围 100..9999", priceRange);
}

// ============================================================
// 第二组：区域分组 —— 每个区域都有怪、分布合理
// ============================================================
{
    var groups = MonsterCatalog.All.GroupBy(e => e.Region).ToList();
    Check("region: 6 个区域", groups.Count == 6, $"count={groups.Count} [{string.Join(",", groups.Select(g => g.Key))}]");
    bool everyRegionHas = groups.All(g => g.Count() >= 3);
    Check("region: 每区 ≥3 种", everyRegionHas);

    // 危险/特殊区是最后一段(顺序:前四个区域 + 危险区)
    Check("region: 危险区最后", MonsterCatalog.All.Last().Region == "危险/特殊");
}

// ============================================================
// 第三组：难度单调性 —— 后面区域的怪平均比前面强（血量）
// ============================================================
{
    // 骷髅洞穴(索引 23..31)平均血量应明显高于矿井 1-39(索引 0..7)
    double mineAvg = MonsterCatalog.All.Take(8).Average(e => e.Hp);
    double skullAvg = MonsterCatalog.All.Where(e => e.Region == "骷髅洞穴").Average(e => e.Hp);
    Check("difficulty: 骷髅洞穴平均血 > 矿井 1-39",
        skullAvg > mineAvg, $"skull={skullAvg:F0} mine={mineAvg:F0}");

    // 每个区域的平均伤害非递减(大趋势检查:火山 > 骷髅洞穴 > 矿井 80-119 > 矿井 40-79 > 矿井 1-39)
    double[] avgDmg = MonsterCatalog.All.GroupBy(e => e.Region).Select(g => g.Average(e => e.Dmg)).ToArray();
    // 后三个区域(矿井 40-79/80-119/骷髅洞穴)的伤害应整体高于矿井 1-39
    Check("difficulty: 后期区域伤害更高",
        avgDmg.Skip(1).Min() >= avgDmg[0] * 1.0, $"first={avgDmg[0]:F0} minLater={avgDmg.Skip(1).Min():F0}");
}

// ============================================================
// 第四组：MonsterEntry ISalable —— 非渲染行为
// ============================================================
{
    var entry = new MonsterEntry("TestMonster", 500, 100, 10, 15, p => null!); // 工厂返回 null(只测元数据)

    // Stack 恒为 1(防 ShopMenu 数量膨胀 bug 的回归)
    entry.Stack = 99;
    CheckEq("entry: Stack 恒 1", entry.Stack, 1);

    // QualifiedItemId 唯一命名
    Check("entry: QID 含名称", entry.QualifiedItemId == "(Salable)TestMonster");

    // 价格/元数据透传
    CheckEq("entry: 价格", entry.salePrice(), 500);
    CheckEq("entry: 血量", entry.Health, 100);
    CheckEq("entry: 伤害", entry.Damage, 10);
    CheckEq("entry: 经验", entry.Experience, 15);

    // ISalable 契约:可买、非配方、非无限库存
    Check("entry: 可买", entry.CanBuyItem(null!));
    Check("entry: 非配方", !entry.IsRecipe);
    Check("entry: 非无限库存", !entry.IsInfiniteStock());
    Check("entry: 不堆叠", !entry.canStackWith(entry));
    CheckEq("entry: 购买即弃", entry.actionWhenPurchased("shop"), true);
    CheckEq("entry: 不套利", entry.sellToStorePrice(), 0);

    // DisplayName 直接用目录名(不调工厂):null 工厂也安全,商店标签 = 玩家选的目录名
    // (旧实现走 GetIcon().displayName,会漏原版怪癖"Skeleton"/"Dust Sprite"/"Wilderness Golem")
    CheckEq("entry: DisplayName = 目录名(null 工厂也安全)", entry.DisplayName, "TestMonster");

    // 两个 entry 不同名 → 不相等(字典键安全)
    var e2 = new MonsterEntry("Other", 100, 1, 1, 1, p => null!);
    Check("entry: 不同名不同键", entry.QualifiedItemId != e2.QualifiedItemId);
}

// ============================================================
// 第五组：地图几何 —— 尺寸、图层、墙完整、门缺口、出生点
// ============================================================
{
    var mapAsset = new ArenaMapAsset();
    Map map = mapAsset.BuildMapPublic();

    // 尺寸:23x17(15x9 房间 + 4 边 pad)
    CheckEq("map: 宽 23", map.DisplayWidth, 23 * 64);
    CheckEq("map: 高 17", map.DisplayHeight, 17 * 64);
    CheckEq("map: 图层数 5", map.Layers.Count, 5);
    Check("map: 图层齐全", map.GetLayer("Back") != null && map.GetLayer("Buildings") != null
        && map.GetLayer("Front") != null && map.GetLayer("Paths") != null && map.GetLayer("AlwaysFront") != null);

    // 地图 ID
    CheckEq("map: 地图 ID", map.Id, "xiepe.MonsterArena.Arena");

    var buildings = map.GetLayer("Buildings");
    int fullW = ArenaMapAsset.FullW, fullH = ArenaMapAsset.FullH;

    // HARD BORDER:整个外圈每一格都有 Buildings tile(防穿墙)
    bool borderComplete = true;
    for (int x = 0; x < fullW; x++)
    {
        if (buildings.Tiles[x, 0] == null || buildings.Tiles[x, fullH - 1] == null) borderComplete = false;
    }
    for (int y = 0; y < fullH; y++)
    {
        if (buildings.Tiles[0, y] == null || buildings.Tiles[fullW - 1, y] == null) borderComplete = false;
    }
    Check("map: 外圈硬边界完整", borderComplete);

    // 房间四面墙:北墙 X0..X1 每格有 tile;西/东墙 Y0+1..Y1-1 每格有 tile
    bool northWall = true, sideWalls = true;
    for (int x = ArenaMapAsset.X0; x <= ArenaMapAsset.X1; x++)
        if (buildings.Tiles[x, ArenaMapAsset.Y0] == null) northWall = false;
    for (int y = ArenaMapAsset.Y0 + 1; y < ArenaMapAsset.Y1; y++)
    {
        if (buildings.Tiles[ArenaMapAsset.X0, y] == null) sideWalls = false;
        if (buildings.Tiles[ArenaMapAsset.X1, y] == null) sideWalls = false;
    }
    Check("map: 北墙完整", northWall);
    Check("map: 西/东墙完整", sideWalls);

    // 南墙:除门洞外都有 tile;门洞恰好两格空
    int doorHoles = 0;
    for (int x = ArenaMapAsset.X0; x <= ArenaMapAsset.X1; x++)
    {
        if (buildings.Tiles[x, ArenaMapAsset.Y1] == null)
            doorHoles++;
    }
    CheckEq("map: 南墙门洞 2 格", doorHoles, 2);
    Check("map: 门洞在 DoorX0/DoorX1", buildings.Tiles[ArenaMapAsset.DoorX0, ArenaMapAsset.Y1] == null
        && buildings.Tiles[ArenaMapAsset.DoorX1, ArenaMapAsset.Y1] == null);
    Check("map: 门洞两侧有墙", buildings.Tiles[ArenaMapAsset.DoorX0 - 1, ArenaMapAsset.Y1] != null
        && buildings.Tiles[ArenaMapAsset.DoorX1 + 1, ArenaMapAsset.Y1] != null);

    // 门洞外(pad 区,南墙下一行)必须可通行——门是出口,玩家走出去;
    // 最终护栏是外圈硬边界(FullH-1 行),那里必须封死
    Check("map: 门洞外可通行(出口)", buildings.Tiles[ArenaMapAsset.DoorX0, ArenaMapAsset.Y1 + 1] == null
        && buildings.Tiles[ArenaMapAsset.DoorX1, ArenaMapAsset.Y1 + 1] == null);
    Check("map: 出口外最终护栏封死", buildings.Tiles[ArenaMapAsset.DoorX0, ArenaMapAsset.FullH - 1] != null
        && buildings.Tiles[ArenaMapAsset.DoorX1, ArenaMapAsset.FullH - 1] != null);

    // 地板:Back 图层全覆盖(无 null)
    var back = map.GetLayer("Back");
    bool floorComplete = true;
    for (int y = 0; y < fullH; y++)
        for (int x = 0; x < fullW; x++)
            if (back.Tiles[x, y] == null) floorComplete = false;
    Check("map: 地板全覆盖", floorComplete);

    // 笔格(Pen)在房间里、靠北墙
    Check("map: 笔格在房内", ArenaMapAsset.PenX > ArenaMapAsset.X0 && ArenaMapAsset.PenX < ArenaMapAsset.X1
        && ArenaMapAsset.PenY > ArenaMapAsset.Y0 && ArenaMapAsset.PenY < ArenaMapAsset.Y1);
    Check("map: 笔格靠北墙", ArenaMapAsset.PenY == ArenaMapAsset.Y0 + 2);
    Check("map: 笔格居中", ArenaMapAsset.PenX == ArenaMapAsset.X0 + ArenaMapAsset.W / 2);

    // 出生点:门内一行、与门同列
    Check("map: 出生点在门内", ArenaMapAsset.SpawnY == ArenaMapAsset.Y1 - 1);
    Check("map: 出生点与门同列", ArenaMapAsset.SpawnX == ArenaMapAsset.DoorX0);
}

// ============================================================
// 第六组：常量一致性 —— 门两格相邻、笔格不压墙、资源路径
// ============================================================
{
    // 门洞两格相邻
    CheckEq("const: 门两格相邻", ArenaMapAsset.DoorX1, ArenaMapAsset.DoorX0 + 1);

    // 笔格三面有基脚板(北墙下 + 两侧)——防怪穿墙
    Check("const: 笔格不压北墙", ArenaMapAsset.PenY > ArenaMapAsset.Y0 + 1);

    // 房间尺寸合理(宽 ≥ 高)
    Check("const: 房间宽 ≥ 高", ArenaMapAsset.W >= ArenaMapAsset.H);

    // 全图尺寸 = 房间 + 2*pad
    CheckEq("const: 全宽公式", ArenaMapAsset.FullW, ArenaMapAsset.W + ArenaMapAsset.Pad * 2);
    CheckEq("const: 全高公式", ArenaMapAsset.FullH, ArenaMapAsset.H + ArenaMapAsset.Pad * 2);

    // Arena 常量与地图资产路径一致
    CheckEq("const: 地图资产路径", ArenaManager.ArenaMapAsset, "Maps/" + ArenaManager.ArenaLocationName);
    CheckEq("const: 地点名", ArenaManager.ArenaLocationName, "xiepe.MonsterArena.Arena");
}

// ============================================================
// 第七组：商店库存映射 —— OnPurchased 的查找语义（名称匹配）
// ============================================================
{
    // 商店把 MonsterEntry(名称) 映射回 MonsterCatalog 条目:名称必须完全匹配
    // (ModEntry.OnPurchased 用 FirstOrDefault(c => c.Name == entry.MonsterName))
    bool allMatch = MonsterCatalog.All.All(e =>
    {
        var entry = new MonsterEntry(e.Name, e.Price, e.Hp, e.Dmg, e.Exp, e.Factory);
        var found = MonsterCatalog.All.FirstOrDefault(c => c.Name == entry.MonsterName);
        return found != null && found.Name == e.Name && found.Price == e.Price;
    });
    Check("shop: 名称回查全部命中", allMatch);

    // 商店里 MonsterEntry 元数据与目录一致(防手抄错)
    bool metaMatch = MonsterCatalog.All.All(e =>
    {
        var entry = new MonsterEntry(e.Name, e.Price, e.Hp, e.Dmg, e.Exp, e.Factory);
        return entry.Health == e.Hp && entry.Damage == e.Dmg && entry.Experience == e.Exp && entry.Price == e.Price;
    });
    Check("shop: 商店元数据与目录一致", metaMatch);
}

// ============================================================
// 第八组：MonsterDataRegistry —— Data/Monsters 行构建(LookupAnything 兼容的兜底注册)
// ============================================================
{
    // 46 个条目都能生成 15 字段行,HP/伤害/经验与目录一致,displayName=怪名(与 parseMonsterInfo 对齐)
    bool rowsValid = MonsterCatalog.All.All(e =>
    {
        string row = MonsterDataRegistry.BuildRow(e);
        var f = row.Split('/');
        return f.Length == 15
            && f[MonsterDataRegistry.IndexHealth] == e.Hp.ToString()
            && f[MonsterDataRegistry.IndexDamage] == e.Dmg.ToString()
            && f[MonsterDataRegistry.IndexExp] == e.Exp.ToString()
            && f[MonsterDataRegistry.IndexDisplayName] == e.Name;
    });
    Check("registry: 全部条目行 15 字段且数值一致", rowsValid);

    // 行内各字段都能被 LookupAnything 的解析(ArgUtility.GetInt/GetBool/GetFloat)接受
    bool parseable = MonsterCatalog.All.All(e =>
    {
        var f = MonsterDataRegistry.BuildRow(e).Split('/');
        return int.TryParse(f[0], out _) && int.TryParse(f[1], out _)
            && bool.TryParse(f[4], out _) && int.TryParse(f[7], out _)
            && double.TryParse(f[8], out _) && double.TryParse(f[11], out _)
            && bool.TryParse(f[12], out _) && int.TryParse(f[13], out _);
    });
    Check("registry: 全部行可被 LookupAnything 解析", parseable);

    // MissingEntries:已有行不补,缺失行才补
    var data = new Dictionary<string, string>();
    foreach (var e in MonsterCatalog.All)
        data[e.Name] = "x";
    CheckEq("registry: 全部存在→无缺失", MonsterDataRegistry.MissingEntries(data).Count, 0);
    data.Remove(MonsterCatalog.All[0].Name);
    var missing = MonsterDataRegistry.MissingEntries(data);
    Check("registry: 缺失行被检出", missing.Count == 1 && missing[0].Name == MonsterCatalog.All[0].Name);

    // 字段索引与 LookupAnything.DataParser / 原版 Monster.parseMonsterInfo 对齐
    CheckEq("registry: 掉落 index=6", MonsterDataRegistry.IndexDrops, 6);
    CheckEq("registry: displayName index=14", MonsterDataRegistry.IndexDisplayName, 14);
}

// ============================================================
// 第九组：真实游戏数据校验 —— 直接加载游戏 Content/Data/Monsters.xnb 与 Maps/Mountain.xnb
// (MonoGame ContentManager 无头加载;校验目录怪名与数据 key 匹配、掉落概率语义、
//  公会开门编辑仍能命中)
// ============================================================
{
    string? contentRoot = FindGameContentDir();
    if (contentRoot == null)
    {
        Check("realdata: 找到游戏 Content 目录", false, "找不到 Content/Data/Monsters.xnb(测试需在 Stardew Valley 安装目录下运行)");
    }
    else
    {
        Dictionary<string, string> real = new();
        try
        {
            var cm = new ContentManager(new NullServiceProvider(), contentRoot);
            real = cm.Load<Dictionary<string, string>>("Data/Monsters");
            Check("realdata: 加载真实 Data/Monsters.xnb", real.Count > 0, $"count={real.Count}");
        }
        catch (Exception ex)
        {
            Check("realdata: 加载真实 Data/Monsters.xnb", false, ex.GetType().Name + ": " + ex.Message);
        }

        // 1) 46 个目录怪名必须全部是真实 Data/Monsters 的 key(LookupAnything 按怪名查表)
        var missing = MonsterCatalog.All.Where(e => !real.ContainsKey(e.Name)).Select(e => e.Name).ToList();
        Check("realdata: 目录 46 怪名全部命中真实 key", missing.Count == 0, $"missing=[{string.Join(",", missing)}]");

        // 2) 每行 15 字段(FieldCount 与 1.6.15 原版行格式一致)
        bool all15 = MonsterCatalog.All.All(e => real.TryGetValue(e.Name, out var row) && row.Split('/').Length == 15);
        Check("realdata: 全部行 15 字段", all15);

        // 3) displayName(index 14) 非空;与原版 key 不一致的仅限已知原版数据怪癖
        //    (1.6.15 原版:Dust Spirit 行写的是 "Dust Sprite";Iridium Golem 行是 Wilderness Golem 的复刻占位)。
        //    LookupAnything / 游戏本体都按 key 匹配,displayName 只影响显示,但出现新怪癖要暴露。
        var knownQuirks = new Dictionary<string, string>
        {
            ["Dust Spirit"] = "Dust Sprite",
            ["Iridium Golem"] = "Wilderness Golem",
        };
        var nameBad = new List<string>();
        var quirkHit = 0;
        foreach (var e in MonsterCatalog.All)
        {
            if (!real.TryGetValue(e.Name, out var row)) { nameBad.Add(e.Name + ":无行"); continue; }
            var dn = row.Split('/')[MonsterDataRegistry.IndexDisplayName];
            if (string.IsNullOrEmpty(dn)) { nameBad.Add(e.Name + ":displayName 为空"); continue; }
            if (dn == e.Name) continue;
            if (knownQuirks.TryGetValue(e.Name, out var expect) && dn == expect) { quirkHit++; continue; }
            nameBad.Add(e.Name + $":displayName 意外({dn})");
        }
        Check("realdata: displayName 非空且仅含已知原版怪癖", nameBad.Count == 0, string.Join(";", nameBad));
        Check("realdata: 两个原版 displayName 怪癖均命中", quirkHit == 2, $"hit={quirkHit}");

        // 3b) 目录数值与原版行一致 —— 除工厂刻意覆写的条目(目前只有 Iridium Golem:500/32/25)。
        //     这是"商店描述/兜底行 vs 实际刷出的怪"一致性的代理校验(工厂构造需贴图管线,无头测不了,
        //     但覆写集合必须显式列出并核对)。
        var statOverrides = new Dictionary<string, (int Hp, int Dmg, int Exp)>
        {
            ["Iridium Golem"] = (500, 32, 25),
        };
        var statBad = new List<string>();
        foreach (var e in MonsterCatalog.All)
        {
            if (!real.TryGetValue(e.Name, out var row)) { statBad.Add(e.Name + ":无行"); continue; }
            var f = row.Split('/');
            if (statOverrides.TryGetValue(e.Name, out var ov))
            {
                if (e.Hp != ov.Hp || e.Dmg != ov.Dmg || e.Exp != ov.Exp)
                    statBad.Add($"{e.Name}:目录({e.Hp},{e.Dmg},{e.Exp})≠工厂覆写({ov.Hp},{ov.Dmg},{ov.Exp})");
            }
            else if (e.Hp != int.Parse(f[0]) || e.Dmg != int.Parse(f[1]) || e.Exp != int.Parse(f[13]))
            {
                statBad.Add($"{e.Name}:目录({e.Hp},{e.Dmg},{e.Exp})≠原版行({f[0]},{f[1]},{f[13]})");
            }
        }
        Check("realdata: 目录数值==原版行(除显式工厂覆写)", statBad.Count == 0, string.Join(";", statBad));

        // 4) 掉落(index 6)解析为 (itemId, prob) 对,概率 ∈ [0,1](1.6 是小数不是百分数)
        var badDrops = new List<string>();
        var sums = new List<double>();
        foreach (var e in MonsterCatalog.All)
        {
            if (!real.TryGetValue(e.Name, out var row)) { badDrops.Add(e.Name + ":无行"); continue; }
            var f = row.Split('/');
            var (ok, pairs, min, max) = ParseDropsField(f[MonsterDataRegistry.IndexDrops]);
            if (!ok) { badDrops.Add(e.Name + $":掉落字段非法({f[MonsterDataRegistry.IndexDrops]})"); continue; }
            sums.Add(ParseDropsSum(f[MonsterDataRegistry.IndexDrops]));
            if (pairs == 0) badDrops.Add(e.Name + ":空掉落"); // 原版 46 怪全有掉落
        }
        Check("realdata: 全部掉落对解析合法且概率∈[0,1]", badDrops.Count == 0, string.Join(";", badDrops));

        // 5) 概率边界 0:原版真实存在 0 概率掉落行(Skeleton Mage / Pepper Rex)
        var zeroProbRows = MonsterCatalog.All.Where(e => real.TryGetValue(e.Name, out var row) &&
            ParseDropsField(row.Split('/')[MonsterDataRegistry.IndexDrops]).min == 0).Select(e => e.Name).ToList();
        Check("realdata: 真实存在 0 概率掉落行", zeroProbRows.Count >= 2, string.Join(",", zeroProbRows));

        // 6) 概率合计语义:SDV 掉落是"每行独立掷骰",合计可 > 1(100%)——防止有人"修"成合计 1 破坏原版
        Check("realdata: 存在合计>100%的怪(独立掷骰语义)", sums.Any(s => s > 1.0), $"maxSum={sums.DefaultIfEmpty(0).Max():F3}");
        Check("realdata: 无怪合计超过 3(明显异常)", sums.All(s => s <= 3.0));

        // 7) 兜底注册在完整原版数据上不该触发任何重建(原版行绝不动)
        CheckEq("realdata: 完整数据 MissingEntries==0", MonsterDataRegistry.MissingEntries(real).Count, 0);

        // 8) 模拟"其他 mod 删掉一行"→ 兜底注册恰好检出 1 个
        var partial = new Dictionary<string, string>(real);
        partial.Remove("Green Slime");
        var missing2 = MonsterDataRegistry.MissingEntries(partial);
        Check("realdata: 删行后被检出且只检出它", missing2.Count == 1 && missing2[0].Name == "Green Slime");

        // 9) F1 路径复刻:按 RunF1Debug / LookupAnything 的匹配逻辑逐只怪解析,不许炸
        int f1Ok = 0; var f1Bad = new List<string>();
        foreach (var e in MonsterCatalog.All)
        {
            if (!real.TryGetValue(e.Name, out var raw)) { f1Bad.Add(e.Name + ":无行"); continue; }
            var fields = raw.Split('/');
            if (fields.Length <= MonsterDataRegistry.IndexDrops) { f1Bad.Add(e.Name + ":字段不足"); continue; }
            string[] dropFields = ArgUtility.SplitBySpace(fields[MonsterDataRegistry.IndexDrops]);
            if (dropFields.Length % 2 != 0) { f1Bad.Add(e.Name + ":掉落 token 奇数"); continue; }
            f1Ok++;
        }
        Check("realdata: F1 查表逐只解析全部通过", f1Bad.Count == 0, string.Join(";", f1Bad));
        Check("realdata: F1 至少一只怪有掉落", f1Ok > 0 && real.Values.Any(v => v.Split('/')[6].Length > 0));

        // 10) ContentPatcher 兼容点:公会大门 tile action 前缀必须匹配(编辑仍会命中)
        try
        {
            var cm2 = new ContentManager(new NullServiceProvider(), contentRoot);
            var mountain = cm2.Load<Map>("Maps/Mountain");
            var tile = mountain.GetLayer("Buildings").Tiles[76, 8];
            string action = tile?.Properties.TryGetValue("Action", out var av) == true ? av.ToString() : "";
            Check("realdata: 公会大门 action 命中编辑前缀", action.StartsWith(ArenaCompat.GuildDoorPrefix), $"action={action}");
            CheckEq("realdata: 编辑后 = 900 时间", ArenaCompat.RewriteAdventureGuildDoorAction(action), "LockedDoorWarp 6 19 AdventureGuild 900 2600");
        }
        catch (Exception ex)
        {
            Check("realdata: 加载真实 Maps/Mountain.xnb", false, ex.GetType().Name + ": " + ex.Message);
        }
    }
}

// ============================================================
// 第十组：未知怪物名查表 + 掉落概率边界(0 与 100%,纯逻辑)
// ============================================================
{
    // 模拟 ModEntry.OnPurchased 的查表语义(FirstOrDefault by Name):未知名 → null,不崩、不入池
    var unknown = MonsterCatalog.All.FirstOrDefault(c => c.Name == "Not A Real Monster");
    Check("lookup: 未知名查表返回 null", unknown == null);
    var unknown2 = MonsterCatalog.All.FirstOrDefault(c => c.Name == "Green Slime ");
    Check("lookup: 带空格变体不误配", unknown2 == null);

    // 概率边界:0(永不掉)与 1(100% 必掉)都合法
    var (ok0, pairs0, min0, max0) = ParseDropsField("766 0 92 1");
    Check("drops: 0% 与 100% 边界解析合法", ok0 && pairs0 == 2 && min0 == 0 && max0 == 1);

    // 越界与畸形
    Check("drops: 概率 >1 判非法", !ParseDropsField("766 1.5").ok);
    Check("drops: 负概率判非法", !ParseDropsField("766 -0.1").ok);
    Check("drops: 奇数 token 判非法", !ParseDropsField("766").ok);
    Check("drops: 非数字概率判非法", !ParseDropsField("766 abc").ok);
    var (okEmpty, pairsEmpty, _, _) = ParseDropsField("");
    Check("drops: 空掉落 = 0 对且合法", okEmpty && pairsEmpty == 0);

    // 兜底行(BuildRow)的掉落字段为空 → 按原版 parseMonsterInfo 消费不会炸
    bool buildRowDropsSafe = MonsterCatalog.All.All(e =>
    {
        var f = MonsterDataRegistry.BuildRow(e).Split('/');
        return ArgUtility.SplitBySpace(f[MonsterDataRegistry.IndexDrops]).Length == 0;
    });
    Check("drops: 兜底行空掉落可安全解析", buildRowDropsSafe);

    // 兜底行可被原版 parseMonsterInfo 的完整字段消费(类型与索引逐一对应)
    bool parseableFull = MonsterCatalog.All.All(e =>
    {
        var f = MonsterDataRegistry.BuildRow(e).Split('/');
        return int.TryParse(f[0], out _) && int.TryParse(f[1], out _)
            && bool.TryParse(f[4], out _) && ArgUtility.SplitBySpace(f[6]).Length % 2 == 0
            && int.TryParse(f[7], out _) && double.TryParse(f[8], NumberStyles.Float, CultureInfo.InvariantCulture, out _)
            && int.TryParse(f[9], out _) && int.TryParse(f[10], out _)
            && double.TryParse(f[11], NumberStyles.Float, CultureInfo.InvariantCulture, out _)
            && bool.TryParse(f[12], out _) && int.TryParse(f[13], out _) && f.Length == 15;
    });
    Check("drops: 兜底行可被 parseMonsterInfo 全字段消费", parseableFull);
}

// ============================================================
// 第十一组：ArenaManager 购买→会话状态流转(主机/客机语义 + 「访客买怪不出现」回归)
// 无头环境注记:怪物实体构造需要贴图管线,刷怪进竞技场的实体部分由游戏内 ma_selftest 覆盖;
// 这里覆盖全部纯状态迁移与守卫分支。
// ============================================================
{
    byte savedMode = Game1.multiplayerMode;
    Dictionary<string, GameLocation>? savedLookup = Game1._locationLookup;
    try
    {
        // 无头运行所需的 Game1 静态桩:game1 实例(空壳)、位置表、网络世界状态
        Game1.game1 = (Game1)FormatterServices.GetUninitializedObject(typeof(Game1));
        Game1.game1._locations = new List<GameLocation>();
        Game1.netWorldState = new NetRoot<NetWorldState>(new NetWorldState());
        Game1._locationLookup = new Dictionary<string, GameLocation>(StringComparer.OrdinalIgnoreCase);

        var am = new ArenaManager(null!, new MonitorStub());
        var e0 = MonsterCatalog.All[0];   // Green Slime, 400g
        var e11 = MonsterCatalog.All[11]; // Ghost, 2250g

        // 1) 访客购买 → 主机入池(带买家标记)
        am.QueuePurchase(e0, 3, 42);
        am.QueuePurchase(e11, 1, 7);
        CheckEq("flow: 购买入池数量", am.Pending.Count, 4);
        Check("flow: 买家标记正确", am.Pending.All(p =>
            (p.BuyerId == 42 && p.Entry == e0) || (p.BuyerId == 7 && p.Entry == e11)));
        Check("flow: HasPending", am.HasPending);

        // 2) 汇总按目录条目分组(联机共享池合计所有买家)
        var summary = am.PendingSummary().ToDictionary(kv => kv.Key, kv => kv.Value);
        Check("flow: 汇总分组正确", summary.Count == 2 && summary[e0] == 3 && summary[e11] == 1);

        // 3) 【回归】会话中购买 → 怪必须立刻离开共享池(修复"访客买怪不出现"的丢怪 bug:
        //    以前会话开着时买的怪永远卡在 Pending,TakePendingForSession 是 SpawnPendingIntoSession 的迁移核心)
        var taken = am.TakePendingForSession();
        Check("flow: 会话迁移清空共享池(访客买怪不出现回归)", taken.Count == 4 && am.Pending.Count == 0 && !am.HasPending);

        // 4) 客机语义:主机权威方法全部拒绝
        Game1.multiplayerMode = 1;
        am.QueuePurchase(e0, 2, 42);
        CheckEq("flow: 客机 SpawnPendingIntoSession 拒绝", am.SpawnPendingIntoSession(), 0);
        Check("flow: 客机拒绝不动共享池", am.Pending.Count == 2);
        Check("flow: 客机 HostOpenArena 拒绝", !am.HostOpenArena());
        CheckEq("flow: 客机 BeginSession 不建场", am.Pending.Count, 2);
        Game1.multiplayerMode = 0;

        // 5) 主机守卫:未开会话不刷、空池不开场(防打空场)
        am.ClearSession();
        CheckEq("flow: 未开会话不刷", am.SpawnPendingIntoSession(), 0);
        Check("flow: 空池不开场", !am.HostOpenArena());
        Check("flow: ClearSession 清空池", !am.HasPending && !am.SessionActive);

        // 6) 主机守卫:已开会话 → 直接放行(不重刷,防怪物翻倍)
        SetSessionActive(am, true);
        Check("flow: 已开会话直接放行", am.HostOpenArena());
        Check("flow: 会话标记生效", am.SessionActive);

        // 7) BeginSessionRemote 是访客加入路径:主机调用必须被拦,不改任何状态
        am.ClearSession();
        am.BeginSessionRemote();
        Check("flow: 主机 BeginSessionRemote 被拦", !am.SessionActive && !am.HasPending);

        // 8) 存活计数 + 标签化退款(真实 GameLocation/Monster 桩;构造目录怪需贴图管线,
        //    无头用 new Monster() + TagPurchase 打标)
        SetSessionActive(am, true);
        var stubLoc = new GameLocation();
        stubLoc.name.Value = ArenaManager.ArenaLocationName;
        var alive1 = new Monster(); alive1.Health = 50;
        ArenaManager.TagPurchase(alive1, new ArenaManager.PendingPurchase(e0, 42));   // 400g,买家42
        stubLoc.characters.Add(alive1);
        var dead1 = new Monster(); dead1.Health = 0;
        ArenaManager.TagPurchase(dead1, new ArenaManager.PendingPurchase(e11, 7));    // 2250g,买家7(死)
        stubLoc.characters.Add(dead1);
        Game1._locationLookup[ArenaManager.ArenaLocationName] = stubLoc;
        CheckEq("flow: 存活计数只看 Health>0", am.RemainingMonsters(), 1);

        // 退款按存活怪的【买家标记】精确归属:死怪不退、未标记怪不退(宁可少退不误退)
        var refunds = am.ComputeRefunds();
        Check("flow: 退款只归买家42", refunds.Count == 1 && refunds.ContainsKey(42) && refunds[42] == 240,
            $"refunds=[{string.Join(",", refunds.Select(kv => kv.Key + ":" + kv.Value))}]");
        var untagged = new Monster(); untagged.Health = 30; stubLoc.characters.Add(untagged);
        Check("flow: 未标记怪不退款", am.ComputeRefunds().Count == 1);
        var alive2 = new Monster(); alive2.Health = 60;
        ArenaManager.TagPurchase(alive2, new ArenaManager.PendingPurchase(e11, 7));   // 2250g,买家7
        stubLoc.characters.Add(alive2);
        refunds = am.ComputeRefunds();
        Check("flow: 两买家份额各自归位", refunds.Count == 2 && refunds[42] == 240 && refunds[7] == 1350,
            $"refunds=[{string.Join(",", refunds.Select(kv => kv.Key + ":" + kv.Value))}]");

        // 退款公式用整数 3/5 —— 0.6 不是二进制精确数,(int)(price*0.6) 浮点截断会差 1 元
        CheckEq("refund: 400×3/5", ArenaManager.RefundForPrice(400), 240);
        CheckEq("refund: 3550×3/5", ArenaManager.RefundForPrice(3550), 2130);
        CheckEq("refund: 950×3/5", ArenaManager.RefundForPrice(950), 570);

        // 9) 退出确认框显示的本机份额(无头 Game1.player=null → 本机买家=0)
        var mine = new Monster(); mine.Health = 40;
        ArenaManager.TagPurchase(mine, new ArenaManager.PendingPurchase(MonsterCatalog.All[16], 0)); // Shadow Brute 1150g
        stubLoc.characters.Add(mine);
        CheckEq("flow: 本机份额 = 买家0 的存活怪退款", am.LocalRefundShare(), 690);

        // 10) 退款支付出口:PayRefunds 逐买家走静态钩子(生产由 ModEntry 接"本地加钱/远程消息")
        var paid = new List<(long, int)>();
        Action<long, int>? savedPay = ArenaManager.PayRefund;
        ArenaManager.PayRefund = (id, amount) => paid.Add((id, amount));
        try
        {
            int total = am.PayRefunds(new Dictionary<long, int> { [42] = 240, [7] = 1350, [9] = 0 });
            CheckEq("flow: 支付总额", total, 1590);
            Check("flow: 逐买家走支付钩子(0 额跳过)", paid.Count == 2 && paid.Contains((42, 240)) && paid.Contains((7, 1350)));
        }
        finally { ArenaManager.PayRefund = savedPay; }

        // 11) 【修复】主机离场 EndSession:先算账→逐买家付款→清场→广播;全部状态可无头断言
        var sse = 0; Action? savedSse = ArenaManager.SessionEndBroadcast;
        ArenaManager.SessionEndBroadcast = () => sse++;
        var payList = new List<(long, int)>(); Action<long, int>? savedPay2 = ArenaManager.PayRefund;
        ArenaManager.PayRefund = (id, amount) => payList.Add((id, amount));
        try
        {
            Game1.multiplayerMode = 0;
            SetSessionActive(am, true);
            int paidTotal = am.EndSession();
            CheckEq("flow: 主机离场支付总额", paidTotal, 690 + 240 + 1350);
            Check("flow: 主机离场逐买家付款", payList.Contains((42, 240)) && payList.Contains((7, 1350)) && payList.Contains((0, 690)));
            Check("flow: 主机离场清场", stubLoc.characters.Count == 0, $"left={stubLoc.characters.Count}");
            CheckEq("flow: 主机离场广播一次", sse, 1);
            Check("flow: 主机离场会话标记清除", !am.SessionActive);
        }
        finally { ArenaManager.SessionEndBroadcast = savedSse; ArenaManager.PayRefund = savedPay2; }

        // 12) 【修复】客机离场 EndSession:不清怪(镜像 NetCollection 乱删会同步回主机污染共享世界)
        //     → 只发离场请求,由主机收回其怪并结算
        var leaveReq = 0; Action? savedLeave = ArenaManager.GuestLeaveRequested;
        ArenaManager.GuestLeaveRequested = () => leaveReq++;
        var sse2 = 0; Action? savedSse2 = ArenaManager.SessionEndBroadcast;
        ArenaManager.SessionEndBroadcast = () => sse2++;
        try
        {
            var mpLoc = new GameLocation();
            mpLoc.name.Value = ArenaManager.ArenaLocationName;
            var m1 = new Monster(); m1.Health = 10; mpLoc.characters.Add(m1);
            var m2 = new Monster(); m2.Health = 20; mpLoc.characters.Add(m2);
            Game1._locationLookup[ArenaManager.ArenaLocationName] = mpLoc;
            Game1.multiplayerMode = 1;
            SetSessionActive(am, true);
            int paidTotal = am.EndSession();
            CheckEq("flow: 客机离场支付 0(由主机结算)", paidTotal, 0);
            Check("flow: 客机离场不动怪物", mpLoc.characters.Count == 2, $"left={mpLoc.characters.Count}");
            CheckEq("flow: 客机离场发一次离场请求", leaveReq, 1);
            CheckEq("flow: 客机离场不广播", sse2, 0);
            Check("flow: 客机离场会话标记清除", !am.SessionActive);
        }
        finally { ArenaManager.GuestLeaveRequested = savedLeave; ArenaManager.SessionEndBroadcast = savedSse2; }
        Game1.multiplayerMode = 0;

        // 13) 【修复】主机结算离场客机 SettleBuyer:只收该买家怪、只退该买家,他人怪与会话原样
        var settledPaid = new List<(long, int)>(); Action<long, int>? savedPay3 = ArenaManager.PayRefund;
        ArenaManager.PayRefund = (id, amount) => settledPaid.Add((id, amount));
        try
        {
            var settleLoc = new GameLocation();
            settleLoc.name.Value = ArenaManager.ArenaLocationName;
            var s1 = new Monster(); s1.Health = 10;
            ArenaManager.TagPurchase(s1, new ArenaManager.PendingPurchase(e0, 42));   // 400g
            settleLoc.characters.Add(s1);
            var s2 = new Monster(); s2.Health = 20;
            ArenaManager.TagPurchase(s2, new ArenaManager.PendingPurchase(e11, 7));   // 2250g
            settleLoc.characters.Add(s2);
            Game1._locationLookup[ArenaManager.ArenaLocationName] = settleLoc;
            SetSessionActive(am, true);
            int settled = am.SettleBuyer(42);
            CheckEq("flow: 结算买家退款额", settled, 240);
            Check("flow: 结算收回该买家怪", settleLoc.characters.OfType<Monster>().Count(c => c.Health > 0) == 1);
            Check("flow: 他人怪保留", settleLoc.characters.Any(c => c.modData.TryGetValue(ArenaManager.BuyTagKey, out var v) && v == "7"));
            Check("flow: 结算走支付钩子", settledPaid.Count == 1 && settledPaid[0] == (42, 240));
            Check("flow: 会话保持激活", am.SessionActive);
        }
        finally { ArenaManager.PayRefund = savedPay3; }

        // 14) 【修复】每天清空购买池必须原价退钱(过去直接 Clear → 买了怪过夜钱被吞)
        var poolPaid = new List<(long, int)>(); Action<long, int>? savedPay4 = ArenaManager.PayRefund;
        ArenaManager.PayRefund = (id, amount) => poolPaid.Add((id, amount));
        try
        {
            Game1.multiplayerMode = 0;
            am.ClearSession();
            am.QueuePurchase(e0, 2, 42);
            am.QueuePurchase(e11, 1, 7);
            int refunded = am.RefundPendingPool();
            CheckEq("flow: 清池退全额(原价,非 0.6)", refunded, 800 + 2250);
            Check("flow: 清池逐买家原价退", poolPaid.Contains((42, 800)) && poolPaid.Contains((7, 2250)));
            Check("flow: 清池后池空", !am.HasPending);
            // 客机模式:池只清调试残留,不动钱
            Game1.multiplayerMode = 1;
            am.QueuePurchase(e0, 1, 5);
            CheckEq("flow: 客机清池不退钱", am.RefundPendingPool(), 0);
            Check("flow: 客机清池仍清空", !am.HasPending);
        }
        finally { ArenaManager.PayRefund = savedPay4; Game1.multiplayerMode = 0; }

        // 15) 【修复】意外离场 AbandonSession(昏倒/他 mod 传送):不清怪外全部状态收敛,且不退款
        var sse3 = 0; Action? savedSse3 = ArenaManager.SessionEndBroadcast;
        ArenaManager.SessionEndBroadcast = () => sse3++;
        try
        {
            var abLoc = new GameLocation();
            abLoc.name.Value = ArenaManager.ArenaLocationName;
            var a1 = new Monster(); a1.Health = 10; abLoc.characters.Add(a1);
            Game1._locationLookup[ArenaManager.ArenaLocationName] = abLoc;
            Game1.multiplayerMode = 0;
            SetSessionActive(am, true);
            am.AbandonSession();
            Check("flow: 意外离场主机清场", abLoc.characters.Count == 0);
            CheckEq("flow: 意外离场广播一次", sse3, 1);
            Check("flow: 意外离场标记清除", !am.SessionActive);

            // 客机侧:不动怪物(镜像),不广播
            abLoc.characters.Add(new Monster { Health = 10 });
            Game1.multiplayerMode = 1;
            SetSessionActive(am, true);
            am.AbandonSession();
            Check("flow: 客机意外离场不动怪", abLoc.characters.Count == 1);
            CheckEq("flow: 客机意外离场不广播", sse3, 1);
        }
        finally { ArenaManager.SessionEndBroadcast = savedSse3; Game1.multiplayerMode = 0; }

        // 16) 【修复】主机结束会话 → 客机 EndSessionAsGuest:退场清标记,不动怪、不再结算
        var egLoc = new GameLocation();
        egLoc.name.Value = ArenaManager.ArenaLocationName;
        var eg1 = new Monster(); eg1.Health = 10; egLoc.characters.Add(eg1);
        Game1._locationLookup[ArenaManager.ArenaLocationName] = egLoc;
        Game1.multiplayerMode = 1;
        SetSessionActive(am, true);
        Game1.currentLocation = null;   // 不在竞技场 → 不触发 warpFarmer(无头不能 warp)
        am.EndSessionAsGuest();
        Check("flow: 客机收尾标记清除", !am.SessionActive);
        Check("flow: 客机收尾不动怪", egLoc.characters.Count == 1);
        Game1.multiplayerMode = 0;

        // 17) RepinMonsters:撞飞的怪被拉回笔格(无头下 Tile 恒 {0,0} → 必走回拉分支)
        var stubLoc2 = new GameLocation();
        stubLoc2.name.Value = ArenaManager.ArenaLocationName;
        var far = new Monster(); far.Health = 80; far.Position = new Vector2(99999, 99999);
        far.xVelocity = 3; far.yVelocity = 4; stubLoc2.characters.Add(far);
        Game1._locationLookup[ArenaManager.ArenaLocationName] = stubLoc2;
        am.RepinMonsters();
        int penX = MonsterArena.ArenaMapAsset.PenX, penY = MonsterArena.ArenaMapAsset.PenY;
        Check("flow: 回拉归位笔格", far.Position.X == penX * 64 - 4 && far.Position.Y == penY * 64,
            $"pos={far.Position}");
        Check("flow: 回拉清零速度", far.xVelocity == 0 && far.yVelocity == 0);
        Check("flow: 回拉保持冻结参数", far.stunTime.Value == int.MaxValue && far.DamageToFarmer == 0);

        // 18) IsPlayerAtExit:不在竞技场 → false(不炸)
        Game1.currentLocation = null;
        Check("flow: 非竞技场不算出口", !am.IsPlayerAtExit());
    }
    finally
    {
        Game1.multiplayerMode = savedMode;
        Game1._locationLookup = savedLookup;
    }
}

// ============================================================
// 第十二组：ArenaCompat —— 掉落减半 + 公会开门重写(纯函数)
// ============================================================
{
    // 掉落减半:确定性(同种子同结果,且必须真删掉一部分)
    var m1 = new Monster();
    for (int i = 0; i < 20; i++) m1.objectsToDrop.Add("item" + i);
    ArenaCompat.HalveArenaDrops(m1, new Random(12345));
    var m2 = new Monster();
    for (int i = 0; i < 20; i++) m2.objectsToDrop.Add("item" + i);
    ArenaCompat.HalveArenaDrops(m2, new Random(12345));
    Check("compat: 掉落减半同种子同结果", m1.objectsToDrop.Count == m2.objectsToDrop.Count
        && m1.objectsToDrop.SequenceEqual(m2.objectsToDrop));
    Check("compat: 掉落减半确实删掉部分(0<剩余<20)", m1.objectsToDrop.Count > 0 && m1.objectsToDrop.Count < 20,
        $"remaining={m1.objectsToDrop.Count}");

    // 边界:空掉落不变、null 怪不崩、单条掉落只可能 0 或 1
    var m3 = new Monster();
    ArenaCompat.HalveArenaDrops(m3, new Random(1));
    CheckEq("compat: 空掉落不变", m3.objectsToDrop.Count, 0);
    ArenaCompat.HalveArenaDrops(null!, new Random(1));
    Check("compat: null 怪不崩", true);
    var m4 = new Monster(); m4.objectsToDrop.Add("766");
    ArenaCompat.HalveArenaDrops(m4, new Random(999));
    Check("compat: 单条掉落 0 或 1", m4.objectsToDrop.Count == 0 || m4.objectsToDrop.Count == 1);

    // 公会开门:1400 → 900,其余字符不动(保持 LockedDoorWarp 格式,CP 等按原版格式解析的 mod 兼容)
    CheckEq("compat: 公会门 1400→900", ArenaCompat.RewriteAdventureGuildDoorAction("LockedDoorWarp 6 19 AdventureGuild 1400 2600"),
        "LockedDoorWarp 6 19 AdventureGuild 900 2600");
    CheckEq("compat: 已改过的不动", ArenaCompat.RewriteAdventureGuildDoorAction("LockedDoorWarp 6 19 AdventureGuild 900 2600"),
        "LockedDoorWarp 6 19 AdventureGuild 900 2600");
    CheckEq("compat: 无尾参数也替换", ArenaCompat.RewriteAdventureGuildDoorAction("LockedDoorWarp 6 19 AdventureGuild 1400"),
        "LockedDoorWarp 6 19 AdventureGuild 900");
    CheckEq("compat: 其他 action 原样", ArenaCompat.RewriteAdventureGuildDoorAction("DoorBug 5 5 Town 0 0"),
        "DoorBug 5 5 Town 0 0");
    CheckEq("compat: null 原样", ArenaCompat.RewriteAdventureGuildDoorAction(null!), null!);
    CheckEq("compat: 空串原样", ArenaCompat.RewriteAdventureGuildDoorAction(""), "");
    Check("compat: 重写保持 LockedDoorWarp 格式",
        ArenaCompat.RewriteAdventureGuildDoorAction("LockedDoorWarp 6 19 AdventureGuild 1400 2600").StartsWith("LockedDoorWarp"));
}

// ============================================================
// SVE 兼容组：公会门全图层扫描(SVE 会把 Mountain 重排,门不一定在 76,8)
// ============================================================
{
    // 造一张合成 Buildings 层:120x40 空层,任意位置戳 action
    var m = new Map();
    var ts = new xTile.Tiles.TileSheet("t", m, "Maps/townInterior", new Size(1, 1), new Size(16, 16));
    m.AddTileSheet(ts);
    var layer = new Layer("Buildings", m, new Size(120, 40), new Size(64, 64));
    m.AddLayer(layer);

    void Stamp(int x, int y, string action)
        => layer.Tiles[x, y] = new xTile.Tiles.StaticTile(layer, ts, xTile.Tiles.BlendMode.Alpha, 0)
        { Properties = { ["Action"] = new xTile.ObjectModel.PropertyValue(action) } };

    // 原版位置 (76,8) 命中
    Stamp(76, 8, "LockedDoorWarp 6 19 AdventureGuild 1400 2600");
    var found = ArenaCompat.FindGuildDoorTiles(m);
    Check("sve: 原版位置 (76,8) 命中", found.Count == 1 && found[0] == (76, 8),
        "found=[" + string.Join(";", found.Select(f => $"({f.X},{f.Y})")) + "]");

    // 门被 SVE 搬到别处 → 按 action 找到,不依赖坐标
    var m2 = new Map();
    var ts2 = new xTile.Tiles.TileSheet("t", m2, "Maps/townInterior", new Size(1, 1), new Size(16, 16));
    m2.AddTileSheet(ts2);
    var l2 = new Layer("Buildings", m2, new Size(120, 40), new Size(64, 64));
    m2.AddLayer(l2);
    l2.Tiles[80, 5] = new xTile.Tiles.StaticTile(l2, ts2, xTile.Tiles.BlendMode.Alpha, 0)
    { Properties = { ["Action"] = new xTile.ObjectModel.PropertyValue("LockedDoorWarp 6 19 AdventureGuild 1400 2600") } };
    var found2 = ArenaCompat.FindGuildDoorTiles(m2);
    Check("sve: 门搬走也能命中", found2.Count == 1 && found2[0] == (80, 5),
        $"found=[{string.Join(";", found2.Select(f => $"({f.X},{f.Y})"))}]");

    // 多扇门 → 全部命中
    Stamp(10, 10, "LockedDoorWarp 6 19 AdventureGuild 1400 2600");
    Stamp(20, 20, "LockedDoorWarp 6 19 AdventureGuild 1400 2600");
    var found3 = ArenaCompat.FindGuildDoorTiles(m);
    Check("sve: 多扇门全命中", found3.Count == 3,
        "count=" + found3.Count + " [" + string.Join("),(", found3.Select(f => $"{f.X},{f.Y}")) + "]");

    // 无关 action / 其他 LockedDoorWarp(非公会) 不命中
    var m3 = new Map();
    var ts3 = new xTile.Tiles.TileSheet("t", m3, "Maps/townInterior", new Size(1, 1), new Size(16, 16));
    m3.AddTileSheet(ts3);
    var l3 = new Layer("Buildings", m3, new Size(50, 30), new Size(64, 64));
    m3.AddLayer(l3);
    l3.Tiles[5, 5] = new xTile.Tiles.StaticTile(l3, ts3, xTile.Tiles.BlendMode.Alpha, 0)
    { Properties = { ["Action"] = new xTile.ObjectModel.PropertyValue("DoorBug 5 5 Town 0 0") } };
    l3.Tiles[6, 5] = new xTile.Tiles.StaticTile(l3, ts3, xTile.Tiles.BlendMode.Alpha, 0)
    { Properties = { ["Action"] = new xTile.ObjectModel.PropertyValue("LockedDoorWarp 5 5 Town 0 0") } };
    Check("sve: 无关 action 不命中", ArenaCompat.FindGuildDoorTiles(m3).Count == 0);

    // 无门/空地图 → 空表,不崩
    Check("sve: 空层无门", ArenaCompat.FindGuildDoorTiles(new Map()).Count == 0);
    Check("sve: null 地图不崩", ArenaCompat.FindGuildDoorTiles(null!).Count == 0);

    // RewriteGuildDoorTiles: 实际改掉 action 并计数,幂等
    var m4 = new Map();
    var ts4 = new xTile.Tiles.TileSheet("t", m4, "Maps/townInterior", new Size(1, 1), new Size(16, 16));
    m4.AddTileSheet(ts4);
    var l4 = new Layer("Buildings", m4, new Size(120, 40), new Size(64, 64));
    m4.AddLayer(l4);
    l4.Tiles[76, 8] = new xTile.Tiles.StaticTile(l4, ts4, xTile.Tiles.BlendMode.Alpha, 0)
    { Properties = { ["Action"] = new xTile.ObjectModel.PropertyValue("LockedDoorWarp 6 19 AdventureGuild 1400 2600") } };
    l4.Tiles[99, 3] = new xTile.Tiles.StaticTile(l4, ts4, xTile.Tiles.BlendMode.Alpha, 0)
    { Properties = { ["Action"] = new xTile.ObjectModel.PropertyValue("LockedDoorWarp 6 19 AdventureGuild 1400") } };
    l4.Tiles[1, 1] = new xTile.Tiles.StaticTile(l4, ts4, xTile.Tiles.BlendMode.Alpha, 0)
    { Properties = { ["Action"] = new xTile.ObjectModel.PropertyValue("DoorBug 1 1 Town 0 0") } };
    CheckEq("sve: 重写 2 扇门", ArenaCompat.RewriteGuildDoorTiles(m4), 2);
    Check("sve: 门 action 已改 900", l4.Tiles[76, 8].Properties["Action"].ToString().Contains("AdventureGuild 900 2600"),
        l4.Tiles[76, 8].Properties["Action"].ToString());
    Check("sve: 无尾参数门也已改", l4.Tiles[99, 3].Properties["Action"].ToString() == "LockedDoorWarp 6 19 AdventureGuild 900",
        l4.Tiles[99, 3].Properties["Action"].ToString());
    Check("sve: 无关门不动", l4.Tiles[1, 1].Properties["Action"].ToString() == "DoorBug 1 1 Town 0 0");
    CheckEq("sve: 幂等(再跑 0 扇)", ArenaCompat.RewriteGuildDoorTiles(m4), 0);
}

// ============================================================
// SVE 兼容组：Data/Monsters 动态收录(SVE 数据驱动怪物)
// ============================================================
{
    // 构造一条 15 字段的 SVE 风格怪物行(格式对齐 Monster.parseMonsterInfo)
    string SVE_ROW = "400/28/0/0/false/0/766 .1/0/0/0/0/0/false/22/腐坏木乃伊";

    // 只有原版怪名的数据 → 不收录(目录 46 种全在)
    var vanillaOnly = new Dictionary<string, string> { ["Green Slime"] = "24/5/0/0/false/0/766 .1/0/1/2/2/0.9/false/3/史莱姆" };
    Check("sve: 原版怪名不收录", SveMonsterCatalog.BuildEntries(vanillaOnly).Count == 0);

    // SVE 新增怪 → 条目正确构建
    var sveData = new Dictionary<string, string>
    {
        ["Green Slime"] = "24/5/0/0/false/0/766 .1/0/1/2/2/0.9/false/3/史莱姆",   // 原版,跳过
        ["Corrupt Mummy"] = SVE_ROW,                                            // SVE 新增
        ["Void Spirit"] = "300/20/0/0/false/0/768 .05/0/0/0/0/0/false/15/虚空之灵",
    };
    var sveEntries = SveMonsterCatalog.BuildEntries(sveData);
    CheckEq("sve: 收录 2 种", sveEntries.Count, 2);
    var corrupt = sveEntries.FirstOrDefault(e => e.Name == "Corrupt Mummy");
    Check("sve: Corrupt Mummy 存在", corrupt != null);
    if (corrupt != null)
    {
        CheckEq("sve: HP 解析", corrupt.Hp, 400);
        CheckEq("sve: 伤害解析", corrupt.Dmg, 28);
        CheckEq("sve: 经验解析", corrupt.Exp, 22);
        CheckEq("sve: 价格公式", corrupt.Price, 400 * 2 + 28 * 40 + 22 * 80);
        Check("sve: 区域分组", corrupt.Region == "星露谷扩展");
        Check("sve: 工厂可构造", corrupt.Factory != null);
    }

    // 价格夹取:超大 HP 不越界
    var bigData = new Dictionary<string, string> { ["Giant Beast"] = "99999/999/999/0/false/0//0/0/0/0/0/false/999/巨兽" };
    var bigEntry = SveMonsterCatalog.BuildEntries(bigData).FirstOrDefault();
    Check("sve: 价格夹取 ≤9999", bigEntry != null && bigEntry.Price == 9999, $"price={bigEntry?.Price}");

    // 坏行跳过:字段不足 / 非数字 / 血量为 0
    var badData = new Dictionary<string, string>
    {
        ["Broken Short"] = "100/10",                                       // 字段不足
        ["Broken Text"] = "abc/10/0/0/false/0//0/0/0/0/0/false/5/坏数据",  // HP 非数字
        ["Broken Zero"] = "0/10/0/0/false/0//0/0/0/0/0/false/5/零血",      // HP=0
        ["Broken Exp"] = "100/10/0/0/false/0//0/0/0/0/0/false/x/坏经验",   // 经验非数字
    };
    Check("sve: 坏行全跳过", SveMonsterCatalog.BuildEntries(badData).Count == 0);

    // SVE 换皮变体:原版数据行 + SVE 贴图(不执行工厂,仅校验条目元数据)
    var variantData = new Dictionary<string, string>
    {
        ["Mummy"] = "260/30/0/0/false/0/768 .1/0/0/0/0/0/false/20/木乃伊",
        ["Ghost"] = "96/10/0/0/false/0/769 .1/0/0/0/0/0/false/15/幽灵",
        ["Serpent"] = "150/23/0/0/false/0/770 .1/0/0/0/0/0/false/20/巨蛇",
    };
    var variants = SveMonsterCatalog.BuildVariantEntries(variantData);
    CheckEq("sve: 换皮变体 3 种", variants.Count, 3);
    Check("sve: 变体名称正确", variants.Select(v => v.Name).SequenceEqual(new[] { "Corrupt Mummy", "Corrupt Spirit", "Corrupt Serpent" }),
        string.Join(",", variants.Select(v => v.Name)));
    Check("sve: 变体数值取原版行", variants[0].Hp == 260 && variants[0].Dmg == 30 && variants[0].Exp == 20);
    Check("sve: 变体区域分组", variants.All(v => v.Region == "星露谷扩展"));
    Check("sve: 变体价格在范围", variants.All(v => v.Price >= 400 && v.Price < 10000));
    Check("sve: 变体工厂非 null", variants.All(v => v.Factory != null));
    // 基础行缺失 → 对应变体跳过
    var partialData = new Dictionary<string, string> { ["Mummy"] = "260/30/0/0/false/0/768 .1/0/0/0/0/0/false/20/木乃伊" };
    CheckEq("sve: 缺基础行跳过对应变体", SveMonsterCatalog.BuildVariantEntries(partialData).Count, 1);
    Check("sve: 剩的是 Corrupt Mummy", SveMonsterCatalog.BuildVariantEntries(partialData)[0].Name == "Corrupt Mummy");

    // 非战斗环境实体行跳过(1.6.15:Fireball/Crow/Frog/Cat 不适合竞技场)
    var ambientData = new Dictionary<string, string>
    {
        ["Fireball"] = "1/18/0/0/true/0/72 .0000001/0/0/-1/3/.00/false/0/Fireball",
        ["Crow"] = "1/0/0/1/false/0/-4 .9/3/0/5/2/.0/false/1/Crow",
        ["Frog"] = "1/0/0/1/false/0/-4 .9/3/0/5/2/.0/false/1/Frog",
        ["Cat"] = "300/0/0/0/false/0/-6 .001/3/0/6/2/.0/false/0/Cat",
        ["Truffle Crab"] = "30/5/0/0/false/0/430 .999/1/0/1/2/.0/true/4/Rock Crab",
    };
    var ambientEntries = SveMonsterCatalog.BuildEntries(ambientData);
    Check("sve: 环境实体行全跳过", ambientEntries.Count == 1, "count=" + ambientEntries.Count);
    Check("sve: Truffle Crab 保留", ambientEntries.Count == 1 && ambientEntries[0].Name == "Truffle Crab");

    // AppendToCatalog:幂等追加(先清旧区域再添加,返回标题重进不累积)
    int baseCount = MonsterCatalog.All.Count;
    int added1 = SveMonsterCatalog.AppendToCatalog(sveEntries);
    CheckEq("sve: 追加成功", added1, 2);
    CheckEq("sve: 目录数量 46+2", MonsterCatalog.All.Count, baseCount + 2);
    int added2 = SveMonsterCatalog.AppendToCatalog(sveEntries);
    CheckEq("sve: 重复追加幂等", added2, 2);
    CheckEq("sve: 目录数量不变", MonsterCatalog.All.Count, baseCount + 2);
    // 清理:测试收尾把 SVE 条目从静态目录移除,不影响其他组断言
    MonsterCatalog.All.RemoveAll(e => e.Region == SveMonsterCatalog.RegionName);
    CheckEq("sve: 清理后恢复", MonsterCatalog.All.Count, baseCount);
}

// ============================================================
// 商店悬停掉落展示:MonsterDrops 纯函数(解析/负 ID 映射/概率格式化)
// ============================================================
{
    // 解析:"itemId 概率" 空格对;概率 ∈ [0,1]
    var drops = MonsterDrops.Parse("766 0.015 92 0.05 380 0.99");
    Check("drops: 解析 3 对", drops.Count == 3 && drops[0].ItemId == "766" && drops[0].Probability == 0.015
        && drops[2].ItemId == "380" && drops[2].Probability == 0.99);

    // 空/空白/畸形
    CheckEq("drops: 空字段 0 对", MonsterDrops.Parse("").Count, 0);
    CheckEq("drops: null 0 对", MonsterDrops.Parse(null!).Count, 0);
    CheckEq("drops: 奇数 token 忽略尾项", MonsterDrops.Parse("766 0.5 92").Count, 1);
    CheckEq("drops: 越界概率忽略", MonsterDrops.Parse("766 1.5 92 0.1").Count, 1);
    CheckEq("drops: 非数字概率忽略", MonsterDrops.Parse("766 abc").Count, 0);

    // 负 ID → 资源映射(Debris.InitializeResource 同款)
    CheckEq("drops: -2 铁矿", MonsterDrops.MapNegativeResource(2), "(O)380");
    CheckEq("drops: -4 煤", MonsterDrops.MapNegativeResource(4), "(O)382");
    CheckEq("drops: -12 木材", MonsterDrops.MapNegativeResource(12), "(O)388");
    CheckEq("drops: 未知负 ID 兜底", MonsterDrops.MapNegativeResource(99), "(O)99");

    // 概率格式化
    CheckEq("drops: 0.05→5%", MonsterDrops.FormatProbability(0.05), "5%");
    CheckEq("drops: 0.015→1.5%", MonsterDrops.FormatProbability(0.015), "1.5%");
    CheckEq("drops: 1.0→100%", MonsterDrops.FormatProbability(1.0), "100%");
    CheckEq("drops: 0.005→0.5%", MonsterDrops.FormatProbability(0.005), "0.5%");
}

Console.WriteLine($"\n总计: PASS={pass} FAIL={fails}");
return fails == 0 ? 0 : 1;

// ---------- 测试辅助 ----------

/// <summary>从测试程序集目录向上找游戏 Content 目录(找到含 Data/Monsters.xnb 的 Content 文件夹)。</summary>
string? FindGameContentDir()
{
    var dir = new DirectoryInfo(AppContext.BaseDirectory);
    for (int i = 0; i < 10 && dir != null; i++, dir = dir.Parent)
    {
        if (File.Exists(Path.Combine(dir.FullName, "Content", "Data", "Monsters.xnb")))
            return Path.Combine(dir.FullName, "Content");
    }
    return null;
}

/// <summary>解析 Data/Monsters 掉落字段(空格分隔的 itemId prob 对,1.6 概率为 [0,1] 小数)。
/// 返回 (是否合法, 掉落对数, 最小概率, 最大概率)。</summary>
(bool ok, int pairs, double min, double max) ParseDropsField(string field)
{
    var toks = field.Split(' ', StringSplitOptions.RemoveEmptyEntries);
    if (toks.Length % 2 != 0)
        return (false, 0, 0, 0);
    double min = 2, max = -1;
    for (int i = 1; i < toks.Length; i += 2)
    {
        if (!double.TryParse(toks[i], NumberStyles.Float, CultureInfo.InvariantCulture, out double p) || p < 0 || p > 1)
            return (false, 0, 0, 0);
        min = Math.Min(min, p);
        max = Math.Max(max, p);
    }
    return (true, toks.Length / 2, min, max);
}

double ParseDropsSum(string field)
{
    var toks = field.Split(' ', StringSplitOptions.RemoveEmptyEntries);
    double sum = 0;
    for (int i = 1; i < toks.Length; i += 2)
    {
        if (double.TryParse(toks[i], NumberStyles.Float, CultureInfo.InvariantCulture, out double p))
            sum += p;
    }
    return sum;
}

/// <summary>反射设置 ArenaManager.SessionActive(私有 setter,仅测试用)。</summary>
void SetSessionActive(ArenaManager manager, bool value)
{
    typeof(ArenaManager).GetProperty("SessionActive")!.SetValue(manager, value);
}

/// <summary>MonoGame ContentManager 的服务桩(字典/地图加载不需要图形设备)。</summary>
class NullServiceProvider : IServiceProvider
{
    public object? GetService(Type serviceType) => null;
}

/// <summary>IMonitor 桩:只吞日志,不输出。</summary>
class MonitorStub : IMonitor
{
    public bool IsVerbose => false;
    public void Log(string message, LogLevel level = LogLevel.Trace) { }
    public void LogOnce(string message, LogLevel level = LogLevel.Trace) { }
    public void VerboseLog(string message) { }
    public void VerboseLog(ref StardewModdingAPI.Framework.Logging.VerboseLogStringHandler message) { }
}

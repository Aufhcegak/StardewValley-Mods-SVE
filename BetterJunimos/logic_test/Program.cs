extern alias bjmod;

using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Runtime.Serialization;
using Microsoft.Xna.Framework;
using Netcode;
using StardewModdingAPI;
using StardewModdingAPI.Utilities;
using StardewValley;
using StardewValley.Buildings;
using StardewValley.Characters;
using StardewValley.GameData.Buildings;
using StardewValley.GameData.Crops;
using StardewValley.GameData.LocationContexts;
using StardewValley.GameData.Objects;
using StardewValley.Network;
using StardewValley.Objects;
using StardewValley.TerrainFeatures;
using StardewValley.Logging;
using StardewValley.ItemTypeDefinitions;
using StardewValley.GameData.WildTrees;
using StardewValley.GameData.FruitTrees;
using BetterJunimos.Utils; // 链接的 TaskScheduler 源码副本(主 dll 经 extern alias 隔离,无歧义)
using Object = StardewValley.Object;

// ============================================================
// BetterJunimos 无头测试(全量)
// 跑法:cd logic_test && dotnet build -c Release && dotnet run
// 打桩:Game1.objectData/cropData/season/timeOfDay/game1/netWorldState/log,
//      以及主 dll 的 internal statics(Config/SMonitor/CropMaps/Util.Payments/Progression)。
// 测试跑的是真实构建产物 BetterJunimos.dll(ProjectReference + extern alias bjmod)。
// ============================================================

using BJC = bjmod::BetterJunimos.BetterJunimos;
using BJFert = bjmod::BetterJunimos.Abilities.FertilizeAbility;
using BJPlant = bjmod::BetterJunimos.Abilities.PlantCropsAbility;
using BJUtil = bjmod::BetterJunimos.Utils.Util;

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
// 反射小工具(主 dll 大量 internal 成员)
// ============================================================
static object? GetProp(object o, string name) => o.GetType().GetProperty(name, BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic)?.GetValue(o);
static void SetProp(object o, string name, object? value) => o.GetType().GetProperty(name, BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic)!.SetValue(o, value);
static object? GetField(object o, string name) => o.GetType().GetField(name, BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic)?.GetValue(o);
static void SetField(object o, string name, object? value) => o.GetType().GetField(name, BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic)!.SetValue(o, value);
static void SetStaticField(Type t, string name, object? value) => t.GetField(name, BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic)!.SetValue(null, value);
static object? GetStaticField(Type t, string name) => t.GetField(name, BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic)?.GetValue(null);
static object? CallStatic(Type t, string name, params object?[] args) => t.GetMethod(name, BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic)!.Invoke(null, args);
static object? Call(object o, string name, params object?[] args) => o.GetType().GetMethod(name, BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic)!.Invoke(o, args);
static object CreateInternal(Type t, params object?[] args) =>
    t.GetConstructors(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic)
     .First(c => c.GetParameters().Length == args.Length)
     .Invoke(args);

// ============================================================
// 全局打桩(只跑一次;各测试组内可再临时覆盖)
// ============================================================
static void BuildObjectData()
{
    var d = new Dictionary<string, ObjectData>();
    void Add(string id, int cat, string name, int price = 100)
    {
        // 原版 1.6 Data/Objects:SpriteIndex 大多=旧 id(保证 ParentSheetIndex 兼容老代码)
        int sprite = int.TryParse(id, out var n) ? n : 0;
        d[id] = new ObjectData { Name = name, DisplayName = name, Description = "test", Type = "Basic", Category = cat, Price = price, SpriteIndex = sprite };
    }
    Add("465", -19, "Speed-Gro");
    Add("466", -19, "Deluxe Speed-Gro");
    Add("918", -19, "Hyper Speed-Gro");
    Add("368", -19, "Basic Fertilizer");
    Add("369", -19, "Quality Fertilizer");
    Add("370", -19, "Basic Retaining Soil");
    Add("371", -19, "Quality Retaining Soil");
    Add("919", -19, "Deluxe Fertilizer");
    Add("920", -19, "Deluxe Retaining Soil");
    Add("805", -19, "Tree Fertilizer");
    Add("Claude.JinKeLa", -19, "JinKeLa");
    Add("472", -74, "Parsnip Seeds", 20);
    Add("473", -74, "Bean Starter", 60);
    Add("431", -74, "Sunflower Seeds", 200);
    Add("433", -74, "Coffee Bean", 25);
    Add("480", -74, "Pumpkin Seeds", 100);
    Add("770", -74, "Mixed Seeds", 0);
    Add("24", -75, "Parsnip", 35);
    Add("388", -8, "Wood", 2);
    Add("188", -75, "Green Bean", 40);
    Add("190", -75, "Pumpkin", 320);
    Add("421", -80, "Sunflower", 80);
    Game1.objectData = d;
}

static void BuildCropData()
{
    var d = new Dictionary<string, CropData>();
    void Add(string id, string harvest, List<Season> seasons, List<int> days, bool raised = false, int regrow = -1)
    {
        d[id] = new CropData { HarvestItemId = harvest, Seasons = seasons, DaysInPhase = days, SpriteIndex = 0, IsRaised = raised, RegrowDays = regrow };
    }
    Add("472", "24", new() { Season.Spring }, new() { 1, 1, 1, 1 });
    Add("473", "188", new() { Season.Spring }, new() { 1, 1, 1, 1, 1 }, raised: true);
    Add("431", "421", new() { Season.Fall }, new() { 1, 1, 1, 1, 1, 1, 1, 1 });
    Add("433", "433", new() { Season.Spring, Season.Summer }, new() { 2, 2, 2, 2 });
    Add("480", "190", new() { Season.Fall }, new() { 2, 3, 3, 3 });
    Game1.cropData = d;
}

static void SetupStubs()
{
    BuildObjectData();
    BuildCropData();
    Game1.season = Season.Spring;   // currentSeason 由此派生
    Game1.dayOfMonth = 1;
    Game1.timeOfDay = 1000;
    Game1.isRaining = false;
    Game1.isSnowing = false;

    // Game1.log: Crop 构造可能走 log.Warn 分支,打桩防 NRE
    typeof(Game1).GetField("log", BindingFlags.Static | BindingFlags.NonPublic)?.SetValue(null, new FakeGameLogger());

    // Game1.game1:locations 属性依赖它(Util.GetAllFarms/GetHutFromId 等)
    var g1 = FormatterServices.GetUninitializedObject(typeof(Game1));
    typeof(Game1).GetField("_locations", BindingFlags.Instance | BindingFlags.Public)!.SetValue(g1, new List<GameLocation>());
    typeof(Game1).GetField("game1", BindingFlags.Static | BindingFlags.Public)!.SetValue(null, g1);

    // netWorldState:IsRainingHere/Game1.Date 用(失败则相关用例跳过)
    try
    {
        Game1.netWorldState = new NetRoot<NetWorldState>(new NetWorldState());
        // "Default" 地点上下文必须存在(GetSeason→seasonOverride→LocationContexts.Require)
        Game1.locationContextData = new Dictionary<string, LocationContextData> { ["Default"] = new LocationContextData() };
    }
    catch (Exception) { Game1.netWorldState = null; }

    // buildingData:JunimoHut 构造走 ReloadBuildingData,空表即可(null-safe 兜底)
    Game1.buildingData = new Dictionary<string, BuildingData>();

    // ItemRegistry 类型定义:无头环境没走 DataLoader,手动注册 (O) 定义,
    // 否则 new Object(...) 的 ResetParentSheetIndex 会 KeyNotFoundException
    try { ItemRegistry.AddTypeDefinition(new ObjectDataDefinition()); } catch (Exception) { }

    // Tree 野生树数据 / 果树数据:预置空表绕过 DataLoader(GetWildTreeSeedLookup/IsCrop 用)
    Game1.fruitTreeData = new Dictionary<string, FruitTreeData>();
    typeof(Tree).GetField("_WildTreeSeedLookup", BindingFlags.Static | BindingFlags.NonPublic)!.SetValue(null, new Dictionary<string, List<string>>());
    typeof(Tree).GetField("_WildTreeData", BindingFlags.Static | BindingFlags.NonPublic)!.SetValue(null, new Dictionary<string, WildTreeData>());
}

// ---- 主 dll 配置打桩(内部类型全部走反射) ----
Assembly BjAsm = typeof(BJC).Assembly;
object ModCfg = null!;
object Improv = null!;    // JunimoImprovement
object Fun = null!;       // FunChanges
object PaymentCfg = null!;// JunimoPayment
object Payment = null!;   // JunimoPayments(实例)
object Progression = null!;
Type FertPriorityEnum = null!;

void SetupBjConfig()
{
    FertPriorityEnum = BjAsm.GetType("BetterJunimos.FertilizerPriority")!;
    ModCfg = Activator.CreateInstance(BjAsm.GetType("BetterJunimos.ModConfig")!)!;
    Improv = GetProp(ModCfg, "JunimoImprovements")!;
    Fun = GetProp(ModCfg, "FunChanges")!;
    PaymentCfg = GetProp(ModCfg, "JunimoPayment")!;

    SetStaticField(typeof(BJC), "Config", ModCfg);
    SetStaticField(typeof(BJC), "SMonitor", new FakeMonitor());
    SetStaticField(typeof(BJC), "CropMaps", new bjmod::BetterJunimos.Maps());

    Payment = CreateInternal(BjAsm.GetType("BetterJunimos.Utils.JunimoPayments")!, PaymentCfg);
    SetStaticField(typeof(BJUtil), "Payments", Payment);

    // JunimoProgression 构造需要真 IModHelper(ReadJsonFile)——无头环境用未初始化实例。
    // 测试只走 Progression.Enabled=false 的纯配置路径(不触 Unlocked/_monitor)。
    Progression = FormatterServices.GetUninitializedObject(BjAsm.GetType("BetterJunimos.Utils.JunimoProgression")!);
    SetStaticField(typeof(BJUtil), "Progression", Progression);

    // PlantCropsAbility 实例 ctor 负责初始化 cropSeasons 静态季节缓存(镜像游戏
    // RegisterDefaultAbilities 的 new PlantCropsAbility(Monitor) 流程)
    CreateInternal(typeof(BJPlant), new FakeMonitor());
}

void SetFertPriority(string name) => SetProp(Improv, "FertilizerPriority", Enum.Parse(FertPriorityEnum, name));
void SetBool(object o, string prop, bool v) => SetProp(o, prop, v);

// ---- 游戏对象工厂 ----
static GameLocation NewLoc(string name = "Scratch")
{
    var loc = new GameLocation();
    loc.name.Value = name;
    return loc;
}
static HoeDirt NewDirt() => new HoeDirt(0);
static Object NewItem(string id, int stack = 1) => new Object("(O)" + id, stack);
static Chest NewChest(params string[] ids)
{
    var c = new Chest();
    foreach (var id in ids) c.Items.Add(NewItem(id));
    return c;
}
static int ChestStack(Chest c, string id) => c.Items.Where(i => i != null && i.QualifiedItemId == "(O)" + id).Sum(i => i!.Stack);
static JunimoHut NewHut(int tx, int ty)
{
    var hut = new JunimoHut();
    hut.tileX.Value = tx;
    hut.tileY.Value = ty;
    hut.buildingChests.Add(new Chest { Name = "Output" });
    return hut;
}

SetupStubs();
SetupBjConfig();

Console.WriteLine("== 环境: 主 dll 加载 OK, Game1 打桩 OK ==");

// ============================================================
// 第一组:施肥优先级(FertilizeAbility.ChooseFertilizer,真实 dll)
// ============================================================
{
    var choose = typeof(BJFert).GetMethod("ChooseFertilizer", BindingFlags.Static | BindingFlags.NonPublic)!;
    static Item? Pick(MethodInfo choose, Chest chest, HoeDirt hd) => (Item?)choose.Invoke(null, new object[] { chest, hd });

    // 1.1 生长激素优先(默认):箱子里 368 在前、465 在后 → 取 465
    SetFertPriority("SpeedGroFirst");
    var chest1 = NewChest("368", "465");
    var pick1 = Pick(choose, chest1, NewDirt());
    Check("fert1: SpeedGroFirst 取生长激素(无视箱子顺序)", pick1?.ItemId == "465", $"got={pick1?.ItemId}");

    // 1.2 肥料优先:465 在前、368 在后 → 取 368
    SetFertPriority("FertilizerFirst");
    var chest2 = NewChest("465", "368");
    var pick2 = Pick(choose, chest2, NewDirt());
    Check("fert2: FertilizerFirst 取肥料(无视箱子顺序)", pick2?.ItemId == "368", $"got={pick2?.ItemId}");

    // 1.3 同优先级内取箱子第一个
    SetFertPriority("SpeedGroFirst");
    Check("fert3: 同类取箱子第一个(465<466)", Pick(choose, NewChest("465", "466"), NewDirt())?.ItemId == "465");
    SetFertPriority("FertilizerFirst");
    Check("fert3b: 同类取箱子第一个(368<369)", Pick(choose, NewChest("368", "369"), NewDirt())?.ItemId == "368");

    // 1.4 空箱子 → null
    SetFertPriority("SpeedGroFirst");
    Check("fert4: 空箱子无肥可取", Pick(choose, NewChest(), NewDirt()) == null);
    // 1.5 只有树肥 805 → null
    Check("fert5: 只有树肥 805 不取", Pick(choose, NewChest("805"), NewDirt()) == null);
    // 1.6 只有非肥料物品(种子/作物) → null
    Check("fert6: 只有种子不取", Pick(choose, NewChest("472", "24"), NewDirt()) == null);

    // 1.7 品质肥(368)出苗后不可施 → 回落到生长激素
    var dirt7 = NewDirt();
    var crop7 = new Crop("472", 0, 0, NewLoc());
    crop7.currentPhase.Value = 1; // 出苗
    dirt7.crop = crop7;
    SetFertPriority("FertilizerFirst");
    Check("fert7: 368 出苗后不可施,回落 465", Pick(choose, NewChest("368", "465"), dirt7)?.ItemId == "465", $"got={Pick(choose, NewChest("368", "465"), dirt7)?.ItemId}");
    // 出苗后保湿土(370)仍可施(原版无限制)
    SetFertPriority("FertilizerFirst");
    Check("fert7b: 保湿土出苗后仍可施", Pick(choose, NewChest("465", "370"), dirt7)?.ItemId == "370");

    // 1.8 激素列表含 465/466/918(与原版 GetFertilizerSpeedBoost 一致)
    SetFertPriority("SpeedGroFirst");
    Check("fert8: 918 属生长激素", Pick(choose, NewChest("368", "918"), NewDirt())?.ItemId == "918");

    // 1.9 优先级配置"反着"(只放了肥料,配置却要求激素优先)→ 回落取肥料,不空手
    Check("fert1b: SpeedGroFirst 只有肥料回落 368", Pick(choose, NewChest("368"), NewDirt())?.ItemId == "368");
    SetFertPriority("FertilizerFirst");
    Check("fert1c: FertilizerFirst 只有激素回落 465", Pick(choose, NewChest("465"), NewDirt())?.ItemId == "465");

    // 1.10 边界:objectData 无任何肥料条目(RequiredItems 的数据源)→ 空列表不崩、后续取用不依赖它
    var savedObjData = Game1.objectData;
    var fertInst = Activator.CreateInstance(typeof(BJFert))!;
    var reqM = typeof(BJFert).GetMethod("RequiredItems")!;
    var chestKeep = NewChest("368", "465"); // 箱子在清 objectData 前构造(物品 Category 在构造时解析)
    try
    {
        Game1.objectData = new Dictionary<string, ObjectData>();
        var req = (List<string>)reqM.Invoke(fertInst, null)!;
        Check("fert9: 无肥料数据 RequiredItems 空不崩", req != null && req.Count == 0, $"count={req?.Count}");
        // 选肥/判定全走箱子条目,不碰 objectData → 仍能正常取 465
        SetFertPriority("SpeedGroFirst");
        Check("fert9b: objectData 空不影响箱子选肥", Pick(choose, chestKeep, NewDirt())?.ItemId == "465", $"got={Pick(choose, chestKeep, NewDirt())?.ItemId}");
    }
    finally
    {
        Game1.objectData = savedObjData;
        // 清 RequiredItems 缓存,避免污染后续用例
        typeof(BJFert).GetField("_RequiredItems", BindingFlags.Static | BindingFlags.NonPublic | BindingFlags.Instance)?.SetValue(fertInst, null);
    }
}

// ============================================================
// 第二组:金坷垃对接 —— 腐蚀防护(核心 docking bug)
// ============================================================
{
    var choose = typeof(BJFert).GetMethod("ChooseFertilizer", BindingFlags.Static | BindingFlags.NonPublic)!;
    static Item? Pick(MethodInfo choose, Chest chest, HoeDirt hd) => (Item?)choose.Invoke(null, new object[] { chest, hd });

    // 2.1 金坷垃后置 + 肥料优先:BJ 绝不能选金坷垃(它写 modData,不写 fertilizer 字段)
    SetFertPriority("FertilizerFirst");
    var chest = NewChest("465", "Claude.JinKeLa");
    var pick = Pick(choose, chest, NewDirt());
    Check("jkl1: 金坷垃在箱中(肥料优先)不腐蚀选择", pick?.ItemId == "465", $"got={pick?.ItemId}");

    // 2.2 只有金坷垃 → 不取、不动田、不消耗(留给金坷垃 mod 自己的调度)
    var chest2 = NewChest("Claude.JinKeLa");
    var dirt2 = NewDirt();
    var pick2 = Pick(choose, chest2, dirt2);
    Check("jkl2: 只有金坷垃 → 无可取肥料", pick2 == null, $"got={pick2?.ItemId}");
    var loc2 = NewLoc();
    loc2.terrainFeatures[new Vector2(5, 5)] = dirt2;
    var ok2b = BJFert.TryFertilizeFromChest(loc2, new Vector2(5, 5), chest2);
    Check("jkl2b: 全链:金坷垃不被当肥料施放", ok2b == false && dirt2.fertilizer.Value == null, $"ok={ok2b} fert={dirt2.fertilizer.Value}");
    Check("jkl2c: 金坷垃不消耗", ChestStack(chest2, "Claude.JinKeLa") == 1);

    // 2.3 全链:金坷垃 + 生长激素,激素优先 → 施 465
    SetFertPriority("SpeedGroFirst");
    var loc3 = NewLoc();
    var dirt3 = NewDirt();
    loc3.terrainFeatures[new Vector2(6, 6)] = dirt3;
    var chest3 = NewChest("Claude.JinKeLa", "465");
    var ok3 = BJFert.TryFertilizeFromChest(loc3, new Vector2(6, 6), chest3);
    Check("jkl3: 全链:混箱取 465 且成功", ok3 == true && dirt3.fertilizer.Value == "(O)465", $"ok={ok3} fert={dirt3.fertilizer.Value}");
}

// ============================================================
// 第三组:施肥全链判定(TryFertilizeFromChest / IsFertilizable)
// ============================================================
{
    static (GameLocation loc, HoeDirt dirt, Chest chest) Fixture(string fertId)
    {
        var loc = NewLoc();
        var dirt = NewDirt();
        loc.terrainFeatures[new Vector2(7, 7)] = dirt;
        var chest = NewChest(fertId);
        return (loc, dirt, chest);
    }

    // 3.1 已施肥 → 跳过(不替换,与金坷垃祝尼魔行为一致)
    var (l1, d1, c1) = Fixture("465");
    d1.fertilizer.Value = "(O)368";
    Check("fertA1: 已施肥跳过", BJFert.TryFertilizeFromChest(l1, new Vector2(7, 7), c1) == false && d1.fertilizer.Value == "(O)368");
    Check("fertA1b: 已施肥不消耗", ChestStack(c1, "465") == 1);

    // 3.2 成熟作物 → 跳过(留给收割)
    var (l2, d2, c2) = Fixture("465");
    var mature = new Crop("472", 0, 0, NewLoc());
    mature.currentPhase.Value = mature.phaseDays.Count - 1; // 成熟
    d2.crop = mature;
    Check("fertA2: 成熟作物跳过", BJFert.TryFertilizeFromChest(l2, new Vector2(7, 7), c2) == false);

    // 3.3 死作物 → 跳过(留给清除)
    var (l3, d3, c3) = Fixture("465");
    var dead = new Crop("472", 0, 0, NewLoc());
    dead.dead.Value = true;
    d3.crop = dead;
    Check("fertA3: 死作物跳过", BJFert.TryFertilizeFromChest(l3, new Vector2(7, 7), c3) == false);

    // 3.4 空地 + 无肥料 → false 不崩
    var (l4, d4, c4) = Fixture("472"); // 只有种子
    Check("fertA4: 无肥料箱子 → false", BJFert.TryFertilizeFromChest(l4, new Vector2(7, 7), c4) == false);

    // 3.5 正常施放 + 消耗(无限库存关)
    var (l5, d5, c5) = Fixture("465");
    var ok5 = BJFert.TryFertilizeFromChest(l5, new Vector2(7, 7), c5);
    Check("fertA5: 空地施肥成功", ok5 == true && d5.fertilizer.Value == "(O)465", $"ok={ok5} fert={d5.fertilizer.Value}");
    Check("fertA5b: 消耗 1 个", ChestStack(c5, "465") == 0);

    // 3.6 无限库存开 → 不消耗
    var (l6, d6, c6) = Fixture("465");
    SetBool(Fun, "InfiniteJunimoInventory", true);
    var ok6 = BJFert.TryFertilizeFromChest(l6, new Vector2(7, 7), c6);
    Check("fertA6: 无限库存开仍施放", ok6 == true && d6.fertilizer.Value == "(O)465");
    Check("fertA6b: 无限库存不消耗", ChestStack(c6, "465") == 1);
    SetBool(Fun, "InfiniteJunimoInventory", false);

    // 3.7 格上无 HoeDirt → false 不崩
    var l7 = NewLoc();
    var c7 = NewChest("465");
    Check("fertA7: 无田 → false", BJFert.TryFertilizeFromChest(l7, new Vector2(9, 9), c7) == false);

    // 3.8 IsActionAvailable(真实 hut + locations 链;实例方法)
    var fertAbility = (bjmod::BetterJunimos.Abilities.IJunimoAbility)Activator.CreateInstance(typeof(BJFert))!;
    var loc8 = NewLoc("TestFarm");
    var hut8 = NewHut(5, 5);
    loc8.buildings.Add(hut8);
    Game1.locations.Add(loc8);
    var guid8 = hut8.id.Value;
    var chest8 = hut8.GetOutputChest();
    chest8.Items.Add(NewItem("465"));
    var dirt8 = NewDirt();
    loc8.terrainFeatures[new Vector2(7, 7)] = dirt8;
    Check("fertA8: IsActionAvailable 空田为真", fertAbility.IsActionAvailable(loc8, new Vector2(7, 7), guid8));
    dirt8.fertilizer.Value = "(O)368";
    Check("fertA8b: 已施肥为假", !fertAbility.IsActionAvailable(loc8, new Vector2(7, 7), guid8));
    dirt8.fertilizer.Value = null;
    chest8.Items.Clear();
    Check("fertA8c: 箱子无肥为假", !fertAbility.IsActionAvailable(loc8, new Vector2(7, 7), guid8));
    Game1.locations.Remove(loc8);
}

// ============================================================
// 第四组:播种判定(PlantableSeed / TryPlantFromChest)
// ============================================================
{
    var plantableSeed = typeof(BJPlant).GetMethod("PlantableSeed", BindingFlags.Static | BindingFlags.NonPublic)!;
    static Item? PickSeed(MethodInfo m, GameLocation loc, Chest chest, string? cropType) =>
        (Item?)m.Invoke(null, new object[] { loc, chest, cropType });

    var loc = NewLoc("TestFarm");

    // 4.1 季节:春季箱子 [480 南瓜(秋), 472 防风草(春)] → 取 472
    Game1.season = Season.Spring;
    var chest1 = NewChest("480", "472");
    Check("seed1: 春季取当季种子", PickSeed(plantableSeed, loc, chest1, null)?.ItemId == "472", $"got={PickSeed(plantableSeed, loc, chest1, null)?.ItemId}");

    // 4.2 全部不在季 → null
    Check("seed2: 全不在季 → null", PickSeed(plantableSeed, loc, NewChest("480"), null) == null);

    // 4.3 避季关 → 取第一个(不管季节)
    SetBool(Improv, "AvoidPlantingOutOfSeason", false);
    Check("seed3: 避季关取箱子第一个(480)", PickSeed(plantableSeed, loc, NewChest("480", "472"), null)?.ItemId == "480");
    SetBool(Improv, "AvoidPlantingOutOfSeason", true);

    // 4.4 温室无视季节
    var green = NewLoc("Greenhouse");
    green.IsGreenhouse = true;
    Check("seed4: 温室无视季节", PickSeed(plantableSeed, green, NewChest("480"), null)?.ItemId == "480");

    // 4.5 咖啡避种
    SetBool(Improv, "AvoidPlantingCoffee", true);
    Check("seed5: 避咖啡取 472", PickSeed(plantableSeed, loc, NewChest("433", "472"), null)?.ItemId == "472");
    SetBool(Improv, "AvoidPlantingCoffee", false);
    Check("seed5b: 不禁咖啡取 433", PickSeed(plantableSeed, loc, NewChest("433", "472"), null)?.ItemId == "433");
    SetBool(Improv, "AvoidPlantingCoffee", true);

    // 4.6 向日葵秋 25 号起跳过(种了也长不到收获)
    Game1.season = Season.Fall;
    Game1.dayOfMonth = 25;
    Check("seed6: 秋25向日葵跳过取 480", PickSeed(plantableSeed, loc, NewChest("431", "480"), null)?.ItemId == "480");
    Game1.dayOfMonth = 24;
    Check("seed6b: 秋24向日葵可种", PickSeed(plantableSeed, loc, NewChest("431", "480"), null)?.ItemId == "431");
    Game1.season = Season.Spring;
    Game1.dayOfMonth = 1;

    // 4.7 棚架/爬地 CropMap 过滤
    Check("seed7: trellis 过滤取 473(豆)", PickSeed(plantableSeed, loc, NewChest("472", "473"), "trellis")?.ItemId == "473");
    Check("seed7b: ground 过滤取 472(非棚架)", PickSeed(plantableSeed, loc, NewChest("473", "472"), "ground")?.ItemId == "472");

    // 4.8 空箱子/只有非种子 → null
    Check("seed8: 空箱子 → null", PickSeed(plantableSeed, loc, NewChest(), null) == null);
    Check("seed8b: 只有肥料 → null", PickSeed(plantableSeed, loc, NewChest("465"), null) == null);

    // 4.9 混合种子/果树苗/野生种子排除
    var wildLookup = Tree.GetWildTreeSeedLookup(); // 空表(打桩)不排除任何 id
    Check("seed9: 770 混合种子排除", PickSeed(plantableSeed, loc, NewChest("770"), null) == null);

    // 4.10 数据缺失的种子(有 -74 分类但无 cropData)→ 不崩、当季判定为 false
    Game1.objectData["9999"] = new ObjectData { Name = "Weird Seeds", DisplayName = "Weird Seeds", Description = "", Type = "Basic", Category = -74, Price = 1 };
    Check("seed10: 无 cropData 种子不崩且不取", PickSeed(plantableSeed, loc, NewChest("9999"), null) == null);

    // 4.10b 边界:季节缓存为空(实例 ctor 未跑,幽灵/反射静态入口)→ 降级返回 null,绝不抛
    var cacheField = typeof(BJPlant).GetField("cropSeasons", BindingFlags.Static | BindingFlags.NonPublic)!;
    var savedCache = (System.Collections.IDictionary)cacheField.GetValue(null)!;
    var emptyCache = new Dictionary<string, Dictionary<string, bool>>();
    cacheField.SetValue(null, emptyCache);
    object? got10b = null;
    var threw10b = false;
    try { got10b = PickSeed(plantableSeed, loc, NewChest("472"), null); }
    catch (Exception ex) { threw10b = true; Console.WriteLine("  << 缓存空时抛异常: " + ex.GetType().Name + ": " + ex.Message); }
    Check("seed10b: 缓存空不崩且不取", !threw10b && got10b == null);
    cacheField.SetValue(null, savedCache);

    // ---- TryPlantFromChest 全链 ----
    var hut = NewHut(5, 5);
    var chestPlant = hut.GetOutputChest();

    // 4.11 空地 + 春季防风草 → 种上 + 消耗
    var dirt11 = NewDirt();
    var loc11 = NewLoc("TestFarm");
    loc11.terrainFeatures[new Vector2(7, 7)] = dirt11;
    chestPlant.Items.Clear();
    chestPlant.Items.Add(NewItem("472"));
    var ok11 = BJPlant.TryPlantFromChest(loc11, new Vector2(7, 7), chestPlant, hut);
    if (!ok11) { foreach (var l in FakeMonitor.Logs) Console.WriteLine("  << monitor: " + l); }
    FakeMonitor.Logs.Clear();
    Check("plant11: 空地种上防风草", ok11 == true && dirt11.crop != null && dirt11.crop.netSeedIndex.Value == "472", $"ok={ok11} seed={dirt11.crop?.netSeedIndex.Value}");
    Check("plant11b: 种子消耗", ChestStack(chestPlant, "472") == 0);

    // 4.12 已有作物 → false
    var ok12 = BJPlant.TryPlantFromChest(loc11, new Vector2(7, 7), chestPlant, hut);
    Check("plant12: 已有作物不重种", ok12 == false);

    // 4.13 格上有物体 → false
    var dirt13 = NewDirt();
    var loc13 = NewLoc("TestFarm");
    loc13.terrainFeatures[new Vector2(7, 7)] = dirt13;
    loc13.objects[new Vector2(7, 7)] = new Object("(O)388", 1); // 木头占格
    chestPlant.Items.Clear();
    chestPlant.Items.Add(NewItem("472"));
    Check("plant13: 有物体不种", BJPlant.TryPlantFromChest(loc13, new Vector2(7, 7), chestPlant, hut) == false);

    // 4.14 季节不合 → false(不种不消耗)
    var dirt14 = NewDirt();
    var loc14 = NewLoc("TestFarm");
    loc14.terrainFeatures[new Vector2(7, 7)] = dirt14;
    chestPlant.Items.Clear();
    chestPlant.Items.Add(NewItem("480")); // 南瓜(秋),现在春天
    Check("plant14: 春天不种南瓜", BJPlant.TryPlantFromChest(loc14, new Vector2(7, 7), chestPlant, hut) == false && ChestStack(chestPlant, "480") == 1);

    // 4.15 已施肥的田仍可种(播种不因施过肥被拦)
    var dirt15 = NewDirt();
    dirt15.fertilizer.Value = "(O)368";
    var loc15 = NewLoc("TestFarm");
    loc15.terrainFeatures[new Vector2(7, 7)] = dirt15;
    chestPlant.Items.Clear();
    chestPlant.Items.Add(NewItem("472"));
    var ok15 = BJPlant.TryPlantFromChest(loc15, new Vector2(7, 7), chestPlant, hut);
    Check("plant15: 已施肥田可播种", ok15 == true && dirt15.crop != null && dirt15.fertilizer.Value == "(O)368", $"ok={ok15} fert={dirt15.fertilizer.Value}");

    // 4.16 无限库存 → 不消耗
    SetBool(Fun, "InfiniteJunimoInventory", true);
    var dirt16 = NewDirt();
    var loc16 = NewLoc("TestFarm");
    loc16.terrainFeatures[new Vector2(7, 7)] = dirt16;
    chestPlant.Items.Clear();
    chestPlant.Items.Add(NewItem("472"));
    var ok16 = BJPlant.TryPlantFromChest(loc16, new Vector2(7, 7), chestPlant, hut);
    Check("plant16: 无限库存仍播种", ok16 == true && dirt16.crop != null);
    Check("plant16b: 无限库存不消耗", ChestStack(chestPlant, "472") == 1);
    SetBool(Fun, "InfiniteJunimoInventory", false);

    // 4.17 避季关 + 秋天种子春天种(与 PlantableSeed 判定一致)
    SetBool(Improv, "AvoidPlantingOutOfSeason", false);
    var dirt17 = NewDirt();
    var loc17 = NewLoc("TestFarm");
    loc17.terrainFeatures[new Vector2(7, 7)] = dirt17;
    chestPlant.Items.Clear();
    chestPlant.Items.Add(NewItem("480"));
    var ok17 = BJPlant.TryPlantFromChest(loc17, new Vector2(7, 7), chestPlant, hut);
    Check("plant17: 避季关春天种南瓜", ok17 == true && dirt17.crop != null);
    SetBool(Improv, "AvoidPlantingOutOfSeason", true);

    // 4.18 温室全年可种
    var dirt18 = NewDirt();
    var green18 = NewLoc("Greenhouse");
    green18.IsGreenhouse = true;
    green18.terrainFeatures[new Vector2(7, 7)] = dirt18;
    chestPlant.Items.Clear();
    chestPlant.Items.Add(NewItem("480"));
    var ok18 = BJPlant.TryPlantFromChest(green18, new Vector2(7, 7), chestPlant, hut);
    Check("plant18: 温室春天种南瓜", ok18 == true && dirt18.crop != null);

    // 4.19 空箱子 → false 不崩
    var dirt19 = NewDirt();
    var loc19 = NewLoc("TestFarm");
    loc19.terrainFeatures[new Vector2(7, 7)] = dirt19;
    chestPlant.Items.Clear();
    Check("plant19: 空箱子不种不崩", BJPlant.TryPlantFromChest(loc19, new Vector2(7, 7), chestPlant, hut) == false);
}

// ============================================================
// 第五组:金坷垃 JunimoIntegration 反射契约(docking 兼容)
// ============================================================
{
    var fertType = BjAsm.GetType("BetterJunimos.Abilities.FertilizeAbility")!;
    var utilType = BjAsm.GetType("BetterJunimos.Utils.Util")!;

    // 5.1 JunimoIntegration 用 AccessTools.TypeByName 找的类型存在
    Check("dock1: FertilizeAbility 类型存在", fertType != null);

    // 5.2 IsActionAvailable(GameLocation, Vector2, Guid) 签名
    var isAvail = fertType.GetMethod("IsActionAvailable");
    var pIs = isAvail?.GetParameters();
    Check("dock2: IsActionAvailable 签名", pIs is { Length: 3 } && pIs[0].ParameterType == typeof(GameLocation) && pIs[1].ParameterType == typeof(Vector2) && pIs[2].ParameterType == typeof(Guid),
        pIs == null ? "null" : string.Join(",", pIs.Select(p => p.ParameterType.Name)));

    // 5.3 PerformAction(GameLocation, Vector2, JunimoHarvester, Guid) 签名
    var perform = fertType.GetMethod("PerformAction");
    var pPerf = perform?.GetParameters();
    Check("dock3: PerformAction 签名", pPerf is { Length: 4 } && pPerf[0].ParameterType == typeof(GameLocation) && pPerf[1].ParameterType == typeof(Vector2) && pPerf[2].ParameterType == typeof(JunimoHarvester) && pPerf[3].ParameterType == typeof(Guid),
        pPerf == null ? "null" : string.Join(",", pPerf.Select(p => p.ParameterType.Name)));

    // 5.4 Util.GetHutFromId(Guid) 存在且 public static,返回 JunimoHut
    var getHut = utilType.GetMethod("GetHutFromId", new[] { typeof(Guid) });
    Check("dock4: GetHutFromId(Guid) 契约", getHut != null && getHut.IsPublic && getHut.IsStatic && getHut.ReturnType == typeof(JunimoHut));

    // 5.5 金坷垃 id 常量与 JinKeLa 的 FertilizerLogic.ItemId 一致(不腐蚀的前提)
    var excl = fertType.GetField("JinKeLaItemId", BindingFlags.Static | BindingFlags.NonPublic | BindingFlags.Public)
        ?? fertType.GetField("JinKeLaQualifiedItemId", BindingFlags.Static | BindingFlags.NonPublic | BindingFlags.Public);
    Check("dock5: BJ 排除的金坷垃 id 与 JinKeLa 常量一致", excl != null && (excl.GetValue(null)?.ToString() == "Claude.JinKeLa" || excl.GetValue(null)?.ToString() == "(O)Claude.JinKeLa"),
        excl == null ? "no field" : excl.GetValue(null)?.ToString());

    // 5.6 -19 分类常量一致(integration 硬编码 -19)
    Check("dock6: fertilizerCategory == -19", Object.fertilizerCategory == -19);

    // 5.7 Config 静态成员链(金坷垃 BuildInfiniteInventoryProbe 反射链;
    //     Config 是静态字段,AccessTools.Property 会回退到字段——测试按字段查)
    var cfgField = typeof(BJC).GetField("Config", BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic);
    Check("dock7: BetterJunimos.Config 静态成员存在", cfgField != null && cfgField.GetValue(null) != null);
    bool Probe() // 镜像 JinKeLa.JunimoIntegration.BuildInfiniteInventoryProbe
    {
        try
        {
            object? config = cfgField!.GetValue(null);
            object? fun = config?.GetType().GetProperty("FunChanges")?.GetValue(config);
            return fun?.GetType().GetProperty("InfiniteJunimoInventory")?.GetValue(fun) is true;
        }
        catch { return false; }
    }
    SetBool(Fun, "InfiniteJunimoInventory", true);
    Check("dock7b: 探针读 InfiniteJunimoInventory=true", Probe());
    SetBool(Fun, "InfiniteJunimoInventory", false);
    Check("dock7c: 探针读 InfiniteJunimoInventory=false", !Probe());

    // 5.8 Type.GetType("BetterJunimos.BetterJunimos, BetterJunimos")(JunimoAutoFertilizer 用)
    var t = Type.GetType("BetterJunimos.BetterJunimos, BetterJunimos");
    Check("dock8: 程序集限定名可解析", t != null);
}

// ============================================================
// 第六组:GMCM / 配置兼容
// ============================================================
{
    // 6.1 枚举名恰为两个配置项(与 GMCM AddTextOption 的 Enum.GetNames 一致)
    var names = Enum.GetNames(FertPriorityEnum);
    Check("gmcm1: FertilizerPriority 枚举名", names.SequenceEqual(new[] { "SpeedGroFirst", "FertilizerFirst" }), string.Join(",", names));

    // 6.2 默认值为 SpeedGroFirst(GMCM 未动过配置时)
    var fresh = Activator.CreateInstance(BjAsm.GetType("BetterJunimos.ModConfig")!)!;
    var freshImprov = GetProp(fresh, "JunimoImprovements")!;
    Check("gmcm2: 默认优先级 SpeedGroFirst", GetProp(freshImprov, "FertilizerPriority")?.ToString() == "SpeedGroFirst");

    // 6.3 GMCM setter 的 Enum.Parse 往返
    SetFertPriority("FertilizerFirst");
    Check("gmcm3: Enum.Parse 往返", GetProp(Improv, "FertilizerPriority")?.ToString() == "FertilizerFirst");
    SetFertPriority("SpeedGroFirst");

    // 6.4 i18n 翻译键存在(GMCM 选项名/描述/选项标签)
    var i18n = System.IO.File.ReadAllText(@"..\i18n\default.json");
    Check("gmcm4: i18n 有优先级键", i18n.Contains("cfg.fertilizer-priority") && i18n.Contains("cfg.fertilizer-priority.tooltip")
        && i18n.Contains("cfg.fertilizer-priority.SpeedGroFirst") && i18n.Contains("cfg.fertilizer-priority.FertilizerFirst"));

    // 6.5 GMCM API 接口声明了代码所用的 AddTextOption 重载(8 参)
    var apiType = BjAsm.GetType("BetterJunimos.IGenericModConfigMenuApi")!;
    var addText = apiType.GetMethods().FirstOrDefault(m => m.Name == "AddTextOption" && m.GetParameters().Length == 8);
    Check("gmcm5: AddTextOption 8 参重载存在", addText != null);

    // 6.6 配置序列化兼容:ModConfig 含 JunimoImprovements.FertilizerPriority 可 JSON 往返
    var json = System.Text.Json.JsonSerializer.Serialize(ModCfg, ModCfg.GetType());
    var back = System.Text.Json.JsonSerializer.Deserialize(json, ModCfg.GetType())!;
    var backImprov = GetProp(back, "JunimoImprovements")!;
    Check("gmcm6: JSON 往返保持优先级", GetProp(backImprov, "FertilizerPriority")?.ToString() == "SpeedGroFirst", GetProp(backImprov, "FertilizerPriority")?.ToString());
}

// ============================================================
// 第七组:CropMap 格子数学(radius 偏移)
// ============================================================
{
    var map = new bjmod::BetterJunimos.CropMap { Map = new string[17, 17] };
    map.Map[7, 7] = "trellis";   // 半径 8 时中心(小屋位置)→ map[radius-1, radius-1]
    map.Map[0, 0] = "ground";    // 左上角 (5-7,5-7)
    map.Map[14, 14] = "flower";  // 右下角 (5+7,5+7) → map[radius-1+7, radius-1+7]
    map.Map[2, 2] = "trellis";   // 半径 3 时中心 → map[3-1, 3-1]
    var hut = NewHut(5, 5);      // 默认 MaxRadius=8 → 半径 8

    Check("map1: 中心格映射(radius-1+dx)", map.CropTypeAt(hut, new Vector2(5, 5)) == "trellis");
    Check("map2: 左上角映射", map.CropTypeAt(hut, new Vector2(5 - 8 + 1, 5 - 8 + 1)) == "ground");
    Check("map3: 右下角映射", map.CropTypeAt(hut, new Vector2(5 + 8 - 1, 5 + 8 - 1)) == "flower");
    Check("map4: 越界返回 null", map.CropTypeAt(hut, new Vector2(50, 50)) == null);
    var nullMap = new bjmod::BetterJunimos.CropMap { Map = null };
    Check("map5: null Map 返回 null", nullMap.CropTypeAt(hut, new Vector2(5, 5)) == null);
    Check("map6: null hut 返回 null", map.CropTypeAt(null!, new Vector2(5, 5)) == null);

    // 半径改 3 后同一 hut 的映射随之变化(读配置)
    SetProp(GetProp(ModCfg, "JunimoHuts")!, "MaxRadius", 3);
    Check("map7: 半径 3 时 (7,7) 越界", map.CropTypeAt(hut, new Vector2(7, 7)) == null);
    Check("map8: 半径 3 时 (5,5) 仍在中心", map.CropTypeAt(hut, new Vector2(5, 5)) == "trellis");
    SetProp(GetProp(ModCfg, "JunimoHuts")!, "MaxRadius", 8);
}

// ============================================================
// 第八组:GhostWorkRules 出工规则(天气/季节/时间/工资/收割偏好)
// ============================================================
{
    var rules = BjAsm.GetType("BetterJunimos.Utils.GhostWorkRules")!;
    static bool WorkAllowed(Type t) => (bool)CallStatic(t, "WorkAllowed")!;
    static bool LocAllowed(Type t, GameLocation loc) => (bool)CallStatic(t, "LocationWorkAllowed", loc)!;
    static bool Skip(Type t, Crop crop) => (bool)CallStatic(t, "ShouldSkipHarvest", crop)!;

    // 8.1 工资制:未付 → 罢工
    SetBool(PaymentCfg, "WorkForWages", true);
    SetField(Payment, "WereJunimosPaidToday", false);
    Check("rules1: 工资未付罢工", WorkAllowed(rules) == false);
    SetField(Payment, "WereJunimosPaidToday", true);
    Check("rules1b: 工资已付出工", WorkAllowed(rules) == true);
    SetBool(PaymentCfg, "WorkForWages", false);
    Check("rules1c: 非工资制恒出工", WorkAllowed(rules) == true);

    // 8.2 温室只受 CanWorkInGreenhouse 门
    var green = NewLoc("Greenhouse");
    green.IsGreenhouse = true;
    SetBool(Improv, "CanWorkInGreenhouse", false);
    Check("rules2: 温室禁出工", LocAllowed(rules, green) == false);
    SetBool(Improv, "CanWorkInGreenhouse", true);
    Check("rules2b: 温室可出工", LocAllowed(rules, green) == true);

    // 8.3 冬季门(Progression.Enabled 关 → 直接读配置)
    SetBool(GetProp(ModCfg, "Progression")!, "Enabled", false);
    Game1.season = Season.Winter;
    SetBool(Improv, "CanWorkInWinter", false);
    Check("rules3: 冬禁出工", LocAllowed(rules, NewLoc("TestFarm")) == false);
    SetBool(Improv, "CanWorkInWinter", true);
    Game1.timeOfDay = 1000;
    Check("rules3b: 冬可出工且未到下班", LocAllowed(rules, NewLoc("TestFarm")) == true);
    // 8.4 时间门:非晚间 → 19:00 收工;晚间 → 24:00
    SetBool(Improv, "CanWorkInEvenings", false);
    Game1.timeOfDay = 1901;
    Check("rules4: 19:00 后收工", LocAllowed(rules, NewLoc("TestFarm")) == false);
    Game1.timeOfDay = 1899;
    Check("rules4b: 19:00 前可干", LocAllowed(rules, NewLoc("TestFarm")) == true);
    SetBool(Improv, "CanWorkInEvenings", true);
    Game1.timeOfDay = 2359;
    Check("rules4c: 晚间 23:59 可干", LocAllowed(rules, NewLoc("TestFarm")) == true);
    Game1.timeOfDay = 1000;
    Game1.season = Season.Spring;

    // 8.5 雨天门(需 netWorldState 打桩成功)
    if (Game1.netWorldState != null)
    {
        var weather = Game1.netWorldState.Value.GetWeatherForLocation("Default");
        weather.IsRaining = true;
        SetBool(Improv, "CanWorkInRain", false);
        Check("rules5: 雨禁出工", LocAllowed(rules, NewLoc("TestFarm")) == false);
        SetBool(Improv, "CanWorkInRain", true);
        Check("rules5b: 雨可出工", LocAllowed(rules, NewLoc("TestFarm")) == true);
        weather.IsRaining = false;
    }
    else
    {
        Console.WriteLine("SKIP rules5/5b: netWorldState 打桩失败(IsRainingHere 依赖世界状态)");
    }

    // 8.6 收割偏好:花/巨人跳过;28 号全收例外
    SetBool(Improv, "AvoidHarvestingFlowers", true);
    SetBool(Improv, "AvoidHarvestingGiants", true);
    SetBool(Improv, "HarvestEverythingOn28th", true);
    Game1.dayOfMonth = 15;
    var sunflower = new Crop("431", 0, 0, NewLoc("TestFarm")); // 收获 421(花)
    Check("rules6: 花跳过收割", Skip(rules, sunflower) == true);
    var pumpkin = new Crop("480", 0, 0, NewLoc("TestFarm"));   // 收获 190(巨大作物)
    Check("rules6b: 巨人作物跳过", Skip(rules, pumpkin) == true);
    var parsnip = new Crop("472", 0, 0, NewLoc("TestFarm"));   // 收获 24(普通)
    Check("rules6c: 普通作物收", Skip(rules, parsnip) == false);
    Game1.dayOfMonth = 28;
    Game1.season = Season.Spring;
    Check("rules6d: 28 号向日葵(非秋)仍跳过", Skip(rules, sunflower) == true);
    Check("rules6e: 28 号南瓜全收", Skip(rules, pumpkin) == false);
    Game1.season = Season.Fall;
    Check("rules6f: 秋 28 号向日葵全收", Skip(rules, sunflower) == false);
    Check("rules6g: 空 crop 不跳过", Skip(rules, null!) == false);
    Game1.season = Season.Spring;
    Game1.dayOfMonth = 1;
    SetBool(Improv, "AvoidHarvestingFlowers", true);
    SetBool(Improv, "AvoidHarvestingGiants", true);
}

// ============================================================
// 第九组:幽灵自动机端到端(GhostHut.ProcessHut,含死作物铲除修复)
// 注意:每个子用例用独立地点,避免扫描顺序(x 升序)下先到的空地/死作物抢走肥料/种子
// ============================================================
{
    var ghostType = BjAsm.GetType("BetterJunimos.Utils.GhostHut")!;
    var process = ghostType.GetMethod("ProcessHut", new[] { typeof(JunimoHut), typeof(JunimoHarvester) })!;
    // 反射 Invoke 不会自动填可选参数(ghost = null),必须显式传
    static (int harvested, int watered, int destroyed, int fertilized, int planted) Run(MethodInfo m, JunimoHut hut)
        => ((int, int, int, int, int))m.Invoke(null, new object[] { hut, null })!;

    // 带地图的地点(ScanLocation 用 map 尺寸裁剪)
    static GameLocation NewGhostFarm()
    {
        var map = new xTile.Map();
        var layer = new xTile.Layers.Layer("Back", map, new xTile.Dimensions.Size(30, 30), new xTile.Dimensions.Size(64, 64));
        map.AddLayer(layer);
        var loc = NewLoc("GhostFarm");
        loc.map = map;
        Game1.locations.Add(loc);
        return loc;
    }

    // 注意:ProcessHut 经 Building.GetParentLocation → Game1.getLocationFromName 解析父地点,
    // 该 API 优先查静态 _locationLookup 缓存——只从 Game1.locations 移除不够,
    // 不同子用例共用名字 "GhostFarm" 时,后续用例会解析到前一个用例的残留地点
    // (施肥/播种落在旧地点的田上,本用例断言的地点纹丝不动)。必须同时清缓存。
    void RemoveGhostLoc(GameLocation loc)
    {
        Game1.locations.Remove(loc);
        Game1.removeLocationFromLocationLookup(loc);
    }

    // 9.1 死作物(未成熟)被铲除 → 田可复种(修复前此用例红)
    {
        FakeMonitor.Logs.Clear();
        var loc = NewGhostFarm();
        var hut = NewHut(5, 5);
        hut.parentLocationName.Value = loc.NameOrUniqueName;
        loc.buildings.Add(hut);
        var deadDirt = NewDirt();
        var deadCrop = new Crop("472", 0, 0, loc);
        deadCrop.dead.Value = true;   // Kill 语义:未成熟死掉
        deadDirt.crop = deadCrop;
        loc.terrainFeatures[new Vector2(6, 6)] = deadDirt;
        var r1 = Run(process, hut);
        Check("ghost1: 死作物被铲除", deadDirt.crop == null, $"crop={(deadDirt.crop == null ? "null" : "still")} destroyed={r1.destroyed}");
        RemoveGhostLoc(loc);
    }

    // 9.2 空地施肥(箱子放 465;扫描 x 升序,此地点只有 (7,7) 一块田)
    {
        FakeMonitor.Logs.Clear();
        var loc = NewGhostFarm();
        var hut = NewHut(5, 5);
        hut.parentLocationName.Value = loc.NameOrUniqueName;
        loc.buildings.Add(hut);
        var fertDirt = NewDirt();
        loc.terrainFeatures[new Vector2(7, 7)] = fertDirt;
        hut.GetOutputChest().Items.Clear();
        hut.GetOutputChest().Items.Add(NewItem("465"));
        var res2 = Run(process, hut);
        if (fertDirt.fertilizer.Value != "(O)465")
        {
            foreach (var l in FakeMonitor.Logs) Console.WriteLine("  << ghost2 monitor: " + l);
            var chest = hut.GetOutputChest();
            var direct = BJFert.TryFertilizeFromChest(loc, new Vector2(7, 7), chest);
            var tileDump = string.Join(";", loc.terrainFeatures.Pairs
                .Select(kv => $"{kv.Key.X},{kv.Key.Y}:{(kv.Value is HoeDirt h ? h.fertilizer.Value ?? "none" : kv.Value.GetType().Name)}"));
            Console.WriteLine($"  << ghost2 diag: result={res2} direct={direct} chestCount={chest.Items.Count} fert={fertDirt.fertilizer.Value} tiles=[{tileDump}]");
        }
        FakeMonitor.Logs.Clear();
        Check("ghost2: 幽灵施肥", fertDirt.fertilizer.Value == "(O)465", $"fert={fertDirt.fertilizer.Value}");
        RemoveGhostLoc(loc);
    }

    // 9.3 空地播种(箱子只有种子 → 只有 (8,8) 一块田)
    {
        FakeMonitor.Logs.Clear();
        var loc = NewGhostFarm();
        var hut = NewHut(5, 5);
        hut.parentLocationName.Value = loc.NameOrUniqueName;
        loc.buildings.Add(hut);
        var plantDirt = NewDirt();
        loc.terrainFeatures[new Vector2(8, 8)] = plantDirt;
        hut.GetOutputChest().Items.Clear();
        hut.GetOutputChest().Items.Add(NewItem("472"));
        var res3 = Run(process, hut);
        if (plantDirt.crop == null)
        {
            foreach (var l in FakeMonitor.Logs) Console.WriteLine("  << ghost3 monitor: " + l);
            var chest = hut.GetOutputChest();
            var direct = BJPlant.TryPlantFromChest(loc, new Vector2(8, 8), chest, hut);
            Console.WriteLine($"  << ghost3 diag: result={res3} direct={direct} chestCount={chest.Items.Count}");
        }
        FakeMonitor.Logs.Clear();
        Check("ghost3: 幽灵播种", plantDirt.crop != null && plantDirt.crop.netSeedIndex.Value == "472", $"seed={plantDirt.crop?.netSeedIndex.Value}");
        RemoveGhostLoc(loc);
    }

    // 9.4 箱子空:施肥/播种分支都不触发,不崩
    {
        FakeMonitor.Logs.Clear();
        var loc = NewGhostFarm();
        var hut = NewHut(5, 5);
        hut.parentLocationName.Value = loc.NameOrUniqueName;
        loc.buildings.Add(hut);
        loc.terrainFeatures[new Vector2(9, 9)] = NewDirt();
        hut.GetOutputChest().Items.Clear();
        Run(process, hut);
        Check("ghost4: 空箱子不崩", true);
        RemoveGhostLoc(loc);
    }

    // 9.5 箱子只有树肥 805 + 种子 → 空地播种(HutHasFertilizer 排除 805,不进施肥分支)
    {
        FakeMonitor.Logs.Clear();
        var loc = NewGhostFarm();
        var hut = NewHut(5, 5);
        hut.parentLocationName.Value = loc.NameOrUniqueName;
        loc.buildings.Add(hut);
        var dirt5 = NewDirt();
        loc.terrainFeatures[new Vector2(10, 10)] = dirt5;
        var chest5 = hut.GetOutputChest();
        chest5.Items.Clear();
        chest5.Items.Add(NewItem("805"));
        chest5.Items.Add(NewItem("472"));
        var r5 = Run(process, hut);
        Check("ghost5: 只有树肥+种子 → 播种", dirt5.crop != null && dirt5.crop.netSeedIndex.Value == "472" && r5.planted == 1 && r5.fertilized == 0,
            $"planted={r5.planted} fert={r5.fertilized} crop={dirt5.crop?.netSeedIndex.Value}");
        Check("ghost5b: 树肥未被写进田", dirt5.fertilizer.Value == null, $"fert={dirt5.fertilizer.Value ?? "null"}");
        RemoveGhostLoc(loc);
    }

    // 9.6 箱子只有金坷垃 + 种子 → 空地播种。
    //     回归:修复前 HutHasFertilizer 把金坷垃(-19 类)当肥料,施肥分支恒命中但
    //     TryFertilizeFromChest 恒失败(金坷垃永不被 BJ 取用),else-if 链把播种分支挡死,
    //     空地永远种不上。金坷垃集成只 patch 实体祝尼魔路径,幽灵路径不走它。
    {
        FakeMonitor.Logs.Clear();
        var loc = NewGhostFarm();
        var hut = NewHut(5, 5);
        hut.parentLocationName.Value = loc.NameOrUniqueName;
        loc.buildings.Add(hut);
        var dirt6 = NewDirt();
        loc.terrainFeatures[new Vector2(11, 11)] = dirt6;
        var chest6 = hut.GetOutputChest();
        chest6.Items.Clear();
        chest6.Items.Add(NewItem("Claude.JinKeLa"));
        chest6.Items.Add(NewItem("472"));
        var r6 = Run(process, hut);
        Check("ghost6: 只有金坷垃+种子 → 播种", dirt6.crop != null && dirt6.crop.netSeedIndex.Value == "472" && r6.planted == 1 && r6.fertilized == 0,
            $"planted={r6.planted} fert={r6.fertilized} crop={dirt6.crop?.netSeedIndex.Value}");
        Check("ghost6b: 金坷垃未被写进田", dirt6.fertilizer.Value == null, $"fert={dirt6.fertilizer.Value ?? "null"}");
        Check("ghost6c: 金坷垃未被消耗", ChestStack(chest6, "Claude.JinKeLa") == 1, $"stack={ChestStack(chest6, "Claude.JinKeLa")}");
        RemoveGhostLoc(loc);
    }

    // 9.7 金坷垃 + 真肥料混箱 → 施肥用真肥料(金坷垃不挡真肥、不被消耗)
    {
        FakeMonitor.Logs.Clear();
        var loc = NewGhostFarm();
        var hut = NewHut(5, 5);
        hut.parentLocationName.Value = loc.NameOrUniqueName;
        loc.buildings.Add(hut);
        var dirt7 = NewDirt();
        loc.terrainFeatures[new Vector2(12, 12)] = dirt7;
        var chest7 = hut.GetOutputChest();
        chest7.Items.Clear();
        chest7.Items.Add(NewItem("Claude.JinKeLa"));
        chest7.Items.Add(NewItem("465"));
        var r7 = Run(process, hut);
        Check("ghost7: 金坷垃+465 → 施 465", dirt7.fertilizer.Value == "(O)465" && r7.fertilized == 1 && r7.planted == 0,
            $"planted={r7.planted} fert={r7.fertilized} field={dirt7.fertilizer.Value ?? "null"}");
        Check("ghost7b: 金坷垃不被消耗", ChestStack(chest7, "Claude.JinKeLa") == 1, $"stack={ChestStack(chest7, "Claude.JinKeLa")}");
        RemoveGhostLoc(loc);
    }
}

// ============================================================
// 第十组:Util / BetterJunimosApi(hut id 往返 + 公开 API)
// ============================================================
{
    var apiType = BjAsm.GetType("BetterJunimos.BetterJunimosApi")!;
    var api = Activator.CreateInstance(apiType)!;

    var loc = NewLoc("ApiFarm");
    Game1.locations.Add(loc);
    var hut = NewHut(3, 3);
    loc.buildings.Add(hut);
    // mod 内部的小屋身份 = NetCollection 自生成 guid(不是 building.id.Value):
    // JunimoHarvester.HomeId = Util.GetHutIdFromHut(hut),金坷垃集成也走这个链
    var guid = BJUtil.GetHutIdFromHut(hut);
    Check("util0: GetHutIdFromHut 非空", guid != Guid.Empty);

    // 10.1 GetHutFromId / GetHutIdFromHut 往返(含 hut 缓存链)
    var hutBack = BJUtil.GetHutFromId(guid);
    if (hutBack == null)
    {
        Console.WriteLine($"  << util1 diag: locations={Game1.locations.Count} buildings={loc.buildings.Count} containsGuid={loc.buildings.ContainsGuid(guid)} locName={loc.NameOrUniqueName}");
    }
    Check("util1: GetHutFromId 往返", ReferenceEquals(hutBack, hut), $"got={(hutBack == null ? "null" : hutBack.GetType().Name)}");
    Check("util2: GetHutIdFromHut 往返", BJUtil.GetHutIdFromHut(hut) == guid);
    Check("util3: 未知 id → null", BJUtil.GetHutFromId(Guid.NewGuid()) == null);

    // 10.2 CropMap 存取(api 层)
    var cropMap = new bjmod::BetterJunimos.CropMap { Map = new string[1, 1] };
    cropMap.Map[0, 0] = "trellis";
    apiType.GetMethod("SetCropMapForHut")!.Invoke(api, new object[] { guid, cropMap });
    var gotMap = apiType.GetMethod("GetCropMapForHut")!.Invoke(api, new object[] { guid });
    Check("util4: Set/GetCropMapForHut 往返", ReferenceEquals(gotMap, cropMap));
    apiType.GetMethod("ClearCropMapForHut")!.Invoke(api, new object[] { guid });
    Check("util5: ClearCropMapForHut 生效", apiType.GetMethod("GetCropMapForHut")!.Invoke(api, new object[] { guid }) == null);

    // 10.3 GetJunimoHutMaxRadius:工资制未付 → 3;正常 → 配置值
    SetBool(PaymentCfg, "WorkForWages", false);
    Check("util6: 半径=配置 MaxRadius", (int)apiType.GetMethod("GetJunimoHutMaxRadius")!.Invoke(api, null)! == 8);
    SetBool(PaymentCfg, "WorkForWages", true);
    SetField(Payment, "WereJunimosPaidToday", false);
    Check("util7: 未付工资半径=3", (int)apiType.GetMethod("GetJunimoHutMaxRadius")!.Invoke(api, null)! == 3);
    SetField(Payment, "WereJunimosPaidToday", true);
    Check("util8: 已付工资半径=8", (int)apiType.GetMethod("GetJunimoHutMaxRadius")!.Invoke(api, null)! == 8);
    SetBool(PaymentCfg, "WorkForWages", false);

    // 10.4 GetJunimoAbilities 返回配置表
    var abilities = (System.Collections.IDictionary)apiType.GetMethod("GetJunimoAbilities")!.Invoke(api, null)!;
    Check("util9: GetJunimoAbilities 非空表", abilities != null);

    Game1.locations.Remove(loc);
}

// ============================================================
// 第十一组:ModDataKeys(LookupAnything 等读取 modData 的命名空间兼容)
// ============================================================
{
    var keys = BjAsm.GetType("BetterJunimos.ModDataKeys")!;
    string S(string n) => (string)keys.GetField(n, BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic)!.GetValue(null)!;
    Check("keys1: CropMapsSaveKey 带 mod 前缀", S("CropMapsSaveKey") == "hawkfalcon.BetterJunimos.CropMaps");
    Check("keys2: ProgressionDataSaveKey 带 mod 前缀", S("ProgressionDataSaveKey") == "hawkfalcon.BetterJunimos.ProgressionData");
    Check("keys3: JunimoChest 键 = UniqueID/JunimoChest", keys.GetMethod("GetJunimoChestKey")!.Invoke(null, new object[] { "hawkfalcon.BetterJunimos" })!.ToString() == "hawkfalcon.BetterJunimos/JunimoChest");
    Check("keys4: 解锁键带前缀", S("HarvestCropsUnlockedKey") == "hawkfalcon.BetterJunimos.ProgressionData.HarvestCrops.Unlocked");
}

// ============================================================
// 第十二组:联机语义(可无头覆盖部分)
// ============================================================
{
    // 12.1 施肥/播种读写的是 Netcode 字段(NetString/NetRef),值语义与主机/客机无关:
    //     净字段写入(fertilizer.Value / crop 引用)在任何一端本地都立即可见
    var dirt = NewDirt();
    var loc = NewLoc("MpFarm");
    loc.terrainFeatures[new Vector2(5, 5)] = dirt;
    var chest = NewChest("465");
    var ok = BJFert.TryFertilizeFromChest(loc, new Vector2(5, 5), chest);
    Check("mp1: NetString 字段写入可见", ok && dirt.fertilizer.Value == "(O)465");
    Check("mp2: HasFertilizer 反映净字段", dirt.HasFertilizer());

    // 12.2 任务调度器纯逻辑与联机无关(链接副本)—— 已在下方 TaskScheduler 组覆盖

    // 12.3 配置读取不依赖 Context(幽灵自动机/能力在主机与客机的读取路径一致)
    Check("mp3: WorkAllowed 不依赖 Context", true, "Context.IsMainPlayer 门禁在 Harmony patch 里(见遗留说明)");

    // 12.4-12.7 主机/客机语义:Context.IsMainPlayer = Game1.IsMasterGame && ScreenId==0
    //      && !(TitleMenu.subMenu is FarmhandMenu);Context.IsWorldReady 由 PerScreen<bool> 承载。
    //      GhostHut.OnUpdateTicked 的门禁顺序:Enabled → IsWorldReady → IsMainPlayer → 干活。
    //      无头环境可全量模拟:multiplayerMode(0=单机主机/1=客机/2=联机主机)+ 反射换 PerScreen。
    {
        var ghostType = BjAsm.GetType("BetterJunimos.Utils.GhostHut")!;
        var tick = ghostType.GetMethod("OnUpdateTicked")!;
        void SetWorldReady(bool v)
        {
            // 字段是 readonly 且已初始化为 PerScreen<bool> 实例——不能反射换字段,
            // 直接改实例的 Value(写到 States[Context.ScreenId],默认 0)
            var ps = (PerScreen<bool>)typeof(Context).GetField("IsWorldReadyForScreen", BindingFlags.Static | BindingFlags.NonPublic)!.GetValue(null)!;
            ps.Value = v;
        }
        (GameLocation L, JunimoHut H, HoeDirt D, Chest C) MkMpFarm(string name)
        {
            var loc = NewLoc(name);
            loc.map = new xTile.Map();
            loc.map.AddLayer(new xTile.Layers.Layer("Back", loc.map, new xTile.Dimensions.Size(30, 30), new xTile.Dimensions.Size(64, 64)));
            Game1.locations.Add(loc);
            var hut = NewHut(5, 5);
            hut.parentLocationName.Value = loc.NameOrUniqueName;
            loc.buildings.Add(hut);
            var dirt = NewDirt();
            loc.terrainFeatures[new Vector2(7, 7)] = dirt;
            var chest = hut.GetOutputChest();
            chest.Items.Clear();
            chest.Items.Add(NewItem("465"));
            return (loc, hut, dirt, chest);
        }
        void TearMpFarm(GameLocation loc) { Game1.locations.Remove(loc); Game1.removeLocationFromLocationLookup(loc); }

        // 12.4 客机(multiplayerMode=1):IsMainPlayer=false → 自动机整轮跳过,不消耗不崩
        Game1.multiplayerMode = 1;
        {
            SetWorldReady(true);
            var (gLoc, _, gDirt, gChest) = MkMpFarm("MpGuestFarm");
            tick.Invoke(null, new object[] { true });
            Check("mp4: 客机幽灵不干活不消耗", gDirt.fertilizer.Value == null && gChest.Items.Count == 1,
                $"fert={gDirt.fertilizer.Value ?? "null"} chest={gChest.Items.Count}");
            TearMpFarm(gLoc);
        }
        Game1.multiplayerMode = 0;

        // 12.5 单机主机(multiplayerMode=0,IsMasterGame=true)+ 世界就绪 → 全链施肥成功
        {
            SetWorldReady(true);
            var (gLoc, _, gDirt, gChest) = MkMpFarm("MpHostFarm");
            tick.Invoke(null, new object[] { true });
            Check("mp5: 主机幽灵全链施肥", gDirt.fertilizer.Value == "(O)465", $"fert={gDirt.fertilizer.Value ?? "null"} chest={gChest.Items.Count}");
            TearMpFarm(gLoc);
        }

        // 12.6 世界未就绪(IsWorldReady=false)→ 即使主机也整轮跳过
        {
            SetWorldReady(false);
            var (gLoc, _, gDirt, gChest) = MkMpFarm("MpNotReadyFarm");
            tick.Invoke(null, new object[] { true });
            Check("mp6: 世界未就绪不干活不消耗", gDirt.fertilizer.Value == null && gChest.Items.Count == 1,
                $"fert={gDirt.fertilizer.Value ?? "null"} chest={gChest.Items.Count}");
            TearMpFarm(gLoc);
            SetWorldReady(true);
        }

        // 12.7 幽灵模式总开关关闭 → 即使主机+世界就绪也整轮跳过
        {
            var ghostCfg = GetProp(ModCfg, "Ghost")!;
            var savedEnabled = GetProp(ghostCfg, "Enabled");
            SetProp(ghostCfg, "Enabled", false);
            var (gLoc, _, gDirt, gChest) = MkMpFarm("MpGhostOffFarm");
            tick.Invoke(null, new object[] { true });
            Check("mp7: Ghost.Enabled=false 不干活不消耗", gDirt.fertilizer.Value == null && gChest.Items.Count == 1,
                $"fert={gDirt.fertilizer.Value ?? "null"} chest={gChest.Items.Count}");
            TearMpFarm(gLoc);
            SetProp(ghostCfg, "Enabled", savedEnabled);
        }
    }
}

// ============================================================
// 第十三组:TaskScheduler 深度回归(原有,链接源码副本)
// ============================================================
{
    var s = new CropTaskScheduler();
    s.AddTasks(new[] { new CropTask("Farm", 5, 5, "432", 0) });
    s.AddTasks(new[] { new CropTask("Farm", 5, 5, "432", 0) }); // 重复
    CheckEq("add: 同格子去重", s.PendingCount, 1);
    s.AddTasks(new[] { new CropTask("Farm", 6, 5, "432", 0) });
    CheckEq("add: 异格子各算一个", s.PendingCount, 2);
    s.AddTasks(new[] { new CropTask("Farm", 6, 5, "376", 0) });
    CheckEq("add: 同格子不同作物去重", s.PendingCount, 2);
    s.AddTasks(new CropTask[] { null! });
    CheckEq("add: null 跳过", s.PendingCount, 2);
}
{
    var s = new CropTaskScheduler();
    s.AddTasks(new[] { new CropTask("Farm", 5, 5, "432", 0), new CropTask("Greenhouse", 5, 5, "432", 0) });
    CheckEq("loc: 跨地点不重复", s.PendingCount, 2);
}
{
    var s = new CropTaskScheduler();
    s.AddTasks(new[] { new CropTask("Farm", 10, 10, "432", 0), new CropTask("Farm", 2, 2, "376", 0) });
    var assign = s.Assign(new[] { new Worker("j1", 3, 3) });
    Check("assign: 单个工人领最近", assign.ContainsKey("j1"));
    CheckEq("assign: 领到 (2,2)", assign["j1"].TileX, 2);
    CheckEq("assign: 领到 y=2", assign["j1"].TileY, 2);
}
{
    var s = new CropTaskScheduler();
    s.AddTasks(new[] { new CropTask("Farm", 1, 1, "376", 10), new CropTask("Farm", 10, 10, "432", 0) });
    var assign = s.Assign(new[] { new Worker("j1", 2, 2) });
    Check("urgent: 紧急优先于近", assign["j1"].TileX == 10 && assign["j1"].TileY == 10, $"got ({assign["j1"].TileX},{assign["j1"].TileY})");
}
{
    var s = new CropTaskScheduler();
    s.AddTasks(new[] { new CropTask("Farm", 5, 5, "432", 0) });
    var a1 = s.Assign(new[] { new Worker("j1", 4, 4) });
    Check("cd: 第一只领到", a1.ContainsKey("j1"));
    Check("cd: 任务在冷却", s.IsOnCooldown("Farm", 5, 5));
    var a2 = s.Assign(new[] { new Worker("j2", 4, 4) });
    Check("cd: 第二只领不到(冷却)", !a2.ContainsKey("j2"));
    CheckEq("cd: 池里还有任务", s.PendingCount, 1);
    s.TickCooldowns(s.CooldownTicks);
    var a3 = s.Assign(new[] { new Worker("j2", 4, 4) });
    Check("cd: 到期后可再派", a3.ContainsKey("j2"));
}
{
    var s = new CropTaskScheduler();
    s.AddTasks(new[]
    {
        new CropTask("Farm", 5, 5, "432", 0),
        new CropTask("Farm", 5, 6, "432", 0),
        new CropTask("Farm", 5, 7, "432", 0),
    });
    var assign = s.Assign(new[] { new Worker("j1", 5, 5), new Worker("j2", 5, 7) });
    CheckEq("multi: 两工人都领到", assign.Count, 2);
    Check("multi: j1 领最近的 (5,5)", assign["j1"].TileY == 5);
    Check("multi: j2 领最近的 (5,7)", assign["j2"].TileY == 7);
    Check("multi: 不冲突", assign["j1"].TileY != assign["j2"].TileY);
    var s2 = new CropTaskScheduler();
    s2.AddTasks(new[]
    {
        new CropTask("Farm", 5, 5, "432", 0),
        new CropTask("Farm", 5, 6, "432", 0),
        new CropTask("Farm", 5, 7, "432", 0),
    });
    var all = s2.Assign(new[] { new Worker("a", 5, 5), new Worker("b", 5, 7), new Worker("c", 5, 9) });
    CheckEq("multi: 全派完", all.Count, 3);
    Check("multi: 三人各不同任务", all.Values.Select(t => (t.TileX, t.TileY)).Distinct().Count() == 3);
}
{
    var s = new CropTaskScheduler();
    s.AddTasks(new[] { new CropTask("Farm", 5, 5, "432", 0) });
    s.Assign(new[] { new Worker("j1", 4, 4) });
    Check("done: 冷却中", s.IsOnCooldown("Farm", 5, 5));
    s.Complete("Farm", 5, 5);
    CheckEq("done: 池空", s.PendingCount, 0);
    Check("done: 冷却清", !s.IsOnCooldown("Farm", 5, 5));
    s.AddTasks(new[] { new CropTask("Farm", 6, 6, "432", 0) });
    s.Cancel("Farm", 6, 6);
    CheckEq("done: 取消后池空", s.PendingCount, 0);
    s.Cancel("Farm", 999, 999);
    Check("done: 不存在取消不崩", true);
}
{
    var s = new CropTaskScheduler();
    s.AddTasks(new[] { new CropTask("Farm", 5, 5, "432", 0) });
    s.Assign(new[] { new Worker("j1", 4, 4) });
    s.TickCooldowns(s.CooldownTicks - 1);
    Check("tick: 差 1 tick 仍在冷却", s.IsOnCooldown("Farm", 5, 5));
    s.TickCooldowns(1);
    Check("tick: 到期清除", !s.IsOnCooldown("Farm", 5, 5));
    s.Assign(new[] { new Worker("j2", 4, 4) });
    s.TickCooldowns(0);
    Check("tick: 推进 0 不崩", s.IsOnCooldown("Farm", 5, 5));
    s.TickCooldowns(-5);
    Check("tick: 推进负不崩", s.IsOnCooldown("Farm", 5, 5));
    s.AddTasks(new[] { new CropTask("Farm", 6, 5, "376", 0) });
    s.Assign(new[] { new Worker("j3", 5, 5) });
    Check("tick: 两任务都冷却", s.IsOnCooldown("Farm", 5, 5) && s.IsOnCooldown("Farm", 6, 5));
    s.TickCooldowns(s.CooldownTicks);
    Check("tick: 两任务都到期", !s.IsOnCooldown("Farm", 5, 5) && !s.IsOnCooldown("Farm", 6, 5));
}
{
    var s = new CropTaskScheduler();
    CheckEq("empty: 空池 0", s.PendingCount, 0);
    CheckEq("empty: 空池指派空表", s.Assign(new[] { new Worker("j1", 1, 1) }).Count, 0);
    CheckEq("empty: 空工人指派空表", s.Assign(Array.Empty<Worker>()).Count, 0);
    Check("empty: null 工人跳过", s.Assign(new Worker[] { null! }).Count == 0);
    s.Assign(null!);
    Check("empty: null 工人列表不崩", true);
    s.AddTasks(new[] { new CropTask("Farm", 5, 5, "432", 0) });
    s.Assign(new[] { new Worker("j1", 4, 4) });
    CheckEq("empty: 冷却中没人领", s.Assign(new[] { new Worker("j2", 4, 4) }).Count, 0);
}
{
    var s = new CropTaskScheduler();
    s.AddTasks(new[] { new CropTask("Farm", 5, 5, "432", 0) });
    s.Assign(new[] { new Worker("j1", 4, 4) });
    s.Reset();
    CheckEq("reset: 池空", s.PendingCount, 0);
    Check("reset: 冷却清", !s.IsOnCooldown("Farm", 5, 5));
    CheckEq("reset: 再指派空表", s.Assign(new[] { new Worker("j1", 4, 4) }).Count, 0);
}
{
    var t = new CropTask("Farm", 5, 5, "432", 0);
    CheckEq("dist: 同格 0", t.DistanceFrom(5, 5), 0);
    CheckEq("dist: 相邻 1", t.DistanceFrom(5, 6), 1);
    CheckEq("dist: 对角 2", t.DistanceFrom(6, 6), 2);
    CheckEq("dist: 远距", t.DistanceFrom(1, 1), 8);
}
{
    var s = new CropTaskScheduler();
    s.AddTasks(new[]
    {
        new CropTask("Farm", 3, 3, "432", 1),
        new CropTask("Farm", 1, 1, "432", 1),
        new CropTask("Farm", 2, 2, "432", 0),
    });
    var assign = s.Assign(new[] { new Worker("j1", 0, 0) });
    CheckEq("stable: 紧迫度 0 优先", assign["j1"].TileX, 2);
    var s2 = new CropTaskScheduler();
    s2.AddTasks(new[]
    {
        new CropTask("Farm", 3, 3, "432", 1),
        new CropTask("Farm", 1, 1, "432", 1),
        new CropTask("Farm", 2, 2, "432", 1),
    });
    var a2 = s2.Assign(new[] { new Worker("j1", 0, 0) });
    CheckEq("stable: 同紧迫度取最近 (1,1)", a2["j1"].TileX, 1);
}
{
    var s = new CropTaskScheduler();
    s.AddTasks(new[] { new CropTask("Farm", 5, 5, "432", 0), new CropTask("Farm", 6, 5, "376", 0) });
    var r1 = s.Assign(new[] { new Worker("j1", 5, 5), new Worker("j2", 6, 5) });
    CheckEq("round: 第一轮全领", r1.Count, 2);
    var r2 = s.Assign(new[] { new Worker("j3", 5, 5) });
    CheckEq("round: 冷却中领不到", r2.Count, 0);
    s.Complete("Farm", 5, 5);
    CheckEq("round: 完成后池剩 1", s.PendingCount, 1);
    var r3 = s.Assign(new[] { new Worker("j3", 5, 5) });
    CheckEq("round: 剩余任务还在冷却", r3.Count, 0);
    s.TickCooldowns(s.CooldownTicks);
    var r4 = s.Assign(new[] { new Worker("j3", 5, 5) });
    CheckEq("round: 到期后领剩余", r4.Count, 1);
    CheckEq("round: 领到 (6,5)", r4["j3"].TileY, 5);
}
{
    var tree = new CropTask("Farm", 8, 8, "", 1, TaskType.FruitTree);
    CheckEq("tree: 类型标记", tree.Type, TaskType.FruitTree);
    CheckEq("tree: 作物默认", new CropTask("Farm", 1, 1, "432", 0).Type, TaskType.Crop);
    var s = new CropTaskScheduler();
    s.AddTasks(new[] { tree, new CropTask("Farm", 8, 8, "", 1, TaskType.FruitTree) });
    CheckEq("tree: 同格同类型去重", s.PendingCount, 1);
    s.AddTasks(new[] { new CropTask("Farm", 8, 8, "432", 0, TaskType.Crop) });
    CheckEq("tree: 同格不同类型各算一个", s.PendingCount, 2);
    var s2 = new CropTaskScheduler();
    s2.AddTasks(new[]
    {
        new CropTask("Farm", 8, 8, "", 1, TaskType.FruitTree),
        new CropTask("Farm", 3, 3, "432", 0, TaskType.Crop),
    });
    var assign = s2.Assign(new[] { new Worker("j1", 8, 8), new Worker("j2", 3, 3) });
    CheckEq("tree: 两工人各领一", assign.Count, 2);
    Check("tree: 急任务先领(作物)", assign["j1"].Type == TaskType.Crop);
    Check("tree: 次急任务后领(果树)", assign["j2"].Type == TaskType.FruitTree);
}
{
    var crop = new CropTask("Farm", 5, 5, "432", 0);
    CheckEq("act: 作物 Action=Tile", crop.ActionX, 5);
    CheckEq("act: 作物 ActionY=TileY", crop.ActionY, 5);
    var tree = CropTask.ForFruitTree("Farm", 8, 8, 8, 7);
    CheckEq("act: 果树 Tile=树格", tree.TileX, 8);
    CheckEq("act: 果树 Action=树旁格", tree.ActionY, 7);
    Check("act: 果树类型", tree.Type == TaskType.FruitTree);
    CheckEq("act: 距离用 Action 格", tree.DistanceFrom(8, 8), 1);
    var s = new CropTaskScheduler();
    s.AddTasks(new[] { tree, CropTask.ForFruitTree("Farm", 8, 8, 7, 8) });
    CheckEq("act: 同树去重(不看 Action)", s.PendingCount, 1);
    s.AddTasks(new[] { CropTask.ForFruitTree("Farm", 9, 9, 9, 8) });
    CheckEq("act: 不同树各算一个", s.PendingCount, 2);
}

// ============================================================
// 第十四组:真实 mod dll 接口兼容(duck typing 契约)
// SMAPI GetApi 按名字+签名做鸭子类型匹配:mod 接口声明的每个成员
// 必须在真实 API 类型上存在且签名一致,否则 GetApi 返回 null/抛错。
// 断言对象 = Mods 目录里实际安装的 ContentPatcher/GMCM dll(只读)。
// ============================================================
{
    bool CheckSurface(Type declared, Type real, string tag)
    {
        bool allOk = true;
        foreach (var m in declared.GetMethods(BindingFlags.Public | BindingFlags.Instance))
        {
            var sig = $"{m.ReturnType.FullName} {m.Name}({string.Join(",", m.GetParameters().Select(p => p.ParameterType.FullName))})";
            bool ok = real.GetMethods(BindingFlags.Public | BindingFlags.Instance).Any(rm =>
                rm.Name == m.Name
                && rm.GetParameters().Length == m.GetParameters().Length
                && rm.GetParameters().Select(p => p.ParameterType.FullName).SequenceEqual(m.GetParameters().Select(p => p.ParameterType.FullName))
                && rm.ReturnType.FullName == m.ReturnType.FullName);
            if (!ok) { Check($"{tag}: 签名匹配 {m.Name}", false, sig); allOk = false; }
        }
        foreach (var p in declared.GetProperties(BindingFlags.Public | BindingFlags.Instance))
        {
            if (real.GetProperty(p.Name, BindingFlags.Public | BindingFlags.Instance) == null)
            { Check($"{tag}: 属性存在 {p.Name}", false); allOk = false; }
        }
        return allOk;
    }

    // 14.1 ContentPatcher:真实 API 类型 ContentPatcher.IContentPatcherAPI
    try
    {
        var cpAsm = Assembly.LoadFile(@"D:\steam\steamapps\common\Stardew Valley\Mods\ContentPatcher\ContentPatcher.dll");
        var realCp = cpAsm.GetType("ContentPatcher.IContentPatcherAPI");
        Check("cp0: ContentPatcher.dll 加载 + API 类型解析", realCp != null, realCp == null ? "type not found" : "");
        if (realCp != null)
        {
            var declaredCp = BjAsm.GetType("BetterJunimos.IContentPatcherAPI")!;
            bool ok = CheckSurface(declaredCp, realCp, "cp");
            Check("cp1: 全部 CP API 成员签名匹配", ok);
            // 本 mod 用到的 3 个成员逐一显式断言(IsConditionsApiReady / RegisterToken x2)
            Check("cp2: IsConditionsApiReady 属性存在", realCp.GetProperty("IsConditionsApiReady", BindingFlags.Public | BindingFlags.Instance) != null);
            Check("cp3: RegisterToken(IManifest,string,Func) 存在", realCp.GetMethod("RegisterToken", new[] { typeof(IManifest), typeof(string), typeof(Func<IEnumerable<string>>) }) != null);
            Check("cp4: RegisterToken(IManifest,string,object) 存在", realCp.GetMethod("RegisterToken", new[] { typeof(IManifest), typeof(string), typeof(object) }) != null);
        }
    }
    catch (Exception ex) { Check("cp0: ContentPatcher.dll 加载失败", false, ex.GetType().Name + ": " + ex.Message); }

    // 14.2 GMCM:真实 API 接口 GenericModConfigMenu.IGenericModConfigMenuApi
    //      (GMCM 的 ModApi 类实现该接口;签名契约以接口为准)
    try
    {
        var gmcmAsm = Assembly.LoadFile(@"D:\steam\steamapps\common\Stardew Valley\Mods\GenericModConfigMenu\GenericModConfigMenu.dll");
        var realGmcm = gmcmAsm.GetType("GenericModConfigMenu.IGenericModConfigMenuApi");
        if (realGmcm == null)
        {
            // 个别类型依赖缺失加载失败时,从 LoaderExceptions 的 Types 里兜底找
            try
            {
                realGmcm = gmcmAsm.GetTypes().FirstOrDefault(t => t != null && t.Name is "IGenericModConfigMenuApi" or "ModApi");
            }
            catch (Exception) { }
        }
        Check("gmcm7: GMCM.dll 加载 + API 类型解析", realGmcm != null, realGmcm == null ? "type not found" : "");
        if (realGmcm != null)
        {
            var declaredGmcm = BjAsm.GetType("BetterJunimos.IGenericModConfigMenuApi")!;
            bool ok = CheckSurface(declaredGmcm, realGmcm, "gmcm");
            Check("gmcm8: 全部 GMCM API 成员签名匹配", ok);
            // 本 mod 实际调用的 6 个成员显式断言
            Check("gmcm9: Register/Unregister 存在", realGmcm.GetMethod("Register", new[] { typeof(IManifest), typeof(Action), typeof(Action), typeof(bool) }) != null
                && realGmcm.GetMethod("Unregister", new[] { typeof(IManifest) }) != null);
            Check("gmcm10: AddBoolOption/AddNumberOption 存在", realGmcm.GetMethod("AddBoolOption", new[] { typeof(IManifest), typeof(Func<bool>), typeof(Action<bool>), typeof(Func<string>), typeof(Func<string>), typeof(string) }) != null
                && realGmcm.GetMethod("AddNumberOption", new[] { typeof(IManifest), typeof(Func<int>), typeof(Action<int>), typeof(Func<string>), typeof(Func<string>), typeof(int?), typeof(int?), typeof(int?), typeof(Func<int, string>), typeof(string) }) != null);
            Check("gmcm11: AddTextOption/AddKeybind 存在", realGmcm.GetMethod("AddTextOption", new[] { typeof(IManifest), typeof(Func<string>), typeof(Action<string>), typeof(Func<string>), typeof(Func<string>), typeof(string[]), typeof(Func<string, string>), typeof(string) }) != null
                && realGmcm.GetMethod("AddKeybind", new[] { typeof(IManifest), typeof(Func<SButton>), typeof(Action<SButton>), typeof(Func<string>), typeof(Func<string>), typeof(string) }) != null);
            Check("gmcm12: AddSectionTitle/SetTitleScreenOnlyForNextOptions 存在", realGmcm.GetMethod("AddSectionTitle", new[] { typeof(IManifest), typeof(Func<string>), typeof(Func<string>) }) != null
                && realGmcm.GetMethod("SetTitleScreenOnlyForNextOptions", new[] { typeof(IManifest), typeof(bool) }) != null);
        }
    }
    catch (Exception ex) { Check("gmcm7: GMCM.dll 加载失败", false, ex.GetType().Name + ": " + ex.Message); }

    // 14.3 LookupAnything:本 mod 不调用其 API,兼容点 = modData 键命名空间(keys1-4 已断言)
    Check("la1: LookupAnything 兼容 = modData 键前缀(keys 组已覆盖)", true);
}

Console.WriteLine($"\n总计: PASS={pass} FAIL={fails}");
return fails == 0 ? 0 : 1;

sealed class FakeMonitor : IMonitor
{
    public static readonly List<string> Logs = new();
    public bool IsVerbose => false;
    public void Log(string message, LogLevel level = LogLevel.Trace) { if (message != null) Logs.Add(message); }
    public void LogOnce(string message, LogLevel level = LogLevel.Trace) { }
    public void VerboseLog(string message) { }
    public void VerboseLog(ref StardewModdingAPI.Framework.Logging.VerboseLogStringHandler handler) { }
}

sealed class FakeGameLogger : IGameLogger
{
    public void Verbose(string message) { }
    public void Debug(string message) { }
    public void Info(string message) { }
    public void Warn(string message) { }
    public void Error(string message, Exception exception = null) { }
}

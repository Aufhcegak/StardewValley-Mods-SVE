using AnimalBarn;
using xTile;

int failures = 0;
void Check(string name, bool cond)
{
    Console.WriteLine((cond ? "PASS " : "FAIL ") + name);
    if (!cond) failures++;
}

// --- AnimalLedger 测试 ---
var ledger = new AnimalLedger { Capacity = 100 };

// 1. 容量上限
for (int i = 0; i < 100; i++)
    Check($"add {i}", ledger.TryAdd(new LedgerAnimal { Room = RoomType.Chicken, TypeKey = "White Chicken" }));
Check("full at 100", ledger.IsFull);
Check("101st rejected", !ledger.TryAdd(new LedgerAnimal { Room = RoomType.Chicken }));

// 2. 可见数量封顶 30
Check("visible capped at 30", ledger.GetVisible().Count == 30);

// 3. 结算:成年动物产产品,幼崽只成长
var adult = new LedgerAnimal { Room = RoomType.Chicken, AgeDays = 10, Happiness = 200, Fullness = 0, DaysSinceProduce = 1 };
var baby = new LedgerAnimal { Room = RoomType.Chicken, AgeDays = 1 };
var l2 = new AnimalLedger { Capacity = 10 };
l2.TryAdd(adult);
l2.TryAdd(baby);
var hay = l2.SettleDay(new SettleContext(6, 20), hayAvailable: 100);
Check("adult produces", adult.ProduceCount == 1);
Check("adult got hay", adult.Fullness == 255);
Check("adult friendship grew", adult.Friendship == 6);
Check("baby aged", baby.AgeDays == 2);
Check("baby no produce", baby.ProduceCount == 0);
Check("hay consumed 1", hay.HayConsumed == 1);

// 4. 没干草:成年掉好感不产
var hungry = new LedgerAnimal { Room = RoomType.Chicken, AgeDays = 10, Happiness = 200, Fullness = 0, DaysSinceProduce = 1, Friendship = 100 };
var l3 = new AnimalLedger { Capacity = 10 };
l3.TryAdd(hungry);
var hay2 = l3.SettleDay(new SettleContext(6, 20), hayAvailable: 0);
Check("hungry no produce", hungry.ProduceCount == 0);
Check("hungry loses friendship", hungry.Friendship == 80);
Check("hungry loses happiness", hungry.Happiness == 100);
Check("hay consumed 0", hay2.HayConsumed == 0);
Check("hungry count 1", hay2.HungryAdults == 1);

// 5. 产品入库
Check("produce buffered", l2.ProduceStacks.ContainsKey("(O)176|0") && l2.ProduceStacks["(O)176|0"] == 1);

// 6. 生产间隔:鸡每天产,鸭 2 天
var duck = new LedgerAnimal { Room = RoomType.Duck, AgeDays = 10, Happiness = 200, Fullness = 0, DaysSinceProduce = 1 };
var l4 = new AnimalLedger { Capacity = 10 };
l4.TryAdd(duck);
l4.SettleDay(new SettleContext(6, 20), 100);
Check("duck not produce day1", duck.ProduceCount == 0);
l4.SettleDay(new SettleContext(6, 20), 100);
Check("duck produces day2", duck.ProduceCount == 1);

// 7. 饱食度每日重置(2026-08-11 修复:台账动物一夜饥饿模拟,每天耗 1 份草)
//    原版机制:FarmAnimal.cs:1112 每晚 fullness=0 → 每天每只成年动物都需要 1 份干草。
var full = new LedgerAnimal { Room = RoomType.Chicken, AgeDays = 10, Happiness = 200, Fullness = 255, DaysSinceProduce = 0, Friendship = 0 };
var l5 = new AnimalLedger { Capacity = 10 };
l5.TryAdd(full);
var hayFull = l5.SettleDay(new SettleContext(6, 20), hayAvailable: 0);
Check("full adult resets to hungry at day start", hayFull.HungryAdults == 1);
Check("full adult no hay: stays hungry", hayFull.HayConsumed == 0 && full.Fullness == 0);
// 多日回归:喂过的动物第二天仍需 1 份草(修复前永远不饿=免费养殖 bug)
var l5b = new AnimalLedger { Capacity = 10 };
var fed = new LedgerAnimal { Room = RoomType.Chicken, AgeDays = 10, Happiness = 200, Fullness = 0, DaysSinceProduce = 1 };
l5b.TryAdd(fed);
Check("fed day1 consumes 1 hay", l5b.SettleDay(new SettleContext(6, 20), hayAvailable: 100).HayConsumed == 1);
Check("fed day2 consumes 1 hay again", l5b.SettleDay(new SettleContext(6, 20), hayAvailable: 100).HayConsumed == 1);
Check("fed day10 still consumes 1 hay", l5b.SettleDay(new SettleContext(6, 20), hayAvailable: 100).HayConsumed == 1);
Check("fed after 10 days still full when fed", fed.Fullness == 255);

// 8. 干草不足:按台账顺序喂,先到的吃饱,后到的挨饿
var a1 = new LedgerAnimal { Room = RoomType.Chicken, AgeDays = 10, Happiness = 200, Fullness = 0, DaysSinceProduce = 1 };
var a2 = new LedgerAnimal { Room = RoomType.Chicken, AgeDays = 10, Happiness = 200, Fullness = 0, DaysSinceProduce = 1, Friendship = 100 };
var l6 = new AnimalLedger { Capacity = 10 };
l6.TryAdd(a1);
l6.TryAdd(a2);
var hayShort = l6.SettleDay(new SettleContext(6, 20), hayAvailable: 1);
Check("short hay: 1 consumed", hayShort.HayConsumed == 1);
Check("short hay: 1 hungry left", hayShort.HungryAdults == 1);

// 8b. 实体动物跳过(双结算防护):excludeIds 里的动物不产/不耗草/不动
var ex1 = new LedgerAnimal { Id = 9001, Room = RoomType.Chicken, AgeDays = 10, Happiness = 200, Fullness = 0, DaysSinceProduce = 3, Friendship = 50 };
var ex2 = new LedgerAnimal { Id = 9002, Room = RoomType.Chicken, AgeDays = 10, Happiness = 200, Fullness = 0, DaysSinceProduce = 3, Friendship = 50 };
var l7 = new AnimalLedger { Capacity = 10 };
l7.TryAdd(ex1);
l7.TryAdd(ex2);
var hayEx = l7.SettleDay(new SettleContext(6, 20), hayAvailable: 100, excludeIds: new HashSet<long> { 9001 });
Check("excluded animal: no hay consumed for it", hayEx.HayConsumed == 1);          // 只有 9002 耗草
Check("excluded animal: not produced", ex1.ProduceCount == 0 && ex1.DaysSinceProduce == 3);  // 9001 完全没动
Check("excluded animal: no friendship gain", ex1.Friendship == 50);
Check("included animal: still settles", ex2.Fullness == 255 && ex2.Friendship > 50);
Check("short hay: first fed", a1.Fullness == 255 && a1.Friendship == 6);
Check("short hay: second hungry", a2.Fullness == 0 && a2.Friendship == 80 && a2.Happiness == 100);
Check("short hay: only fed one produces", l6.ProduceCount == 1 && a1.ProduceCount == 1 && a2.ProduceCount == 0);

// --- 星级判定回归(2026-08-05 修复:台账产物不再硬编码 0 星) ---
// 原版公式(FarmAnimal.cs:1034-1053):num4 = 好感/1000 - (1 - 心情/225);
// ⚠️ 本 mod 在结算时先加心情增益再掷质量(与"原版+自动抚摸机"语义一致:
//    自动抚摸机白天 +心情 → 次日夜里质量掷骰用加后的心情)。
// 确定性:同一天(DaySeed 相同)同一只动物结算多次,结果完全一致(联机同步/防双结算刷星)。

// 9. 好感 300+心情 200 的动物会出银/金(不再全是 0 星)
//    (加增益后心情=220 → num4 = 0.3 - (1-220/225) = 0.278 → 金/银各 13.9%、普通 72%)
{
    int silver = 0, gold = 0, iridium = 0, normal = 0;
    for (int i = 0; i < 1000; i++)
    {
        var a9 = new LedgerAnimal { Id = 50000 + i, Room = RoomType.Chicken, AgeDays = 10, Happiness = 200, Fullness = 255, DaysSinceProduce = 1, Friendship = 300 };
        var lg9 = new AnimalLedger { Capacity = 500 };
        lg9.TryAdd(a9);
        lg9.SettleDay(new SettleContext(6, 20, DaySeed: 1), hayAvailable: 100);
        int q = lg9.ProduceStacks.ContainsKey("(O)176|1") ? 1 : lg9.ProduceStacks.ContainsKey("(O)176|2") ? 2 : lg9.ProduceStacks.ContainsKey("(O)176|4") ? 4 : 0;
        if (q == 1) silver++;
        else if (q == 2) gold++;
        else if (q == 4) iridium++;
        else normal++;
    }
    Check("QUAL: 好感300 心情200 → 有银星产出(非全0星)", silver > 30);
    Check("QUAL: 好感300 心情200 → 有金星产出(非全0星)", gold > 30);
    Check("QUAL: 好感300 心情200 → 大多数还是普通(原版概率)", normal > silver + gold + iridium);
    Check("QUAL: 好感300 心情200 → 不出铱星(需要好感近满)", iridium == 0);
}

// 10. 确定性:同一天同参数动物(同 Id/同种子)多次结算 → 星级完全一致
//    (防双结算刷星/联机不同步)。用全新实例,避免复用同一只导致结算后不再产。
{
    var mk = () => new LedgerAnimal { Id = 77777, Room = RoomType.Chicken, AgeDays = 10, Happiness = 255, Fullness = 255, DaysSinceProduce = 1, Friendship = 800 };
    int Qual(LedgerAnimal a)
    {
        var lg = new AnimalLedger { Capacity = 10 };
        lg.TryAdd(a);
        lg.SettleDay(new SettleContext(6, 20, DaySeed: 42), 100);
        string? k = lg.ProduceStacks.Keys.FirstOrDefault(kk => kk.StartsWith("(O)176"));
        if (k == null) return -1;
        var parts = k.Split('|');
        return parts.Length == 2 && int.TryParse(parts[1], out var v) ? v : -1;
    }
    int q1 = Qual(mk()), q2 = Qual(mk()), q3 = Qual(mk());
    Check("DETERM: 同一天同动物 3 次结算星级一致", q1 == q2 && q2 == q3 && q1 >= 0);
}

// 11. 不同天(DaySeed 不同)星级可变(不会永远同一星)
{
    var qs = new HashSet<int>();
    for (int seed = 0; seed < 50; seed++)
    {
        var a11 = new LedgerAnimal { Id = 88888, Room = RoomType.Chicken, AgeDays = 10, Happiness = 255, Fullness = 255, DaysSinceProduce = 1, Friendship = 800 };
        var lg11 = new AnimalLedger { Capacity = 10 };
        lg11.TryAdd(a11);
        lg11.SettleDay(new SettleContext(6, 20, DaySeed: seed), 100);
        int q = lg11.ProduceStacks.Keys.FirstOrDefault(k => k.StartsWith("(O)176"))?.Split('|')[^1] is { } s && int.TryParse(s, out var v) ? v : 0;
        qs.Add(q);
    }
    Check("DETERM: 不同天星级有变化(不会永远同一星)", qs.Count >= 2);
}

// 12. 好感 1000 + 心情 255 → 出铱星(原版 num4 = 1 - (1-255/225) = 1.13 > 1 → 铱≈57%)
//    (原版公式特性:num4>=0.95 时铱"吞掉"金 → 金≈0,银被铱挤到≈43% —— 真实行为,不是 bug)
{
    int irid = 0;
    for (int i = 0; i < 500; i++)
    {
        var a12 = new LedgerAnimal { Id = 70000 + i, Room = RoomType.Chicken, AgeDays = 10, Happiness = 255, Fullness = 255, DaysSinceProduce = 1, Friendship = 1000 };
        var lg12 = new AnimalLedger { Capacity = 500 };
        lg12.TryAdd(a12);
        lg12.SettleDay(new SettleContext(6, 20, DaySeed: 1), 100);
        if (lg12.ProduceStacks.ContainsKey("(O)176|4")) irid++;
    }
    Check("QUAL: 好感1000 心情255 → 出铱星(原版 num4>1 铱≈57%)", irid > 200);
}

// --- UpgradeSystem 测试 ---
Check("unlock chicken lvl1", UpgradeSystem.IsUnlocked(RoomType.Chicken, 1));
Check("no pig lvl1", !UpgradeSystem.IsUnlocked(RoomType.Pig, 1));
Check("pig lvl2", UpgradeSystem.IsUnlocked(RoomType.Pig, 2));
Check("no cow lvl2", !UpgradeSystem.IsUnlocked(RoomType.Cow, 2));
Check("cow lvl3", UpgradeSystem.IsUnlocked(RoomType.Cow, 3));
Check("duck lvl4", UpgradeSystem.IsUnlocked(RoomType.Duck, 4));
Check("rabbit lvl4", UpgradeSystem.IsUnlocked(RoomType.Rabbit, 4));
Check("no duck lvl3", !UpgradeSystem.IsUnlocked(RoomType.Duck, 3));
Check("dino lvl5", UpgradeSystem.IsUnlocked(RoomType.Dinosaur, 5));
Check("ostrich lvl5", UpgradeSystem.IsUnlocked(RoomType.Ostrich, 5));
Check("sheep lvl5", UpgradeSystem.IsUnlocked(RoomType.Sheep, 5));
Check("goat lvl5", UpgradeSystem.IsUnlocked(RoomType.Goat, 5));
Check("no dino lvl4", !UpgradeSystem.IsUnlocked(RoomType.Dinosaur, 4));
Check("chicken cap 600", UpgradeSystem.CapacityAt(RoomType.Chicken, 5) == 600);
Check("chicken cap 100", UpgradeSystem.CapacityAt(RoomType.Chicken, 0) == 100);
Check("pig cap 90", UpgradeSystem.CapacityAt(RoomType.Pig, 5) == 90);
Check("rabbit cap 300", UpgradeSystem.CapacityAt(RoomType.Rabbit, 5) == 300);
Check("dino cap 60", UpgradeSystem.CapacityAt(RoomType.Dinosaur, 5) == 60);
Check("ostrich cap 70", UpgradeSystem.CapacityAt(RoomType.Ostrich, 5) == 70);
Check("ostrich cap clamp", UpgradeSystem.CapacityAt(RoomType.Ostrich, 9) == 70);
Check("goat cap 90", UpgradeSystem.CapacityAt(RoomType.Goat, 5) == 90);
Check("friendship lvl1", UpgradeSystem.FriendshipGainAt(1) == 6);
Check("friendship lvl3", UpgradeSystem.FriendshipGainAt(3) == 9);

// --- RoomDefinitions:9 种动物各一间房(羊/山羊已分开),RoomFor 全 1:1(兼容旧存档) ---
Check("RoomFor sheep -> sheep house", RoomDefinitions.RoomFor(RoomType.Sheep) == RoomType.Sheep);
Check("RoomFor goat -> goat house", RoomDefinitions.RoomFor(RoomType.Goat) == RoomType.Goat);
Check("RoomFor chicken 1:1", RoomDefinitions.RoomFor(RoomType.Chicken) == RoomType.Chicken);
Check("RoomFor cow 1:1", RoomDefinitions.RoomFor(RoomType.Cow) == RoomType.Cow);
Check("Get(sheep) via RoomFor no-throw", RoomDefinitions.Get(RoomDefinitions.RoomFor(RoomType.Sheep)).DisplayName == "养羊场");
Check("RoomDefinitions has 9 rooms", RoomDefinitions.All.Count == 9);
Check("catalog has 9 animals", FarmAnimalCatalog.All.Length == 9);
Check("friendship lvl5", UpgradeSystem.FriendshipGainAt(5) == 12);
Check("friendship clamp low", UpgradeSystem.FriendshipGainAt(0) == 6);
Check("friendship clamp high", UpgradeSystem.FriendshipGainAt(99) == 12);

// --- SaveSerializer 往返(纯 JsonSerializer,不经 Building) ---
// 选项须与 SaveSerializer 一致(IncludeFields:本 mod 数据类均用公共字段)。
var serOpts = new System.Text.Json.JsonSerializerOptions { IncludeFields = true };
var sd = new BarnSaveData
{
    OverallLevel = 3,
    HayStock = 500,
    ProduceCount = 10,
};
sd.GlobalProduceStacks["(O)176"] = 10;
var room = sd.GetRoom(RoomType.Chicken);
room.UpgradeLevel = 2;
room.ProduceCount = 10;
room.ProduceStacks["(O)176"] = 5;
room.Animals.Add(new LedgerAnimal { Room = RoomType.Chicken, TypeKey = "White Chicken", AgeDays = 5, Friendship = 300, Happiness = 200, DaysSinceProduce = 1, ProduceCount = 2, OwnerId = 99 });
var json = System.Text.Json.JsonSerializer.Serialize(sd, serOpts);
var back = System.Text.Json.JsonSerializer.Deserialize<BarnSaveData>(json, serOpts)!;
Check("serialize level", back.OverallLevel == 3);
Check("serialize hay", back.HayStock == 500);
Check("serialize produce", back.ProduceCount == 10);
Check("serialize global stack", back.GlobalProduceStacks["(O)176"] == 10);
Check("serialize room exists", back.HasRoom(RoomType.Chicken));
Check("serialize room level", back.GetRoom(RoomType.Chicken).UpgradeLevel == 2);
Check("serialize room stack", back.GetRoom(RoomType.Chicken).ProduceStacks["(O)176"] == 5);
Check("serialize animal", back.GetRoom(RoomType.Chicken).Animals.Count == 1);
Check("serialize animal fields", back.GetRoom(RoomType.Chicken).Animals[0].Friendship == 300 && back.GetRoom(RoomType.Chicken).Animals[0].TypeKey == "White Chicken");
Check("serialize animal room enum", back.GetRoom(RoomType.Chicken).Animals[0].Room == RoomType.Chicken);

// --- AnimalLedger.FromRoom/SaveTo 往返 ---
var rs = new BarnSaveData.RoomSaveData { UpgradeLevel = 2 };
rs.Animals.Add(new LedgerAnimal { Room = RoomType.Chicken, TypeKey = "White Chicken", AgeDays = 5, Friendship = 300, Happiness = 200 });
rs.ProduceStacks["(O)176"] = 3;
var lg = AnimalLedger.FromRoom(rs);
Check("fromroom animals", lg.Animals.Count == 1);
Check("fromroom animal fields", lg.Animals[0].Friendship == 300 && lg.Animals[0].AgeDays == 5);
Check("fromroom stacks", lg.ProduceStacks["(O)176"] == 3);
lg.ProduceStacks["(O)176"] = 5;
lg.ProduceCount = 7;
lg.SaveTo(rs);
Check("saveto stacks", rs.ProduceStacks["(O)176"] == 5);
Check("saveto count", rs.ProduceCount == 7);
Check("saveto animals", rs.Animals.Count == 1 && rs.Animals[0].Friendship == 300);

// --- 取货"实际放入量"回归测试(原版 addItemToInventory 语义模拟器) ---
// 背景:2026-08-04 用户实测"进大门第 1 次取东西,弹背包已满 + 扣的给的不对"。
// 根因:旧算法靠 item.Stack 差值算放入量,但原版放进【空格】时 Stack 不减 → 算成 0。
// 以下用 AddItemSimulator(照抄 Farmer.cs:4277-4335 + Item.cs:504-523,主工程共享)先复现旧算法错误,
// 再验证新算法(数背包前后差)在全部场景精确。

// 场景 1【用户实测根因】背包没有同类物品(第 1 次取货)→ 物品进空格:
//   旧算法误判 0(实际放进了 5 个),新算法精确 5。
{
    var inv = new AddItemSimulator.FakeInventory();
    var item = new AddItemSimulator.FakeItem("(O)176", 0, 5);   // 5 个普通鸡蛋
    int oldCalc = AddItemSimulator.OldAddCounted(inv, item);
    Check("REG1 空格场景:旧算法误判0(实锤bug)", oldCalc == 0);
    Check("REG1 空格场景:新算法精确5", inv.CountOf("(O)176", 0) == 5);
    int newCalc = AddItemSimulator.NewAddCounted(inv, new AddItemSimulator.FakeItem("(O)176", 0, 5));
    Check("REG1 新算法(再放5)=5", newCalc == 5);
}

// 场景 2【部分合并】背包已有 3 个普通蛋(堆叠上限 999)→ 再放 10 个:
//   合并 3 → 剩余 7 进空格。新算法精确 10;旧算法:合并时 item.Stack 变 7(剩 7 进空格,Stack 不减)→ 算成 3。
{
    var inv = new AddItemSimulator.FakeInventory();
    inv.Slots[0] = new AddItemSimulator.FakeItem("(O)176", 0, 3);
    var item = new AddItemSimulator.FakeItem("(O)176", 0, 10);
    inv.AddItem(item);
    Check("REG2 部分合并:放满10", inv.CountOf("(O)176", 0) == 13);
    int newCalc = AddItemSimulator.NewAddCounted(inv, new AddItemSimulator.FakeItem("(O)176", 0, 10));
    Check("REG2 部分合并:新算法精确10", newCalc == 10);
}

// 场景 3【背包满】全部格子占用(无同类)→ 一个都放不进:
//   新旧算法都算 0(旧算法不误判,因为 item.Stack 未减 = 差值 0 = 实际放不进)。
{
    var inv = new AddItemSimulator.FakeInventory(2);
    inv.Slots[0] = new AddItemSimulator.FakeItem("(O)174", 0, 3);   // 别的物品占满
    inv.Slots[1] = new AddItemSimulator.FakeItem("(O)174", 0, 4);
    int oldCalc = AddItemSimulator.OldAddCounted(inv, new AddItemSimulator.FakeItem("(O)176", 0, 5));
    int newCalc = AddItemSimulator.NewAddCounted(inv, new AddItemSimulator.FakeItem("(O)176", 0, 5));
    Check("REG3 背包满:旧算法0", oldCalc == 0);
    Check("REG3 背包满:新算法0", newCalc == 0);
}

// 场景 4【同 ID 不同质量独立堆叠】背包已有普通蛋,取银星蛋:
//   不同质量不合并(原版 canStackWith),银星进空格。新算法按质量分开数 → 精确。
{
    var inv = new AddItemSimulator.FakeInventory();
    inv.Slots[0] = new AddItemSimulator.FakeItem("(O)176", 0, 8);
    int newCalc = AddItemSimulator.NewAddCounted(inv, new AddItemSimulator.FakeItem("(O)176", 1, 3));
    Check("REG4 不同质量分开:新算法精确3", newCalc == 3);
    Check("REG4 不同质量分开:普通8银3", inv.CountOf("(O)176", 0) == 8 && inv.CountOf("(O)176", 1) == 3);
}

// 场景 5【合并 + 剩余进空格(旧算法错得最离谱)】背包已有 998 个普通蛋(堆叠上限 999)+ 2 个空格,再放 5 个:
//   合并 1 个(998+1=999,上限) → 剩 4 个进空格(item.Stack 保持 4!)→ 实际放进 5 个。
//   旧算法:before=5, after(Stack)=4 → 算成 1(只算合并的 1 个,漏算进空格的 4 个)→ 仓库只扣 1、背包白得 4。
{
    var inv = new AddItemSimulator.FakeInventory(3);
    inv.Slots[0] = new AddItemSimulator.FakeItem("(O)176", 0, 998);
    var item = new AddItemSimulator.FakeItem("(O)176", 0, 5);
    int oldCalc = AddItemSimulator.OldAddCounted(inv, item);
    Check("REG5 合并+空格:旧算法误判1(实锤bug)", oldCalc == 1);
    Check("REG5 合并+空格:实际放进5(背包1003)", inv.CountOf("(O)176", 0) == 1003);   // 999(上限)+ 4(进空格)
    // 新算法:数背包前后差 → 精确 5
    inv.Slots[0] = new AddItemSimulator.FakeItem("(O)176", 0, 998);
    inv.Slots[1] = null;
    inv.Slots[2] = null;
    int newCalc = AddItemSimulator.NewAddCounted(inv, new AddItemSimulator.FakeItem("(O)176", 0, 5));
    Check("REG5 合并+空格:新算法精确5", newCalc == 5);
}

// --- S13 联机状态合并(主机权威,SyncStateLogic;原 MultiplayerSync.HandleWriteOp 分支的纯逻辑) ---
// 取货防刷蛋核心:主机只有 10 个,访客请求 100 → 只扣 10,绝不扣成负数(防重复请求超扣)
{
    var st = new BarnSaveData();
    var r = st.GetRoom(RoomType.Chicken);
    r.ProduceStacks[SyncStateLogic.ProduceKey("(O)176", 0)] = 10;
    r.ProduceCount = 10;
    int got = SyncStateLogic.RemoveProduce(st, "(O)176", 0, 100);
    Check("SYNC 库存不足:按实际扣10", got == 10);
    Check("SYNC 库存不足:堆叠清空", r.ProduceStacks.Count == 0);
    Check("SYNC 库存不足:计数不越界", r.ProduceCount == 0);
}
// 跨房汇总扣:鸡房 3 + 鸭房 2,取 4
{
    var st = new BarnSaveData();
    var chicken = st.GetRoom(RoomType.Chicken);
    chicken.ProduceStacks["(O)176|0"] = 3; chicken.ProduceCount = 3;
    var duckRoom = st.GetRoom(RoomType.Duck);
    duckRoom.ProduceStacks["(O)176|0"] = 2; duckRoom.ProduceCount = 2;
    int got = SyncStateLogic.RemoveProduce(st, "(O)176", 0, 4);
    Check("SYNC 跨房:实际扣4", got == 4);
    Check("SYNC 跨房:鸡房扣完清key", !chicken.ProduceStacks.ContainsKey("(O)176|0") && chicken.ProduceCount == 0);
    Check("SYNC 跨房:鸭房剩1", duckRoom.ProduceStacks["(O)176|0"] == 1 && duckRoom.ProduceCount == 1);
}
// 按星级独立扣(银/金星不受普通取货影响)
{
    var st = new BarnSaveData();
    var r = st.GetRoom(RoomType.Chicken);
    r.ProduceStacks["(O)176|0"] = 5; r.ProduceStacks["(O)176|2"] = 3; r.ProduceCount = 8;
    int got = SyncStateLogic.RemoveProduce(st, "(O)176", 0, 5);
    Check("SYNC 按星级:普通扣5清key", got == 5 && !r.ProduceStacks.ContainsKey("(O)176|0"));
    Check("SYNC 按星级:金星不动", r.ProduceStacks["(O)176|2"] == 3 && r.ProduceCount == 3);
}
// 精确取完 / 取 0 / 负数请求 / 不存在的物品
{
    var st = new BarnSaveData();
    var r = st.GetRoom(RoomType.Chicken);
    r.ProduceStacks["(O)176|0"] = 5; r.ProduceCount = 5;
    Check("SYNC 精确取完", SyncStateLogic.RemoveProduce(st, "(O)176", 0, 5) == 5 && r.ProduceCount == 0);
    Check("SYNC 取0", SyncStateLogic.RemoveProduce(st, "(O)176", 0, 0) == 0);
    Check("SYNC 负数请求", SyncStateLogic.RemoveProduce(st, "(O)176", 0, -3) == 0);
    Check("SYNC 不存在物品", SyncStateLogic.RemoveProduce(st, "(O)999", 0, 5) == 0);
}
// TakeAll:清空所有房间 + 全局
{
    var st = new BarnSaveData();
    var r = st.GetRoom(RoomType.Chicken);
    r.ProduceStacks["(O)176|0"] = 3; r.ProduceCount = 3;
    st.GlobalProduceStacks["(O)176|0"] = 9; st.ProduceCount = 9;
    SyncStateLogic.ApplyTakeAll(st);
    Check("SYNC TakeAll 清房间", r.ProduceStacks.Count == 0 && r.ProduceCount == 0);
    Check("SYNC TakeAll 清全局", st.GlobalProduceStacks.Count == 0 && st.ProduceCount == 0);
}
// 整体升级 1→5 封顶
{
    var st = new BarnSaveData { OverallLevel = 1 };
    SyncStateLogic.ApplyUpgradeOverall(st);
    Check("SYNC 整体升到2", st.OverallLevel == 2);
    SyncStateLogic.ApplyUpgradeOverall(st); SyncStateLogic.ApplyUpgradeOverall(st); SyncStateLogic.ApplyUpgradeOverall(st);
    Check("SYNC 整体升到5", st.OverallLevel == 5);
    SyncStateLogic.ApplyUpgradeOverall(st);
    Check("SYNC 满级不再升", st.OverallLevel == 5);
}
// 房间升级:0→5 封顶,非法参数拒绝
{
    var st = new BarnSaveData();
    Check("SYNC 房间0→1", SyncStateLogic.TryUpgradeRoom(st, nameof(RoomType.Chicken)) && st.GetRoom(RoomType.Chicken).UpgradeLevel == 1);
    for (int i = 0; i < 10; i++) SyncStateLogic.TryUpgradeRoom(st, nameof(RoomType.Chicken));
    Check("SYNC 房间封顶5", st.GetRoom(RoomType.Chicken).UpgradeLevel == 5 && !SyncStateLogic.TryUpgradeRoom(st, nameof(RoomType.Chicken)));
    Check("SYNC 非法参数", !SyncStateLogic.TryUpgradeRoom(st, "NotARoom"));
    Check("SYNC 其他房独立升级", SyncStateLogic.TryUpgradeRoom(st, nameof(RoomType.Pig)) && st.GetRoom(RoomType.Pig).UpgradeLevel == 1);
}
// 买动物:字段完整、容量截断、满房拒绝
{
    var st = new BarnSaveData();
    long next = 1000;
    int added = SyncStateLogic.AddAnimals(st, RoomType.Chicken, 3, 42, () => next++);
    var chickenRs = st.GetRoom(RoomType.Chicken);
    Check("SYNC 买3只", added == 3 && chickenRs.Animals.Count == 3);
    var a0 = chickenRs.Animals[0];
    Check("SYNC 新动物字段(成年/满饱/满心/周期满/归属)", a0.TypeKey == "White Chicken" && a0.AgeDays == 3 && a0.Happiness == 255 && a0.Fullness == 255 && a0.DaysSinceProduce == 1 && a0.ProduceCount == 0 && a0.OwnerId == 42 && a0.Id == 1000);
    int added2 = SyncStateLogic.AddAnimals(st, RoomType.Chicken, 200, 42, () => next++);   // 默认鸡房容量100 → 只能再进 97
    Check("SYNC 容量截断(200只→97)", added2 == 97 && chickenRs.Animals.Count == 100);
    Check("SYNC 满了不再买", SyncStateLogic.AddAnimals(st, RoomType.Chicken, 5, 42, () => next++) == 0);
    Check("SYNC 买0只", SyncStateLogic.AddAnimals(st, RoomType.Pig, 0, 42, () => next++) == 0);
}
// 干草库存增减(主机侧,负数按 0 防恶意扣库存)
{
    var st = new BarnSaveData { HayStock = 10 };
    SyncStateLogic.ApplyBuyHay(st, 5);
    Check("SYNC 买草+5", st.HayStock == 15);
    SyncStateLogic.ApplyDepositHay(st, 3);
    Check("SYNC 存草+3", st.HayStock == 18);
    SyncStateLogic.ApplyWithdrawHay(st, 20);
    Check("SYNC 取草截断0", st.HayStock == 0);
    SyncStateLogic.ApplyWithdrawHay(st, 1);
    Check("SYNC 取草不为负", st.HayStock == 0);
    SyncStateLogic.ApplyBuyHay(st, -5);
    Check("SYNC 负数进货不扣库存", st.HayStock == 0);
}

// --- S14 中枢菜单快照(HubSnapshotBuilder.Build:解锁态/容量/成本/刷新) ---
{
    var st = new BarnSaveData { OverallLevel = 1, HayStock = 42 };
    var snap = HubSnapshotBuilder.Build(st);
    Check("HUB lvl1 鸡房解锁", snap.Rooms.First(r => r.Room == RoomType.Chicken).Unlocked);
    Check("HUB lvl1 猪未解锁", !snap.Rooms.First(r => r.Room == RoomType.Pig).Unlocked);
    Check("HUB lvl1 牛未解锁", !snap.Rooms.First(r => r.Room == RoomType.Cow).Unlocked);
    Check("HUB lvl1 恐龙未解锁", !snap.Rooms.First(r => r.Room == RoomType.Dinosaur).Unlocked);
    Check("HUB lvl1 可整体升级(35000解锁猪)", snap.CanUpgradeOverall && snap.OverallUpgradeCost == 35000 && snap.OverallUpgradeUnlocks.Contains("养猪场"));
    Check("HUB 干草库存透传", snap.HayStock == 42);
    Check("HUB 房间数9", snap.Rooms.Count == 9);
    var c = st.GetRoom(RoomType.Chicken);
    c.UpgradeLevel = 2; c.ProduceCount = 7;
    c.Animals.Add(new LedgerAnimal { Room = RoomType.Chicken });
    var snap2 = HubSnapshotBuilder.Build(st);
    var cr = snap2.Rooms.First(r => r.Room == RoomType.Chicken);
    Check("HUB 鸡房容量=lvl2 300", cr.Capacity == 300);
    Check("HUB 鸡房数量", cr.Count == 1);
    Check("HUB 鸡房产品数", cr.ProduceCount == 7);
    Check("HUB 快照可变字段可刷新", (cr.Count = 5) == 5 && cr.Capacity == 300 && cr.ProduceCount == 7 && cr.UpgradeLevel == 2);
    var st5 = new BarnSaveData { OverallLevel = 5 };
    var snap5 = HubSnapshotBuilder.Build(st5);
    Check("HUB lvl5 全部解锁", snap5.Rooms.All(r => r.Unlocked));
    Check("HUB lvl5 不可升级(按钮消失)", !snap5.CanUpgradeOverall && snap5.OverallUpgradeCost == 0);
}

// --- S15 地图构建结构不变量(纯 xTile 构建,无头验证防穿墙/门洞/出口/喂食属性) ---
{
    var (mapS, backS, buildingsS, frontS, pathsS, alwaysFrontS, sheetS) = BarnMapRecipe.CreateMapShell(15, 11);
    Check("MAP 五层齐全", mapS.Layers.Count == 5 && mapS.GetLayer("Back") != null && mapS.GetLayer("Buildings") != null && mapS.GetLayer("Front") != null && mapS.GetLayer("Paths") != null && mapS.GetLayer("AlwaysFront") != null);
    Check("MAP 图层 tile 尺寸 64x64", backS.TileSize.Width == 64 && backS.TileSize.Height == 64);
    Check("MAP barn sheet 注册", mapS.GetTileSheet("barn") != null);
}
// 大堂 13x9:四边封死防穿墙、唯一门洞+门后墙、出口 warp → Farm、标记、AutoFeed
{
    var map = LobbyMapBuilder.BuildMap();
    var backL = map.GetLayer("Back"); var bL = map.GetLayer("Buildings");
    Check("LOBBY 尺寸13x9", LobbyMapBuilder.Width == 13 && LobbyMapBuilder.Height == 9 && backL.LayerWidth == 13 && backL.LayerHeight == 9);
    bool floorOk = true;
    for (int x = 0; x < 13; x++) for (int y = 0; y < 9; y++) if (backL.Tiles[x, y] == null) floorOk = false;
    Check("LOBBY 地板全覆盖", floorOk);
    bool sides = true, top = true, bottom = true;
    for (int y = 0; y < 9; y++) { if (bL.Tiles[0, y] == null) sides = false; if (bL.Tiles[12, y] == null) sides = false; }
    for (int x = 0; x < 13; x++) { if (bL.Tiles[x, 0] == null) top = false; if (x != 6 && bL.Tiles[x, 8] == null) bottom = false; }
    Check("LOBBY 左右整列封死", sides);
    Check("LOBBY 顶行封死", top);
    Check("LOBBY 底行只留门洞", bottom);
    Check("LOBBY 门洞可通行", bL.Tiles[6, 1] == null);
    Check("LOBBY 门洞后是墙(防踩空)", bL.Tiles[5, 1] != null);
    Check("LOBBY 无AutoFeed(防原版抽筒仓草)", !map.Properties.ContainsKey("AutoFeed"));
    Check("LOBBY warp→Farm", map.Properties.TryGetValue("Warp", out var w) && w == "6 8 Farm 0 0");
    Check("LOBBY 养殖场标记", map.Properties.ContainsKey("xiepe.AnimalBarn") && map.Properties.ContainsKey("xiepe.AnimalBarn.Lobby"));
}
// 门厅 11x9:终端 tile、门洞、底部门、warp、标记
{
    var map = HallMapBuilder.BuildMap();
    var backH = map.GetLayer("Back"); var bH = map.GetLayer("Buildings");
    Check("HALL 尺寸11x9", HallMapBuilder.Width == 11 && HallMapBuilder.Height == 9 && backH.LayerWidth == 11);
    Check("HALL 终端tile(5,4)", HallMapBuilder.TerminalTile.X == 5 && HallMapBuilder.TerminalTile.Y == 4 && HallMapBuilder.IsTerminalTile(5, 4) && !HallMapBuilder.IsTerminalTile(4, 4));
    Check("HALL 门洞可通行", bH.Tiles[5, 1] == null);
    bool hallBottom = true;
    for (int x = 0; x < 11; x++) if (x != 5 && bH.Tiles[x, 8] == null) hallBottom = false;
    Check("HALL 底行只留门洞", hallBottom);
    Check("HALL 无AutoFeed(防原版抽筒仓草)", !map.Properties.ContainsKey("AutoFeed"));
    Check("HALL warp→Farm", map.Properties.TryGetValue("Warp", out var hw) && hw == "5 8 Farm 0 0");
    Check("HALL 门厅标记", map.Properties.ContainsKey("xiepe.AnimalBarn.Hall"));
}
// 9 个房间:尺寸、门洞、封边、干草槽 Trough、AutoFeed、ProduceArea、warp、RoomType 标记、确定性
{
    foreach (var rt in Enum.GetValues<RoomType>())
    {
        var map = RoomMapBuilder.BuildRoomMap(rt);
        var backR = map.GetLayer("Back"); var bR = map.GetLayer("Buildings");
        Check($"ROOM {rt}: 尺寸15x11", backR.LayerWidth == 15 && backR.LayerHeight == 11);
        Check($"ROOM {rt}: 门洞可通行", bR.Tiles[7, 1] == null);
        bool sealed2 = true;
        for (int y = 0; y < 11; y++) { if (bR.Tiles[0, y] == null) sealed2 = false; if (bR.Tiles[14, y] == null) sealed2 = false; }
        for (int x = 0; x < 15; x++) if (x != 7 && bR.Tiles[x, 10] == null) sealed2 = false;
        Check($"ROOM {rt}: 左右+底边封死", sealed2);
        bool troughOk = true;
        for (int x = 2; x <= 5; x++) if (backR.Tiles[x, 3]?.Properties.TryGetValue("Trough", out var tv) != true || tv != "T") troughOk = false;
        for (int x = 9; x <= 12; x++) if (backR.Tiles[x, 3]?.Properties.TryGetValue("Trough", out var tv) != true || tv != "T") troughOk = false;
        Check($"ROOM {rt}: 干草槽Trough(全宽除走道)", troughOk);
        Check($"ROOM {rt}: 无AutoFeed(喂食走中枢干草,不抽筒仓)", !map.Properties.ContainsKey("AutoFeed"));
        Check($"ROOM {rt}: ProduceArea", map.Properties.TryGetValue("ProduceArea", out var pa) && pa == "2 3 11 6");
        Check($"ROOM {rt}: warp→Farm", map.Properties.TryGetValue("Warp", out var rw) && rw == "7 10 Farm 0 0");
        Check($"ROOM {rt}: RoomType标记", map.Properties.TryGetValue("xiepe.AnimalBarn.RoomType", out var rp) && rp == rt.ToString());
        // 确定性:同房两次构建 Back 层完全一致(联机/重建不闪变)
        var map2 = RoomMapBuilder.BuildRoomMap(rt);
        var back2 = map2.GetLayer("Back");
        bool same = true;
        for (int x = 0; x < 15; x++) for (int y = 0; y < 11; y++)
            if (backR.Tiles[x, y]?.TileIndex != back2.Tiles[x, y]?.TileIndex) same = false;
        Check($"ROOM {rt}: 构建确定性", same);
    }
}

// --- S16 边界用例 ---
// 0 动物结算:不耗草、无产物、不崩溃
{
    var lg0 = new AnimalLedger { Capacity = 10 };
    var r0 = lg0.SettleDay(new SettleContext(6, 20), 100);
    Check("EDGE 0动物:不耗草不饿", r0.HayConsumed == 0 && r0.HungryAdults == 0);
    Check("EDGE 0动物:无产物", lg0.ProduceCount == 0 && lg0.ProduceStacks.Count == 0);
}
// 重复结算:实体排除(防双结算防护)时零变化;无防护时台账同一天两次确实双产(防护职责在调用方:已创建房间跳过)
{
    var dup = new LedgerAnimal { Id = 123, Room = RoomType.Chicken, AgeDays = 10, Happiness = 200, Fullness = 0, DaysSinceProduce = 1, Friendship = 50 };
    var lgd = new AnimalLedger { Capacity = 10 };
    lgd.TryAdd(dup);
    var ex = new HashSet<long> { 123 };
    var r1 = lgd.SettleDay(new SettleContext(6, 20), 100, ex);
    var r2 = lgd.SettleDay(new SettleContext(6, 20), 100, ex);
    Check("EDGE 重复结算(实体排除):零变化", r1.HayConsumed == 0 && r2.HayConsumed == 0 && dup.ProduceCount == 0 && dup.DaysSinceProduce == 1 && dup.Friendship == 50 && dup.Fullness == 0 && lgd.ProduceStacks.Count == 0);
    var twice = new LedgerAnimal { Id = 124, Room = RoomType.Chicken, AgeDays = 10, Happiness = 200, Fullness = 0, DaysSinceProduce = 1 };
    var lgt = new AnimalLedger { Capacity = 10 };
    lgt.TryAdd(twice);
    lgt.SettleDay(new SettleContext(6, 20), 100);
    lgt.SettleDay(new SettleContext(6, 20), 100);
    Check("EDGE 台账无防护双结算双产(调用方防)", twice.ProduceCount == 2);
}
// 容量 0 / 干草负数 / 成年边界
{
    var lgz = new AnimalLedger { Capacity = 0 };
    Check("EDGE 容量0:即满", lgz.IsFull);
    Check("EDGE 容量0:拒绝添加", !lgz.TryAdd(new LedgerAnimal { Room = RoomType.Chicken }));
    var neg = new LedgerAnimal { Room = RoomType.Chicken, AgeDays = 10, Happiness = 200, Fullness = 0, DaysSinceProduce = 1 };
    var lgn = new AnimalLedger { Capacity = 10 };
    lgn.TryAdd(neg);
    var rn = lgn.SettleDay(new SettleContext(6, 20), -5);
    Check("EDGE 干草-5:不崩溃不扣草", rn.HayConsumed == 0 && neg.Fullness == 0);
    Check("EDGE 鸡3天成年", new LedgerAnimal { Room = RoomType.Chicken, AgeDays = 3 }.IsAdult);
    Check("EDGE 鸡2天未成年", !new LedgerAnimal { Room = RoomType.Chicken, AgeDays = 2 }.IsAdult);
}

// --- S17 兼容性/数据注册格式断言(manifest / 资产命名 / 数据格式,无 SDV 运行依赖) ---
{
    var manifestPath = Path.Combine(AppContext.BaseDirectory, "../../../../manifest.json");
    bool manifestExists = File.Exists(manifestPath);
    Check("COMPAT manifest 存在", manifestExists);
    if (manifestExists)
    {
        using var doc = System.Text.Json.JsonDocument.Parse(File.ReadAllText(manifestPath));
        var root = doc.RootElement;
        Check("COMPAT UniqueID=xiepe.AnimalBarn", root.GetProperty("UniqueID").GetString() == "xiepe.AnimalBarn");
        Check("COMPAT EntryDll=AnimalBarn.dll", root.GetProperty("EntryDll").GetString() == "AnimalBarn.dll");
        Check("COMPAT MinApiVersion 4.x(SMAPI4/LookupAnything/GMCM/CP 兼容前提)", root.GetProperty("MinimumApiVersion").GetString()!.StartsWith("4."));
    }
    // 资产命名全部带 mod ID 前缀(ContentPatcher/其他模组不撞资产);显示名唯一
    Check("COMPAT 9张地图名唯一且带前缀", RoomDefinitions.All.Select(d => d.MapName).Distinct().Count() == 9 && RoomDefinitions.All.All(d => d.MapName.StartsWith("xiepe.AnimalBarn.")));
    Check("COMPAT 显示名唯一", RoomDefinitions.All.Select(d => d.DisplayName).Distinct().Count() == 9);
    // 动物目录数据格式:9 折价整数精确、产物 ID 格式、生产间隔
    Check("COMPAT 9折价全部精确", FarmAnimalCatalog.All.All(a => a.BuyPrice == a.VanillaPrice * 9 / 10));
    // 定价 = 玛妮购买价(PurchasePrice)的 9 折(2026-08-13 修正:原错值用售价=约1.8倍玛妮价)
    Check("V15 定价=玛妮价9折(鸡360/鸭540/兔3600/羊3600)",
        FarmAnimalCatalog.Get(RoomType.Chicken).BuyPrice == 360
        && FarmAnimalCatalog.Get(RoomType.Duck).BuyPrice == 540
        && FarmAnimalCatalog.Get(RoomType.Rabbit).BuyPrice == 3600
        && FarmAnimalCatalog.Get(RoomType.Sheep).BuyPrice == 3600);
    Check("V15 定价=玛妮价9折(牛675/羊3600/猪7200/山羊1800)",
        FarmAnimalCatalog.Get(RoomType.Cow).BuyPrice == 675
        && FarmAnimalCatalog.Get(RoomType.Goat).BuyPrice == 1800
        && FarmAnimalCatalog.Get(RoomType.Pig).BuyPrice == 7200);
    Check("COMPAT 产物ID格式(O)", FarmAnimalCatalog.All.All(a => a.ProduceId != null && a.ProduceId.StartsWith("(O)")));
    Check("COMPAT 生产间隔>=1", FarmAnimalCatalog.All.All(a => a.DaysToProduce >= 1));
    // 房间 1:1 映射(羊不再落到山羊房,旧存档迁移逻辑已收敛)
    Check("COMPAT RoomFor 全1:1", Enum.GetValues<RoomType>().All(t => RoomDefinitions.RoomFor(t) == t));
    // 升级曲线:每房 6 档、容量【严格递增】(每档都花钱,容量必须涨 —— 锁定鸵鸟房 5 级 60→60 零收益 bug)
    bool mono = true;
    foreach (var rt in Enum.GetValues<RoomType>())
    {
        var rows = UpgradeSystem.CapacityFor(rt);
        if (rows.Length != 6) mono = false;
        for (int i = 1; i < rows.Length; i++) if (rows[i].Capacity <= rows[i - 1].Capacity) mono = false;
    }
    Check("COMPAT 容量曲线6档严格递增", mono);
    Check("COMPAT 整体5档", UpgradeSystem.Overall.Length == 5 && UpgradeSystem.Overall[4].Level == 5);
    Check("COMPAT 整体升级价一致", UpgradeSystem.Overall.Skip(1).All(t => t.Cost == 35000));
    Check("COMPAT 好感曲线6/8/9/10/12", UpgradeSystem.Overall.Select(t => t.FriendshipGain).SequenceEqual(new[] { 6, 8, 9, 10, 12 }));
    // 门牌映射:9 房全部落在贴图 8 列内(羊复用山羊牌,不再错挂鸡牌)
    Check("COMPAT 门牌映射8列内", Enum.GetValues<RoomType>().All(t => LobbyMapBuilder.PlaqueIndex(t) is >= 0 and <= 7));
    Check("COMPAT 羊场复用山羊牌", LobbyMapBuilder.PlaqueIndex(RoomType.Sheep) == LobbyMapBuilder.PlaqueIndex(RoomType.Goat));
    // 取货防刷蛋 key 单一来源格式
    Check("COMPAT ProduceKey 格式id|星级", SyncStateLogic.ProduceKey("(O)176", 2) == "(O)176|2");
}

// --- S18 2026-08-13 修复回归 ---
// 1) 目录数值与 1.6.15 Data/FarmAnimals 实测对齐(解包 xnb 核对)
{
    Check("V15 山羊每2天产奶(原1=每天产,收益翻倍)", FarmAnimalCatalog.Get(RoomType.Goat).DaysToProduce == 2);
    Check("V15 绵羊每3天产毛(原4=慢25%)", FarmAnimalCatalog.Get(RoomType.Sheep).DaysToProduce == 3);
    Check("V15 鸭5天成年", FarmAnimalCatalog.Get(RoomType.Duck).MatureDays == 5);
    Check("V15 兔6天成年", FarmAnimalCatalog.Get(RoomType.Rabbit).MatureDays == 6);
    Check("V15 恐龙0天成年(原7,原版孵出即成年)", FarmAnimalCatalog.Get(RoomType.Dinosaur).MatureDays == 0);
    Check("V15 鸵鸟7天成年(原15)", FarmAnimalCatalog.Get(RoomType.Ostrich).MatureDays == 7);
    Check("V15 鸡3天成年/1天产", FarmAnimalCatalog.Get(RoomType.Chicken).MatureDays == 3 && FarmAnimalCatalog.Get(RoomType.Chicken).DaysToProduce == 1);
    Check("V15 牛5天成年/1天产", FarmAnimalCatalog.Get(RoomType.Cow).MatureDays == 5 && FarmAnimalCatalog.Get(RoomType.Cow).DaysToProduce == 1);
    Check("V15 猪10天成年/1天产", FarmAnimalCatalog.Get(RoomType.Pig).MatureDays == 10 && FarmAnimalCatalog.Get(RoomType.Pig).DaysToProduce == 1);
    Check("V15 鸭2天产/兔4天产/恐龙7天产/鸵鸟7天产",
        FarmAnimalCatalog.Get(RoomType.Duck).DaysToProduce == 2
        && FarmAnimalCatalog.Get(RoomType.Rabbit).DaysToProduce == 4
        && FarmAnimalCatalog.Get(RoomType.Dinosaur).DaysToProduce == 7
        && FarmAnimalCatalog.Get(RoomType.Ostrich).DaysToProduce == 7);
    // 鸵鸟房 5 级升级容量必须 > 4 级(修复前 60→60 = 花 100000g+700 石零收益)
    Check("V15 鸵鸟房5级容量70>4级60", UpgradeSystem.CapacityAt(RoomType.Ostrich, 5) == 70
        && UpgradeSystem.CapacityAt(RoomType.Ostrich, 4) == 60);
    // 基础产物 ID 必须是 ProduceItemIds[0],不是豪华产物(修复前奶牛 186 大奶 / 兔 446 兔脚)
    Check("V15 奶牛基础产物=184奶(非186大奶)", FarmAnimalCatalog.Get(RoomType.Cow).ProduceId == "(O)184");
    Check("V15 兔基础产物=440羊毛(非446兔脚)", FarmAnimalCatalog.Get(RoomType.Rabbit).ProduceId == "(O)440");
    Check("V15 山羊436羊奶/绵羊440羊毛/鸭442鸭蛋/鸡176蛋",
        FarmAnimalCatalog.Get(RoomType.Goat).ProduceId == "(O)436"
        && FarmAnimalCatalog.Get(RoomType.Sheep).ProduceId == "(O)440"
        && FarmAnimalCatalog.Get(RoomType.Duck).ProduceId == "(O)442"
        && FarmAnimalCatalog.Get(RoomType.Chicken).ProduceId == "(O)176");
    // TypeKey 必须是 1.6.15 Data/FarmAnimals 真实 key(原错值 "Dairy Cow" 会被原版构造器映射成 Brown Cow)
    Check("V15 TypeKey 与 1.6.15 对齐(白牛/白鸡等)",
        FarmAnimalCatalog.Get(RoomType.Cow).TypeKey == "White Cow"
        && FarmAnimalCatalog.Get(RoomType.Chicken).TypeKey == "White Chicken"
        && FarmAnimalCatalog.Get(RoomType.Goat).TypeKey == "Goat"
        && FarmAnimalCatalog.Get(RoomType.Sheep).TypeKey == "Sheep"
        && FarmAnimalCatalog.Get(RoomType.Pig).TypeKey == "Pig"
        && FarmAnimalCatalog.Get(RoomType.Duck).TypeKey == "Duck"
        && FarmAnimalCatalog.Get(RoomType.Rabbit).TypeKey == "Rabbit"
        && FarmAnimalCatalog.Get(RoomType.Dinosaur).TypeKey == "Dinosaur"
        && FarmAnimalCatalog.Get(RoomType.Ostrich).TypeKey == "Ostrich");
}
// 2) 负数取干草不得反加库存(修复前 Math.Max(0, stock-负数) 会加库存)
{
    var st = new BarnSaveData { HayStock = 50 };
    SyncStateLogic.ApplyWithdrawHay(st, -10);
    Check("V15 负数取干草:库存不变(不反加)", st.HayStock == 50);
    SyncStateLogic.ApplyWithdrawHay(st, 20);
    Check("V15 正常取干草:50-20=30", st.HayStock == 30);
    SyncStateLogic.ApplyWithdrawHay(st, 999);
    Check("V15 超取干草:钳制0", st.HayStock == 0);
}
// 3) 访客取货防重复锁(GuestTakeGuard:标记→阻止→主机同步后解除)
{
    GuestTakeGuard.Reset();
    var st = new BarnSaveData();
    st.GetRoom(RoomType.Chicken).ProduceStacks["(O)176|0"] = 50;
    st.GetRoom(RoomType.Chicken).ProduceCount = 50;
    Check("GUARD 初始不阻止", !GuestTakeGuard.IsBlocked("(O)176", 0));
    GuestTakeGuard.Mark("(O)176", 0, 5, baselineStock: 50);
    Check("GUARD 标记后在途阻止", GuestTakeGuard.IsBlocked("(O)176", 0));
    Check("GUARD 其他物品不受影响", !GuestTakeGuard.IsBlocked("(O)176", 1) && !GuestTakeGuard.IsBlocked("(O)442", 0));
    GuestTakeGuard.Resolve(st);
    Check("GUARD 主机未同步(库存仍50):继续阻止(防重复点击)", GuestTakeGuard.IsBlocked("(O)176", 0));
    st.GetRoom(RoomType.Chicken).ProduceStacks["(O)176|0"] = 45;   // 主机已扣 5 并同步
    st.GetRoom(RoomType.Chicken).ProduceCount = 45;
    GuestTakeGuard.Resolve(st);
    Check("GUARD 主机扣减同步(库存45<基线50):解除", !GuestTakeGuard.IsBlocked("(O)176", 0));
    Check("GUARD 解除后同物品可再取", !GuestTakeGuard.IsBlocked("(O)176", 0));
    GuestTakeGuard.Mark("(O)176", 0, 3, baselineStock: 45);
    Check("GUARD 再取后再次在途阻止", GuestTakeGuard.IsBlocked("(O)176", 0));
    GuestTakeGuard.Mark("(O)176", 0, -1, baselineStock: 45);   // 负数登记无效(不崩溃)
    Check("GUARD 负数登记不崩溃且仍阻止", GuestTakeGuard.IsBlocked("(O)176", 0));
    GuestTakeGuard.Reset();
    Check("GUARD Reset 清空", !GuestTakeGuard.IsBlocked("(O)176", 0));
}

// --- SVE 动物整合(2026-08-13,SVE 1.15.11 FarmAnimals.json 核对) ---
{
    // 目录数据:3 种动物、TypeKey 带 SVE 前缀、9 折定价精确、产物 (O) 前缀
    Check("SVE 3 种动物", SveAnimalCatalog.SveAnimals.Length == 3);
    Check("SVE TypeKey 前缀", SveAnimalCatalog.SveAnimals.All(a => a.TypeKey.StartsWith("FlashShifter.StardewValleyExpandedCP_")));
    Check("SVE 9折价精确", SveAnimalCatalog.SveAnimals.All(a => a.BuyPrice == a.VanillaPrice * 9 / 10));
    Check("SVE 产物ID带(O)", SveAnimalCatalog.SveAnimals.All(a => a.ProduceId != null && a.ProduceId.StartsWith("(O)")));
    Check("SVE 房间映射", SveAnimalCatalog.SveAnimals.Select(a => a.Room).SequenceEqual(new[] { RoomType.Camel, RoomType.Goose, RoomType.Bear }));
    Check("SVE 熊不产型(DaysToProduce=0)", SveAnimalCatalog.SveAnimals.First(a => a.Room == RoomType.Bear).DaysToProduce == 0);

    // 未激活:GetAll 仍是 9 种原版
    Check("SVE 未激活时 GetAll=9", FarmAnimalCatalog.GetAll().Length == 9);

    // AppendSveRooms:幂等追加 3 个 SVE 房间
    RoomDefinitions.AppendSveRooms();
    Check("SVE 房间 12 个", RoomDefinitions.All.Count == 12);
    RoomDefinitions.AppendSveRooms();
    Check("SVE 房间追加幂等", RoomDefinitions.All.Count == 12);
    Check("SVE 房间定义齐全", RoomDefinitions.Get(RoomType.Camel).DisplayName == "骆驼场"
        && RoomDefinitions.Get(RoomType.Goose).DisplayName == "鹅场"
        && RoomDefinitions.Get(RoomType.Bear).DisplayName == "熊场");
    Check("SVE RoomFor 1:1", RoomDefinitions.RoomFor(RoomType.Camel) == RoomType.Camel
        && RoomDefinitions.RoomFor(RoomType.Goose) == RoomType.Goose
        && RoomDefinitions.RoomFor(RoomType.Bear) == RoomType.Bear);

    // 激活后 GetAll=12,Get 能查到 SVE 动物
    SveAnimalCatalog.Activate();
    Check("SVE 激活后 GetAll=12", FarmAnimalCatalog.GetAll().Length == 12);
    Check("SVE Get(Camel) 可查", FarmAnimalCatalog.Get(RoomType.Camel).TypeKey == "FlashShifter.StardewValleyExpandedCP_Camel");

    // 解锁:骆驼/鹅/熊整体等级 5,等级 4 不解锁
    Check("SVE 等级5解锁骆驼", UpgradeSystem.IsUnlocked(RoomType.Camel, 5));
    Check("SVE 等级5解锁鹅", UpgradeSystem.IsUnlocked(RoomType.Goose, 5));
    Check("SVE 等级5解锁熊", UpgradeSystem.IsUnlocked(RoomType.Bear, 5));
    Check("SVE 等级4不解锁", !UpgradeSystem.IsUnlocked(RoomType.Camel, 4) && !UpgradeSystem.IsUnlocked(RoomType.Bear, 4));
    Check("SVE 容量曲线默认分支", UpgradeSystem.CapacityAt(RoomType.Camel, 0) > 0);

    // 门牌复用映射不越界(贴图只有 8 列 0..7)
    Check("SVE 门牌索引在贴图列内", LobbyMapBuilder.PlaqueIndex(RoomType.Camel) <= 7
        && LobbyMapBuilder.PlaqueIndex(RoomType.Goose) <= 7
        && LobbyMapBuilder.PlaqueIndex(RoomType.Bear) <= 7);

    // 清理:还原基础状态(测试间隔离)
    RoomDefinitions.All.RemoveAll(r => r.Room == RoomType.Camel || r.Room == RoomType.Goose || r.Room == RoomType.Bear);
    SveAnimalCatalog.Active.Clear();
    Check("SVE 清理后 GetAll=9", FarmAnimalCatalog.GetAll().Length == 9);
}

Console.WriteLine(failures == 0 ? "ALL PASS" : $"{failures} FAILURES");
return failures == 0 ? 0 : 1;

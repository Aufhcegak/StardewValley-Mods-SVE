namespace AnimalBarn;

/// <summary>动物类型(与动物房间一一对应;山羊和羊共用羊场房间)。
/// 后三个(Camel/Goose/Bear)是 SVE 动物房间,仅 SVE 环境启用
/// (房间/目录由 ModEntry 检测 SVE 后追加,见 <see cref="SveAnimalCatalog"/>)。</summary>
public enum RoomType
{
    Chicken, Duck, Rabbit, Dinosaur, Ostrich, Pig, Goat, Cow, Sheep,
    Camel, Goose, Bear
}

/// <summary>动物类型常量表:类型 key、价格、成长/生产数据。纯逻辑,无 SMAPI 依赖。
/// VanillaPrice = 玛妮购买价(Data/FarmAnimals.PurchasePrice,2026-08-13 解包 xnb 核对;
/// 原错值用了 SellPrice 售价 → 定价约 1.8 倍玛妮价,已改)。
/// MatureDays/DaysToProduce 与 1.6.15 Data/FarmAnimals 实测逐项对齐(2026-08-13 解包 xnb 核对;
/// 原错值:山羊 1→2 天产、绵羊 4→3 天产、鸭 4→5 天成年、兔 4→6、恐龙 7→0、鸵鸟 15→7)。
/// ProduceId 必须是【基础产物】(ProduceItemIds[0]),不是豪华产物(DeluxeProduceItemIds):
/// 原错值:奶牛 186(大奶)→184(奶)、兔 446(兔脚)→440(羊毛);豪华产物由实体动物高好感走原版判定。
/// TypeKey 必须是 1.6.15 Data/FarmAnimals 的真实 key:原错值 "Dairy Cow"(原版构造器会把它映射成 Brown Cow,
/// 即实体奶牛变成棕色牛)——正确是 "White Cow"。</summary>
public static class FarmAnimalCatalog
{
    public record AnimalInfo(
        RoomType Room,       // 所属房间
        string TypeKey,      // Data/FarmAnimals 的 key
        int VanillaPrice,    // 玛妮原价
        int BuyPrice,        // 9 折价(整数)
        int MatureDays,      // 成年天数
        string? ProduceId,   // 默认产物 (O)xxx
        int DaysToProduce    // 生产间隔
    );

    public static readonly AnimalInfo[] All =
    {
        // VanillaPrice = 玛妮购买价(PurchasePrice);BuyPrice = 9 折价(整数,= VanillaPrice*9/10)。
        // 恐龙/鸵鸟玛妮不卖(孵化获得),保留 mod 自定价(稀有溢价)。
        new(RoomType.Chicken,  "White Chicken", 400,  360,  3,  "(O)176", 1),
        new(RoomType.Duck,     "Duck",          600,  540,  5,  "(O)442", 2),
        new(RoomType.Rabbit,   "Rabbit",        4000, 3600, 6,  "(O)440", 4),
        new(RoomType.Dinosaur, "Dinosaur",      20000,18000, 0,  "(O)107", 7),
        new(RoomType.Ostrich,  "Ostrich",       15000,13500, 7, "(O)289", 7),
        new(RoomType.Pig,      "Pig",           8000, 7200, 10, "(O)430", 1),
        new(RoomType.Goat,     "Goat",          2000, 1800, 5,  "(O)436", 2),
        new(RoomType.Cow,      "White Cow",     750,  675,  5,  "(O)184", 1),
        new(RoomType.Sheep,    "Sheep",         4000, 3600, 4,  "(O)440", 3),
    };

    /// <summary>全部可售动物(原版 9 种 + SVE 检测到后追加的动物)。
    /// 注意:SVE 动物 DaysToProduce 可能为 0(熊:不产,直接掉蜂蜜罐),别按原版假设 ≥1。</summary>
    public static AnimalInfo[] GetAll()
    {
        if (SveAnimalCatalog.Active.Count == 0)
            return All;
        return All.Concat(SveAnimalCatalog.Active).ToArray();
    }

    public static AnimalInfo Get(RoomType room)
        => GetAll().First(a => a.Room == room);
}

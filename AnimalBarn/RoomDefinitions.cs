namespace AnimalBarn;

/// <summary>动物房间的定义(地图名/显示名)。每种动物独立一间房(羊和山羊也分开)。</summary>
public record RoomDef(RoomType Room, string MapName, string DisplayName);

public static class RoomDefinitions
{
    public const string MapPrefix = "xiepe.AnimalBarn.Room.";

    /// <summary>基础房间(原版 9 种)。SVE 房间由 <see cref="AppendSveRooms"/> 在检测到 SVE 后追加
    /// (List 便于运行时扩展;无 SVE 时与旧版数组行为一致)。</summary>
    public static readonly List<RoomDef> All = new()
    {
        new(RoomType.Chicken,  MapPrefix + "Chicken",  "养鸡场"),
        new(RoomType.Duck,     MapPrefix + "Duck",     "养鸭场"),
        new(RoomType.Rabbit,   MapPrefix + "Rabbit",   "养兔场"),
        new(RoomType.Dinosaur, MapPrefix + "Dino",     "恐龙场"),
        new(RoomType.Ostrich,  MapPrefix + "Ostrich",  "鸵鸟场"),
        new(RoomType.Pig,      MapPrefix + "Pig",      "养猪场"),
        new(RoomType.Goat,     MapPrefix + "Goat",     "羊场"),
        new(RoomType.Cow,      MapPrefix + "Cow",      "养牛场"),
        new(RoomType.Sheep,    MapPrefix + "Sheep",    "养羊场"),
    };

    /// <summary>SVE 动物房间定义(显示名与 SveAnimalCatalog 对应;仅 SVE 环境追加)。</summary>
    public static readonly RoomDef[] SveRooms =
    {
        new(RoomType.Camel, MapPrefix + "Camel", "骆驼场"),
        new(RoomType.Goose, MapPrefix + "Goose", "鹅场"),
        new(RoomType.Bear,  MapPrefix + "Bear",  "熊场"),
    };

    /// <summary>追加 SVE 房间(幂等:已存在则跳过)。由 ModEntry 检测到 SVE 时调用。</summary>
    public static void AppendSveRooms()
    {
        foreach (var def in SveRooms)
        {
            if (!All.Any(r => r.Room == def.Room))
                All.Add(def);
        }
    }

    public static RoomDef Get(RoomType room) => All.First(r => r.Room == room);

    /// <summary>动物类型 -> 实际容纳它的房间。9 种动物各一间房,1:1 恒等映射。
    /// (旧版"羊→山羊房"的迁移分支已删:HasRoom(Sheep) 恒真使该分支永不生效,
    /// 旧存档里 Room=Sheep 的记录留在羊场房、结算仍按 Sheep 类型产毛,无需迁移。)
    /// SVE 动物同样 1:1(骆驼/鹅/熊各自独立房间)。</summary>
    public static RoomType RoomFor(RoomType animalType) => animalType;

    /// <summary>是否已有该房间定义。</summary>
    public static bool HasRoom(RoomType room) => All.Any(r => r.Room == room);
}

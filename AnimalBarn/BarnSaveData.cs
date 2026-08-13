namespace AnimalBarn;

/// <summary>存档数据(序列化为 JSON 存 Building.ModData)。
/// ⚠️ 注意:字典 key(Rooms)用 RoomType.ToString() 是字符串;但 LedgerAnimal.Room 是 enum,
/// System.Text.Json 默认把 enum 序列化为【整数】(Options 只开 IncludeFields,无 StringEnumConverter)。
/// 整数往返安全,但【勿加】JsonStringEnumConverter —— 那会把已有存档的整数读不成字符串,旧档全崩。</summary>
public class BarnSaveData
{
    public int OverallLevel = 1;
    public int HayStock = 0;
    public int ProduceCount = 0;
    public Dictionary<string, int> GlobalProduceStacks = new();
    public Dictionary<string, RoomSaveData> Rooms = new();  // key = RoomType.ToString()

    public class RoomSaveData
    {
        public int UpgradeLevel = 0;
        public int ProduceCount = 0;
        public Dictionary<string, int> ProduceStacks = new();
        public List<LedgerAnimal> Animals = new();
    }

    public RoomSaveData GetRoom(RoomType room)
    {
        var key = room.ToString();
        if (!Rooms.TryGetValue(key, out var data))
        {
            data = new RoomSaveData();
            Rooms[key] = data;
        }
        return data;
    }

    public bool HasRoom(RoomType room) => Rooms.ContainsKey(room.ToString());
}

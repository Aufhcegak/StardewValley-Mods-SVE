namespace AnimalBarn;

/// <summary>联机写操作的状态合并纯逻辑(主机权威执行,MultiplayerSync.HandleWriteOp 的各分支)。
/// 纯逻辑、无 SMAPI/SDV 依赖 → 可无头测试。
/// 防刷蛋/防超扣的核心扣减(RemoveProduce)、容量边界(AddAnimals)、升级上限都在这里。</summary>
public static class SyncStateLogic
{
    /// <summary>产品分桶 key:物品ID|星级(与 AutoGrabberInterceptor.ProduceKey 同一格式,单一来源)。</summary>
    public static string ProduceKey(string qualifiedId, int quality) => qualifiedId + "|" + quality;

    /// <summary>整体升级:1→5 封顶。</summary>
    public static void ApplyUpgradeOverall(BarnSaveData state)
    {
        if (state.OverallLevel < 5) state.OverallLevel++;
    }

    /// <summary>房间独立升级:按该房容量曲线封顶。返回是否成功升级(参数合法且未满级)。</summary>
    public static bool TryUpgradeRoom(BarnSaveData state, string roomArg)
    {
        if (!Enum.TryParse<RoomType>(roomArg, out var room)) return false;
        var houseRoom = RoomDefinitions.RoomFor(room);
        var rs = state.GetRoom(houseRoom);
        var rows = UpgradeSystem.CapacityFor(houseRoom);
        if (rs.UpgradeLevel >= rows.Length - 1) return false;
        rs.UpgradeLevel++;
        return true;
    }

    /// <summary>购买动物(主机权威):按房间当前容量截断,超出的不买(防超容量刷动物)。
    /// 新动物=成年、满饱食满心情、生产周期=满间隔(次日即可产)。返回实际添加数。</summary>
    public static int AddAnimals(BarnSaveData state, RoomType animalType, int quantity, long ownerId, Func<long> nextId)
    {
        if (quantity <= 0) return 0;
        var houseRoom = RoomDefinitions.RoomFor(animalType);
        var rs = state.GetRoom(houseRoom);
        var ledger = AnimalLedger.FromRoom(rs);
        ledger.Capacity = UpgradeSystem.CapacityAt(houseRoom, rs.UpgradeLevel);
        var info = FarmAnimalCatalog.Get(animalType);
        int added = 0;
        for (int i = 0; i < quantity; i++)
        {
            if (ledger.IsFull) break;
            ledger.TryAdd(new LedgerAnimal
            {
                Id = nextId(),
                Room = animalType,
                TypeKey = info.TypeKey,
                AgeDays = info.MatureDays,
                Friendship = 0,
                Happiness = 255,
                Fullness = 255,
                DaysSinceProduce = info.DaysToProduce,
                ProduceCount = 0,
                OwnerId = ownerId,
            });
            added++;
        }
        ledger.SaveTo(rs);
        return added;
    }

    /// <summary>进货干草:库存增加(负数请求按 0 处理,防恶意扣库存)。</summary>
    public static void ApplyBuyHay(BarnSaveData state, int quantity) => state.HayStock += Math.Max(0, quantity);

    /// <summary>手动存干草:库存增加(负数按 0)。</summary>
    public static void ApplyDepositHay(BarnSaveData state, int quantity) => state.HayStock += Math.Max(0, quantity);

    /// <summary>手动取干草:库存扣减,不低于 0(防超扣)。
    /// ⚠️ 负数请求钳制为 0:否则 Math.Max(0, stock - 负数) 会【反加库存】。</summary>
    public static void ApplyWithdrawHay(BarnSaveData state, int quantity)
        => state.HayStock = Math.Max(0, state.HayStock - Math.Max(0, quantity));

    /// <summary>一键取空:清空所有房间 + 全局产品堆叠与计数。</summary>
    public static void ApplyTakeAll(BarnSaveData state)
    {
        foreach (var roomState in state.Rooms.Values)
        {
            roomState.ProduceStacks.Clear();
            roomState.ProduceCount = 0;
        }
        state.GlobalProduceStacks.Clear();
        state.ProduceCount = 0;
    }

    /// <summary>从所有房间扣减指定产品堆叠(按星级,跨房汇总扣)。
    /// 返回实际扣减数量:库存不足按实际扣(防访客重复请求超扣 = 刷蛋),绝不扣成负数。</summary>
    public static int RemoveProduce(BarnSaveData state, string id, int quality, int take)
    {
        if (take <= 0) return 0;
        string key = ProduceKey(id, quality);
        int remaining = take;
        foreach (var roomState in state.Rooms.Values)
        {
            if (remaining <= 0) break;
            if (!roomState.ProduceStacks.TryGetValue(key, out int n) || n <= 0) continue;
            int removed = Math.Min(remaining, n);
            roomState.ProduceStacks[key] = n - removed;
            roomState.ProduceCount = Math.Max(0, roomState.ProduceCount - removed);
            remaining -= removed;
            if (roomState.ProduceStacks[key] <= 0) roomState.ProduceStacks.Remove(key);
        }
        return take - remaining;   // 实际扣了多少
    }
}

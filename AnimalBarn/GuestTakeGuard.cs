namespace AnimalBarn;

/// <summary>访客取货防重复锁(纯逻辑,可无头测试):
/// 访客取货 = 本地放背包 + 转发主机扣减。NetField 同步有延迟窗口,期间重复点击同一物品
/// 会再次放入背包(主机只扣一次库存)→ 刷蛋。本类在"已请求扣减、主机未同步"期间阻止再取。
///
/// 解除判定(2026-08-13 修复):标记时记录【库存基线】,主机扣减同步后库存低于基线即解除。
/// ⚠️ 旧实现拿"当前库存 &lt; 待确认量"比较 —— 库存大(如 500 个蛋取 5 个)时永不满足
/// → 锁永不解除,访客每种物品每局只能取一次(且旧实现根本没接线,连"一次"都没真正防住)。
/// 用"库存下降 &lt; 基线"判定:任何扣减(自己的或别人的)都意味着状态已推进,解除安全。</summary>
public static class GuestTakeGuard
{
    /// <summary>key = "物品ID|星级"(单一来源 SyncStateLogic.ProduceKey)→ (标记时库存基线, 累计待确认量)。</summary>
    private static readonly Dictionary<string, (int Baseline, int Pending)> Pending = new();

    /// <summary>该物品还有未确认的取货在途 → 阻止再次取(防 NetField 延迟窗口刷蛋)。</summary>
    public static bool IsBlocked(string id, int quality)
    {
        string key = SyncStateLogic.ProduceKey(id, quality);
        return Pending.TryGetValue(key, out var p) && p.Pending > 0;
    }

    /// <summary>访客取货后登记:baselineStock = 转发前访客读到的库存总数(主机扣减后会低于它)。</summary>
    public static void Mark(string id, int quality, int qty, int baselineStock)
    {
        if (qty <= 0) return;
        string key = SyncStateLogic.ProduceKey(id, quality);
        if (Pending.TryGetValue(key, out var p))
            Pending[key] = (p.Baseline, p.Pending + qty);
        else
            Pending[key] = (baselineStock, qty);
    }

    /// <summary>同步解除:当前库存 &lt; 标记基线 → 主机扣减已同步 → 解除防重复。
    /// 每次重读状态/点击取货前调用(防御:即使 NetField 延迟,最多等一次重读就解除)。</summary>
    public static void Resolve(BarnSaveData? state)
    {
        if (Pending.Count == 0 || state == null) return;
        foreach (var pair in Pending.ToList())
        {
            var parts = pair.Key.Split('|');
            string id = parts[0];
            int quality = parts.Length > 1 && int.TryParse(parts[1], out int q) ? q : 0;
            if (CountProduce(state, id, quality) < pair.Value.Baseline)
                Pending.Remove(pair.Key);
        }
    }

    /// <summary>跨房汇总某物品+星级的当前库存(与 HubMenu.TakeOne 同一口径)。</summary>
    public static int CountProduce(BarnSaveData state, string id, int quality)
    {
        int total = 0;
        foreach (var roomState in state.Rooms.Values)
            if (roomState.ProduceStacks.TryGetValue(SyncStateLogic.ProduceKey(id, quality), out int n))
                total += n;
        return total;
    }

    /// <summary>测试/读档用:清空所有在途锁。</summary>
    public static void Reset() => Pending.Clear();
}

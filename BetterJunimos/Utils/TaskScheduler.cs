using System;
using System.Collections.Generic;
using System.Linq;
#nullable enable

namespace BetterJunimos.Utils;

/// <summary>任务类型:作物(terrainFeatures 的 HoeDirt 成熟作物)或果树(FruitTree 上的果子)。</summary>
public enum TaskType
{
    Crop,
    FruitTree,
}

/// <summary>
/// 一棵可被祝尼魔处理的作物/果树(任务池里的一项)。
/// 纯数据 + 元数据,不依赖游戏运行时,可无头测试。
/// </summary>
public class CropTask
{
    /// <summary>所在地点的唯一键(Farm / Greenhouse 等)。</summary>
    public string LocationKey { get; }

    /// <summary>果树所在格(用于识别果树本体);作物任务 = 作物格。</summary>
    public int TileX { get; }
    public int TileY { get; }

    /// <summary>作业目标格(行动发生处)。
    /// 作物任务 = 作物格本身;果树任务 = 树旁的可通行格(树格本身不可通行)。</summary>
    public int ActionX { get; private set; }
    public int ActionY { get; private set; }

    /// <summary>作物 ID(indexOfHarvest,如 432=蓝莓)。果树任务里可为空。</summary>
    public string CropId { get; }

    /// <summary>
    /// 枯萎紧迫度:延迟收获损失的紧迫程度,越小越急。
    /// 0 = 今天必须收(今晚枯萎/当天产物),1 = 明天也行(多年生错过一天),
    /// Infinity = 无所谓(茶/灌木等不会因错过一天而损失)。
    /// </summary>
    public double Urgency { get; }

    /// <summary>任务类型(作物/果树),默认作物。</summary>
    public TaskType Type { get; }

    /// <summary>离某个祝尼魔(格子坐标)的曼哈顿距离(调度启发用)。
    /// 果树任务以作业格(ActionX/ActionY)计,祝尼魔只需要走到树旁。</summary>
    public int DistanceFrom(int workerTileX, int workerTileY)
    {
        return Math.Abs(ActionX - workerTileX) + Math.Abs(ActionY - workerTileY);
    }

    public CropTask(string locationKey, int tileX, int tileY, string cropId, double urgency, TaskType type = TaskType.Crop)
    {
        LocationKey = locationKey;
        TileX = tileX;
        TileY = tileY;
        ActionX = tileX;
        ActionY = tileY;
        CropId = cropId;
        Urgency = urgency;
        Type = type;
    }

    /// <summary>果树任务:作业格为树旁的可通行格(树格本身不可通行,祝尼魔走不到)。</summary>
    public static CropTask ForFruitTree(string locationKey, int treeX, int treeY, int actionX, int actionY, double urgency = 0)
    {
        var t = new CropTask(locationKey, treeX, treeY, "", urgency, TaskType.FruitTree);
        t.ActionX = actionX;
        t.ActionY = actionY;
        return t;
    }
}

/// <summary>一个空闲祝尼魔(工人)。</summary>
public class Worker
{
    public string Id { get; }
    public int TileX { get; }
    public int TileY { get; }

    public Worker(string id, int tileX, int tileY)
    {
        Id = id;
        TileX = tileX;
        TileY = tileY;
    }
}

/// <summary>
/// 作物→祝尼魔反向指派的核心(纯逻辑,可无头测试):
/// 一次扫描把全部成熟作物收进任务池,按紧迫度排序;
/// 每个空闲祝尼魔领"最近且未在冷却"的任务,直达终点(终点已知,寻路一次)。
/// 比"每只祝尼魔独立全图 A* 扫能力"少一个数量级的重复寻路。
/// </summary>
public class CropTaskScheduler
{
    /// <summary>任务池:未分配/已分配未完成的任务(按紧迫度排序后的稳定顺序)。</summary>
    private readonly List<CropTask> pending = new();

    /// <summary>任务冷却:刚被分配的 (地点,格子) → 剩余 tick(防止多只祝尼魔同时扑同一个任务)。</summary>
    private readonly Dictionary<(string LocKey, int X, int Y), int> cooldowns = new();

    /// <summary>冷却时长(tick):一只祝尼魔被派给某任务后,该任务对其他人冷却的时间。
    /// 祝尼魔 1 秒走 1 格,到达通常 <10 秒,60 秒足够覆盖。</summary>
    public int CooldownTicks { get; set; } = 3600; // 60 秒 @ 60tick/s

    /// <summary>当前任务池数量。</summary>
    public int PendingCount => pending.Count;

    public IEnumerable<CropTask> Pending => pending;

    /// <summary>把新扫到的成熟作物加入任务池(已存在的同类型同格子跳过)。</summary>
    public void AddTasks(IEnumerable<CropTask> tasks)
    {
        foreach (var t in tasks)
        {
            if (t == null)
                continue;
            bool exists = pending.Any(p =>
                p.LocationKey == t.LocationKey && p.TileX == t.TileX && p.TileY == t.TileY && p.Type == t.Type);
            if (!exists)
                pending.Add(t);
        }
    }

    /// <summary>给一批空闲祝尼魔指派任务。
    /// 多优先级贪心:任务先按紧迫度升序(最急在前)。
    /// 每个工人按序扫描任务,挑"第一个未冷却且离自己最近"的任务;
    /// 但**同紧迫度批次内的任务不会因更远而被跳过**(紧迫度优先于距离)。
    /// 实现:按紧迫度分组,从最急组开始,每组内工人挑最近;若该组任务全被
    /// 冷却占用,继续尝试下一组——保证果树(不急)在作物冷却时也能被派到,
    /// 不会饿死。
    /// 返回 (workerId, task) 的指派表;没领到任务的工人不出现在结果里。</summary>
    public Dictionary<string, CropTask> Assign(IEnumerable<Worker> workers)
    {
        var result = new Dictionary<string, CropTask>();
        // 稳定排序:紧迫度升序;同紧迫度按 (x, y) 字典序(确定性,方便测试)
        var ordered = pending
            .OrderBy(t => t.Urgency)
            .ThenBy(t => t.TileX)
            .ThenBy(t => t.TileY)
            .ToList();
        if (ordered.Count == 0)
            return result;

        // 按紧迫度分组(升序)
        var groups = ordered.GroupBy(t => t.Urgency).Select(g => g.ToList()).ToList();
        var workersList = workers?.ToList() ?? new List<Worker>();

        foreach (var worker in workersList)
        {
            if (worker == null)
                continue;
            // 从最急组开始,每组内挑最近;组内全冷却则尝试下一组
            CropTask? best = null;
            int bestDist = int.MaxValue;
            foreach (var group in groups)
            {
                CropTask? groupBest = null;
                int groupBestDist = int.MaxValue;
                foreach (var task in group)
                {
                    if (task == null)
                        continue;
                    if (cooldowns.ContainsKey((task.LocationKey, task.TileX, task.TileY)))
                        continue;
                    int dist = task.DistanceFrom(worker.TileX, worker.TileY);
                    if (dist < groupBestDist)
                    {
                        groupBestDist = dist;
                        groupBest = task;
                    }
                }
                if (groupBest != null)
                {
                    // 最急组有可用任务 → 用这一组里最近的,不再看更不紧急的组
                    best = groupBest;
                    bestDist = groupBestDist;
                    break;
                }
                // 该组全冷却 → 落到下一组(果树在作物冷却时也能被派)
            }
            if (best != null)
            {
                result[worker.Id] = best;
                cooldowns[(best.LocationKey, best.TileX, best.TileY)] = CooldownTicks;
            }
        }
        return result;
    }

    /// <summary>任务完成(收割/浇水等):从池中移除并清冷却。</summary>
    public void Complete(string locationKey, int tileX, int tileY)
    {
        pending.RemoveAll(t => t.LocationKey == locationKey && t.TileX == tileX && t.TileY == tileY);
        cooldowns.Remove((locationKey, tileX, tileY));
    }

    /// <summary>任务取消(作物没了/无法到达):同样移除并清冷却。</summary>
    public void Cancel(string locationKey, int tileX, int tileY)
    {
        Complete(locationKey, tileX, tileY);
    }

    /// <summary>每个 tick 推进冷却(主线程调用)。</summary>
    public void TickCooldowns(int ticks = 1)
    {
        if (ticks <= 0)
            return;
        var expired = new List<(string, int, int)>();
        foreach (var kv in cooldowns)
        {
            int remaining = kv.Value - ticks;
            if (remaining <= 0)
                expired.Add(kv.Key);
            else
                cooldowns[kv.Key] = remaining;
        }
        foreach (var k in expired)
            cooldowns.Remove(k);
    }

    /// <summary>冷却中是否还有任务(调试/测试)。</summary>
    public bool IsOnCooldown(string locationKey, int tileX, int tileY)
        => cooldowns.ContainsKey((locationKey, tileX, tileY));

    /// <summary>清空任务池与冷却(换天/进标题时)。</summary>
    public void Reset()
    {
        pending.Clear();
        cooldowns.Clear();
    }
}

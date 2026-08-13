using System;
using StardewValley.Monsters;

namespace MonsterArena;

/// <summary>原版内容 / 外部 mod 兼容层的纯函数(不依赖游戏运行状态,可无头测试)。
/// 这里只放"改了别的 mod 能看见的东西"的逻辑:公会大门 tile action 重写(ContentPatcher
/// 可见的地图编辑)与竞技场掉落减半(原版掉落行的概率修改)。保持纯函数让 logic_test
/// 直接断言,行为与游戏内完全一致。</summary>
public static class ArenaCompat
{
    // 冒险者公会大门 tile action 前缀与开门时间 token(原版 Mountain 地图 76,8)
    public const string GuildDoorPrefix = "LockedDoorWarp 6 19 AdventureGuild 1400";
    public const string GuildDoorNewTime = "LockedDoorWarp 6 19 AdventureGuild 900";

    /// <summary>把公会大门的开门时间 14:00 → 09:00(与竞技场早上可用的设定对齐)。
    /// 只替换时间 token,其余字符原样保留 —— LockedDoorWarp 的格式不动,
    /// ContentPatcher 等按原版格式解析的 mod 照常兼容。非目标 action 原样返回。</summary>
    public static string RewriteAdventureGuildDoorAction(string action)
    {
        if (string.IsNullOrEmpty(action) || !action.StartsWith(GuildDoorPrefix, StringComparison.Ordinal))
            return action;
        return GuildDoorNewTime + action.Substring(GuildDoorPrefix.Length);
    }

    /// <summary>在任意地图的 Buildings 层扫描冒险者公会门 tile(action 以 LockedDoorWarp 开头
    /// 且含 AdventureGuild)。SVE 会把 Mountain 地图重排、公会门可能不在原版 (76,8) 位置,
    /// 按 action 特征全图层扫描,门搬到哪里都能命中。返回空表 = 地图上没有公会门
    /// (如被其他 mod 彻底改版/换 action,此时放弃重写,原样放行)。</summary>
    public static List<(int X, int Y)> FindGuildDoorTiles(xTile.Map? map)
    {
        var result = new List<(int, int)>();
        if (map == null)
            return result;
        var buildings = map.GetLayer("Buildings");
        if (buildings == null)
            return result;
        for (int y = 0; y < buildings.LayerHeight; y++)
        {
            for (int x = 0; x < buildings.LayerWidth; x++)
            {
                var tile = buildings.Tiles[x, y];
                if (tile?.Properties == null)
                    continue;
                if (!tile.Properties.TryGetValue("Action", out var action))
                    continue;
                string a = action.ToString();
                if (string.IsNullOrEmpty(a))
                    continue;
                if (a.StartsWith("LockedDoorWarp", StringComparison.Ordinal) && a.Contains("AdventureGuild", StringComparison.Ordinal))
                    result.Add((x, y));
            }
        }
        return result;
    }

    /// <summary>扫描并重写地图上所有公会门 tile 的开门时间(14:00 → 09:00)。
    /// 返回实际重写了几扇门;0 = 地图上没有可识别的公会门。</summary>
    public static int RewriteGuildDoorTiles(xTile.Map? map)
    {
        int rewritten = 0;
        foreach (var (x, y) in FindGuildDoorTiles(map))
        {
            var tile = map!.GetLayer("Buildings").Tiles[x, y];
            string original = tile.Properties["Action"].ToString();
            string after = RewriteAdventureGuildDoorAction(original);
            if (after != original)
            {
                tile.Properties["Action"] = new xTile.ObjectModel.PropertyValue(after);
                rewritten++;
            }
        }
        return rewritten;
    }

    /// <summary>竞技场怪掉落减半:对每个已排队掉落以 50% 概率移除(rng.NextDouble() &lt; 0.5)。
    /// 原版在怪物生成时(parseMonsterInfo)已掷过掉落,这里只能按行删 —— 等效把每条掉落线
    /// 的有效概率减半,且不碰 100% 必掉行的掉落类别。rng 显式传入以便测试固定种子。</summary>
    public static void HalveArenaDrops(Monster monster, Random rng)
    {
        if (monster?.objectsToDrop == null)
            return;
        for (int i = monster.objectsToDrop.Count - 1; i >= 0; i--)
        {
            if (rng.NextDouble() < 0.5)
                monster.objectsToDrop.RemoveAt(i);
        }
    }
}

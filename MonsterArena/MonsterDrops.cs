using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using StardewValley;

namespace MonsterArena;

/// <summary>Data/Monsters 掉落字段的解析与展示(商店悬停提示用)。
/// 掉落字段(index 6)是空格分隔的 "itemId 概率" 对,概率是 1.6 的 [0,1] 小数;
/// 负 ID 是老式"1-3 个资源"掉落(与 Debris.InitializeResource 同款映射)。</summary>
public static class MonsterDrops
{
    /// <summary>把掉落字段解析成 (物品ID, 概率) 列表。纯函数,可无头测试。</summary>
    internal static List<(string ItemId, double Probability)> Parse(string? dropsField)
    {
        var result = new List<(string, double)>();
        if (string.IsNullOrWhiteSpace(dropsField))
            return result;
        string[] tokens = ArgUtility.SplitBySpace(dropsField);
        for (int i = 0; i + 1 < tokens.Length; i += 2)
        {
            if (double.TryParse(tokens[i + 1], NumberStyles.Float, CultureInfo.InvariantCulture, out double prob)
                && prob >= 0 && prob <= 1)
            {
                result.Add((tokens[i], prob));
            }
        }
        return result;
    }

    /// <summary>负 ID → 资源限定 ID(与 Debris.InitializeResource 的映射一致)。纯函数。</summary>
    internal static string MapNegativeResource(int absId) => absId switch
    {
        0 or 378 => "(O)378",   // 铜矿
        2 or 380 => "(O)380",   // 铁矿
        4 or 382 => "(O)382",   // 煤
        6 or 384 => "(O)384",   // 金矿
        10 or 386 => "(O)386",  // 铱矿
        12 or 388 => "(O)388",  // 木材
        14 or 390 => "(O)390",  // 石头
        _ => "(O)" + absId,
    };

    /// <summary>把掉落 ID 解析成显示名。负 ID → "资源名 x1-3";正/限定 ID 走 ItemRegistry。
    /// 依赖内容管线(游戏内调用),查不到时回退为原 ID。</summary>
    internal static string ResolveDropName(string itemId)
    {
        if (itemId.StartsWith('-') && int.TryParse(itemId, out int neg))
        {
            string name = ItemRegistry.GetData(MapNegativeResource(Math.Abs(neg)))?.DisplayName ?? itemId;
            return $"{name} x1-3";
        }
        return ItemRegistry.GetData(itemId)?.DisplayName ?? itemId;
    }

    /// <summary>概率 → 百分比文本(0.05 → "5%",0.015 → "1.5%")。纯函数。</summary>
    internal static string FormatProbability(double probability) => $"{probability * 100:0.##}%";

    /// <summary>读 Data/Monsters 生成本怪的掉落摘要(游戏内调用)。
    /// 无数据/无掉落/内容不可用时返回 null(商店仍显示生命/伤害/经验,静默降级)。</summary>
    internal static string? BuildSummary(string monsterName)
    {
        try
        {
            if (!DataLoader.Monsters(Game1.content).TryGetValue(monsterName, out string? row))
                return null;
            string[] fields = row.Split('/');
            if (fields.Length <= MonsterDataRegistry.IndexDrops)
                return null;
            var drops = Parse(fields[MonsterDataRegistry.IndexDrops]);
            if (drops.Count == 0)
                return null;
            string joined = string.Join(" · ", drops.Select(d => $"{ResolveDropName(d.ItemId)} {FormatProbability(d.Probability)}"));
            return "掉落：" + joined;
        }
        catch (Exception)
        {
            return null;
        }
    }
}

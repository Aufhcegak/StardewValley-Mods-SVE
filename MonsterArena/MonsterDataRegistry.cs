using System.Collections.Generic;
using System.Linq;

namespace MonsterArena;

/// <summary>Data/Monsters 行构建与校验(竞技场怪物 → LookupAnything 兼容)。
///
/// LookupAnything(Pathoschild, 1.54)对怪物的解析方式(已核对 GitHub 源码):
///   - 名字/血量/经验/防御/攻击 → 直接读怪物实例字段,不查数据;
///   - 掉落清单及概率 → GetMonsterData().FirstOrDefault(p => p.Name == monster.Name)?.Drops,
///     即用 <see cref="StardewValley.Monsters.Monster.Name"/> 匹配 Data/Monsters 的【字典 key】,
///     掉落行解析 index 6(Drops:"itemId 概率" 空格对)。
/// 竞技场 46 种怪全部是原版怪名、原版 Data/Monsters 都有行(1.6.15),所以原生就能查;
/// 本类只做防御性兜底:若其他 mod 删掉了原版行,注册时按目录值重建,保证 F1 永不空白。</summary>
public static class MonsterDataRegistry
{
    // Data/Monsters 行字段索引(与 Monster.parseMonsterInfo / LookupAnything.DataParser 对齐)
    public const int IndexHealth = 0;
    public const int IndexDamage = 1;
    public const int IndexDrops = 6;
    public const int IndexResilience = 7;
    public const int IndexJitteriness = 8;
    public const int IndexMoveThreshold = 9;
    public const int IndexSpeed = 10;
    public const int IndexMissChance = 11;
    public const int IndexMineMonster = 12;
    public const int IndexExp = 13;
    public const int IndexDisplayName = 14;
    public const int FieldCount = 15;

    /// <summary>为目录条目构建一条完整的 Data/Monsters 行(15 字段,以 '/' 分隔)。
    /// 数值用目录值(HP/伤害/经验),其余字段给合法默认值让 LookupAnything 的解析不炸;
    /// 掉落留空 —— 竞技场掉落由原版行决定,补行只保证"能解析、不空白"。</summary>
    public static string BuildRow(MonsterCatalog.Entry entry)
    {
        string[] f = new string[FieldCount];
        f[IndexHealth] = entry.Hp.ToString();
        f[IndexDamage] = entry.Dmg.ToString();
        f[2] = "0";
        f[3] = "0";
        f[4] = "false";       // isGlider: 竞技场怪全冻结,飞行与否不影响玩法
        f[5] = "0";
        f[IndexDrops] = "";   // 无掉落
        f[IndexResilience] = "0";
        f[IndexJitteriness] = "0";
        f[IndexMoveThreshold] = "0";
        f[IndexSpeed] = "0";
        f[IndexMissChance] = "0";
        f[IndexMineMonster] = "false";
        f[IndexExp] = entry.Exp.ToString();
        f[IndexDisplayName] = entry.Name;
        return string.Join("/", f);
    }

    /// <summary>收集 Data/Monsters 里缺失数据行的竞技场怪(按目录名)。注册时只补缺失,不动原版行。</summary>
    public static List<MonsterCatalog.Entry> MissingEntries(IDictionary<string, string> data)
        => MonsterCatalog.All.Where(e => !data.ContainsKey(e.Name)).ToList();
}

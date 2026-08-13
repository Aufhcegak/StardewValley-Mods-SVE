using System;
using System.Collections.Generic;
using System.Linq;
using Microsoft.Xna.Framework;
using StardewValley;
using StardewValley.Monsters;

namespace MonsterArena;

/// <summary>SVE(Stardew Valley Expanded)内容整合。
///
/// 2026-08-13 从 SVE 1.15.11 源码核对的事实:
/// 1. SVE 的 Data/Monsters 只有对原版怪物的 Fields 强化(StrongerMonsters 配置,默认关),
///    没有新增任何怪物类型;其"新怪"(Corrupt Mummy 等)是 FTM 用原版怪名 + 自定义贴图生成的换皮。
/// 2. SVE 的 CP 包加载了 Characters/Monsters/CorruptMummy、CorruptSpirit、CorruptSerpent 贴图。
/// 因此:动态收录(Data/Monsters 里非原版名的行)对 SVE 通常返回空;真正的"加 SVE 的怪" =
/// 用原版数据行 + SVE 贴图构造换皮变体进商店。
/// 3. 若玩家开了 StrongerMonsters,原版怪会被 SVE 强化 —— 用活体构造刷新目录数值,
///    商店描述/LookupAnything 兜底行与实际刷出的怪保持一致。</summary>
public static class SveMonsterCatalog
{
    /// <summary>SVE 内容包 UniqueID(SMAPI ModRegistry 检测用,2026-08-13 从 SVE 1.15.11
    /// manifest 核对:CP 包是 FlashShifter.StardewValleyExpandedCP,配套 dll 是
    /// FlashShifter.SVECode,FTM 包是 FlashShifter.SVE-FTM;三件套一起装,查 CP 包即可)。</summary>
    public const string SveUniqueId = "FlashShifter.StardewValleyExpandedCP";

    /// <summary>SVE 怪在商店里的区域分组名。</summary>
    public const string RegionName = "星露谷扩展";

    // Data/Monsters 行字段索引(与 MonsterDataRegistry / Monster.parseMonsterInfo 对齐)
    private const int IndexHealth = 0;
    private const int IndexDamage = 1;
    private const int IndexExp = 13;
    private const int IndexDisplayName = 14;

    /// <summary>不适合竞技场的数据行(1.6.15 核对):环境/事件实体,构造出来没法打
    /// (0 伤害、纯飞行物、无贴图碰撞)。动态收录时跳过;其余非目录行(如 Truffle Crab)
    /// 是正经可战斗怪物,正常收录。</summary>
    private static readonly HashSet<string> NonFightableRows = new(StringComparer.OrdinalIgnoreCase)
    {
        "Fireball", // 火山火球:1 血飞行物,竞技场冻结态下行为异常
        "Crow",     // 1 血 0 伤环境乌鸦
        "Frog",     // 1 血 0 伤环境青蛙
        "Cat",      // 300 血 0 伤,玛妮家的猫(事件实体)
    };

    // SVE 换皮变体:原版数据行 + SVE 贴图(贴图由 SVE CP 包加载,仅 SVE 环境存在)。
    // 数据核对 2026-08-13:Mummy 260/30/20、Ghost 96/10/15、Serpent 150/23/20。
    private static readonly (string VariantName, string BaseName, string Texture)[] Variants =
    {
        ("Corrupt Mummy",   "Mummy",   "Characters\\Monsters\\CorruptMummy"),
        ("Corrupt Spirit",  "Ghost",   "Characters\\Monsters\\CorruptSpirit"),
        ("Corrupt Serpent", "Serpent", "Characters\\Monsters\\CorruptSerpent"),
    };

    /// <summary>从 Data/Monsters 构建 SVE 怪物条目:跳过目录已有的原版怪名(46 种)。
    /// 行数不足/数值非法/血量为 0 的坏行直接跳过(构造器也会失败,不如不进商店)。
    /// 价格启发式:hp×2 + dmg×40 + exp×80,夹在 400..9999 —— 与原版目录价格区间一致;
    /// 原版 46 种是手工调价,新怪无法手工调,公式保证强度与价格单调一致。</summary>
    public static List<MonsterCatalog.Entry> BuildEntries(IDictionary<string, string> data)
    {
        var result = new List<MonsterCatalog.Entry>();
        if (data == null)
            return result;

        var existing = new HashSet<string>(MonsterCatalog.All.Select(e => e.Name));
        foreach (var pair in data)
        {
            string name = pair.Key;
            if (string.IsNullOrWhiteSpace(name) || existing.Contains(name) || NonFightableRows.Contains(name))
                continue;
            string row = pair.Value;
            if (string.IsNullOrWhiteSpace(row))
                continue;

            string[] f = row.Split('/');
            if (f.Length <= IndexDisplayName)
                continue;
            if (!int.TryParse(f[IndexHealth], out int hp) || hp <= 0)
                continue;
            if (!int.TryParse(f[IndexDamage], out int dmg))
                continue;
            if (!int.TryParse(f[IndexExp], out int exp))
                continue;

            string display = f[IndexDisplayName];
            if (string.IsNullOrWhiteSpace(display))
                display = name;
            int price = Math.Clamp(hp * 2 + dmg * 40 + exp * 80, 400, 9999);

            // 泛型构造器按数据行实例化;名称闭包捕获,防 foreach 变量共享。
            string monsterName = name;
            result.Add(new MonsterCatalog.Entry(RegionName, monsterName, hp, dmg, exp, price,
                p => new Monster(monsterName, p)));
        }
        return result;
    }

    /// <summary>SVE 换皮变体:原版怪数据行 + SVE 专属贴图(如 Corrupt Mummy = Mummy 数据 +
    /// CorruptMummy 贴图)。SVE 的 FTM 就是这么生成它们的(MonsterName 用原版名 + Sprite 换皮),
    /// 竞技场商店直接卖变体。贴图帧尺寸沿用原版数据行的 SpriteWidth/Height。
    /// 变体构造为泛型 Monster(不带原版类特殊 AI),与目录里 MakeMummy 等换壳思路一致,
    /// 竞技场冻结态下行为稳定。</summary>
    public static List<MonsterCatalog.Entry> BuildVariantEntries(IDictionary<string, string> data)
    {
        var result = new List<MonsterCatalog.Entry>();
        if (data == null)
            return result;

        foreach (var (variant, baseName, texture) in Variants)
        {
            if (!data.TryGetValue(baseName, out string row) || string.IsNullOrWhiteSpace(row))
                continue;
            string[] f = row.Split('/');
            if (f.Length <= IndexDisplayName)
                continue;
            if (!int.TryParse(f[IndexHealth], out int hp) || hp <= 0)
                continue;
            if (!int.TryParse(f[IndexDamage], out int dmg))
                continue;
            if (!int.TryParse(f[IndexExp], out int exp))
                continue;

            int price = Math.Clamp(hp * 2 + dmg * 40 + exp * 80, 400, 9999);
            string monName = variant;
            string tex = texture;
            result.Add(new MonsterCatalog.Entry(RegionName, monName, hp, dmg, exp, price, p =>
            {
                var m = new Monster(baseName, p);
                // 换 SVE 贴图,帧尺寸保持原版数据行定义的尺寸(换皮不改帧布局)
                m.Sprite = new AnimatedSprite(tex, 0, m.Sprite.SpriteWidth, m.Sprite.SpriteHeight);
                return m;
            }));
        }
        return result;
    }

    /// <summary>用活体构造刷新目录数值:把每个目录条目实际构造一次,把真实 MaxHealth/
    /// DamageToFarmer/ExperienceGained 同步回条目 —— 商店描述与 LookupAnything 兜底行
    /// 永远等于实际刷出的怪。原版下构造值 = 数据值,无变化;SVE 开了 StrongerMonsters
    /// (或任何 mod 改数据)时自动跟上。构造失败(数据缺失/贴图缺失)的条目保持原值。</summary>
    public static void RefreshStatsFromLiveData()
    {
        foreach (var e in MonsterCatalog.All)
        {
            try
            {
                var m = e.Factory(Vector2.Zero);
                e.Hp = m.MaxHealth;
                e.Dmg = m.DamageToFarmer;
                e.Exp = m.ExperienceGained;
            }
            catch (Exception)
            {
                // 数据/贴图缺失等:保持目录原值,商店仍可展示
            }
        }
    }

    /// <summary>把 SVE 条目追加进目录(幂等:先移除旧追加再添加,防返回标题后重复累积)。
    /// 返回追加数量。</summary>
    public static int AppendToCatalog(IEnumerable<MonsterCatalog.Entry> entries)
    {
        var list = entries?.ToList() ?? new List<MonsterCatalog.Entry>();
        if (list.Count == 0)
            return 0;
        MonsterCatalog.All.RemoveAll(e => e.Region == RegionName);
        MonsterCatalog.All.AddRange(list);
        return list.Count;
    }
}

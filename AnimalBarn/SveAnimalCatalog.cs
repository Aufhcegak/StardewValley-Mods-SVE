using System.Collections.Generic;
using System.Linq;

namespace AnimalBarn;

/// <summary>SVE(Stardew Valley Expanded)动物整合。
/// 数据核对 2026-08-13(SVE 1.15.11 master 源码 code/other/FarmAnimals.json):
/// - 骆驼 FlashShifter.StardewValleyExpandedCP_Camel:Barn,12000g,0 天成年,2 天产,
///   产物 FlashShifter.StardewValleyExpandedCP_Camel_Wool(骆驼毛 450g);
/// - 鹅   FlashShifter.StardewValleyExpandedCP_Goose:Coop,6000g,7 天成年,2 天产,
///   产物 FlashShifter.StardewValleyExpandedCP_Goose_Egg(鹅蛋 300g,1% 金鹅蛋);
/// - 熊   FlashShifter.StardewValleyExpandedCP_Bear:Barn,14000g,0 天成年,0 天产,
///   产物 FlashShifter.StardewValleyExpandedCP_Honey_Jar(蜂蜜罐 1000g,不产型动物)。
/// 定价沿用目录规则:BuyPrice = VanillaPrice×9/10。SVE 动物的解锁走 SVE 自己的
/// PremiumBarn/PremiumCoop 建筑与事件,养殖场这边统一按整体等级 5 解锁(最高档)。
/// 仅 SVE 检测到后由 ModEntry 追加进 Active,无 SVE 时列表为空、行为与原版一致。</summary>
public static class SveAnimalCatalog
{
    /// <summary>SVE 内容包 UniqueID(2026-08-13 从 SVE 1.15.11 manifest 核对)。</summary>
    public const string SveUniqueId = "FlashShifter.StardewValleyExpandedCP";

    /// <summary>SVE 动物(运行时追加到 FarmAnimalCatalog.GetAll 的视图)。</summary>
    public static readonly List<FarmAnimalCatalog.AnimalInfo> Active = new();

    public static readonly FarmAnimalCatalog.AnimalInfo[] SveAnimals =
    {
        new(RoomType.Camel, "FlashShifter.StardewValleyExpandedCP_Camel", 12000, 10800, 0, "(O)FlashShifter.StardewValleyExpandedCP_Camel_Wool", 2),
        new(RoomType.Goose, "FlashShifter.StardewValleyExpandedCP_Goose",  6000,  5400, 7, "(O)FlashShifter.StardewValleyExpandedCP_Goose_Egg", 2),
        new(RoomType.Bear,  "FlashShifter.StardewValleyExpandedCP_Bear",  14000, 12600, 0, "(O)FlashShifter.StardewValleyExpandedCP_Honey_Jar", 0),
    };

    /// <summary>把 SVE 动物加入可售视图(幂等:先清空再添加,防重复累积)。</summary>
    public static void Activate()
    {
        Active.Clear();
        Active.AddRange(SveAnimals);
    }
}

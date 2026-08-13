using StardewValley;
#nullable enable

namespace BetterJunimos.Utils;

/// <summary>
/// 幽灵自动机的出工规则(合并自 JunimoTaskScheduler 的 BjConfigBridge):
/// 让无实体自动机的行为与实体祝尼魔一致——天气/季节/时间/温室/工资/收割偏好。
/// 合并后与 BJ 同程序集,直接读 Config/Util.Progression/Util.Payments,无反射。
/// CanWorkInWinter/Rain/Evenings 走 Util.Progression 属性(含技能进度解锁逻辑,
/// 与实体祝尼魔的出工判定完全一致);收割偏好读 Config 直接值(BJ 内部也是这么读的)。
/// 任何读取异常 → 放行,不影响干活。
/// </summary>
internal static class GhostWorkRules
{
    /// <summary>工资制:开了工资制但今天还没付工资 → 罢工(与实体祝尼魔一致)。</summary>
    public static bool WorkAllowed()
    {
        try
        {
            if (!BetterJunimos.Config.JunimoPayment.WorkForWages) return true;
            return Util.Payments.WereJunimosPaidToday;
        }
        catch
        {
            return true;
        }
    }

    /// <summary>
    /// 这个地点现在能不能干活(与 JunimoHut 出工 gate 一致):
    /// 温室只受 CanWorkInGreenhouse 门;户外受 冬季/下雨/时间(夜晚 19:00 或全天)门。
    /// 任何读取异常 → 放行。
    /// </summary>
    public static bool LocationWorkAllowed(GameLocation loc)
    {
        if (loc == null) return true;
        try
        {
            if (loc.IsGreenhouse)
                return BetterJunimos.Config.JunimoImprovements.CanWorkInGreenhouse;

            if (loc.IsWinterHere() && !Util.Progression.CanWorkInWinter) return false;
            if (loc.IsRainingHere() && !Util.Progression.CanWorkInRain) return false;

            int quittingTime = Util.Progression.CanWorkInEvenings ? 2400 : 1900;
            return Game1.timeOfDay <= quittingTime;
        }
        catch
        {
            return true;
        }
    }

    /// <summary>
    /// 这个作物该不该跳过收割(照 HarvestCropsAbility.ShouldAvoidHarvesting):
    /// 不收获花 / 不收获巨大作物(南瓜·花椰菜·甜瓜·粉瓜),最后一天 28 号全收例外。
    /// </summary>
    public static bool ShouldSkipHarvest(Crop crop)
    {
        if (crop == null) return false;
        try
        {
            var improvements = BetterJunimos.Config.JunimoImprovements;
            if (improvements.HarvestEverythingOn28th && Game1.dayOfMonth >= 28)
            {
                // 向日葵 421:只在秋天 28 号全收(向日葵秋天后枯萎);其余作物 28 号全收
                if (crop.indexOfHarvest.Value != "421" || Game1.IsFall)
                    return false;
            }

            var item = new StardewValley.Object(crop.indexOfHarvest.Value, 1);
            if (improvements.AvoidHarvestingGiants && GiantCrops.Contains(item.ParentSheetIndex))
                return true;
            if (improvements.AvoidHarvestingFlowers && item.Category == StardewValley.Object.flowersCategory)
                return true;
            return false;
        }
        catch
        {
            return false;
        }
    }

    // 巨大作物:南瓜、花椰菜、甜瓜、粉瓜(与 HarvestCropsAbility 一致)
    private static readonly System.Collections.Generic.HashSet<int> GiantCrops = new() { 190, 254, 276, 889 };
}

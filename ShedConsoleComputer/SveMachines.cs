using System.Collections.Generic;

namespace ShedConsoleComputer
{
    /// <summary>SVE(Stardew Valley Expanded)新增机器 ID 清单。
    /// 来源:SVE 1.15.11 安装包 code/Items/Machines.json 的 Data/BigCraftables + Data/Machines 编辑
    /// (2026-08-13 从 SVE master 源码核对)。
    /// 说明:Statue Of Treasure 是"无输入"(HasInput=false, DayUpdate 触发)的产出机,不吃投料,
    /// 不纳入;WineryKegsOutputRules(木桶加速)整块被 SVE 注释掉,不存在;Galdoran Gem 与
    /// Goose Egg Mayo 是对原版水晶球/蛋黄酱机的输出规则追加,机器本体已是原版,无需列入。
    /// ModEntry 检测到 SVE 时并入 AutomationCore.SveMachineIds,自动纳入自动化。</summary>
    public static class SveMachines
    {
        public static readonly string[] Ids =
        {
            "FlashShifter.StardewValleyExpandedCP_Butter_Churner",  // 黄油搅拌器:奶油 → 黄油
            "FlashShifter.StardewValleyExpandedCP_Yarn_Spooler",    // 纺纱机:羊毛 → 纱线
        };
    }
}

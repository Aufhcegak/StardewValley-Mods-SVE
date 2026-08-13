namespace ShedConsoleComputer
{
    /// <summary>Mod 配置，可在游戏目录 <c>Mods/ShedConsoleComputer/config.json</c> 或 GMCM 中修改。</summary>
    public class ModConfig
    {
        /// <summary>小桶空时，按优先级从投料箱自动投放原料。</summary>
        public bool AutoFeed { get; set; } = true;

        /// <summary>机器加工完成时，自动把产物收进成果箱。</summary>
        public bool AutoCollect { get; set; } = true;

        /// <summary>是否把木桶（陈酿）纳入自动化。</summary>
        public bool IncludeCasks { get; set; } = true;

        /// <summary>是否把罐头瓶纳入自动化。</summary>
        public bool IncludePreservesJar { get; set; } = false;

        /// <summary>是否把"有输入规则的数据驱动机器"也纳入自动化(熔炉/织布机/种子制造机,
        /// 以及 SVE 等 mod 新增的机器)。默认关:只管小桶/木桶/罐头瓶三种原版机器。
        /// 注:SVE 的机器在检测到 SVE 时自动纳入,不受本开关控制。</summary>
        public bool IncludeModdedMachines { get; set; } = false;
    }
}

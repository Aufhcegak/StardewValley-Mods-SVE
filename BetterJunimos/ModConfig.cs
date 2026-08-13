using System.Collections.Generic;
using StardewModdingAPI;

namespace BetterJunimos {
    internal class ModConfig {
        public Dictionary<string, bool> JunimoAbilities { get; set; } = new();

        public HutSettings JunimoHuts { get; set; } = new();

        internal class HutSettings {
            public int MaxJunimos { get; set; } = 3;
            public int MaxRadius { get; set; } = 8;
            public bool AvailableAfterCommunityCenterComplete { get; set; } = true;
            public bool AvailableImmediately { get; set; }
            public bool ReducedCostToConstruct { get; set; } = true;
            public bool FreeToConstruct { get; set; }
        }

        public JunimoImprovement JunimoImprovements { get; set; } = new();

        internal class JunimoImprovement {
            public bool CanWorkInRain { get; set; } = true;
            public bool CanWorkInWinter { get; set; } = true;
            public bool CanWorkInEvenings { get; set; } = true;
            public bool CanWorkInGreenhouse { get; set; } = true;
            public bool WorkFaster { get; set; } = true;
            public bool WorkRidiculouslyFast { get; set; }
            public bool AvoidHarvestingFlowers { get; set; } = true;
            public bool AvoidHarvestingGiants { get; set; } = true;
            public bool HarvestEverythingOn28th { get; set; } = true;
            public bool AvoidPlantingCoffee { get; set; } = true;
            public bool AvoidPlantingOutOfSeason { get; set; } = true;
            /// <summary>祝尼魔自动施肥的取用优先级：生长激素优先 / 肥料优先（同优先级内按箱子摆放顺序取第一个）。</summary>
            public FertilizerPriority FertilizerPriority { get; set; } = FertilizerPriority.SpeedGroFirst;
        }

        public JunimoPayments JunimoPayment { get; set; } = new();

        internal class JunimoPayments {
            public bool WorkForWages { get; set; }
            public PaymentAmount DailyWage { get; set; } = new();

            internal class PaymentAmount {
                public int ForagedItems { get; set; } = 1;
                public int Flowers { get; set; }
                public int Fruit { get; set; }
                public int Wine { get; set; }
            }

            public bool GiveExperience { get; set; }
        }

        public FunSettings FunChanges { get; set; } = new();

        internal class FunSettings {
            public float RainyJunimoSpiritFactor = 0.7f;
            public bool JunimosAlwaysHaveLeafUmbrellas { get; set; }
            public bool MoreColorfulLeafUmbrellas { get; set; }
            public bool InfiniteJunimoInventory { get; set; }
        }

        public OtherSettings Other { get; set; } = new();

        internal class OtherSettings {
            public SButton SpawnJunimoKeybind { get; set; } = SButton.J;
            public bool ReceiveMessages { get; set; } = true;
            public bool HutClickEnabled { get; set; } = true;
            public SButton HutMenuKeybind { get; set; } = SButton.None;
        }

        public JunimoProgression Progression { get; set; } = new();

        internal class JunimoProgression {
            public bool Enabled { get; set; } = true;
        }

        /// <summary>幽灵模式（合并自 JunimoTaskScheduler）：无实体祝尼魔，小屋自动机直接干活。</summary>
        public JunimoGhost Ghost { get; set; } = new();

        internal class JunimoGhost {
            /// <summary>幽灵模式总开关：开 = 实体祝尼魔不生成，农活由幽灵自动机完成；关 = 完全回退 BJ 原版实体行为。</summary>
            public bool Enabled { get; set; } = true;
        }
    }

    /// <summary>祝尼魔施肥优先级：生长激素（Speed-Gro 465/466/918）优先，还是其余肥料（品质/保湿系）优先。</summary>
    internal enum FertilizerPriority {
        SpeedGroFirst,
        FertilizerFirst,
    }
}
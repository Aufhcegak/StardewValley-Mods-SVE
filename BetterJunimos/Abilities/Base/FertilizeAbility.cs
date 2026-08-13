using System;
using System.Linq;
using System.Collections.Generic;
using BetterJunimos.Utils;
using Microsoft.Xna.Framework;
using StardewModdingAPI;
using StardewValley;
using StardewValley.Characters;
using StardewValley.Objects;
using StardewValley.TerrainFeatures;
using SObject = StardewValley.Object;

namespace BetterJunimos.Abilities {
    /// <summary>
    /// 祝尼魔自动施肥：从小屋箱子取生长激素（Speed-Gro 系）或肥料，施到小屋范围内的可种植地上。
    /// 施肥规则照搬原版 sdv-src HoeDirt（CheckApplyFertilizerRules / plant(isFertilizer)）：
    ///   - 已施肥的田一律跳过，不替换（与金坷垃的祝尼魔行为一致）；
    ///   - 品质肥（368/369）只能施在无作物或刚种下（phase 0）的田上，出苗后不可施（原版 CanApplyFertilizer 判定）；
    ///   - 生长激素（465/466/918）、保湿土（370/371/920）、豪华肥料（919）无阶段限制；
    ///   - 树肥（805）不取用；施肥本身无季节限制（原版 HoeDirt 无季节检查，季节限制只作用于播种）。
    /// 优先级（生长激素优先 / 肥料优先）由 GMCM 配置 JunimoImprovements.FertilizerPriority 控制，
    /// 同优先级类内按箱子摆放顺序取第一个。消耗尊重 InfiniteJunimoInventory 配置（Util.RemoveItemFromChest）。
    /// 成熟作物/死作物不施肥：成熟作物留给 HarvestCrops 收割、死作物留给 ClearDeadCrops 清除，避免抢行动与浪费肥料。
    /// 类名/方法签名与 BJ 3.1.2 保持一致（金坷垃的 JunimoIntegration 反射 patch 依赖它们）。
    /// </summary>
    public class FertilizeAbility : IJunimoAbility {
        private const int ItemCategory = SObject.fertilizerCategory;
        private const string TreeFertilizer = "805";
        private List<string> _RequiredItems;

        // 生长激素（有加速效果的肥料），与原版 HoeDirt.GetFertilizerSpeedBoost 的 ID 集合一致
        private static readonly HashSet<string> SpeedGroIds = new() { "465", "466", "918" };

        // 金坷垃（JinKeLa mod 的 FertilizerLogic.ItemId，Category 同为 -19）：
        // 它不写 HoeDirt.fertilizer 字段（存 modData，由 JinKeLa 自己的调度器/集成补丁施放），
        // BJ 若把它当普通肥料取用会把 (O)Claude.JinKeLa 写进 fertilizer 字段——字段被写坏
        // （加速/品质/保湿全失效，且该田从此"已施肥"无法再施真肥料），还白消耗金坷垃。
        // 所以取用阶段一律跳过它；"田能不能施肥"判定保持包含（IsActionAvailable 为真时
        // 金坷垃的 JunimoIntegration.PerformPrefix 会接管施放）。
        internal const string JinKeLaItemId = "Claude.JinKeLa";

        public string AbilityName() {
            return "Fertilize";
        }

        public bool IsActionAvailable(GameLocation location, Vector2 pos, Guid guid) {
            if (!location.terrainFeatures.ContainsKey(pos)) return false;
            if (location.terrainFeatures[pos] is not HoeDirt hd) return false;
            var chest = Util.GetHutFromId(guid)?.GetOutputChest();
            return chest is not null && IsFertilizable(hd, chest);
        }

        public bool PerformAction(GameLocation location, Vector2 pos, JunimoHarvester junimo, Guid guid) {
            var hut = Util.GetHutFromId(guid);
            if (hut is null) return false;
            var chest = hut.GetOutputChest();
            if (chest is null) return false;

            return TryFertilizeFromChest(location, pos, chest);
        }

        /// <summary>
        /// 幽灵/外部调度器入口（JunimoTaskScheduler 幽灵自动机反射调用）：
        /// 对 pos 的田做一次完整施肥——判定→选肥→施加→扣库存，规则与
        /// IsActionAvailable/PerformAction 完全一致（已施肥跳过、阶段限制、
        /// 优先级配置、InfiniteJunimoInventory）。任何失败返回 false，不抛异常。
        /// </summary>
        public static bool TryFertilizeFromChest(GameLocation location, Vector2 pos, Chest chest) {
            try {
                if (chest is null) return false;
                if (!location.terrainFeatures.TryGetValue(pos, out var feature) || feature is not HoeDirt hd) return false;
                if (!IsFertilizable(hd, chest)) return false;

                var foundItem = ChooseFertilizer(chest, hd);
                if (foundItem is null) return false;
                if (!ApplyFertilizer(location, pos, hd, foundItem)) return false;

                Util.RemoveItemFromChest(chest, foundItem);
                return true;
            }
            catch (Exception ex) {
                BetterJunimos.SMonitor.Log($"TryFertilizeFromChest 异常(location={location?.Name}, pos={pos}): {ex}", LogLevel.Info);
                return false;
            }
        }

        /// <summary>这块田现在能被施肥吗（已施肥跳过、成熟/死作物跳过、箱子有可用肥料）。</summary>
        private static bool IsFertilizable(HoeDirt hd, Chest chest) {
            // 已施肥：跳过（与金坷垃一致，不替换）
            if (hd.HasFertilizer()) return false;
            // 成熟作物优先留给 HarvestCrops 收割、死作物留给 ClearDeadCrops 清除
            if (hd.crop is { dead.Value: true } || hd.readyForHarvest()) return false;

            return HutHasApplicableFertilizer(chest, hd);
        }

        public List<string> RequiredItems() {
            // this is heavy, cache it
            if (_RequiredItems is not null) return _RequiredItems;
            var fertilizers = Game1.objectData.Where(pair =>
                pair.Value.Category == StardewValley.Object.fertilizerCategory && pair.Key != TreeFertilizer);
            _RequiredItems = (from kvp in fertilizers select kvp.Key).ToList();

            return _RequiredItems;
        }

        /// <summary>箱子里是否存在这块田能用的肥料（逐项过原版 CanApplyFertilizer 规则）。</summary>
        private static bool HutHasApplicableFertilizer(Chest chest, HoeDirt hd) {
            foreach (var item in chest.Items) {
                if (item is null || item.Category != ItemCategory || item.ItemId == TreeFertilizer) continue;
                if (hd.CanApplyFertilizer(item.QualifiedItemId)) return true;
            }
            return false;
        }

        /// <summary>
        /// 按配置的优先级从箱子选肥料：生长激素优先 → 先取 Speed-Gro 系；肥料优先 → 先取其余。
        /// 逐项过原版 CanApplyFertilizer（品质肥出苗后不可施等），同优先级内取箱子里第一个。
        /// 金坷垃（Claude.JinKeLa）永不被 BJ 取用（见 JinKeLaItemId 注释）。
        /// </summary>
        private static Item ChooseFertilizer(Chest chest, HoeDirt hd) {
            Item speedGro = null;
            Item other = null;
            foreach (var item in chest.Items) {
                if (item is null || item.Category != ItemCategory || item.ItemId == TreeFertilizer) continue;
                if (item.ItemId == JinKeLaItemId) continue; // 金坷垃由 JinKeLa 自己施放,不写 fertilizer 字段
                if (!hd.CanApplyFertilizer(item.QualifiedItemId)) continue;

                if (IsSpeedGro(item.ItemId)) {
                    speedGro ??= item;
                } else {
                    other ??= item;
                }
            }

            return BetterJunimos.Config.JunimoImprovements.FertilizerPriority == FertilizerPriority.SpeedGroFirst
                ? speedGro ?? other
                : other ?? speedGro;
        }

        /// <summary>是否生长激素系（有加速效果的肥料），ID 集合与原版 HoeDirt.GetFertilizerSpeedBoost 一致。</summary>
        private static bool IsSpeedGro(string itemId) => SpeedGroIds.Contains(itemId);

        /// <summary>
        /// 施肥本体：照原版 HoeDirt.plant(itemId, who, isFertilizer: true) 的实现
        /// （fertilizer 存 QualifiedItemId + applySpeedIncreases 重算作物生长加速），仅声音加 isOnScreen 保护。
        /// 返回是否施放成功（执行前再查一次原版规则，防多只祝尼魔同抢一块田）。
        /// 玩家缺失（标题画面/极端情况）时跳过加速重算——施肥本身不依赖玩家。
        /// </summary>
        private static bool ApplyFertilizer(GameLocation location, Vector2 pos, HoeDirt hd, Item item) {
            if (!hd.CanApplyFertilizer(item.QualifiedItemId)) return false;

            hd.fertilizer.Value = item.QualifiedItemId;
            if (Game1.player is not null) {
                hd.applySpeedIncreases(Game1.player);
            }
            if (Utility.isOnScreen(Utility.Vector2ToPoint(pos), 64, location)) {
                location.playSound("dirtyHit");
            }
            return true;
        }
    }
}

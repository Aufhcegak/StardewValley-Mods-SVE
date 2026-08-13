using System;
using System.Linq;
using BetterJunimos.Utils;
using Microsoft.Xna.Framework;
using StardewValley;
using StardewValley.Characters;
using StardewValley.Objects;
using StardewValley.TerrainFeatures;
using System.Collections.Generic;
using StardewModdingAPI;
using StardewValley.Buildings;
using SObject = StardewValley.Object;

namespace BetterJunimos.Abilities {
    public class PlantCropsAbility : IJunimoAbility {
        int ItemCategory = SObject.SeedsCategory;
        private readonly IMonitor Monitor;

        private const string SunflowerSeeds = "431";
        static Dictionary<string, Dictionary<string, bool>> cropSeasons = new();

        internal PlantCropsAbility(IMonitor Monitor) {
            this.Monitor = Monitor;
            var seasons = new List<string> { "spring", "summer", "fall", "winter" };
            foreach (string season in seasons) {
                cropSeasons[season] = new Dictionary<string, bool>();
            }
        }

        public string AbilityName() {
            return "PlantCrops";
        }

        public bool IsActionAvailable(GameLocation location, Vector2 pos, Guid guid) {
            var plantable = location.terrainFeatures.ContainsKey(pos) && location.terrainFeatures[pos] is HoeDirt { crop: null } && !location.objects.ContainsKey(pos);
            if (!plantable) return false;

            // todo: this section is potentially slow and might be refined
            JunimoHut hut = Util.GetHutFromId(guid);
            Chest chest = hut.GetOutputChest();
            string cropType = BetterJunimos.CropMaps.GetCropForPos(hut, pos);
            Item foundItem = PlantableSeed(location, chest, cropType);

            return foundItem is not null;
        }

        public bool PerformAction(GameLocation location, Vector2 pos, JunimoHarvester junimo, Guid guid) {
            JunimoHut hut = Util.GetHutFromId(guid);
            if (hut is null) return false;
            Chest chest = hut.GetOutputChest();
            if (chest is null) return false;
            string cropType = BetterJunimos.CropMaps.GetCropForPos(hut, pos);
            Item foundItem = PlantableSeed(location, chest, cropType);
            if (foundItem is null) {
                Monitor.Log($"No seed to plant at {location.Name} [{pos.X} {pos.Y}]", LogLevel.Warn);
                return false;
            }

            if (Plant(location, pos, foundItem.ItemId)) {
                Util.RemoveItemFromChest(chest, foundItem);
                return true;
            }

            BetterJunimos.SMonitor.Log($"PerformAction did not plant", LogLevel.Warn);
            return false;
        }

        /// <summary>
        /// 幽灵/外部调度器入口（JunimoTaskScheduler 幽灵自动机反射调用）：
        /// 对 pos 的田做一次完整播种——判定→选种→种下→扣库存，规则与
        /// IsActionAvailable/PerformAction 完全一致（季节/温室/棚架 CropMap/
        /// 咖啡/避季配置、InfiniteJunimoInventory）。任何失败返回 false，不抛异常。
        /// </summary>
        public static bool TryPlantFromChest(GameLocation location, Vector2 pos, Chest chest, JunimoHut hut) {
            try {
                if (chest is null || hut is null) return false;
                if (!location.terrainFeatures.TryGetValue(pos, out var feature) || feature is not HoeDirt hd) return false;
                if (hd.crop is not null || location.objects.ContainsKey(pos)) return false;

                // CropMaps 在 SaveLoaded 后初始化;标题画面/异常时为 null → 不区分棚架/爬地(照旧行为)
                string cropType = BetterJunimos.CropMaps?.GetCropForPos(hut, pos);
                Item foundItem = PlantableSeed(location, chest, cropType);
                if (foundItem is null) {
                    // 幽灵自动机扫描空地无种子是常态,Debug 级(排查时开 trace)
                    BetterJunimos.SMonitor.Log($"TryPlantFromChest: 无可用种子(location={location?.Name}, pos={pos}, chestCount={chest.Items.Count})", LogLevel.Debug);
                    return false;
                }
                if (!Plant(location, pos, foundItem.ItemId)) {
                    BetterJunimos.SMonitor.Log($"TryPlantFromChest: 播种失败(location={location?.Name}, pos={pos}, seed={foundItem.ItemId})", LogLevel.Debug);
                    return false;
                }

                Util.RemoveItemFromChest(chest, foundItem);
                return true;
            }
            catch (Exception ex) {
                BetterJunimos.SMonitor.Log($"TryPlantFromChest 异常(location={location?.Name}, pos={pos}): {ex}", LogLevel.Info);
                return false;
            }
        }

        /// <summary>Get an item from the chest that is a crop seed, plantable in this season</summary>
        private static Item PlantableSeed(GameLocation location, Chest chest, string cropType = null) {
            var foundItems = chest.Items.ToList().FindAll(item => item != null
                //&& new StardewValley.Object(item.ItemId, 1).Type == "Seeds"
                && !(BetterJunimos.Config.JunimoImprovements.AvoidPlantingCoffee && item.ItemId == Util.CoffeeItemId));
            foundItems = foundItems.FindAll(item => IsCrop(item, location));
            switch (cropType) {
                case CropTypes.Trellis:
                    foundItems = foundItems.FindAll(item => IsTrellisCrop(item, location));
                    break;
                case CropTypes.Ground:
                    foundItems = foundItems.FindAll(item => !IsTrellisCrop(item, location));
                    break;
            }

            if (foundItems.Count == 0) return null;
            if (location.IsGreenhouse) return foundItems.First();
            if (!BetterJunimos.Config.JunimoImprovements.AvoidPlantingOutOfSeason) return foundItems.First();

            foreach (var foundItem in foundItems) {
                // TODO: check if item can grow to harvest before end of season
                if (foundItem.ItemId == SunflowerSeeds && Game1.IsFall && Game1.dayOfMonth >= 25) {
                    // there is no way that a sunflower planted on Fall 25 will grow to harvest
                    continue;
                }

                var key = foundItem.ItemId;
                // 季节缓存:查不到(幽灵自动机静态入口在实例 ctor 未跑时 cropSeasons 为空/
                // 未知季节)按"不在季"降级处理,绝不抛异常——原 try/catch 在缓存缺失时会
                // 在 catch 里再抛一次(KeyNotFoundException),把异常漏出 PlantableSeed。
                if (!cropSeasons.TryGetValue(Game1.currentSeason, out var seasonCache)) {
                    continue;
                }
                if (!seasonCache.TryGetValue(key, out var inSeason)) {
                    var crop = new Crop(key, 0, 0, location);
                    inSeason = crop.IsInSeason(location);
                    seasonCache[key] = inSeason;
                }
                if (inSeason) {
                    return foundItem;
                }
            }

            return null;
        }

        private static bool IsTrellisCrop(Item item, GameLocation location) {
            Crop crop = new Crop(item.ItemId, 0, 0, location);
            return crop.raisedSeeds.Value;
        }

        //Verify if the item is a crop seed
        private static bool IsCrop(Item item, GameLocation location) {
            return (item.Category == -74 || item.ItemId == Util.CoffeeItemId) && item.ItemId != "770" && item.ItemId != "MixedFlowerSeeds" && !Tree.GetWildTreeSeedLookup().Keys.Contains(item.ItemId) &&
                !Game1.fruitTreeData.Keys.Contains(item.ItemId);
        }

        public List<string> RequiredItems() {
            return new List<string> { ItemCategory.ToString() };
        }

        private static bool Plant(GameLocation location, Vector2 pos, string index) {
            Crop crop = new Crop(index, (int)pos.X, (int)pos.Y, location);

            if (!location.IsGreenhouse && !crop.IsInSeason(location) && BetterJunimos.Config.JunimoImprovements.AvoidPlantingOutOfSeason) {
                BetterJunimos.SMonitor.Log($"Crop {crop} ({index}) cannot be planted in {Game1.currentSeason}", LogLevel.Warn);
                return false;
            }

            if (location.terrainFeatures[pos] is not HoeDirt hd) return true;
            hd.crop = crop;
            applySpeedIncreases(hd);
            ApplyPaddy(hd, location);

            if (Utility.isOnScreen(Utility.Vector2ToPoint(pos), 64, location)) {
                if (crop.raisedSeeds.Value) location.playSound("stoneStep");
                location.playSound("dirtyHit");
            }

            // 标题画面/极端情况 stats 未初始化时跳过统计(播种本身不依赖它)。
            // 注意:Game1.stats 的 getter 会解引用 Game1.player(→ player.stats),
            // 玩家缺失时访问它本身就会 NRE——必须用 player 判空,不能写 Game1.stats != null。
            if (Game1.player != null) {
                ++Game1.stats.SeedsSown;
            }
            return true;
        }

        private static void ApplyPaddy(HoeDirt hd, GameLocation location) {
            hd.nearWaterForPaddy.Value = -1;
            if (!hd.hasPaddyCrop()) return;
            if (!hd.paddyWaterCheck()) return;
            hd.state.Value = 1;
            hd.updateNeighbors();
        }

        private static void applySpeedIncreases(HoeDirt hd) {
            var who = Game1.player;
            // 玩家缺失(标题画面/极端情况)时跳过加速重算——播种本身不依赖玩家
            if (who is null) return;

            if (hd.crop == null) return;

            var paddyWaterCheck = hd.paddyWaterCheck();
            var fertilizerSpeedBoost = hd.GetFertilizerSpeedBoost();
            var agriculturalist = who.professions.Contains(5);

            if (fertilizerSpeedBoost <= 0 && !agriculturalist && !paddyWaterCheck) return;

            hd.crop.ResetPhaseDays();
            var num1 = 0;
            for (var index = 0; index < hd.crop.phaseDays.Count - 1; ++index) num1 += hd.crop.phaseDays[index];
            var num2 = fertilizerSpeedBoost;

            if (paddyWaterCheck) num2 += 0.25f;
            if (agriculturalist) num2 += 0.1f;
            var num3 = (int)Math.Ceiling((double)num1 * num2);
            for (var index1 = 0; num3 > 0 && index1 < 3; ++index1) {
                for (var index2 = 0; index2 < hd.crop.phaseDays.Count; ++index2) {
                    if ((index2 > 0 || hd.crop.phaseDays[index2] > 1) && hd.crop.phaseDays[index2] != 99999) {
                        hd.crop.phaseDays[index2]--;
                        --num3;
                    }

                    if (num3 <= 0) break;
                }
            }
        }
    }
}

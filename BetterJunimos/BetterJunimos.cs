using HarmonyLib;
using StardewModdingAPI;
using StardewModdingAPI.Events;
using StardewValley.Buildings;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using BetterJunimos.Patches;
using StardewValley;
using StardewValley.Characters;
using StardewValley.Menus;
using BetterJunimos.Utils;
using StardewValley.Objects;
using static StardewValley.Menus.CarpenterMenu;

namespace BetterJunimos {
    public class BetterJunimos : Mod {
        internal static ModConfig Config;
        internal static IMonitor SMonitor;
        internal static IModHelper SHelper;
        internal static Maps CropMaps;

        private IGenericModConfigMenuApi configMenu;
        internal static IContentPatcherAPI ContentPatcherAPI;

        /// <summary>自动测试钩子:autotest.txt 存在时,标题画面自动跑集成测试(不加载存档)。</summary>
        private bool autotestPending;

        /// <summary>The mod entry point, called after the mod is first loaded.</summary>
        /// <param name="helper">Provides simplified APIs for writing mods.</param>
        public override void Entry(IModHelper helper) {
            SMonitor = Monitor;
            SHelper = helper;

            Config = helper.ReadConfig<ModConfig>();
            SaveConfig();

            Util.Reflection = helper.Reflection;

            Util.Abilities = new JunimoAbilities(Config.JunimoAbilities, Monitor);
            Util.Payments = new JunimoPayments(Config.JunimoPayment);
            Util.Progression = new JunimoProgression(ModManifest, Monitor, Helper);
            Util.Greenhouse = new JunimoGreenhouse(ModManifest, Monitor, Helper);

            helper.Events.Content.AssetRequested += BuildingEditor.OnAssetRequested;
            helper.Events.Content.AssetRequested += JunimoEditor.OnAssetRequested;

            helper.Events.GameLoop.OneSecondUpdateTicked += Util.Progression.ConfigureFromWizard;
            helper.Events.Input.ButtonPressed += OnButtonPressed;
            helper.Events.Display.MenuChanged += OnMenuChanged;
            helper.Events.GameLoop.GameLaunched += OnGameLaunched;
            helper.Events.GameLoop.DayStarted += OnDayStarted;
            helper.Events.GameLoop.SaveLoaded += OnSaveLoaded;
            helper.Events.GameLoop.Saving += OnSaving;
            helper.Events.World.BuildingListChanged += OnBuildingListChanged;
            // 幽灵模式自动机 + 任务池节流扫描（内部按 60 tick 节流）
            helper.Events.GameLoop.UpdateTicked += OnGhostUpdateTicked;
            // 换天：清空幽灵自动机"今天已浇水"记录（每天新一批干地）
            helper.Events.GameLoop.DayStarted += (_, _) => Utils.GhostHut.OnNewDay();
            // 回标题：清任务池（防跨存档残留任务）
            helper.Events.GameLoop.ReturnedToTitle += (_, _) => Patches.JunimoSchedulerPatches.Scheduler.Reset();

            DoHarmonyRegistration();

            helper.ConsoleCommands.Add("bj_list_huts", "List available huts", ListHuts);
            helper.ConsoleCommands.Add("bj_list_actions", "List available actions", ListActions);
            helper.ConsoleCommands.Add("bj_list_abilities", "List configurable abilities", ListConfigurableAbilities);
            helper.ConsoleCommands.Add("bj_prompt_all", "Prompt all quests", PromptAllQuests);
            helper.ConsoleCommands.Add("bj_prompt", "Prompt a quest", PromptQuest);
            helper.ConsoleCommands.Add("bj_unlock", "Unlock a quest", UnlockQuest);
            helper.ConsoleCommands.Add("bj_list_cooldowns", "List cooldowns", ListCooldowns);
            helper.ConsoleCommands.Add("bj_reset_cooldowns", "Reset cooldowns", ResetCooldowns);
            helper.ConsoleCommands.Add("bj_ghost_status", "Ghost mode: show task pool / cooldown status", GhostStatus);
            helper.ConsoleCommands.Add("bj_testtree", "Integration test: fruit tree harvest full chain (title screen, no save)", (_, _) => Patches.JunimoSchedulerPatches.RunFruitTreeIntegrationTest(Monitor));
            helper.ConsoleCommands.Add("bj_testghost", "Integration test: ghost automaton harvest/water/fruit (title screen, no save)", (_, _) => Patches.JunimoSchedulerPatches.RunGhostHutIntegrationTest(Monitor));

            // automated test hook: if autotest.txt sits next to the DLL, run integration
            // tests automatically on the title screen (used for headless runs)
            this.autotestPending = System.IO.File.Exists(System.IO.Path.Combine(helper.DirectoryPath, "autotest.txt"));
        }

        private void GhostStatus(string command, string[] args) {
            var s = Patches.JunimoSchedulerPatches.Scheduler;
            Monitor.Log($"幽灵模式: {(Config.Ghost.Enabled ? "开" : "关")};任务池 {s.PendingCount} 项;冷却任务 {s.Pending.Where(t => Patches.JunimoSchedulerPatches.Scheduler.IsOnCooldown(t.LocationKey, t.TileX, t.TileY)).Count()} 项。", LogLevel.Info);
        }

        /// <summary>幽灵自动机 + 任务池节流扫描（每 60 tick 一次，内部自行节流）。</summary>
        private void OnGhostUpdateTicked(object sender, StardewModdingAPI.Events.UpdateTickedEventArgs e) {
            // 自动测试钩子(照 JTS autotest 模式):
            // 标题画面直接跑集测——不加载任何存档(不动 Saves 目录),
            // 集测用独立临时地点,测完丢弃。content 管线在标题画面已就绪。
            if (this.autotestPending && Context.IsGameLaunched && !Context.IsWorldReady) {
                this.autotestPending = false;
                Patches.JunimoSchedulerPatches.RunFruitTreeIntegrationTest(Monitor);
                Patches.JunimoSchedulerPatches.RunGhostHutIntegrationTest(Monitor);
            }

            Utils.GhostHut.OnUpdateTicked(e.IsMultipleOf(60));
            Patches.JunimoSchedulerPatches.OnUpdateTicked(e.IsMultipleOf(60));
        }

        private void ListHuts(string command, string[] args) {
            Util.Progression.ListHuts();
        }

        private void ListActions(string command, string[] args) {
            Util.Progression.ListAllAvailableActions();
        }

        private void ListConfigurableAbilities(string command, string[] args) {
            Util.Progression.ListConfigurableAbilities();
        }

        private void PromptAllQuests(string command, string[] args) {
            Util.Progression.PromptAllQuests();
        }

        private void PromptQuest(string command, string[] args) {
            Util.Progression.SetPrompted(args[0]);
        }

        private void UnlockQuest(string command, string[] args) {
            Util.Progression.SetUnlocked(args[0]);
        }

        private void ListCooldowns(string command, string[] args) {
            Util.Abilities.ListCooldowns();
        }

        private void ResetCooldowns(string command, string[] args) {
            JunimoAbilities.ResetCooldowns();
        }

        private void DoHarmonyRegistration() {
            var harmony = new Harmony("com.hawkfalcon.BetterJunimos");
            // Thank you to Cat (danvolchek) for this harmony setup implementation
            // https://github.com/danvolchek/StardewMods/blob/master/BetterGardenPots/BetterGardenPots/BetterGardenPotsMod.cs#L29
            IList<Tuple<string, Type, Type>> replacements = new List<Tuple<string, Type, Type>>();

            // Junimo Harvester patches
            var junimoType = typeof(JunimoHarvester);
            replacements.Add("foundCropEndFunction", junimoType, typeof(PatchFindingCropEnd));
            replacements.Add("tryToHarvestHere", junimoType, typeof(PatchTryToHarvestHere));
            replacements.Add("update", junimoType, typeof(PatchJunimoShake));
            replacements.Add("pokeToHarvest", junimoType, typeof(PatchPokeToHarvest));
            replacements.Add("get_home", junimoType, typeof(PatchGet_home));
            replacements.Add("set_home", junimoType, typeof(PatchSet_home));

            // 挡路修复：祝尼魔站在传送门 tile 上时挪开（不堵门口）
            replacements.Add("update", junimoType, typeof(PatchJunimoMoveOffWarp));

            // improve pathfinding
            replacements.Add("pathfindToRandomSpotAroundHut", junimoType, typeof(PatchPathfindToRandomSpotAroundHut));
            replacements.Add("pathfindToNewCrop", junimoType, typeof(PatchPathfindDoWork));

            // Junimo Hut patches
            var junimoHutType = typeof(JunimoHut);
            replacements.Add("areThereMatureCropsWithinRadius", junimoHutType, typeof(PatchSearchAroundHut));

            // replacements for hardcoded max junimos
            replacements.Add("dayUpdate", junimoHutType, typeof(ReplaceJunimoHutdayUpdate));
            replacements.Add("Update", junimoHutType, typeof(ReplaceJunimoHutUpdate));
            replacements.Add("updateWhenFarmNotCurrentLocation", junimoHutType, typeof(ReplaceJunimoHutupdateWhenFarmNotCurrentLocation));
            replacements.Add("getUnusedJunimoNumber", junimoHutType, typeof(ReplaceJunimoHutNumber));
            replacements.Add("performTenMinuteAction", junimoHutType, typeof(ReplaceJunimoTimerNumber));

            foreach (Tuple<string, Type, Type> replacement in replacements) {
                MethodInfo original = replacement.Item2.GetMethods(BindingFlags.Instance | BindingFlags.Public).ToList()
                    .Find(m => m.Name == replacement.Item1);
                MethodInfo prefix = replacement.Item3.GetMethods(BindingFlags.Static | BindingFlags.Public)
                    .FirstOrDefault(item => item.Name == "Prefix");
                MethodInfo postfix = replacement.Item3.GetMethods(BindingFlags.Static | BindingFlags.Public)
                    .FirstOrDefault(item => item.Name == "Postfix");

                if (original == null) {
                    Monitor.Log($"Missing method {replacement.Item1}", LogLevel.Error);
                    continue;
                }

                harmony.Patch(original, prefix == null ? null : new HarmonyMethod(prefix),
                    postfix == null ? null : new HarmonyMethod(postfix));
            }

            RegisterSchedulerPatches(harmony);
        }

        /// <summary>
        /// 幽灵模式 + 任务池补丁（合并自 JunimoTaskScheduler）：
        /// 优先级 500 高于上面 BJ 自身同名补丁（400/200），保证任务池派发/幽灵拦截
        /// 先于 BJ 的能力扫描/实体流程执行。开关在补丁内部按 Config.Ghost.Enabled 判断。
        /// </summary>
        private static void RegisterSchedulerPatches(Harmony harmony) {
            var harvester = typeof(JunimoHarvester);
            var hutType = typeof(JunimoHut);
            var sp = typeof(Patches.JunimoSchedulerPatches);

            harmony.Patch(AccessTools.Method(harvester, "pathfindToNewCrop"),
                prefix: new HarmonyMethod(AccessTools.Method(sp, nameof(Patches.JunimoSchedulerPatches.BeforePathfindToNewCrop)), 500));
            harmony.Patch(AccessTools.Method(harvester, "foundCropEndFunction"),
                prefix: new HarmonyMethod(AccessTools.Method(sp, nameof(Patches.JunimoSchedulerPatches.BeforeFoundCropEnd)), 500));
            harmony.Patch(AccessTools.Method(harvester, "tryToHarvestHere"),
                prefix: new HarmonyMethod(AccessTools.Method(sp, nameof(Patches.JunimoSchedulerPatches.BeforeTryToHarvestHere)), 500));
            harmony.Patch(AccessTools.Method(hutType, "areThereMatureCropsWithinRadius"),
                prefix: new HarmonyMethod(AccessTools.Method(sp, nameof(Patches.JunimoSchedulerPatches.BeforeAreThereMatureCrops)), 500));
            harmony.Patch(AccessTools.Method(typeof(Util), nameof(Util.SpawnJunimoAtHut)),
                prefix: new HarmonyMethod(AccessTools.Method(sp, nameof(Patches.JunimoSchedulerPatches.SuppressJunimoSpawn)), 500));
            harmony.Patch(AccessTools.Method(hutType, "dayUpdate"),
                postfix: new HarmonyMethod(AccessTools.Method(sp, nameof(Patches.JunimoSchedulerPatches.AfterDayUpdate))));
        }

        /// <summary>Raised after the player presses a button on the keyboard, controller, or mouse.</summary>
        /// <param name="sender">The event sender.</param>
        /// <param name="e">The event arguments.</param>
        private void OnButtonPressed(object sender, ButtonPressedEventArgs e) {
            if (!Context.IsWorldReady) {
                return;
            }

            if (e.Button.IsUseToolButton() && Config.Other.HutClickEnabled) {
                if (!AlternativeTexturesActive() && ShowPerfectionTracker(e)) {
                    Helper.Input.Suppress(e.Button);
                    return;
                }
            }

            if (e.Button == Config.Other.HutMenuKeybind) {
                if (ShowPerfectionTracker(e)) {
                    Helper.Input.Suppress(e.Button);
                    return;
                }
            }

            if (e.Button == Config.Other.SpawnJunimoKeybind) {
                Monitor.Log($"spawn {e.Button} {Config.Other.SpawnJunimoKeybind}", LogLevel.Info);
                SpawnJunimoCommand();
            }
        }


        private const string PAINT_BUCKET_FLAG = "AlternativeTextures.PaintBucketFlag";
        private const string PAINT_BRUSH_FLAG = "AlternativeTextures.PaintBrushFlag";
        private const string SCISSORS_FLAG = "AlternativeTextures.ScissorsFlag";

        private static bool AlternativeTexturesActive() {
            // make sure Alternative Textures still works
            if (Game1.player.CurrentTool is null) return false;

            string[] flags = { PAINT_BUCKET_FLAG, PAINT_BRUSH_FLAG, SCISSORS_FLAG };
            return flags.Any(flag => Game1.player.CurrentTool.modData.ContainsKey(flag));
        }

        private bool ShowPerfectionTracker(ButtonPressedEventArgs e) {
            if (!Game1.player.currentLocation.IsFarm) return false;
            if (Game1.activeClickableMenu != null) return false;
            if (!JunimoProgression.HutOnTile(e.Cursor.Tile)) return false;
            if (Helper.ModRegistry.Get("ceruleandeep.BetterJunimosForestry") != null) return false;

            Util.Progression.ShowPerfectionTracker();
            return true;
        }

        /// <summary>Raised after a the game is saved</summary>
        /// <param name="sender">The event sender.</param>
        /// <param name="e">The event arguments.</param>
        private void OnSaving(object sender, SavingEventArgs e) {
            if (!Context.IsMainPlayer) return;
            Helper.Data.WriteSaveData(ModDataKeys.CropMapsSaveKey, CropMaps);
            SaveConfig();
        }

        /// <summary>Raised after a game menu is opened, closed, or replaced.</summary>
        /// <param name="sender">The event sender.</param>
        /// <param name="e">The event arguments.</param>
        void OnMenuChanged(object sender, MenuChangedEventArgs e) {
            // check that e.NewMenu is null because this event also fires when items are added to the chest
            // caution: this runs after any chest is closed, not just Junimo huts
            if (e.OldMenu is not ItemGrabMenu menu || e.NewMenu is not null) return;
            if (menu.context is not (JunimoHut or Chest)) return;
            if (menu.context is Chest chest && !chest.modData.ContainsKey(ModDataKeys.GetJunimoChestKey(ModManifest.UniqueID))) return;

            CheckHutsForWagesAndProgressionItems();
            JunimoAbilities.ResetCooldowns();
        }

        /// <summary>Raised after the game begins a new day (including when the player loads a save).</summary>
        /// <param name="sender">The event sender.</param>
        /// <param name="e">The event arguments.</param>
        void OnDayStarted(object sender, DayStartedEventArgs e) {
            if (Config.JunimoPayment.WorkForWages) {
                Util.Payments.JunimoPaymentsToday.Clear();
                Util.Payments.WereJunimosPaidToday = false;
            }

            var huts = Util.GetAllHuts();

            // tag each hut chest so later we can tell whether a GrabMenu close is for a Junimo chest or some other chest 
            foreach (var hut in huts) {
                hut.GetOutputChest().modData[ModDataKeys.GetJunimoChestKey(ModManifest.UniqueID)] = "true";
            }

            if (huts.Any()) {
                CheckHutsForWagesAndProgressionItems();
                Util.Progression.DayStartedProgressionPrompt(Game1.IsWinter, Game1.isRaining);
                JunimoAbilities.ResetCooldowns();
            }

            foreach (var location in Game1.locations) {
                var toRemove = location.characters.Where(npc => npc is JunimoHarvester).ToList();
                if (toRemove.Count > 0) {
                    Monitor.Log($"{location.Name} has {toRemove.Count} Junimos", LogLevel.Trace);
                }

                foreach (var npc in toRemove) {
                    var junimo = (JunimoHarvester)npc;
                    Monitor.Log($"    Removing Junimo {junimo.whichJunimoFromThisHut} from {location.Name}", LogLevel.Trace);
                    location.characters.Remove(npc);
                }
            }

            // reset for rainy days, winter, or Generic Mod Config Menu options change
            SaveConfig();
        }

        private void CheckHutsForWagesAndProgressionItems() {
            var alreadyPaid = Util.Payments.WereJunimosPaidToday;

            var junimoHuts = Util.GetAllHuts();
            if (!junimoHuts.Any()) return;

            foreach (var hut in junimoHuts) {
                // this might be getting called a bit too much
                // but since OnMenuChanged doesn't tell us reliably which hut has changed
                // it's safer to update items from all huts here
                Util.Abilities.UpdateHutItems(Util.GetHutIdFromHut(hut));

                if (Config.JunimoPayment.WorkForWages) {
                    CheckForWages(hut);
                }

                if (Config.Progression.Enabled) {
                    CheckForProgressionItems(hut);
                }

                Util.Abilities.UpdateHutItems(Util.GetHutIdFromHut(hut));
            }

            if (!Config.JunimoPayment.WorkForWages) return;
            switch (Util.Payments.WereJunimosPaidToday) {
                case false:
                    Util.SendMessage(Helper.Translation.Get("msg.no-work-until-paid") + " " + Util.Payments.PaymentOutstanding());
                    break;
                case true when !alreadyPaid:
                    Util.SendMessage(Helper.Translation.Get("msg.happy-with-payment"));
                    break;
            }
        }

        /// <summary>Raised after a building is added</summary>
        /// <param name="sender">The event sender.</param>
        /// <param name="e">The event arguments.</param>
        private void OnBuildingListChanged(object sender, BuildingListChangedEventArgs e) {
            foreach (Building building in e.Added) {
                if (building is JunimoHut hut) {
                    Util.Abilities.UpdateHutItems(Util.GetHutIdFromHut(hut));
                }
            }
        }

        /// <summary>Raised after the player loads a save slot and the world is initialised.</summary>
        /// <param name="sender">The event sender.</param>
        /// <param name="e">The event arguments.</param>
        private void OnSaveLoaded(object sender, EventArgs e) {
            AllowJunimoHutPurchasing();

            // make sure crop harvesting is on for everyone
            var farm = Game1.getFarm();
            farm.modData[ModDataKeys.HarvestCropsUnlockedKey] = "1";

            // rebuild the GMCM menu now we know who's host/farmhand
            SetupGenericModConfigMenu();

            if (!Context.IsMainPlayer) return;

            // check for old progression data stored in the save, migrate it
            MigrateProgressionData();

            // load crop maps from save (TODO: not MP-safe)
            CropMaps = Helper.Data.ReadSaveData<Maps>(ModDataKeys.CropMapsSaveKey) ?? new Maps();
        }

        // copy any progress made from the SaveData into modData
        private void MigrateProgressionData() {
            var pd = Helper.Data.ReadSaveData<ProgressionData>(ModDataKeys.ProgressionDataSaveKey);
            if (pd?.Progress is null) return;
            var farm = Game1.getFarm();
            foreach (var (key, value) in pd.Progress) {
                if (value.Prompted) farm.modData[ModDataKeys.GetPromptedKey(key)] = "1";
                if (value.Unlocked) farm.modData[ModDataKeys.GetUnlockedKey(key)] = "1";
            }
        }

        private void OnGameLaunched(object sender, GameLaunchedEventArgs e) {
            ContentPatcherAPI = Helper.ModRegistry.GetApi<IContentPatcherAPI>("Pathoschild.ContentPatcher");

            SetupGenericModConfigMenu();

            // only register after the game is launched so we can query the object registry
            Util.Abilities.RegisterDefaultAbilities();

            // write the config file again to populate JunimoAbilities with registered abilities
            SaveConfig();

            // register GMCM token
            Util.Progression.SetupHutsToken();
        }

        private void SetupGenericModConfigMenu() {
            configMenu = Helper.ModRegistry.GetApi<IGenericModConfigMenuApi>("spacechase0.GenericModConfigMenu");
            if (configMenu is null) return;

            configMenu.Unregister(ModManifest);
            configMenu.Register(ModManifest, () => Config = new ModConfig(), SaveConfig);
            configMenu.SetTitleScreenOnlyForNextOptions(ModManifest, false);

            configMenu.AddSectionTitle(ModManifest,
                () => Helper.Translation.Get("cfg.hut-settings"));

            AddHostNumberOption(
                () => Config.JunimoHuts.MaxJunimos,
                val => Config.JunimoHuts.MaxJunimos = val,
                "cfg.max-junimos",
                1, 40
            );
            AddHostNumberOption(
                () => Config.JunimoHuts.MaxRadius,
                val => Config.JunimoHuts.MaxRadius = val,
                "cfg.max-radius",
                1, 40
            );

            AddBoolOption(
                () => Config.JunimoHuts.AvailableAfterCommunityCenterComplete,
                val => Config.JunimoHuts.AvailableAfterCommunityCenterComplete = val,
                "cfg.avail-after-cc",
                "cfg.avail-after-cc.tooltip"
            );
            AddBoolOption(
                () => Config.JunimoHuts.AvailableImmediately,
                val => Config.JunimoHuts.AvailableImmediately = val,
                "cfg.avail-immediately"
            );
            AddBoolOption(
                () => Config.JunimoHuts.ReducedCostToConstruct,
                val => Config.JunimoHuts.ReducedCostToConstruct = val,
                "cfg.reduced-cost"
            );
            AddBoolOption(
                () => Config.JunimoHuts.FreeToConstruct,
                val => Config.JunimoHuts.FreeToConstruct = val,
                "cfg.free"
            );

            configMenu.AddSectionTitle(ModManifest,
                () => Helper.Translation.Get("cfg.improvements"),
                () => ""
            );
            AddBoolOption(
                () => Config.Progression.Enabled,
                val => Config.Progression.Enabled = val,
                "cfg.skills-progression",
                "cfg.skills-progression.tooltip");
            AddHostBoolOption(
                () => Config.JunimoImprovements.CanWorkInRain,
                val => Config.JunimoImprovements.CanWorkInRain = val,
                "cfg.can-work-in-rain"
            );
            AddHostBoolOption(
                () => Config.JunimoImprovements.CanWorkInWinter,
                val => Config.JunimoImprovements.CanWorkInWinter = val,
                "cfg.can-work-in-winter"
            );
            AddHostBoolOption(
                () => Config.JunimoImprovements.CanWorkInEvenings,
                val => Config.JunimoImprovements.CanWorkInEvenings = val,
                "cfg.can-work-in-evenings"
            );
            AddHostBoolOption(
                () => Config.JunimoImprovements.CanWorkInGreenhouse,
                val => Config.JunimoImprovements.CanWorkInGreenhouse = val,
                "cfg.can-work-in-greenhouse",
                "cfg.can-work-in-greenhouse.tooltip"
            );
            AddHostBoolOption(
                () => Config.JunimoImprovements.WorkFaster,
                val => Config.JunimoImprovements.WorkFaster = val,
                "cfg.work-faster",
                "cfg.work-faster.tooltip"
            );
            AddHostBoolOption(
                () => Config.JunimoImprovements.WorkRidiculouslyFast,
                val => Config.JunimoImprovements.WorkRidiculouslyFast = val,
                "cfg.work-ridiculously-fast",
                "cfg.work-ridiculously-fast.tooltip"
            );

            AddHostBoolOption(
                () => Config.JunimoImprovements.AvoidHarvestingFlowers,
                val => Config.JunimoImprovements.AvoidHarvestingFlowers = val,
                "cfg.avoid-harvesting-flowers"
            );
            AddHostBoolOption(
                () => Config.JunimoImprovements.AvoidHarvestingGiants,
                val => Config.JunimoImprovements.AvoidHarvestingGiants = val,
                "cfg.avoid-harvesting-giant-crops",
                "cfg.avoid-harvesting-giant-crops.tooltip"
            );
            AddHostBoolOption(
                () => Config.JunimoImprovements.HarvestEverythingOn28th,
                val => Config.JunimoImprovements.HarvestEverythingOn28th = val,
                "cfg.harvest-everything-on-28th",
                "cfg.harvest-everything-on-28th.tooltip"
            );
            AddHostBoolOption(
                () => Config.JunimoImprovements.AvoidPlantingCoffee,
                val => Config.JunimoImprovements.AvoidPlantingCoffee = val,
                "cfg.avoid-planting-coffee"
            );
            AddHostBoolOption(
                () => Config.JunimoImprovements.AvoidPlantingOutOfSeason,
                val => Config.JunimoImprovements.AvoidPlantingOutOfSeason = val,
                "cfg.avoid-planting-out-of-season"
            );
            // 施肥优先级（主机配置）：生长激素优先 / 肥料优先
            if (Context.IsMainPlayer) {
                configMenu.AddTextOption(ModManifest,
                    () => Config.JunimoImprovements.FertilizerPriority.ToString(),
                    val => Config.JunimoImprovements.FertilizerPriority = Enum.Parse<FertilizerPriority>(val),
                    () => Helper.Translation.Get("cfg.fertilizer-priority"),
                    () => Helper.Translation.Get("cfg.fertilizer-priority.tooltip"),
                    Enum.GetNames<FertilizerPriority>(),
                    val => Helper.Translation.Get($"cfg.fertilizer-priority.{val}"));
            }

            configMenu.AddSectionTitle(ModManifest,
                () => Helper.Translation.Get("cfg.payment"),
                () => "");
            AddBoolOption(
                () => Config.JunimoPayment.WorkForWages,
                val => Config.JunimoPayment.WorkForWages = val,
                "cfg.work-for-wages"
            );
            AddNumberOption(
                () => Config.JunimoPayment.DailyWage.ForagedItems,
                val => Config.JunimoPayment.DailyWage.ForagedItems = val,
                "cfg.foraged-items",
                0, 20
            );
            AddNumberOption(
                () => Config.JunimoPayment.DailyWage.Flowers,
                val => Config.JunimoPayment.DailyWage.Flowers = val,
                "cfg.flowers",
                0, 20
            );
            AddNumberOption(
                () => Config.JunimoPayment.DailyWage.Fruit,
                val => Config.JunimoPayment.DailyWage.Fruit = val,
                "cfg.fruit",
                0, 20
            );
            AddNumberOption(
                () => Config.JunimoPayment.DailyWage.Wine,
                val => Config.JunimoPayment.DailyWage.Wine = val,
                "cfg.wine",
                0, 20
            );
            
            AddHostBoolOption(
                () => Config.JunimoPayment.GiveExperience,
                val => Config.JunimoPayment.GiveExperience = val,
                "cfg.give-experience",
                "cfg.give-experience.tooltip"
            );

            configMenu.AddSectionTitle(ModManifest,
                () => Helper.Translation.Get("cfg.other"),
                () => "");
            AddBoolOption(
                () => Config.Ghost.Enabled,
                val => Config.Ghost.Enabled = val,
                "cfg.ghost-mode",
                "cfg.ghost-mode.tooltip"
            );
            configMenu.AddNumberOption(ModManifest,
                () => Config.FunChanges.RainyJunimoSpiritFactor,
                val => Config.FunChanges.RainyJunimoSpiritFactor = val,
                () => Helper.Translation.Get("cfg.rainy-spirit-factor"),
                () => Helper.Translation.Get("cfg.rainy-spirit-factor.tooltip"),
                0.0f,
                1.0f,
                0.05f);
            AddBoolOption(
                () => Config.FunChanges.JunimosAlwaysHaveLeafUmbrellas,
                val => Config.FunChanges.JunimosAlwaysHaveLeafUmbrellas = val,
                "cfg.always-have-umbrellas",
                "cfg.always-have-umbrellas.tooltip"
            );
            AddBoolOption(
                () => Config.FunChanges.MoreColorfulLeafUmbrellas,
                val => Config.FunChanges.MoreColorfulLeafUmbrellas = val,
                "cfg.more-colorful-umbrellas",
                "cfg.more-colorful-umbrellas.tooltip"
            );
            AddBoolOption(
                () => Config.FunChanges.InfiniteJunimoInventory,
                val => Config.FunChanges.InfiniteJunimoInventory = val,
                "cfg.infinite-inventory",
                "cfg.infinite-inventory.tooltip"
            );
            AddKeybind(
                () => Config.Other.SpawnJunimoKeybind,
                val => Config.Other.SpawnJunimoKeybind = val,
                "cfg.spawn-junimo-keybind"
            );
            AddKeybind(
                () => Config.Other.HutMenuKeybind,
                val => Config.Other.HutMenuKeybind = val,
                "cfg.hut-menu-keybind",
                "cfg.hut-menu-keybind.tooltip"
            );
            AddHostBoolOption(
                () => Config.Other.HutClickEnabled,
                val => Config.Other.HutClickEnabled = val,
                "cfg.hut-click-enabled",
                "cfg.hut-click-enabled.tooltip"
            );
            AddBoolOption(
                () => Config.Other.ReceiveMessages,
                val => Config.Other.ReceiveMessages = val,
                "cfg.receive-messages"
            );
        }

        private void AddHostBoolOption(Func<bool> getValue, Action<bool> setValue, string translationKey, string tooltipKey = null) {
            if (!Context.IsMainPlayer) return;
            AddBoolOption(getValue, setValue, translationKey, tooltipKey);
        }

        private void AddHostNumberOption(Func<int> getValue, Action<int> setValue, string translationKey, int min, int max) {
            if (!Context.IsMainPlayer) return;
            AddNumberOption(getValue, setValue, translationKey, min, max);
        }

        private void AddBoolOption(Func<bool> getValue, Action<bool> setValue, string translationKey, string tooltipKey = null) {
            configMenu.AddBoolOption(ModManifest, getValue, setValue, () => Helper.Translation.Get(translationKey),
                () => tooltipKey != null ? Helper.Translation.Get(tooltipKey) : "");
        }

        private void AddNumberOption(Func<int> getValue, Action<int> setValue, string translationKey, int min, int max) {
            configMenu.AddNumberOption(ModManifest, getValue, setValue, () => Helper.Translation.Get(translationKey), () => "", min, max);
        }

        private void AddKeybind(Func<SButton> getValue, Action<SButton> setValue, string translationKey, string tooltipKey = null) {
            configMenu.AddKeybind(ModManifest, getValue, setValue, () => Helper.Translation.Get(translationKey),
                () => tooltipKey != null ? Helper.Translation.Get(tooltipKey) : "");
        }

        // save config.json and invalidate caches
        internal static void SaveConfig() {
            SHelper.WriteConfig(Config);
            SHelper.GameContent.InvalidateCache("Characters/Junimo");
            SHelper.GameContent.InvalidateCache($"Characters/Junimo.{SHelper.Translation.Locale}");
            SHelper.GameContent.InvalidateCache("Data/Buildings");
            SHelper.GameContent.InvalidateCache($"Data/Buildings.{SHelper.Translation.Locale}");
        }

        private static void AllowJunimoHutPurchasing() {
            if (Config.JunimoHuts.AvailableImmediately || (Config.JunimoHuts.AvailableAfterCommunityCenterComplete && Game1.MasterPlayer.mailReceived.Contains("ccIsComplete"))) {
                Game1.player.hasMagicInk = true;
            }
        }

        private void SpawnJunimoCommand() {
            var currentLocation = Game1.player.currentLocation;

            if (currentLocation.IsFarm || currentLocation.IsGreenhouse) {
                var junimoHuts = Util.GetAllFarms().FindAll(farm => 
                    farm.Equals(currentLocation)).SelectMany(farm => farm.buildings.OfType<JunimoHut>()).ToList();

                if (!junimoHuts.Any()) {
                    Util.SendMessage(Helper.Translation.Get("msg.cannot-spawn-without-hut"));
                    return;
                }

                var hut = junimoHuts.ElementAt(Game1.random.Next(0, junimoHuts.Count));
                Util.SpawnJunimoAtPosition(currentLocation, Game1.player.Position, hut, Game1.random.Next(4, 100));
            } else {
                Util.SendMessage(Helper.Translation.Get("msg.cannot-spawn-here"));
            }
        }

        private static void CheckForWages(JunimoHut hut) {
            if (!Config.JunimoPayment.WorkForWages) return;
            if (Util.Payments.WereJunimosPaidToday) return;
            if (Util.Payments.ReceivePaymentItems(hut)) {
                Util.Payments.WereJunimosPaidToday = true;
            }
        }

        private static void CheckForProgressionItems(JunimoHut hut) {
            if (!Config.Progression.Enabled) return;
            Util.Progression.ReceiveProgressionItems(hut);
        }

        public override object GetApi() {
            return new BetterJunimosApi();
        }
    }
}
# BetterJunimos 无头测试进度

## 阶段 1:初始基线(前 agent 遗留)
- 环境:logic_test\ 已就绪(csproj 链接 TaskScheduler 源码 + ProjectReference 主工程 extern alias bjmod)。
- 跑法:`cd logic_test && dotnet build -c Release && dotnet run`。
- 基线:PASS=183 FAIL=2(ghost2 幽灵施肥 / ghost3 幽灵播种)。

## 阶段 2:ghost2/ghost3 失败排查与修复(2026-08-11)
- 现象:ProcessHut 返回 fertilized=1/planted=1 且箱子物品被消耗,但测试断言的地块肥料/作物没变化。
- 根因:测试 harness bug。Building.GetParentLocation → Game1.getLocationFromName 优先查静态
  `_locationLookup` 缓存;前一个子用例(同名 "GhostFarm")只从 Game1.locations 移除、没清缓存,
  后续用例解析到残留旧地点,施肥/播种落在旧地点的 (6,6) 上。
- 修复:ghost 组 teardown 改为 `RemoveGhostLoc()` = Game1.locations.Remove + Game1.removeLocationFromLocationLookup。
- 结果:185/185 全绿。

## 阶段 3:新增用例 + 发现并修复真实 mod bug(2026-08-11)
- 新增 27 用例 → 212/212 全绿:
  - fert1b/1c/9/9b:优先级回落边界(配置"反了")、objectData 无肥料条目边界。
  - ghost5/5b/6/6b/6c/7/7b:树肥 805 不挡播种、金坷垃不挡播种、金坷垃+真肥混箱。
  - mp4-mp7:客机(multiplayerMode=1)/单机主机/世界未就绪/Ghost.Enabled=false 的
    GhostHut.OnUpdateTicked 门禁语义(经 multiplayerMode + PerScreen<bool> 真实模拟 Context)。
  - cp0-4 + gmcm7-12:对 Mods 目录真实 ContentPatcher.dll / GenericModConfigMenu.dll 做
    duck-typing 成员签名面检查(mod 接口每个成员必须存在于真实 API 类型)。
- 发现的真实 mod bug:Utils/GhostHut.cs HutHasFertilizer 把金坷垃(Category -19)当可用肥料,
  箱子只有金坷垃+种子时施肥分支恒命中恒失败(TryFertilizeFromChest 永不取金坷垃),
  else-if 链把播种分支挡死 → 空地永远种不上。
- 修复:Abilities/Base/FertilizeAbility.cs JinKeLaItemId private→internal;
  Utils/GhostHut.cs HutHasFertilizer 排除金坷垃。
- 回归验证:临时还原修复 → ghost6 变红(planted=0),恢复后 212/212。
- 部署:dotnet build -c Release 0 错误;BetterJunimos.dll 已复制到
  D:\steam\steamapps\common\Stardew Valley\Mods\BetterJunimos\(md5 一致)。

## 覆盖范围(14 组)
施肥优先级(fert1-9b)/金坷垃全链(jkl)/施肥全链(fertA)/播种判定+全链(seed/plant)/
金坷垃 dock 反射契约(dock)/GMCM 配置+真实 dll(gmcm)/CropMap(map)/出工规则(rules)/
幽灵端到端(ghost)/Util+API(util)/ModDataKeys LookupAnything 兼容(keys)/联机语义(mp)/
TaskScheduler 深度(TaskScheduler)/真实 dll 接口面(cp/gmcm7-12/la1)。

## 遗留风险
- 联机:OnUpdateTicked 的门禁本身(IsMainPlayer/IsWorldReady 语义)已测;实体祝尼魔的
  Harmony patch(JunimoHarvesterPatches/JunimoHutPatches 等)无法无头运行,只在代码层门禁一致。
- 幽灵模式不施放金坷垃(JinKeLa 集成只 patch 实体路径 PerformAction/IsActionAvailable),
  属既有设计,已用注释记录。
- 物理收割/浇水音效、贴图、动画等表现层无法无头验证。

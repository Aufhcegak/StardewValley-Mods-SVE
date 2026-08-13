# AnimalBarn 测试进度 (TEST_PROGRESS)

更新:2026-08-11 (无头测试 + 找 bug + 修 bug 阶段)

## 阶段 1:harness 盘点(续跑)
- 磁盘现状:logic_test/ 已由前序 agent 搭好(TestProgram.cs + logic_test.csproj,纯逻辑测试,7 个源文件编译入内),无 TEST_PROGRESS.md → 本次新建。
- 基线:logic_test 原有用例全部通过(旧版 107 项)。

## 阶段 2:harness 扩展 + 源码可测性改造
- 新增 `SyncStateLogic.cs`(纯逻辑、无 SMAPI/SDV 依赖):从 MultiplayerSync.HandleWriteOp 提取的联机状态合并逻辑
  (整体/房间升级、买动物(容量截断)、买/存/取干草、TakeAll、RemoveProduce 防超扣)。
  MultiplayerSync.cs 改为委托调用(行为不变),AutoGrabberInterceptor.ProduceKey 改为委托(单一来源)。
- logic_test.csproj 新增编译入内的源文件:HubSnapshotBuilder / HubMenuState / BarnMapRecipe /
  AnimalBarnLocations / LobbyMapBuilder / HallMapBuilder / RoomMapBuilder;
  引用游戏本体 DLL(xTile / MonoGame.Framework / StardewModdingAPI / Stardew Valley,仅编译期,测试进程不初始化 Game1)。
- 修复一个潜在 bug:LobbyMapBuilder.PlaqueIndex(Sheep) 原默认 0=鸡牌(羊场错挂鸡牌),
  改为复用山羊牌(贴图仅 8 列无羊图标)。

## 阶段 3:新增用例(约 +261 项,总 368 项全 PASS)
- S13 联机状态合并 31 项:RemoveProduce 防超扣(库存不足按实际扣/跨房汇总/按星级独立/取0/负数/不存在)、
  TakeAll、整体升级封顶、房间升级封顶、买动物字段+容量截断+满房拒绝、干草增减不越界。
- S14 中枢快照 13 项:解锁态/容量/成本/可变字段刷新/满级按钮消失。
- S15 地图构建不变量 81+ 项:五层结构/64px tile/左右顶底封死防穿墙/门洞可通行+门后是墙/
  Trough 干草槽/AutoFeed/ProduceArea/Warp→Farm/房间标记/同房两次构建完全一致(确定性)。
- S16 边界 9 项:0 动物结算、重复结算(实体排除零变化/无防护双产=调用方防)、容量 0、干草负数、成年边界。
- S17 兼容断言 17 项:manifest(UniqueID/EntryDll/MinApiVersion 4.x)、资产名唯一带 mod 前缀、
  9 折价整数精确、RoomFor 1:1、容量曲线 6 档单调、门牌映射 8 列内、ProduceKey 格式。

## 阶段 4:结果
- logic_test:368 项 PASS / 0 FAIL(ALL PASS),命令:`cd logic_test && dotnet build -c Release && dotnet run -c Release`。
- 主工程 `dotnet build -c Release` = 0 错误(警告均为原有)。
- 发现的 bug:1 个(羊场错挂鸡牌 PlaqueIndex),已修。

## 阶段 5:代码审查找 bug + 修复(2026-08-13)
- 全量源码审查(30 个文件)+ 原版源码对照(sdv-src FarmAnimal.cs dayUpdate/AnimalHouse.DayUpdate/Game1.OnDayStarted/GetHayFromAnySilo)+
  **1.6.15 Data/FarmAnimals.xnb 实测解包**(新工具 stardew-tools\xnbcheck,MonoGame LzxDecoder+ContentManager 反射读取,可复用于任何 Data 核对)。
- logic_test 394 项 PASS / 0 FAIL(368 → +26 新增 S18 回归);主工程构建 0 错误;无头启动实测 dll 加载 + 资产注入正常。
- 修复 6 个 bug:
  1. **访客取货防重复锁永不解除**:旧 GuestTakeResolve 从没被调用(死代码),且解除条件(库存<待确认量)库存大时永不满足
     → 访客每种物品每局只能取一次。修复:抽纯逻辑 GuestTakeGuard(基线库存,库存下降即解除),
     接线 receiveLeftClick/TakeOne/TakeAllProduce;TakeAllProduce 也走防重复锁。
  2. **目录数值与 1.6.15 不符**:山羊 1→2 天产(旧=每天产,收益翻倍)、绵羊 4→3 天产(旧=慢 25%)、
     鸭 4→5 天成年、兔 4→6、恐龙 7→0(原版孵出即成年)、鸵鸟 15→7。
  3. **鸵鸟房 5 级升级零收益**:容量 60→60 花 100000g+700 石,改 70;测试改"6 档严格递增"锁定。
  4. **地图 AutoFeed=T 偷筒仓干草**:原版 AnimalHouse.DayUpdate 见 AutoFeed 就 feedAllAnimals
     → 每晚从玩家筒仓抽干草填槽(每房最多 8 份)、中枢干草耗尽时实体动物绕过中枢吃筒仓草
     = "干草消耗异常"残留来源。房间/大堂/门厅三处移除 AutoFeed(喂食全走中枢 HayStock)。
  5. **负数取干草反加库存**:ApplyWithdrawHay 负数请求 Math.Max(0, stock-负数) 会加库存,钳制。
  6. RoomDefinitions.RoomFor 兼容分支清理(旧分支 HasRoom(Sheep) 恒真永不生效,恒等 + 注释更新)。
- 核查后排除的疑似 bug:实体鸡鸭不耗草(1.6.15 全动物 GrassEatAmount≥2,OnDayStarted 不设 fullness,不成立)、
  实体双结算(prefix/postfix+excludeIds 防护正确)、星级公式(与 FarmAnimal.cs:1034-1053 一致,仅换成确定性种子)。
- 遗留(需游戏内/联机实测,无法无头):主机信任模型(访客越权请求未校验——需完整请求/回执协议,超出本次范围)、
  节日原版 fullness=250 不喂草(台账照扣 1 份/天,微差异)、仓库页 _scroll 死滚动、LobbyDoors._warpedLobbyThisTick 死字段。

## 阶段 6:第二轮排查(2026-08-13,用户"再检测一遍")
- 用 xnbcheck 补转储 ProduceItemIds/DeluxeProduceItemIds,又抓 2 个实质 bug:
  1. **台账基础产物 ID 用成豪华产物**:奶牛 186(大奶)→184(奶)、兔 446(兔脚)→440(羊毛)。
     ProduceId 应是 ProduceItemIds[0](基础),豪华产物由实体动物高好感走原版判定。
     旧值让台账动物(绝大多数)每天产豪华货 = 收益虚高(兔脚 565g vs 羊毛 340g、大奶 190g vs 奶 125g)。
  2. **RoomManager.ClearCache() 从未接线**:文档写"读档后缓存清空、首次进门重建",但 SaveLoaded 只清 BarnManager。
     修复:SaveLoaded 同时清 RoomManager 缓存(防 GetExisting 返回旧实例、SettleAllRooms 误跳过房间)。
- 同时确认无 bug 项:currentProduce 是纯数字 ID(mod 的 "(O)"+pid 正确);spawnObjectAround 单方法默认参数
  (3 参调用走 5 参补丁签名,拦截完整);AutoGrabberInterceptor.IsProduceItem 覆盖全部 9 动物基础+豪华变体。
- logic_test 394→397 全绿;主工程 0 错误;dll 已部署。

## 阶段 7:第三轮排查 + 动物表/定价核对(2026-08-13,用户"动物房动物不全")
- 解包 Data/FarmAnimals 全量 key(14 种),又抓 1 个 bug + 1 处定价错:
  1. **奶牛 TypeKey "Dairy Cow" 无效**:原版构造器有 `if (type=="Dairy Cow") type="Brown Cow";` 兼容映射 →
     实体奶牛实际生成的是【棕色牛】。1.6.15 真实 key 是 "White Cow"。已改 FarmAnimalCatalog + HubMenu.AnimalDisplayNames。
  2. **定价用了售价而非玛妮购买价**:原 VanillaPrice=售价(鸡800/牛1500…),定价约 1.8 倍玛妮价。已改为
     玛妮 PurchasePrice×0.9:鸡 400→360、鸭 600→540、兔 4000→3600、牛 750→675、山羊 2000→1800、
     羊 4000→3600、猪 8000→7200;恐龙/鸵鸟玛妮不卖(孵化获得),保留 mod 自定价。
- 动物表缺口(用户拍板"不用补"):缺棕鸡/蓝鸡/虚空鸡/金鸡/棕牛(原版 14 种,mod 9 种,均非玛妮可买的特殊解锁/随机变体)。
- logic_test 398→400 全绿;主工程 0 错误;dll 已部署。

## 遗留(无法无头测试,需游戏内验证)
- 取货/干草的真实 Farmer.addItemToInventoryBool + ItemRegistry(需 Game1.content,headless 会 NRE):
  算法层已由 AddItemSimulator REG1-5 覆盖,游戏内路径由 AutoTester(autotest.txt 触发)覆盖。
- 访客侧守卫(IsMasterGame 早退)、NetField 同步、RoomManager/SettlementService 的房间级编排:
  依赖 Game1.locations/世界状态,需联机实测。
- BuildDataInjection 的 Data/Buildings 注入形状:SMAPI 资产 API glue,由游戏内 IntegrationTest 覆盖。
- GMCM:本 mod 无 GMCM 配置页(不存在该接口点);context tag 未使用(非必需)。

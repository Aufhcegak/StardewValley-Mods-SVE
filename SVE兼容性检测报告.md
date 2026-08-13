# SVE 兼容性检测报告(2026-08-13)

检测对象:本机 16 个自研/魔改 mod × SVE(Stardew Valley Expanded 1.15.11)
检测方法:静态代码审查(硬编码地点/坐标/ID/资产替换扫描)+ 独立测试环境实测
(SVE 1.15.11 全套 + FTM 1.26.1 + 26 个 mod,`--mods-path` 启动,标题画面无头验证,不碰存档)

## 一、全量定级表

| Mod | 定级 | SVE 兼容结论 |
|---|---|---|
| AnimalBarn | 🟡 → ✅ | SVE 有 3 种新动物(骆驼/鹅/熊)原版目录没有 → **已整合** |
| MonsterArena | 🟡 → ✅ | SVE 重做 Mountain 移除公会门,原硬编码坐标失效 → **已修复**;SVE 怪物全是原版换皮 → **已整合变体** |
| BetterJunimos | 🟡 → ✅ | 配置向导事件硬编码农场瓦片,SVE 农场(IF2R/Grandpa's)会卡位 → **已修复** |
| ShedConsoleComputer | 🟡 → ✅ | 机器白名单只有原版 3 种,SVE 新机器(黄油搅拌器/纺纱机)不覆盖 → **已整合** |
| JinKeLa | 🟢 | 全部增量编辑 + 稳定原版 ID(368/369/919 等);对 SVE 作物自动生效 |
| PhoneGift | 🟢 | NPC 名单数据驱动,SVE 新 NPC(Olivia/Sophia/Lance 等)自动可送礼;未知 NPC 优雅跳过 |
| GeniusWatch | 🟢 | 定位名单 modData 驱动,世界地图坐标有数据则显示、无则跳过 |
| RobinOvertime | 🟢 | 建筑扫描按 IsFarm/IslandFarm 过滤,农舍升级走玩家数据,SVE 农场兼容 |
| BidirectionalHopper | 🟢 | 纯瓦片相对交互,无地点/数据假设 |
| AutoEatLowHealth | 🟢 | 纯玩家状态逻辑,食物按 QualifiedItemId 匹配 |
| SkipFishingMinigame | 🟢 | 运行时鱼数据驱动,SVE 新鱼同样跳过小游戏 |
| RingPack | 🟢 | 命名空间 ID + AdventureShop 交互(SVE 保留该 action) |
| StackableTackle | 🟢 | 纯堆叠逻辑,与 SVE 正交 |
| Maotai | 🟢 | CP 增量编辑(物品/机器规则),与 SVE 的 CP 编辑天然合并 |
| UltraOrganizedChests | 🟢 | 纯箱子逻辑,无地点/数据假设 |
| TimeSpeed / 第三方框架类 | 🟢 | 不涉及 SVE 改动的系统 |

## 二、修复与整合明细(4 个 mod)

### 1. MonsterArena(SVE 版)
- **修复**:Mountain 公会门开门时间重写从硬编码 tile (76,8) 改为全 Buildings 层扫描
  `LockedDoorWarp…AdventureGuild` action(门搬到哪里都能命中)。实测发现 **SVE 的 Mountain.tmx
  完全没有公会门 action**(公会改从 Custom_AdventurerSummit 进入)——扫描找不到时优雅降级
  (警告日志,不崩,竞技场功能不受影响)。SVE 的 AdventureGuild 内部保留 AdventureShop action,
  竞技场商店拦截正常。
- **整合**:检测到 SVE 后 ① 活体构造刷新 46 种原版怪数值(商店描述跟随 SVE StrongerMonsters 强化);
  ② 动态收录目录外可战斗行(Truffle Crab 等,排除 Fireball/Crow/Frog/Cat 环境实体);
  ③ 新增 SVE 换皮变体:Corrupt Mummy / Corrupt Spirit / Corrupt Serpent(原版数据 + SVE 贴图)。
  实测日志:新增 4 种,selftest 46/46 通过。

### 2. BetterJunimos(SVE 版)
- **修复**:配置向导事件 22210001 从 `data/events/Farm`(硬编码瓦片 64,15/64,17)迁移到
  `data/events/WizardHouse`(法师塔内)。SVE 完全替换 WizardHouse 地图(15x35,含地下室入口),
  迁移坐标 (7,15)/(7,17) 已从 SVE 地图 Buildings 层核实可行走。触发条件不变:有小屋后进法师塔触发。
- dll 与 3.1.2 完全一致,仅 CP 向导包调整。

### 3. ShedConsoleComputer(SVE 版)
- **整合**:检测到 SVE 自动把黄油搅拌器(Butter Churner)、纺纱机(Yarn Spooler)纳入自动收/投;
  SVE 的财宝雕像是无输入产出机,不纳入(文档注明)。
- **新增 GMCM 配置「管所有数据驱动机器」**(IncludeModdedMachines,默认关):开启后任意带输入规则的
  机器(原版熔炉/织布机/种子制造机 + 任何 mod 机器)纳入自动化。

### 4. AnimalBarn(SVE 版)
- **整合**(用户指出"少动物"):SVE 1.15.11 新增 3 种农场动物,原版目录只有 9 种。
  新增骆驼(12000g,2 天产骆驼毛)、鹅(6000g,2 天产鹅蛋,1% 金鹅蛋)、熊(14000g,产蜂蜜罐),
  数据与 SVE FarmAnimals.json 逐项核对(9 折定价、基础产物规则、成熟/生产天数一致)。
  新增 3 个房间(骆驼场/鹅场/熊场),整体等级 5 解锁(与恐龙/鸵鸟同级);门牌复用现有图标;
  房间程序生成管线自动扩展(尺寸/干草槽/生产区/出口测试全绿)。

## 三、实测证据(SVE 测试环境,标题画面,不碰存档)

- 26 个 mod 全部加载成功,SMAPI 无 error(SVE 1.15.11 dll + CP + FTM,安装自检通过)
- `AnimalBarn` 日志:已检测到 SVE,动物养殖场新增 3 种动物(骆驼/鹅/熊)与房间
- `ShedConsoleComputer` 日志:已检测到 SVE,其新增机器已纳入小屋电脑自动化
- `MonsterArena` 日志:已检测到 SVE,竞技场商店新增 4 种怪物;selftest 46/46 通过
- 原版基线(SVE 未装):全部 mod 零报错(2026-08-13 01:17 运行日志)

## 四、SVE 安装指引(需要时装)

1. 从 Nexus 下载 SVE 1.15.x 安装包(Nexus:3758),解压得到:
   `[CP] Stardew Valley Expanded`、`[FTM] Stardew Valley Expanded`、`Stardew Valley Expanded`(dll mod)三个文件夹
2. 安装依赖:ContentPatcher(已有)、Farm Type Manager(FTM,需要下载,测试环境用 1.26.1)
3. 把 4 个 `*_SVE.zip` 覆盖安装到 Mods 目录
4. 可选的农场包:Grandpa's Farm / Immersive Farm 2 Remastered / Frontier Farm(本检测未覆盖这些农场包的专项验证)

## 五、交付物(Desktop\N mods\)

| 文件 | 说明 |
|---|---|
| MonsterArena_SVE.zip | 门扫描修复 + SVE 换皮变体 + 动态收录 + 数值同步 |
| BetterJunimos_SVE.zip | 向导事件迁移 WizardHouse(dll 与原版一致) |
| ShedConsoleComputer_SVE.zip | SVE 机器自动纳入 + IncludeModdedMachines 配置 |
| AnimalBarn_SVE.zip | 骆驼/鹅/熊 3 种动物与房间 |
| SVE兼容性检测报告.md | 本报告 |

**说明**:SVE 版 dll 均为"超集"——无 SVE 环境运行与原版行为完全一致(SVE 内容仅检测到 SVE 时激活)。
原版 zip 保持不动;SVE 版另附 README_SVE.md 差异说明。

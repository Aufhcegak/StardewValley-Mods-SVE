# StardewValley-Mods-SVE — 星露谷 mod 的 SVE 兼容版合集

本仓库收录 4 个 mod 的 **SVE(Stardew Valley Expanded)兼容版源码**,基于 SVE **1.15.11**
实测与数据核对(2026-08-13)。原版版本见 [StardewValley-Mods](https://github.com/Aufhcegak/StardewValley-Mods)。

**共同原则**:SVE 版 dll 是"超集"——无 SVE 环境运行行为与原版完全一致(SVE 内容仅在
检测到 SVE 时激活);原版发布包不受影响。

## 目录与 SVE 改动

| Mod | SVE 内容 | 说明 |
|---|---|---|
| AnimalBarn | 骆驼/鹅/熊 3 种动物 + 3 房间 | 数据与 SVE FarmAnimals.json 逐项核对;房间等级 5 解锁;SveAnimalCatalog.cs |
| MonsterArena | SVE 换皮怪 + 动态收录 + 数值同步 + 公会门扫描 | Corrupt Mummy/Spirit/Serpent 变体;SveMonsterCatalog.cs;门重写改全图层扫描(兼容 SVE 删门) |
| ShedConsoleComputer | SVE 机器自动纳入 + 数据驱动机器开关 | 黄油搅拌器/纺纱机;SveMachines.cs;GMCM「管所有数据驱动机器」 |
| BetterJunimos | 配置向导事件迁移 WizardHouse | SVE 完全替换 WizardHouse 地图,坐标 (7,15)/(7,17) 已核实;仅 CP 包改动,dll 与原版一致 |

## 安装

1. 安装 SVE 1.15.x + 依赖(Farm Type Manager 等)
2. 用本仓库各 mod 目录替换原版同名 mod 目录
3. 详细说明见各目录 `README_SVE.md` 与完整检测报告(Desktop\N mods\SVE兼容性检测报告.md)

## 测试环境

`Mods_SVEtest\`(SVE 三件套 + FTM 1.26.1 + 26 个 mod),启动命令:
`StardewModdingAPI.exe --mods-path "…\Mods_SVEtest"`,测试只在标题画面跑(不碰存档)。

## 说明

- MonsterArena 目录同时包含商店掉落提示功能(工作副本未提交改动一并归档)。
- SVE 1.15.11 关键事实:无新增怪物类型(全是原版怪换皮)、Mountain 无公会门 action、
  WizardHouse 整图替换、动物 3 种、机器 2 台(详见各 README_SVE.md)。

# Weapon Workbench

[English](README.md) | 简体中文

SPT 5.0 枪械预设网页改枪台。版本 `0.0.4-alpha`，作者 MiTarkov。

在浏览器里按武器分类生成合法枪械预设，命名后直接写入 SPT 存档的 `userbuilds.weaponBuilds`，不需要手动导入改枪码。WeaponBuildMaster 改枪码仍可导出，作为备用分享方式。

版本历史见 [CHANGELOG.md](CHANGELOG.md)。

## 功能

- 按 7 类武器生成方案：突击步枪/卡宾枪、冲锋枪、机枪、手枪、栓动狙击步枪、精确射手步枪、霰弹枪。
- 可选件统一默认空项：弹匣、光学瞄具、激光/战术灯、前握把、两脚架；模板强制要求的槽位不会被清空。
- 消音器独立开关，默认关闭：开启后必须安装；关闭时不要求但仍允许优化器按属性选择（人机/后坐/重量已计入）。开启时会沿枪管/枪口/转接件递归寻找可安装消音器的路径，并过滤掉无法接消音器的枪口。
- 所有武器以**裸枪**为编辑与生成基准：不加载原厂预设作为起点；页面保留“恢复裸枪”和“套用原厂”两个按钮。
- 所有配件（含必装槽）都可“卸下”；缺少必需件时提示并禁止保存。
- 推荐排序按**原厂预设数据**计算（无原厂预设的武器回退裸枪）；存档内用户预设以基础数值同池合并排名，左侧用不同颜色卡片区分，点击可直接加载。
- 按类别权重推荐：五要素（人机、MOA、后坐、重量、膛口初速）+ 射速；权重按类别固定，网页暂不提供修改入口；射速只对全自动/连发武器计分，手枪、霰弹枪、栓动步枪不计射速。
- 属性口径（`0.0.4-alpha`）：目录在首次请求时构建，晚于所有 Mod 的 `OnLoad`，因此会包含 BetterAttachments 等 Mod 对配件的数值修改；人机计入 SkillsExtended 熟练度修正；熟练度后坐修正默认关闭，可在技能面板开启；原版武器技能只做“实战预估”，不计入主数值。
- MOA 无效规则：裸枪基准 MOA < 0.38 视为无效（根 COI 常为失真值），不显示红绿差值；优化器改用原厂 MOA 作参考；无有效 COI 时显示 `—`。
- 折叠枪托：主数值按展开计算，折叠后的后坐以参考小字显示（枪托后坐不计、人机照计）。
- 强制消音槽位与结构判定（三态）：VSS、AS VAL、PP-91-01 Kedr-B 为「必须消音」（界面开关强制开启并禁用）；必需槽位无任何可完成候选的武器单独标记为「结构无解」，不会误标为强制消音。
- 开火声音（`Loudness`）：按 Σ 配件 `Loudness` 计算并展示（负数更安静），仅作参考，不参与消音器身份判定与生成评分。
- 可选件（弹匣/瞄具/战术/前握把/两脚架）开启后必须安装实际配件；两脚架转接器不算已安装脚架，优化器会优先选择带脚架的护木或转接器+脚架组合。
- 存档内预设全部可编辑（含 SPT 内置 GunSmith 预设），来源仅作展示标签；写入前自动备份 `weaponBuilds`，按存档加锁，保存失败回滚，战局内禁止写入。
- 存档预设列表支持搜索、加载、改名、覆盖、删除、复制改枪码。
- 枪匠任务（WeaponAssembly）：解析存档任务数据，按人机、总后坐（垂直+水平）、重量、弹匣容量、背包占格、必装件与必装类别求解达标方案；右侧「枪匠任务」页可一键生成或打开武器编辑，中间约束清单逐项显示通过/未过/差值并随手动改装实时刷新；支持自定义条件、自选必装物品求解。任务校验口径为基础数值（不含技能）。

## 构建

需要 .NET 10 SDK。工作区自带 SDK 时可使用：

```bash
./tools/dotnet-sdk/dotnet.exe build WeaponWorkbench/WeaponWorkbench.csproj -c Release
```

默认会在仓库根生成一个干净、可直接打包的暂存目录：

```text
SPT_Runtime\user\mods\WeaponWorkbench\
```

暂存目录包含 `WeaponWorkbench.dll`、`config.json`、`README.md`、`README.zh_CN.md`、`CHANGELOG.md` 与 `wwwroot/`。生成的 `SPT_Runtime` 目录由 Git 忽略，可直接压缩。默认构建不会写入真实游戏运行目录。

如需额外把暂存文件部署到真实 SPT 运行目录，显式开启 `DeployLive`：

```bash
./tools/dotnet-sdk/dotnet.exe build WeaponWorkbench/WeaponWorkbench.csproj -c Release -p:DeployLive=true
```

实时部署只复制 DLL、`wwwroot` 与文档，不删除运行目录下的 `state/`、`backups/`。运行目录已有的 `config.json` 会保留，仅在文件缺失时复制默认配置。

生成顶层目录为 `SPT_Runtime` 的发布压缩包：

```powershell
Compress-Archive -Path .\WeaponWorkbench\SPT_Runtime -DestinationPath .\WeaponWorkbench-0.0.4-alpha.zip -Force
```

项目文件默认 `GameDir` 为 `F:\Games\EscapeFromTarkov`；安装在其他位置时可通过 `-p:GameDir=<路径>` 覆盖，例如：

```bash
./tools/dotnet-sdk/dotnet.exe build WeaponWorkbench/WeaponWorkbench.csproj -c Release -p:GameDir=D:\Games\EscapeFromTarkov -p:DeployLive=false
```

暂存根也可通过 `-p:StageRoot=<路径>` 修改；其下的打包层级仍然从 `SPT_Runtime\user\mods\WeaponWorkbench` 开始。

## 接口

所有接口均位于 `https://127.0.0.1:6969/weapon-workbench/api` 下。

- `GET  /weapon-workbench/api/bootstrap`
- `GET  /weapon-workbench/api/weapons?profileId=`（返回 `weapons` 与 `presets`，同池合并排名）
- `GET  /weapon-workbench/api/weapon/{tpl}?profileId=`
- `GET  /weapon-workbench/api/catalog/version`
- `POST /weapon-workbench/api/catalog/reload`
- `GET  /weapon-workbench/api/self-test?profileId=`
- `POST /weapon-workbench/api/evaluate`
- `POST /weapon-workbench/api/generate`
- `GET  /weapon-workbench/api/gunsmith/tasks`
- `POST /weapon-workbench/api/gunsmith/solve`
- `POST /weapon-workbench/api/gunsmith/check`
- `GET  /weapon-workbench/api/builds?profileId=`
- `POST /weapon-workbench/api/builds`
- `PATCH /weapon-workbench/api/builds/{id}`
- `DELETE /weapon-workbench/api/builds/{id}?profileId=`

写接口要求请求头 `X-Workbench-Request: 1`，并只接受本机访问或已通过 SPT 网页认证的会话。

## 注意

- 保存后需要回游戏重开改枪界面或重新登录，客户端才会刷新预设列表。
- 属性口径（`0.0.4-alpha`）：
  - 数据源：所有 Mod `OnLoad` 完成后的 `TemplateTable`（首次请求懒加载构建，可用 `/weapon-workbench/api/catalog/reload` 重建）。
  - 重量 = Σ(枪 + 配件) 重量；人机 = min(100, 基础人机 × (1 + 熟练度人机%/级 × 等级) + Σ配件人机)。
  - 后坐 = 基础后坐 × (1 + Σ配件后坐修正/100) × (1 − 熟练度后坐%/级 × 等级)（后坐熟练度默认不计，开启开关后生效）。
  - 折叠参考：根 `upd.Foldable.Folded=true` 时忽略 `mod_stock` 后坐修正、保留人机；主数值仍按展开计算。
  - MOA = COI × 34.3775 × (1 − Σ精度修正/100)；已装枪管时用枪管 COI 替代枪身 COI；无有效 COI 时 `moaValid=false` 显示 `—`；裸枪基准 MOA < 0.38 判为无效基准，不显示差值。
  - 膛口初速 = 默认弹药 InitialSpeed × (1 + Σ初速修正/100)。
  - 开火声音 = Σ配件 `Loudness`（负数更安静），仅展示。
  - 原版武器技能（每级 -10% 后坐 / +0.2% 人机）只在“实战预估”里显示，不进入主数值。
- 熟练度配置来自 `user/mods/SkillsExtended/Resources/Configs/SkillsConfig.json` 的 `NatoWeapons` / `EasternWeapons`；缺失时自动停用修正。
- 9 组 Gunsmith 与 PL-15 Balanced 校准数据在 `tests/gunsmith-calibration.json`；`/weapon-workbench/api/self-test` 返回实时偏差表（容差：人机 ±0.5、后坐 ±2）。
- 自动生成会跳过属性明显异常的 Mod 配件（重量 < 0.001、|人机| > 60、|后坐| > 50、|精度| > 25）；合法轻量枪托不再被过滤，手动配件列表始终可见全部配件。
- 枪匠任务求解使用基础数值；折叠占格条件会分别尝试展开/折叠两态。不可行时返回最接近方案与逐项差值。
- 当前版本不处理装备预设、弹匣预设、跳蚤购买、云端 AI 或分类权重可视化设置。

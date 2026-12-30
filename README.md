# Weapon Workbench

SPT 5.0 枪械预设网页改枪台。版本 `0.0.3-alpha`，作者 MiTarkov。

在浏览器里按武器分类生成合法枪械预设，命名后直接写入 SPT 存档的 `userbuilds.weaponBuilds`，不需要手动导入改枪码。WeaponBuildMaster 改枪码仍可导出，作为备用分享方式。

## 功能

- 按 7 类武器生成方案：突击步枪/卡宾枪、冲锋枪、机枪、手枪、栓动狙击步枪、精确射手步枪、霰弹枪。
- 分类权重固定为第一版：后坐、人机、MOA、重量；暂不提供网页修改权重的入口。
- 可选件统一默认空项：弹匣、光学瞄具、激光/战术灯、前握把、两脚架；模板强制要求的槽位不会被清空。
- 消音器独立开关，默认关闭；开启后必须安装并参与属性计算，关闭时枪口制退器/补偿器仍可正常参与搜索。
- 所有武器以**裸枪**为编辑与生成基准：不加载原厂预设作为起点；页面保留“恢复裸枪”和“套用原厂”两个按钮。
- 所有配件（含必装槽）都可“卸下”；缺少必需件时提示并禁止保存。
- 推荐排序按**原厂预设数据**计算（无原厂预设的武器回退裸枪）；存档内用户预设以基础数值同池合并排名，左侧用不同颜色卡片区分，点击可直接加载。
- 按类别推荐：五要素（人机、MOA、后坐、重量、膛口初速）+ 射速；射速只对全自动/连发武器计分，手枪、霰弹枪、栓动步枪不计射速。
- 属性口径（0.0.3-alpha）：目录在首次请求时构建，晚于所有 Mod 的 `OnLoad`，因此会包含 BetterAttachments 等 Mod 对配件的数值修改；人机计入 SkillsExtended 熟练度修正；熟练度后坐修正默认关闭，可在技能面板开启；原版武器技能只做“实战预估”，不计入主数值。
- MOA 无效规则：裸枪基准 MOA < 0.38 视为无效（根 COI 常为失真值），不显示红绿差值；优化器改用原厂 MOA 作参考；无有效 COI 时显示 `—`。
- 折叠枪托：主数值按展开计算，折叠后的后坐以参考小字显示（枪托后坐不计、人机照计）。
- 强制消音槽位：VSS、AS VAL、PP-91-01 Kedr-B 等枪口必需消音器的武器，关闭消音器开关时仍自动安装必需消音器，界面开关强制开启并禁用。
- 存档内预设全部可编辑（含 SPT 内置 GunSmith 预设），来源仅作展示标签；写入前自动备份 `weaponBuilds`，按存档加锁，保存失败回滚，战局内禁止写入。
- 存档预设列表支持搜索、加载、改名、覆盖、删除、复制改枪码。

## 安装

把本目录构建后的内容放到：

```
SPT_Runtime/user/mods/WeaponWorkbench/
  WeaponWorkbench.dll
  config.json
  wwwroot/index.html
  wwwroot/app.js
  wwwroot/style.css
```

启动 SPT 服务端，访问：

```
https://127.0.0.1:6969/weapon-workbench
```

SPT 首页的 Mod 链接区也会出现入口卡片。服务端使用自签名证书，浏览器首次访问需要放行。

不需要安装客户端插件。WeaponBuildMaster 仅用于“改枪码”备用导入。

## 配置

`config.json`：

```json
{
  "allowedProfileIds": []
}
```

- `allowedProfileIds`：允许网页访问的存档 ID 列表；留空表示本机所有存档。

## 预设编辑权限

- `userbuilds.weaponBuilds` 中的预设全部可编辑（SPT 内置 GunSmith 预设与用户预设均可改名/覆盖/删除）。
- `state/build-protection.json` 仅记录本工具创建的预设 ID，用于显示“本工具创建”标签，不参与权限判断。
- 原版基础预设（`globals.ItemPresets`）不在 `userbuilds` 中，不受影响。
- 写入前自动备份；按存档加锁；失败回滚；战局内禁止写入；权限与校验在服务端接口完成。

## 构建

需要 .NET 10 SDK。工作区自带 SDK 时可使用：

```bash
./tools/dotnet-sdk/dotnet.exe build WeaponWorkbench/WeaponWorkbench.csproj -c Release
```

默认会把 DLL 和 `wwwroot` 部署到 `SPT_Runtime/user/mods/WeaponWorkbench/`。只构建不部署：

```bash
./tools/dotnet-sdk/dotnet.exe build WeaponWorkbench/WeaponWorkbench.csproj -c Release -p:DeployLive=false
```

## 接口

- `GET  /weapon-workbench/api/bootstrap`
- `GET  /weapon-workbench/api/weapons?profileId=`（返回 `weapons` 与 `presets`，同池合并排名）
- `GET  /weapon-workbench/api/weapon/{tpl}?profileId=`
- `GET  /weapon-workbench/api/catalog/version`
- `POST /weapon-workbench/api/catalog/reload`
- `GET  /weapon-workbench/api/self-test?profileId=`
- `POST /weapon-workbench/api/evaluate`
- `POST /weapon-workbench/api/generate`
- `GET  /weapon-workbench/api/builds?profileId=`
- `POST /weapon-workbench/api/builds`
- `PATCH /weapon-workbench/api/builds/{id}`
- `DELETE /weapon-workbench/api/builds/{id}?profileId=`

写接口要求请求头 `X-Workbench-Request: 1`，并只接受本机访问或已通过 SPT 网页认证的会话。

## 注意

- 保存后需要回游戏重开改枪界面或重新登录，客户端才会刷新预设列表。
- 属性口径（0.0.3-alpha）：
  - 数据源：所有 Mod `OnLoad` 完成后的 `TemplateTable`（首次请求懒加载构建，可用 `/api/catalog/reload` 重建）。
  - 重量 = Σ(枪 + 配件) 重量；人机 = min(100, 基础人机 × (1 + 熟练度人机%/级 × 等级) + Σ配件人机)。
  - 后坐 = 基础后坐 × (1 + Σ配件后坐修正/100) × (1 − 熟练度后坐%/级 × 等级)（后坐熟练度默认不计，开启开关后生效）。
  - 折叠参考：根 `upd.Foldable.Folded=true` 时忽略 `mod_stock` 后坐修正、保留人机；主数值仍按展开计算。
  - MOA = COI × 34.3775 × (1 − Σ精度修正/100)；已装枪管时用枪管 COI 替代枪身 COI；无有效 COI 时 `moaValid=false` 显示 `—`；裸枪基准 MOA < 0.38 判为无效基准，不显示差值。
  - 膛口初速 = 默认弹药 InitialSpeed × (1 + Σ初速修正/100)。
  - 原版武器技能（每级 -10% 后坐 / +0.2% 人机）只在“实战预估”里显示，不进入主数值。
- 熟练度配置来自 `user/mods/SkillsExtended/Resources/Configs/SkillsConfig.json` 的 `NatoWeapons` / `EasternWeapons`；缺失时自动停用修正。
- 9 组 Gunsmith 与 PL-15 Balanced 校准数据在 `tests/gunsmith-calibration.json`；`/api/self-test` 返回实时偏差表（容差：人机 ±0.5、后坐 ±2）。
- 自动生成会跳过属性明显异常的 Mod 配件（负重量、极端属性、异常高性价比）；手动配件列表仍可看到它们。
- 当前版本不处理装备预设、弹匣预设、跳蚤购买、云端 AI 或分类权重可视化设置。

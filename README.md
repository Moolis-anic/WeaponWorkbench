# Weapon Workbench

SPT 5.0 枪械预设网页改枪台。版本 `0.0.1-beta`，作者 MiTarkov。

在浏览器里按武器分类生成合法枪械预设，命名后直接写入 SPT 存档的 `userbuilds.weaponBuilds`，不需要手动导入改枪码。WeaponBuildMaster 改枪码仍可导出，作为备用分享方式。

## 功能

- 按 7 类武器生成方案：突击步枪/卡宾枪、冲锋枪、机枪、手枪、栓动狙击步枪、精确射手步枪、霰弹枪。
- 分类权重固定为第一版：后坐、人机、MOA、重量；暂不提供网页修改权重的入口。
- 可选件统一默认空项：弹匣、光学瞄具、激光/战术灯、前握把、两脚架；模板强制要求的槽位不会被清空。
- 消音器独立开关，默认关闭；开启后必须安装并参与属性计算，关闭时枪口制退器/补偿器仍可正常参与搜索。
- 所有武器以**裸枪**为基准：不加载原厂预设作为起点；页面保留“恢复裸枪”和“套用原厂”两个按钮，原厂预设只作参考。
- 所有配件（含必装槽）都可“卸下”；缺少必需件时提示并禁止保存。
- 按类别推荐枪械：五要素（人机、MOA、后坐、重量、膛口初速）+ 射速；射速只对全自动/连发武器计分，手枪、霰弹枪、栓动步枪不计射速。
- 属性为理论基准值：不含角色技能、专精与护甲修正；游戏内控枪技能与武器分类等级会使后坐力更低、人机更高。
- 只读保护：首次启动时已存在的预设默认只读；`TRG M10` 为已确认可编辑；本工具新建的预设自动可编辑；`AKS74U P1` 保持只读。
- 写入前自动备份 `weaponBuilds`；按存档加锁；保存失败回滚；战局内禁止写入。
- 存档预设列表支持加载、只读模板另存、改名、删除、复制改枪码。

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
  "allowedProfileIds": [],
  "extraEditableBuildIds": []
}
```

- `allowedProfileIds`：允许网页访问的存档 ID 列表；留空表示本机所有存档。
- `extraEditableBuildIds`：额外允许改名/覆盖/删除的预设 ID。默认只读保护见上。

## 只读保护

- 运行时状态保存在 `state/build-protection.json`，按存档记录本工具创建的预设 ID。
- 未登记为可编辑的预设全部只读；只读预设可加载为模板，改名后可另存为新预设。
- 本工具创建的预设会自动登记为可编辑；删除后自动移除登记。
- 保护判断在服务端接口完成，不依赖网页按钮隐藏。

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
- `GET  /weapon-workbench/api/weapons`
- `GET  /weapon-workbench/api/weapon/{tpl}`
- `POST /weapon-workbench/api/evaluate`
- `POST /weapon-workbench/api/generate`
- `GET  /weapon-workbench/api/builds?profileId=`
- `POST /weapon-workbench/api/builds`
- `PATCH /weapon-workbench/api/builds/{id}`
- `DELETE /weapon-workbench/api/builds/{id}?profileId=`

写接口要求请求头 `X-Workbench-Request: 1`，并只接受本机访问或已通过 SPT 网页认证的会话。

## 注意

- 保存后需要回游戏重开改枪界面或重新登录，客户端才会刷新预设列表。
- 属性口径（0.0.1-beta）：
  - 重量 = Σ(枪 + 配件) 重量；人机 = Σ 人机（0–100 截断）；后坐 = 裸枪后坐 × (1 + Σ配件后坐修正/100)。
  - MOA = COI × 34.3775 × (1 − Σ精度修正/100)；已装枪管时用枪管 COI 替代枪身 COI；COI 为 0 时显示 0.00。
  - 膛口初速 = 默认弹药 InitialSpeed × (1 + Σ初速修正/100)。
  - 以上为理论值；游戏内控枪技能与武器分类等级会影响后坐、人机等数值。
- 9 组 Gunsmith 游戏读数校准数据在 `tests/gunsmith-calibration.json`。
- 自动生成会跳过属性明显异常的 Mod 配件（负重量、极端属性、异常高性价比）；手动配件列表仍可看到它们。
- 当前版本不处理装备预设、弹匣预设、跳蚤购买、云端 AI 或分类权重可视化设置。

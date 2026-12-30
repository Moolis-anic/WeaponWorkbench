using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using SPTarkov.Server.Core.Controllers;
using SPTarkov.Server.Core.Models.Common;
using SPTarkov.Server.Core.Models.Eft.Common.Tables;
using SPTarkov.Server.Core.Models.Eft.PresetBuild;
using SPTarkov.Server.Core.Models.Eft.Profile;
using SPTarkov.Server.Core.Services.Profile;
using SPTarkov.Server.Core.Servers;
using SPTarkov.Server.Core.Utils;

namespace WeaponWorkbench
{
    public sealed class BuildSummaryDto
    {
        public string Id { get; set; } = "";
        public string Name { get; set; } = "";
        public string Root { get; set; } = "";
        public int ItemCount { get; set; }
        public bool Editable { get; set; }
        public string Source { get; set; } = "protected";
        public string SourceLabel { get; set; } = "只读";
        public string WeaponTpl { get; set; } = "";
        public string WeaponName { get; set; } = "";
        public BuildNode Tree { get; set; }
    }

    public sealed class ProfileSummaryDto
    {
        public string Id { get; set; } = "";
        public string Username { get; set; } = "";
        public string Nickname { get; set; } = "";
        public int BuildCount { get; set; }
        public int EditableCount { get; set; }
        public bool InRaid { get; set; }
    }

    public sealed class SaveResultDto
    {
        public bool Ok { get; set; }
        public string Error { get; set; } = "";
        public BuildSummaryDto Build { get; set; }
        public string Backup { get; set; } = "";
    }

    public static class WorkbenchService
    {
        private static readonly Regex NameRegex = new Regex("^[A-Za-z0-9 -]{1,40}$", RegexOptions.Compiled);

        public static bool ValidateName(string raw, out string normalized, out string error)
        {
            normalized = (raw ?? "").Trim();
            normalized = Regex.Replace(normalized, " {2,}", " ");
            error = "";
            if (normalized.Length == 0) { error = "名称不能为空"; return false; }
            if (normalized.Length > WorkbenchStore.MaxNameLength) { error = "名称最长 " + WorkbenchStore.MaxNameLength + " 个字符"; return false; }
            if (!NameRegex.IsMatch(normalized)) { error = "名称仅允许英文字母、数字、空格和 -"; return false; }
            if (!normalized.Any(char.IsLetterOrDigit)) { error = "名称至少包含一个字母或数字"; return false; }
            return true;
        }

        public static string UniqueName(string profileId, string baseName, SaveServer saveServer)
        {
            string normalized = (baseName ?? "").Trim();
            if (normalized.Length > WorkbenchStore.MaxNameLength) normalized = normalized.Substring(0, WorkbenchStore.MaxNameLength).Trim();
            var existing = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            try
            {
                if (!string.IsNullOrEmpty(profileId) && MongoId.IsValidMongoId(profileId))
                {
                    var p = saveServer.GetProfile(profileId);
                    if (p?.UserBuildData?.WeaponBuilds != null)
                        foreach (var b in p.UserBuildData.WeaponBuilds) existing.Add(b.Name ?? "");
                }
            }
            catch { }
            if (!existing.Contains(normalized)) return normalized;
            for (int i = 2; i < 1000; i++)
            {
                string suffix = " " + i.ToString(CultureInfo.InvariantCulture);
                string stem = normalized;
                if (stem.Length + suffix.Length > WorkbenchStore.MaxNameLength) stem = stem.Substring(0, Math.Max(1, WorkbenchStore.MaxNameLength - suffix.Length)).TrimEnd();
                var candidate = stem + suffix;
                if (!existing.Contains(candidate)) return candidate;
            }
            return normalized;
        }

        public static string SuggestName(string weaponTpl, string variantName, string profileId, SaveServer saveServer)
        {
            string weapon = "Weapon";
            if (WorkbenchStore.Catalog != null && WorkbenchStore.Catalog.Items.TryGetValue(weaponTpl ?? "", out var item))
                weapon = BuildLogic.SanitizeWeaponName(item.EnShortName);
            string variant = BuildLogic.SanitizeWeaponName(variantName);
            int maxWeapon = Math.Max(1, WorkbenchStore.MaxNameLength - 3 - variant.Length);
            if (weapon.Length > maxWeapon) weapon = weapon.Substring(0, maxWeapon).Trim();
            var baseName = (weapon + " - " + variant).Trim();
            if (baseName.Length > WorkbenchStore.MaxNameLength) baseName = baseName.Substring(0, WorkbenchStore.MaxNameLength).Trim();
            return UniqueName(profileId, baseName, saveServer);
        }

        public static List<ProfileSummaryDto> Profiles(SaveServer saveServer, JsonUtil jsonUtil, ProfileActivityService activity)
        {
            var list = new List<ProfileSummaryDto>();
            foreach (var kv in saveServer.GetProfiles())
            {
                var id = kv.Key.ToString();
                if (!WorkbenchStore.IsProfileAllowed(id)) continue;
                var p = kv.Value;
                string username = "", nickname = "";
                try
                {
                    var infoJson = p.ProfileInfo != null ? jsonUtil.Serialize(p.ProfileInfo) : null;
                    if (!string.IsNullOrEmpty(infoJson))
                    {
                        using var doc = JsonDocument.Parse(infoJson);
                        var root = doc.RootElement;
                        if (root.TryGetProperty("username", out var u)) username = u.GetString() ?? "";
                        if (root.TryGetProperty("nickname", out var n)) nickname = n.GetString() ?? "";
                        if (root.TryGetProperty("id", out var pid) && string.IsNullOrEmpty(username)) username = pid.ToString();
                    }
                }
                catch { }
                if (string.IsNullOrEmpty(username)) username = id;
                if (string.IsNullOrEmpty(nickname)) nickname = username;
                var builds = p?.UserBuildData?.WeaponBuilds ?? new List<WeaponBuild>();
                int editable = builds.Count(b => WorkbenchStore.IsEditable(id, b.Id.ToString()));
                bool inRaid = false;
                try { inRaid = activity != null && activity.IsInRaid(kv.Key); } catch { }
                list.Add(new ProfileSummaryDto
                {
                    Id = id, Username = username, Nickname = nickname,
                    BuildCount = builds.Count, EditableCount = editable, InRaid = inRaid
                });
            }
            return list.OrderByDescending(x => x.BuildCount).ThenBy(x => x.Nickname, StringComparer.CurrentCulture).ToList();
        }

        public static List<BuildSummaryDto> Builds(string profileId, SaveServer saveServer)
        {
            var list = new List<BuildSummaryDto>();
            if (string.IsNullOrEmpty(profileId) || !MongoId.IsValidMongoId(profileId)) return list;
            SptProfile profile;
            try { profile = saveServer.GetProfile(profileId); } catch { return list; }
            var builds = profile?.UserBuildData?.WeaponBuilds;
            if (builds == null) return list;
            foreach (var b in builds)
            {
                var id = b.Id.ToString();
                bool editable = WorkbenchStore.IsEditable(profileId, id);
                string source, label;
                if (editable)
                {
                    if (string.Equals(id, WorkbenchStore.KnownUserBuildId, StringComparison.OrdinalIgnoreCase)) { source = "user"; label = "用户预设"; }
                    else if (IsCreated(profileId, id)) { source = "tool"; label = "本工具创建"; }
                    else { source = "user"; label = "可编辑"; }
                }
                else if ((b.Name ?? "").StartsWith("GunSmith", StringComparison.OrdinalIgnoreCase)) { source = "spt"; label = "SPT 内置 · 只读"; }
                else { source = "protected"; label = "未确认归属 · 只读"; }
                var tree = BuildFromItems(b.Items, b.Root);
                var weaponTpl = tree?.Tpl ?? "";
                list.Add(new BuildSummaryDto
                {
                    Id = id, Name = b.Name ?? "", Root = b.Root.ToString(), ItemCount = b.Items?.Count ?? 0,
                    Editable = editable, Source = source, SourceLabel = label,
                    WeaponTpl = weaponTpl,
                    WeaponName = WorkbenchStore.Catalog != null && WorkbenchStore.Catalog.Items.TryGetValue(weaponTpl, out var wi) ? wi.Name : "",
                    Tree = tree
                });
            }
            return list;
        }

        private static bool IsCreated(string profileId, string id)
        {
            return WorkbenchStore.IsCreated(profileId, id);
        }

        public static BuildNode BuildFromItems(List<Item> items, string rootId = null)
        {
            if (items == null || items.Count == 0) return null;
            var rootRow = items.FirstOrDefault(x => string.IsNullOrEmpty(x.ParentId));
            if (rootRow == null && !string.IsNullOrEmpty(rootId)) rootRow = items.FirstOrDefault(x => string.Equals(x.Id.ToString(), rootId, StringComparison.OrdinalIgnoreCase));
            rootRow ??= items[0];
            var children = new Dictionary<string, List<Item>>(StringComparer.OrdinalIgnoreCase);
            foreach (var row in items)
            {
                if (string.IsNullOrEmpty(row.ParentId)) continue;
                if (!children.TryGetValue(row.ParentId, out var l)) children[row.ParentId] = l = new List<Item>();
                l.Add(row);
            }
            BuildNode Visit(Item row, HashSet<string> seen)
            {
                var id = row.Id.ToString();
                var node = new BuildNode(row.Template.ToString());
                if (!seen.Add(id)) return node;
                if (children.TryGetValue(id, out var kids))
                {
                    foreach (var kid in kids)
                    {
                        var slotName = kid.SlotId;
                        if (string.IsNullOrEmpty(slotName)) continue;
                        if (node.Mods.ContainsKey(slotName)) continue;
                        node.Mods[slotName] = Visit(kid, new HashSet<string>(seen, StringComparer.OrdinalIgnoreCase));
                    }
                }
                return node;
            }
            var tree = Visit(rootRow, new HashSet<string>(StringComparer.OrdinalIgnoreCase));
            if (tree != null && rootRow.Upd?.Foldable?.Folded == true) tree.Folded = true;
            return tree;
        }

        public static async Task<SaveResultDto> SaveAsync(SaveBuildRequest req, BuildController controller, SaveServer saveServer,
            ProfileActivityService activity, CancellationToken ct)
        {
            var result = new SaveResultDto();
            string profileId = req?.ProfileId ?? "";
            if (!WorkbenchStore.IsProfileAllowed(profileId) || !MongoId.IsValidMongoId(profileId)) { result.Error = "存档不在允许列表内"; return result; }
            if (WorkbenchStore.Catalog == null) { result.Error = "目录尚未加载"; return result; }
            if (!ValidateName(req.Name, out var name, out var nameError)) { result.Error = nameError; return result; }
            if (req.Tree == null || string.IsNullOrEmpty(req.WeaponTpl)) { result.Error = "缺少预设数据"; return result; }
            if (!WorkbenchStore.Catalog.Items.ContainsKey(req.WeaponTpl)) { result.Error = "武器不存在：" + req.WeaponTpl; return result; }

            var check = BuildLogic.Validate(WorkbenchStore.Catalog, req.Tree, req.WeaponTpl, new OptionsDto(), false);
            if (!check.StructurallyValid)
            {
                result.Error = "预设不合法：" + string.Join("；", check.Errors.Concat(check.MissingRequired).Take(5));
                return result;
            }

            var sessionId = new MongoId(profileId);
            if (activity != null && activity.IsInRaid(sessionId)) { result.Error = "角色处于战局中，禁止写入预设；请撤离或返回主菜单后重试"; return result; }

            var gate = WorkbenchStore.LockFor(profileId);
            await gate.WaitAsync(ct);
            try
            {
                SptProfile profile;
                try { profile = saveServer.GetProfile(sessionId); }
                catch (Exception ex) { result.Error = "找不到存档：" + ex.Message; return result; }
                if (profile.UserBuildData == null) profile.UserBuildData = new UserBuilds();
                if (profile.UserBuildData.WeaponBuilds == null) profile.UserBuildData.WeaponBuilds = new List<WeaponBuild>();
                var builds = profile.UserBuildData.WeaponBuilds;

                bool overwrite = string.Equals(req.Mode, "overwrite", StringComparison.OrdinalIgnoreCase);
                WeaponBuild target = null;
                string buildId;
                if (overwrite)
                {
                    if (string.IsNullOrEmpty(req.TargetId) || !MongoId.IsValidMongoId(req.TargetId)) { result.Error = "缺少要覆盖的预设 ID"; return result; }
                    target = builds.FirstOrDefault(b => string.Equals(b.Id.ToString(), req.TargetId, StringComparison.OrdinalIgnoreCase));
                    if (target == null) { result.Error = "要覆盖的预设不存在（可能已被删除）"; return result; }
                    if (!WorkbenchStore.IsEditable(profileId, target.Id.ToString())) { result.Error = "该预设是只读的，禁止覆盖"; return result; }
                    buildId = target.Id.ToString();
                    if (builds.Any(b => !ReferenceEquals(b, target) && string.Equals(b.Name ?? "", name, StringComparison.OrdinalIgnoreCase)))
                    { result.Error = "已存在同名预设：" + name; return result; }
                }
                else
                {
                    if (builds.Any(b => string.Equals(b.Name ?? "", name, StringComparison.OrdinalIgnoreCase)))
                    { result.Error = "已存在同名预设：" + name; return result; }
                    do { buildId = PresetBuilder.NewObjectId(); } while (builds.Any(b => string.Equals(b.Id.ToString(), buildId, StringComparison.OrdinalIgnoreCase)));
                }

                List<Item> items;
                try { items = PresetBuilder.ToItems(WorkbenchStore.Catalog, req.Tree, WorkbenchStore.JsonUtil); }
                catch (Exception ex) { result.Error = "预设序列化失败：" + ex.Message; return result; }

                var backup = WorkbenchStore.BackupBuilds(profileId, builds);
                result.Backup = backup ?? "";
                var snapshot = new List<WeaponBuild>(builds);
                try
                {
                    var request = new PresetBuildActionRequestData
                    {
                        Action = "save",
                        Id = new MongoId(buildId),
                        Name = name,
                        Root = null,
                        Items = items
                    };
                    controller.SaveWeaponBuild(sessionId, request);
                    await saveServer.SaveProfileAsync(sessionId, ct);

                    var saved = builds.FirstOrDefault(b => string.Equals(b.Id.ToString(), buildId, StringComparison.OrdinalIgnoreCase));
                    if (saved == null || !string.Equals(saved.Name, name, StringComparison.Ordinal))
                        throw new InvalidOperationException("保存后未在存档中找到该预设");
                    if (!overwrite) WorkbenchStore.MarkCreated(profileId, buildId);

                    result.Ok = true;
                    result.Build = Builds(profileId, saveServer).FirstOrDefault(b => b.Id == buildId);
                    return result;
                }
                catch (Exception ex)
                {
                    builds.Clear();
                    builds.AddRange(snapshot);
                    try { await saveServer.SaveProfileAsync(sessionId, CancellationToken.None); } catch { }
                    result.Error = "写入存档失败，已回滚：" + ex.Message;
                    return result;
                }
            }
            finally
            {
                gate.Release();
            }
        }

        public static async Task<SaveResultDto> RenameAsync(string profileId, string buildId, string rawName, SaveServer saveServer,
            ProfileActivityService activity, CancellationToken ct)
        {
            var result = new SaveResultDto();
            if (!WorkbenchStore.IsProfileAllowed(profileId) || !MongoId.IsValidMongoId(profileId)) { result.Error = "存档不在允许列表内"; return result; }
            if (!ValidateName(rawName, out var name, out var nameError)) { result.Error = nameError; return result; }
            if (string.IsNullOrEmpty(buildId) || !MongoId.IsValidMongoId(buildId)) { result.Error = "预设 ID 无效"; return result; }
            var sessionId = new MongoId(profileId);
            if (activity != null && activity.IsInRaid(sessionId)) { result.Error = "角色处于战局中，禁止改名"; return result; }
            var gate = WorkbenchStore.LockFor(profileId);
            await gate.WaitAsync(ct);
            try
            {
                var profile = saveServer.GetProfile(sessionId);
                var builds = profile?.UserBuildData?.WeaponBuilds;
                var target = builds?.FirstOrDefault(b => string.Equals(b.Id.ToString(), buildId, StringComparison.OrdinalIgnoreCase));
                if (target == null) { result.Error = "预设不存在"; return result; }
                if (!WorkbenchStore.IsEditable(profileId, buildId)) { result.Error = "该预设是只读的，禁止改名"; return result; }
                if (builds.Any(b => !ReferenceEquals(b, target) && string.Equals(b.Name ?? "", name, StringComparison.OrdinalIgnoreCase))) { result.Error = "已存在同名预设：" + name; return result; }
                var backup = WorkbenchStore.BackupBuilds(profileId, builds);
                result.Backup = backup ?? "";
                var oldName = target.Name;
                target.Name = name;
                try
                {
                    await saveServer.SaveProfileAsync(sessionId, ct);
                    result.Ok = true;
                    result.Build = Builds(profileId, saveServer).FirstOrDefault(b => b.Id == buildId);
                    return result;
                }
                catch (Exception ex)
                {
                    target.Name = oldName;
                    try { await saveServer.SaveProfileAsync(sessionId, CancellationToken.None); } catch { }
                    result.Error = "改名失败，已回滚：" + ex.Message;
                    return result;
                }
            }
            finally { gate.Release(); }
        }

        public static async Task<SaveResultDto> DeleteAsync(string profileId, string buildId, SaveServer saveServer,
            ProfileActivityService activity, CancellationToken ct)
        {
            var result = new SaveResultDto();
            if (!WorkbenchStore.IsProfileAllowed(profileId) || !MongoId.IsValidMongoId(profileId)) { result.Error = "存档不在允许列表内"; return result; }
            if (string.IsNullOrEmpty(buildId) || !MongoId.IsValidMongoId(buildId)) { result.Error = "预设 ID 无效"; return result; }
            var sessionId = new MongoId(profileId);
            if (activity != null && activity.IsInRaid(sessionId)) { result.Error = "角色处于战局中，禁止删除"; return result; }
            var gate = WorkbenchStore.LockFor(profileId);
            await gate.WaitAsync(ct);
            try
            {
                var profile = saveServer.GetProfile(sessionId);
                var builds = profile?.UserBuildData?.WeaponBuilds;
                var target = builds?.FirstOrDefault(b => string.Equals(b.Id.ToString(), buildId, StringComparison.OrdinalIgnoreCase));
                if (target == null) { result.Error = "预设不存在"; return result; }
                if (!WorkbenchStore.IsEditable(profileId, buildId)) { result.Error = "该预设是只读的，禁止删除"; return result; }
                var backup = WorkbenchStore.BackupBuilds(profileId, builds);
                result.Backup = backup ?? "";
                var snapshot = new List<WeaponBuild>(builds);
                builds.Remove(target);
                try
                {
                    await saveServer.SaveProfileAsync(sessionId, ct);
                    WorkbenchStore.UnmarkCreated(profileId, buildId);
                    result.Ok = true;
                    return result;
                }
                catch (Exception ex)
                {
                    builds.Clear();
                    builds.AddRange(snapshot);
                    try { await saveServer.SaveProfileAsync(sessionId, CancellationToken.None); } catch { }
                    result.Error = "删除失败，已回滚：" + ex.Message;
                    return result;
                }
            }
            finally { gate.Release(); }
        }
    }
}

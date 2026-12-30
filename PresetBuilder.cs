using System;
using System.Collections.Generic;
using System.Security.Cryptography;
using System.Text.Json;
using SPTarkov.Server.Core.Models.Eft.Common.Tables;
using SPTarkov.Server.Core.Utils;

namespace WeaponWorkbench
{
    public static class PresetBuilder
    {
        private static long _counter = DateTimeOffset.UtcNow.ToUnixTimeSeconds() & 0xFFFFFF;

        public static string NewObjectId()
        {
            var bytes = new byte[12];
            uint ts = (uint)DateTimeOffset.UtcNow.ToUnixTimeSeconds();
            bytes[0] = (byte)(ts >> 24); bytes[1] = (byte)(ts >> 16); bytes[2] = (byte)(ts >> 8); bytes[3] = (byte)ts;
            var rnd = RandomNumberGenerator.GetBytes(5);
            Array.Copy(rnd, 0, bytes, 4, 5);
            long c = System.Threading.Interlocked.Increment(ref _counter) & 0xFFFFFF;
            bytes[9] = (byte)(c >> 16); bytes[10] = (byte)(c >> 8); bytes[11] = (byte)c;
            return Convert.ToHexString(bytes).ToLowerInvariant();
        }

        public static string ToItemsJson(WorkbenchCatalog cat, BuildNode tree)
        {
            var items = new List<Dictionary<string, object>>();
            var used = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            string NextId()
            {
                string id;
                do { id = NewObjectId(); } while (!used.Add(id));
                return id;
            }

            void Visit(BuildNode node, string parentId, string slotId, bool isRoot)
            {
                var id = NextId();
                var d = new Dictionary<string, object>
                {
                    ["_id"] = id,
                    ["_tpl"] = node.Tpl
                };
                if (!isRoot)
                {
                    d["parentId"] = parentId;
                    d["slotId"] = slotId;
                }
                var upd = BuildUpd(cat, node, isRoot, slotId);
                if (upd != null) d["upd"] = upd;
                items.Add(d);

                if (!cat.Items.TryGetValue(node.Tpl ?? "", out var item)) return;
                foreach (var slot in item.Slots)
                {
                    if (node.Mods.TryGetValue(slot.Name, out var child) && child != null)
                        Visit(child, id, slot.Name, false);
                }
            }

            Visit(tree, null, null, true);
            return JsonSerializer.Serialize(items);
        }

        private static Dictionary<string, object> BuildUpd(WorkbenchCatalog cat, BuildNode node, bool isRoot, string slotId)
        {
            if (!cat.Items.TryGetValue(node.Tpl ?? "", out var item)) return null;
            if (isRoot)
            {
                var upd = new Dictionary<string, object>
                {
                    ["Repairable"] = new Dictionary<string, object> { ["Durability"] = 100, ["MaxDurability"] = 100 },
                    ["FireMode"] = new Dictionary<string, object> { ["FireMode"] = string.IsNullOrEmpty(item.FactoryFireMode) ? "single" : item.FactoryFireMode },
                    ["SpawnedInSession"] = true
                };
                if (item.FactoryFoldable) upd["Foldable"] = new Dictionary<string, object> { ["Folded"] = node.Folded };
                return upd;
            }
            if (slotId != null && slotId.StartsWith("mod_scope", StringComparison.OrdinalIgnoreCase))
            {
                return new Dictionary<string, object>
                {
                    ["Sight"] = new Dictionary<string, object>
                    {
                        ["ScopesCurrentCalibPointIndexes"] = new[] { 0 },
                        ["ScopesSelectedModes"] = new[] { 0 },
                        ["SelectedScope"] = 0,
                        ["ScopeZoomValue"] = 0
                    }
                };
            }
            if (slotId != null && (slotId.StartsWith("mod_tactical", StringComparison.OrdinalIgnoreCase) || slotId.StartsWith("mod_flashlight", StringComparison.OrdinalIgnoreCase)))
            {
                return new Dictionary<string, object>
                {
                    ["Light"] = new Dictionary<string, object> { ["IsActive"] = true, ["SelectedMode"] = 0 }
                };
            }
            if (slotId != null && slotId.StartsWith("mod_magazine", StringComparison.OrdinalIgnoreCase))
            {
                return new Dictionary<string, object> { ["SpawnedInSession"] = true };
            }
            return null;
        }

        public static List<Item> ToItems(WorkbenchCatalog cat, BuildNode tree, JsonUtil jsonUtil)
        {
            var json = ToItemsJson(cat, tree);
            var items = jsonUtil.Deserialize<List<Item>>(json);
            if (items == null || items.Count == 0) throw new InvalidOperationException("预设序列化失败");
            return items;
        }
    }
}

using System;
using System.Collections.Generic;
using System.Text;

namespace WeaponWorkbench
{
    /// <summary>
    /// WeaponBuildMaster / ProjectSpark clipboard code:
    /// "SPT-ProjectSpark-WBM-" + Base64 of 15-byte rows:
    /// [12-byte item tpl][row index][parent row index][slot index + 1], root parent/slot = 255.
    /// </summary>
    public static class WeaponCodec
    {
        public const string Prefix = "SPT-ProjectSpark-WBM-";

        private sealed class Row
        {
            public string Tpl;
            public int Parent;
            public int SlotIndex;
        }

        public static string Encode(WorkbenchCatalog cat, BuildNode tree)
        {
            if (tree == null) return "";
            var rows = new List<Row>();
            void Visit(BuildNode node, int parent, int slotIndex)
            {
                if (rows.Count >= 255) throw new InvalidOperationException("改枪码物品数超过 255 上限");
                int index = rows.Count;
                rows.Add(new Row { Tpl = node.Tpl, Parent = parent, SlotIndex = slotIndex });
                if (!cat.Items.TryGetValue(node.Tpl ?? "", out var item)) return;
                for (int i = 0; i < item.Slots.Count; i++)
                {
                    if (i + 1 >= 255) break;
                    if (node.Mods.TryGetValue(item.Slots[i].Name, out var child) && child != null)
                        Visit(child, index, i + 1);
                }
            }
            Visit(tree, 255, 255);

            var bytes = new byte[rows.Count * 15];
            for (int i = 0; i < rows.Count; i++)
            {
                var row = rows[i];
                var tpl = row.Tpl ?? "";
                for (int j = 0; j < 12; j++)
                {
                    bytes[i * 15 + j] = j * 2 + 2 <= tpl.Length
                        ? Convert.ToByte(tpl.Substring(j * 2, 2), 16)
                        : (byte)0;
                }
                bytes[i * 15 + 12] = (byte)i;
                bytes[i * 15 + 13] = (byte)row.Parent;
                bytes[i * 15 + 14] = (byte)row.SlotIndex;
            }
            return Prefix + Convert.ToBase64String(bytes);
        }
    }
}

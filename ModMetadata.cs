using System.Collections.Generic;
using SemanticVersioning;
using SPTarkov.Server.Core.Models.Spt.Mod;
using SPTarkov.Server.Web;

namespace WeaponWorkbench
{
    /// <summary>
    /// SPT 5 mod metadata + web integration marker. wwwroot is served under
    /// /weapon-workbench/* and the landing page gets a link card to /weapon-workbench.
    /// </summary>
    public class ModMetadata : IModMetadata, IModBlazorMetadata
    {
        public string ModGuid { get; init; } = "com.m168.weaponworkbench";
        public string Name { get; init; } = "Weapon Workbench";
        public string Author { get; init; } = "MiTarkov";
        public List<string> Contributors { get; init; } = new List<string>();
        public Version Version { get; init; } = new Version("0.0.2-preview", false);
        public Range SptVersion { get; init; } = new Range("~5.0.0", false);
        public bool HasPrepatcher { get; init; } = false;
        public List<string> Incompatibilities { get; init; } = new List<string>();
        public Dictionary<string, Range> ModDependencies { get; init; } = new Dictionary<string, Range>();
        public string Url { get; init; } = "";
        public string License { get; init; } = "MIT";

        public string WWWRootUrl { get; init; } = "weapon-workbench";
        public string HomePage { get; init; } = "/weapon-workbench";
        public string HomePageDescription { get; init; } = "按武器分类生成合法枪械预设并直接保存到存档";
    }
}

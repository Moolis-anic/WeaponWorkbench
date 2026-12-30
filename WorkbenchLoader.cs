using System;
using System.Linq;
using System.Reflection;
using System.Threading;
using System.Threading.Tasks;
using SPTarkov.Common.Models.Logging;
using SPTarkov.DI.Annotations;
using SPTarkov.Server.Core.DI;
using SPTarkov.Server.Core.Helpers.Server;
using SPTarkov.Server.Core.Models.Spt.Tables;
using SPTarkov.Server.Core.Utils;

namespace WeaponWorkbench
{
    /// <summary>
    /// Builds the catalog once after SPT and all mod loaders have populated the template tables.
    /// Priority is intentionally very high so custom-item mods are already merged.
    /// </summary>
    [Injectable(InjectionType.Transient, 400000)]
    public sealed class WorkbenchLoader : IOnLoad
    {
        private readonly ISptLogger<WorkbenchLoader> _log;
        private readonly ModHelper _modHelper;
        private readonly TemplateTable _templates;
        private readonly LocaleTable _locales;
        private readonly GlobalTable _globals;
        private readonly JsonUtil _jsonUtil;

        public WorkbenchLoader(ISptLogger<WorkbenchLoader> log, ModHelper modHelper, TemplateTable templates,
            LocaleTable locales, GlobalTable globals, JsonUtil jsonUtil)
        {
            _log = log;
            _modHelper = modHelper;
            _templates = templates;
            _locales = locales;
            _globals = globals;
            _jsonUtil = jsonUtil;
        }

        public Task OnLoadAsync(CancellationToken cancellationToken)
        {
            try
            {
                var folder = _modHelper.GetAbsolutePathToModFolder(Assembly.GetExecutingAssembly());
                var catalog = CatalogBuilder.Build(_templates, _locales, _globals, _jsonUtil, msg => _log.Warning("[WeaponWorkbench] " + msg));
                WorkbenchStore.Initialize(folder, catalog, _jsonUtil,
                    msg => _log.Info("[WeaponWorkbench] " + msg),
                    msg => _log.Warning("[WeaponWorkbench] " + msg),
                    msg => _log.Error("[WeaponWorkbench] " + msg));
                _log.Success("[WeaponWorkbench] ready: weapons=" + catalog.Weapons.Count +
                             ", items=" + catalog.Items.Count +
                             ", factoryPresets=" + catalog.Factory.Count +
                             ", silencers=" + catalog.Items.Values.Count(x => x.IsSilencer) +
                             ", modFolder=" + folder);
            }
            catch (Exception ex)
            {
                _log.Error("[WeaponWorkbench] initialization failed: " + ex);
            }
            return Task.CompletedTask;
        }
    }
}

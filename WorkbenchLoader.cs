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
    /// 0.0.2-preview: do not build the catalog inside OnLoadAsync. Other mods (BetterAttachments etc.)
    /// patch TemplateTable in their own OnLoadAsync, and load order between mods is not guaranteed.
    /// The catalog is built lazily on the first API request (or via /api/catalog/reload), after every
    /// mod's OnLoad has finished.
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
                WorkbenchStore.Initialize(folder, _jsonUtil,
                    msg => _log.Info("[WeaponWorkbench] " + msg),
                    msg => _log.Warning("[WeaponWorkbench] " + msg),
                    msg => _log.Error("[WeaponWorkbench] " + msg));
                WorkbenchStore.SetSources(_templates, _locales, _globals);
                _log.Success("[WeaponWorkbench] loader ready (catalog deferred until first request), modFolder=" + folder);
            }
            catch (Exception ex)
            {
                _log.Error("[WeaponWorkbench] initialization failed: " + ex);
            }
            return Task.CompletedTask;
        }
    }
}

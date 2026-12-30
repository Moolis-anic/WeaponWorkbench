using System.IO;
using System.Reflection;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace WeaponWorkbench.Controllers
{
    /// <summary>
    /// Serves the single-page app at /weapon-workbench. Static assets (app.js/style.css) are served
    /// by the SPT web host from the mod's wwwroot, mapped through IModBlazorMetadata.WWWRootUrl.
    /// </summary>
    [ApiController]
    [AllowAnonymous]
    public sealed class WorkbenchPageController : ControllerBase
    {
        private IActionResult ServeIndex()
        {
            var root = !string.IsNullOrEmpty(WorkbenchStore.WwwRoot)
                ? WorkbenchStore.WwwRoot
                : Path.Combine(Path.GetDirectoryName(Assembly.GetExecutingAssembly().Location) ?? ".", "wwwroot");
            var file = Path.Combine(root, "index.html");
            if (!System.IO.File.Exists(file)) return NotFound("WeaponWorkbench wwwroot/index.html not found: " + file);
            return PhysicalFile(file, "text/html; charset=utf-8");
        }

        [HttpGet("/weapon-workbench")]
        public IActionResult Index() => ServeIndex();

        [HttpGet("/weapon-workbench/index.html")]
        public IActionResult IndexFile() => ServeIndex();
    }
}

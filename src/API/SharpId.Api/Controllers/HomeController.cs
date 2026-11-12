using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace SharpId.Api.Controllers;

[Authorize]
[Route("")]
public sealed class HomeController : Controller
{
    [HttpGet]
    public IActionResult Index() => View();
}

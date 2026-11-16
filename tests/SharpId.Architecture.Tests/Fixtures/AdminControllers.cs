using Microsoft.AspNetCore.Mvc;

namespace SharpId.Api.Controllers.Admin;

internal abstract class AdminControllerBase : ControllerBase;

internal sealed class PlacedAdminController : AdminControllerBase;

internal sealed class RogueAdminController : ControllerBase;

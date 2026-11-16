using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.ApplicationModels;

namespace SharpId.Api.Controllers.Admin;

/// <summary>Puts every Admin API controller's routes under /api/v1, whatever route the controller declares.</summary>
internal sealed class AdminRoutePrefixConvention : IControllerModelConvention
{
    public const string Prefix = "api/v1";

    private static readonly AttributeRouteModel PrefixModel = new(new RouteAttribute(Prefix));

    public static bool IsAdminController(Type type) => typeof(AdminControllerBase).IsAssignableFrom(type);

    public void Apply(ControllerModel controller)
    {
        ArgumentNullException.ThrowIfNull(controller);

        if (!IsAdminController(controller.ControllerType))
        {
            return;
        }

        foreach (var selector in controller.Selectors)
        {
            selector.AttributeRouteModel = AttributeRouteModel.CombineAttributeRouteModel(PrefixModel, selector.AttributeRouteModel);
        }
    }
}

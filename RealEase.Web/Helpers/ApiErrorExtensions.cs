using System.Net;
using Microsoft.AspNetCore.Mvc;

namespace RealEase.Web.Helpers;

public static class ApiErrorExtensions
{
    /// <summary>
    /// Convierte un error de la API en una respuesta para el navegador. Los errores de validación
    /// (400, 404, 409) conservan el mensaje de la API para que el formulario pueda mostrarlo;
    /// el resto se resume en un mensaje genérico para no exponer detalles internos.
    /// </summary>
    public static ObjectResult ApiError(this ControllerBase controller, HttpRequestException exception)
    {
        var status = exception.StatusCode ?? HttpStatusCode.BadGateway;
        var message = status switch
        {
            HttpStatusCode.BadRequest or HttpStatusCode.NotFound or HttpStatusCode.Conflict => exception.Message,
            HttpStatusCode.Forbidden => "No tienes permiso para realizar esta acción.",
            HttpStatusCode.Unauthorized => "Tu sesión expiró. Vuelve a iniciar sesión.",
            _ => "No fue posible completar la operación. Inténtalo más tarde."
        };
        return controller.StatusCode((int)status, message);
    }
}

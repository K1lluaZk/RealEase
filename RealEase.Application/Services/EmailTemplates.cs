using System.Net;

namespace RealEase.Application.Services;

public static class EmailTemplates
{
    public static string RenderLayout(
        string badgeText,
        string badgeBgHex,
        string badgeColorHex,
        string heading,
        string introParagraph,
        IEnumerable<(string Label, string Value)> details,
        string? noteText = null,
        string? ctaText = null,
        string? ctaUrl = null)
    {
        var encodedBadge = WebUtility.HtmlEncode(badgeText);
        var encodedHeading = WebUtility.HtmlEncode(heading);
        var encodedIntro = WebUtility.HtmlEncode(introParagraph);

        var rowsHtml = string.Join(string.Empty, details.Select(d =>
            $"""
            <tr>
                <td style="padding:10px 14px;border-bottom:1px solid #e2e8f0;color:#64748b;font-size:13px;font-weight:600;width:40%;">{WebUtility.HtmlEncode(d.Label)}</td>
                <td style="padding:10px 14px;border-bottom:1px solid #e2e8f0;color:#0f172a;font-size:13px;font-weight:700;text-align:right;">{WebUtility.HtmlEncode(d.Value)}</td>
            </tr>
            """));

        var noteHtml = string.IsNullOrWhiteSpace(noteText)
            ? string.Empty
            : $"""
            <div style="margin-top:20px;padding:14px 16px;background:#f0fdf4;border-left:4px solid #059669;border-radius:8px;color:#065f46;font-size:13px;line-height:1.5;">
                {WebUtility.HtmlEncode(noteText)}
            </div>
            """;

        var ctaHtml = string.IsNullOrWhiteSpace(ctaText) || string.IsNullOrWhiteSpace(ctaUrl)
            ? string.Empty
            : $"""
            <div style="margin-top:24px;text-align:center;">
                <a href="{WebUtility.HtmlEncode(ctaUrl)}" style="display:inline-block;background:#059669;color:#ffffff;text-decoration:none;font-weight:700;font-size:14px;padding:12px 28px;border-radius:999px;">
                    {WebUtility.HtmlEncode(ctaText)}
                </a>
            </div>
            """;

        return $"""
        <!DOCTYPE html>
        <html lang="es">
        <head>
            <meta charset="utf-8" />
            <meta name="viewport" content="width=device-width, initial-scale=1.0" />
            <title>{encodedHeading}</title>
        </head>
        <body style="margin:0;padding:0;background-color:#f1f5f9;font-family:'Segoe UI',Roboto,Helvetica,Arial,sans-serif;color:#0f172a;">
            <table role="presentation" width="100%" cellspacing="0" cellpadding="0" style="background-color:#f1f5f9;padding:32px 16px;">
                <tr>
                    <td align="center">
                        <table role="presentation" width="600" cellspacing="0" cellpadding="0" style="max-width:600px;width:100%;background:#ffffff;border-radius:20px;overflow:hidden;box-shadow:0 10px 30px rgba(15,23,42,0.08);border:1px solid #e2e8f0;">
                            <!-- Brand Header -->
                            <tr>
                                <td style="background:linear-gradient(135deg,#064e3b 0%,#059669 100%);padding:26px 32px;text-align:left;">
                                    <table role="presentation" width="100%" cellspacing="0" cellpadding="0">
                                        <tr>
                                            <td>
                                                <span style="display:inline-block;font-size:24px;font-weight:800;letter-spacing:-0.03em;color:#ffffff;">
                                                    Real<span style="color:#6ee7b7;">Ease</span>
                                                </span>
                                                <div style="color:#d1fae5;font-size:12px;margin-top:4px;font-weight:500;">
                                                    Gestión Inmobiliaria Segura &amp; Digital
                                                </div>
                                            </td>
                                            <td align="right">
                                                <span style="display:inline-block;background:{badgeBgHex};color:{badgeColorHex};font-size:11px;font-weight:700;text-transform:uppercase;letter-spacing:0.05em;padding:6px 12px;border-radius:999px;">
                                                    {encodedBadge}
                                                </span>
                                            </td>
                                        </tr>
                                    </table>
                                </td>
                            </tr>

                            <!-- Content Body -->
                            <tr>
                                <td style="padding:32px;">
                                    <h1 style="margin:0 0 12px;font-size:22px;font-weight:800;color:#0f172a;letter-spacing:-0.02em;">
                                        {encodedHeading}
                                    </h1>
                                    <p style="margin:0 0 24px;font-size:14px;line-height:1.6;color:#475569;">
                                        {encodedIntro}
                                    </p>

                                    <table role="presentation" width="100%" cellspacing="0" cellpadding="0" style="background:#f8fafc;border:1px solid #e2e8f0;border-radius:12px;overflow:hidden;">
                                        {rowsHtml}
                                    </table>

                                    {noteHtml}
                                    {ctaHtml}
                                </td>
                            </tr>

                            <!-- Footer -->
                            <tr>
                                <td style="background:#f8fafc;border-top:1px solid #e2e8f0;padding:20px 32px;text-align:center;">
                                    <p style="margin:0 0 6px;font-size:12px;color:#64748b;">
                                        Este es un mensaje automático de <strong>RealEase</strong>. Por favor, no respondas directamente a este correo.
                                    </p>
                                    <p style="margin:0;font-size:11px;color:#94a3b8;">
                                        © {DateTime.UtcNow.Year} RealEase Inc. · Santo Domingo, República Dominicana
                                    </p>
                                </td>
                            </tr>
                        </table>
                    </td>
                </tr>
            </table>
        </body>
        </html>
        """;
    }

    public static string InstantRentConfirmation(
        long contractId,
        string propertyTitle,
        DateTime startDate,
        DateTime endDate,
        decimal totalAmount,
        string? paymentMethod)
    {
        var nights = Math.Max(1, (endDate.Date - startDate.Date).Days);
        return RenderLayout(
            badgeText: "Reserva registrada",
            badgeBgHex: "#fef3c7",
            badgeColorHex: "#92400e",
            heading: $"¡Tu reserva #{contractId} está en proceso!",
            introParagraph: "Hemos registrado tu solicitud de alquiler y reservado temporalmente tus fechas. Un asesor inmobiliario verificará tu pago a la brevedad para confirmar tu estadía.",
            details:
            [
                ("Propiedad", propertyTitle),
                ("Check-in / Entrada", startDate.ToString("dd/MM/yyyy")),
                ("Check-out / Salida", endDate.ToString("dd/MM/yyyy")),
                ("Duración", $"{nights} {(nights == 1 ? "noche" : "noches")}"),
                ("Método de pago", string.IsNullOrWhiteSpace(paymentMethod) ? "Por definir" : paymentMethod),
                ("Total acordado", totalAmount.ToString("C2")),
                ("Estado", "Pendiente de verificación")
            ],
            noteText: "Puedes revisar el estado de tu reserva, descargar tu resumen o cancelarla mientras esté pendiente desde tu panel 'Mis Contratos' en RealEase.");
    }

    public static string PaymentVerification(
        long paymentId,
        long? contractId,
        decimal amount,
        string paymentMethod,
        bool approved)
    {
        return RenderLayout(
            badgeText: approved ? "Pago confirmado" : "Pago rechazado",
            badgeBgHex: approved ? "#dcfce7" : "#fee2e2",
            badgeColorHex: approved ? "#166534" : "#991b1b",
            heading: approved
                ? $"¡Hemos confirmado tu pago #{paymentId}!"
                : $"No pudimos validar tu pago #{paymentId}",
            introParagraph: approved
                ? "Tu pago fue verificado exitosamente por nuestro equipo. Ya se refleja en el balance de tu contrato en RealEase."
                : "Lamentablemente el pago reportado fue rechazado durante la verificación. Por favor revisa el comprobante o intenta registrar un nuevo pago desde tu panel.",
            details:
            [
                ("Referencia de pago", $"#{paymentId}"),
                ("Contrato asociado", contractId.HasValue ? $"#{contractId.Value}" : "—"),
                ("Monto", amount.ToString("C2")),
                ("Método", string.IsNullOrWhiteSpace(paymentMethod) ? "Transferencia bancaria" : paymentMethod),
                ("Estado final", approved ? "Confirmado" : "Rechazado")
            ],
            noteText: approved
                ? "Gracias por confiar en RealEase. Tu agente puede ahora proceder con la activación o entrega correspondiente."
                : "Si crees que se trata de un error, comunícate con tu agente asignado para revisar el comprobante juntos.");
    }
}

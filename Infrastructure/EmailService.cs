using Azure;
using Azure.Communication.Email;
using Domain.Interfaces;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;
using System.Net;

namespace Infrastructure.Services
{
    public class EmailService : IEmailService
    {
        private readonly EmailClient? _emailClient;
        private readonly string? _senderAddress;
        private readonly IConfiguration _config;
        private readonly ILogger<EmailService> _logger;

        // Las fechas se guardan en UTC; en los emails se muestran en hora de Argentina.
        // Si el sistema no tiene la base de zonas horarias, UTC-3 fijo (Argentina no usa horario de verano).
        private static readonly TimeZoneInfo ArgentinaTimeZone = FindArgentinaTimeZone();

        private static TimeZoneInfo FindArgentinaTimeZone()
        {
            try
            {
                return TimeZoneInfo.FindSystemTimeZoneById("America/Argentina/Buenos_Aires");
            }
            catch (Exception ex) when (ex is TimeZoneNotFoundException or InvalidTimeZoneException)
            {
                return TimeZoneInfo.CreateCustomTimeZone("Argentina", TimeSpan.FromHours(-3), "Argentina", "Argentina");
            }
        }

        private static DateTime ToArgentinaTime(DateTime utcDate) =>
            TimeZoneInfo.ConvertTimeFromUtc(DateTime.SpecifyKind(utcDate, DateTimeKind.Utc), ArgentinaTimeZone);

        public EmailService(IConfiguration config, ILogger<EmailService> logger)
        {
            _config = config;
            _logger = logger;
            _senderAddress = config["Email:SenderAddress"];

            var connectionString = config["Email:ConnectionString"];
            if (!string.IsNullOrWhiteSpace(connectionString))
                _emailClient = new EmailClient(connectionString);
        }

        public bool IsConfigured => _emailClient != null && !string.IsNullOrWhiteSpace(_senderAddress);

        private async Task<bool> SendEmailAsync(string toEmail, string subject, string htmlContent)
        {
            if (!IsConfigured)
            {
                _logger.LogWarning("Email is not configured (Email:ConnectionString / Email:SenderAddress). Skipping email to {ToEmail}.", toEmail);
                return false;
            }

            try
            {
                var message = new EmailMessage(_senderAddress, toEmail, new EmailContent(subject) { Html = htmlContent });

                // WaitUntil.Started: vuelve cuando Azure acepta el envío, sin esperar la entrega.
                await _emailClient!.SendAsync(WaitUntil.Started, message);
                return true;
            }
            // 429: se superó el límite de envíos de Azure. Se deja pasar para que EmailQueueWorker reintente más tarde.
            catch (Exception ex) when (ex is not RequestFailedException { Status: (int)HttpStatusCode.TooManyRequests })
            {
                _logger.LogError(ex, "Error sending email to {ToEmail}.", toEmail);
                return false;
            }
        }

        private string ApplyEmailLayout(string bodyContent)
        {
            return $@"
                <!DOCTYPE html>
                <html>
                <head>
                    <meta charset='utf-8'>
                    <meta name='viewport' content='width=device-width, initial-scale=1.0'>
                    <link href=""https://fonts.googleapis.com/css2?family=Roboto:wght@700&display=swap"" rel=""stylesheet"">
                    <style>
                        @media only screen and (max-width: 600px) {{
                            .email-header {{ width: 90% !important; }}
                            .email-body {{ padding: 24px 16px !important; }}
                            .info-card {{ margin: 16px 0 !important; }}
                        }}
                    </style>
                </head>
                <body style='margin: 0; padding: 0; font-family: system-ui, -apple-system, ""Segoe UI""; color: #333; line-height: 1.6; background-color: #f5f5f5;'>

                    <div class='email-header' style='background-color: #EBEBEB; padding: 20px; width: 50%; margin: auto; text-align: center; border-bottom: 1px solid #eeeeee;'>
                        <img src='https://raw.githubusercontent.com/ezewheel/hemalink-assets/refs/heads/main/logo.png' alt='HemaLink' style='vertical-align: middle; margin-right: 10px; height: 50px;'>
                    </div>

                    <div class='email-body' style='padding: 40px 20px; max-width: 600px; margin: 0 auto; background-color: #ffffff;'>
                        {bodyContent}
                    </div>

                </body>
                </html>";
        }

        public async Task<bool> SendReservationEmailAsync(string toEmail, string donorName, string hospitalName, string hospitalAddress, DateTime date, int bloodRequestId, string cancellationToken)
        {
            var cancelUrl = $"{_config["Frontend:BaseUrl"]}/donation-cancelation/{bloodRequestId}/{cancellationToken}";
            var localDate = ToArgentinaTime(date);

            var body = $@"
                <p style='font-size: 16px;'>Hola, <strong>{WebUtility.HtmlEncode(donorName)}</strong>,</p>
                
                <p style='font-size: 16px;'>Tu reserva ha sido confirmada.</p>

                <div class='info-card' style='background-color: #ffffff; border-left: 4px solid #d32f2f; border-right: 1px solid #e0e0e0; border-top: 1px solid #e0e0e0; border-bottom: 1px solid #e0e0e0; padding: 20px; margin: 25px 0; border-radius: 4px;'>
                    <p style='margin: 0 0 10px 0; font-size: 15px;'>
                        <strong style='color: #555;'>Solicitante:</strong> {WebUtility.HtmlEncode(hospitalName)}
                    </p>
                    <p style='margin: 0 0 10px 0; font-size: 15px;'>
                        <strong style='color: #555;'>Lugar:</strong> {WebUtility.HtmlEncode(hospitalAddress)}
                    </p>
                    <p style='margin: 0; font-size: 15px;'>
                        <strong style='color: #555;'>Fecha:</strong> {localDate:dd/MM/yyyy} &nbsp;&nbsp; 
                        <strong style='color: #555;'>Hora:</strong> {localDate:HH:mm}
                    </p>
                </div>

                <p style='font-size: 16px; margin-top: 30px;'>
                    Gracias por ayudar a salvar vidas,<br>
                    Equipo de HemaLink
                </p>
                <a style='color:#555;' href='{cancelUrl}' clicktracking='off'>Cancelar reserva</a>";

            return await SendEmailAsync(toEmail, "Confirmación de tu reserva de donación", ApplyEmailLayout(body));
        }

        public async Task<bool> SendCancellationEmailAsync(string toEmail, string donorName, string hospitalName, string hospitalAddress, DateTime date)
        {
            var localDate = ToArgentinaTime(date);
            var body = $@"
                <p style='font-size: 16px;'>Hola, <strong>{WebUtility.HtmlEncode(donorName)}</strong>,</p>
                
                <p style='font-size: 16px;'>Te informamos que {WebUtility.HtmlEncode(hospitalName)} decidió dar de baja la siguiente campaña de donación:</p>

                <div class='info-card' style='background-color: #ffffff; border-left: 4px solid #d32f2f; border-right: 1px solid #e0e0e0; border-top: 1px solid #e0e0e0; border-bottom: 1px solid #e0e0e0; padding: 20px; margin: 25px 0; border-radius: 4px;'>
                    <p style='margin: 0 0 10px 0; font-size: 15px;'>
                        <strong style='color: #555;'>Lugar:</strong> {WebUtility.HtmlEncode(hospitalAddress)}
                    </p>
                    <p style='margin: 0; font-size: 15px;'>
                        <strong style='color: #555;'>Fecha:</strong> {localDate:dd/MM/yyyy} &nbsp;&nbsp; 
                        <strong style='color: #555;'>Hora:</strong> {localDate:HH:mm}
                    </p>
                </div>

                <p style='font-size: 16px;'>Ya no será necesario que te presentes en el lugar en la fecha establecida.</p>

                <p style='font-size: 16px; margin-top: 30px;'>
                    Pedimos disculpas por cualquier molestia ocasionada,<br>
                    Equipo de HemaLink
                </p>";

            return await SendEmailAsync(toEmail, "Notificación sobre cancelación de donación", ApplyEmailLayout(body));
        }

        public async Task<bool> SendAcceptingNotificationEmailAsync(string toEmail, string requesterName)
        {
            var body = $@"
                <p style='font-size: 16px;'><strong>{WebUtility.HtmlEncode(requesterName)}</strong>,</p>

                <p style='font-size: 16px;'>Nos complace informarte que tu cuenta de HemaLink ha sido aceptada. Puedes iniciar sesión y comenzar a crear colectas de sangre.</p>
                <p style='font-size: 16px;'>
                    Gracias por confiar en nosotros,<br>
                    Equipo de HemaLink
                </p>";
            return await SendEmailAsync(toEmail, "Notificación de aceptación de solicitud", ApplyEmailLayout(body));

        }
        public async Task<bool> SendRejectingNotificationEmailAsync(string toEmail, string requesterName)
        {
            var body = $@"
                <p style='font-size: 16px;'><strong>{WebUtility.HtmlEncode(requesterName)}</strong>,</p>

                <p style='font-size: 16px;'>Lamentamos informarte que tu cuenta de HemaLink ha sido rechazada.</p>
                <p style='font-size: 16px;'>Si crees que se trata de un error, no dudes en contactarnos.</p>
                <p style='font-size: 16px;'>
                    Gracias por confiar en nosotros,<br>
                    Equipo de HemaLink
                </p>";
            return await SendEmailAsync(toEmail, "Notificación de rechazo de solicitud", ApplyEmailLayout(body));
        }
    }
}
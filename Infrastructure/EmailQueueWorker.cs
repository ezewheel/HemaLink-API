using Azure;
using Domain.Interfaces;
using Infrastructure.Services;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using System.Net;
using System.Threading.RateLimiting;

namespace Infrastructure.BackgroundServices
{
    // Manda, de a uno, los emails encolados en EmailQueue, sin pasar el límite de envíos de Azure.
    public class EmailQueueWorker : BackgroundService
    {
        // Esperas entre reintentos cuando Azure rechaza un envío por exceso (429).
        private static readonly TimeSpan[] ThrottleDelays =
        [
            TimeSpan.FromMinutes(1),
            TimeSpan.FromMinutes(5),
            TimeSpan.FromMinutes(15),
            TimeSpan.FromMinutes(30),
            TimeSpan.FromMinutes(60)
        ];

        private readonly EmailQueue _queue;
        private readonly IServiceProvider _serviceProvider;
        private readonly ILogger<EmailQueueWorker> _logger;
        private readonly RateLimiter _minuteLimiter;
        private readonly RateLimiter _hourLimiter;

        public EmailQueueWorker(EmailQueue queue, IServiceProvider serviceProvider, IConfiguration config, ILogger<EmailQueueWorker> logger)
        {
            _queue = queue;
            _serviceProvider = serviceProvider;
            _logger = logger;
            _minuteLimiter = CreateLimiter(config.GetValue("Email:MaxPerMinute", 5), TimeSpan.FromMinutes(1));
            _hourLimiter = CreateLimiter(config.GetValue("Email:MaxPerHour", 10), TimeSpan.FromHours(1));
        }

        private static SlidingWindowRateLimiter CreateLimiter(int maxEmails, TimeSpan window) =>
            new(new SlidingWindowRateLimiterOptions
            {
                PermitLimit = Math.Max(1, maxEmails),
                Window = window,
                SegmentsPerWindow = 12,
                QueueLimit = 1
            });

        protected override async Task ExecuteAsync(CancellationToken stoppingToken)
        {
            await foreach (var sendEmail in _queue.ReadAllAsync(stoppingToken))
            {
                try
                {
                    await SendAsync(sendEmail, stoppingToken);
                }
                catch (Exception ex) when (!stoppingToken.IsCancellationRequested)
                {
                    _logger.LogError(ex, "Error sending queued email.");
                }
            }
        }

        private async Task SendAsync(Func<IEmailService, Task> sendEmail, CancellationToken stoppingToken)
        {
            using var scope = _serviceProvider.CreateScope();
            var emailService = scope.ServiceProvider.GetRequiredService<IEmailService>();

            for (int attempt = 0; ; attempt++)
            {
                if (emailService.IsConfigured)
                {
                    using var hourLease = await _hourLimiter.AcquireAsync(1, stoppingToken);
                    using var minuteLease = await _minuteLimiter.AcquireAsync(1, stoppingToken);
                }

                try
                {
                    await sendEmail(emailService);
                    return;
                }
                catch (RequestFailedException ex) when (ex.Status == (int)HttpStatusCode.TooManyRequests && attempt < ThrottleDelays.Length)
                {
                    TimeSpan delay = ThrottleDelays[attempt];
                    _logger.LogWarning("Azure rejected an email because of its sending limits. Retrying in {Delay}.", delay);
                    await Task.Delay(delay, stoppingToken);
                }
            }
        }
    }
}

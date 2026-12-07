using Domain.Interfaces;
using Infrastructure.Services;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace Infrastructure.BackgroundServices
{
    // Manda, de a uno, los emails encolados en EmailQueue.
    public class EmailQueueWorker : BackgroundService
    {
        private readonly EmailQueue _queue;
        private readonly IServiceProvider _serviceProvider;
        private readonly ILogger<EmailQueueWorker> _logger;

        public EmailQueueWorker(EmailQueue queue, IServiceProvider serviceProvider, ILogger<EmailQueueWorker> logger)
        {
            _queue = queue;
            _serviceProvider = serviceProvider;
            _logger = logger;
        }

        protected override async Task ExecuteAsync(CancellationToken stoppingToken)
        {
            await foreach (var sendEmail in _queue.ReadAllAsync(stoppingToken))
            {
                try
                {
                    using var scope = _serviceProvider.CreateScope();
                    var emailService = scope.ServiceProvider.GetRequiredService<IEmailService>();
                    await sendEmail(emailService);
                }
                catch (Exception ex)
                {
                    _logger.LogError(ex, "Error sending queued email.");
                }
            }
        }
    }
}

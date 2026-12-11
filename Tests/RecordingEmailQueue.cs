using System.Collections.Concurrent;
using Domain.Interfaces;

namespace Tests
{
    // Reemplaza la cola de emails: anota a quién se le iba a mandar cada aviso de cancelación.
    public class RecordingEmailQueue : IEmailQueue, IEmailService
    {
        public ConcurrentQueue<string> CancellationEmails { get; } = new();

        public bool IsConfigured => true;

        public void Enqueue(Func<IEmailService, Task> sendEmail) => sendEmail(this).GetAwaiter().GetResult();

        public Task<bool> SendCancellationEmailAsync(string toEmail, string donorName, string hospitalName, string hospitalAddress, DateTime date)
        {
            CancellationEmails.Enqueue(toEmail);
            return Task.FromResult(true);
        }

        public Task<bool> SendReservationEmailAsync(string toEmail, string donorName, string hospitalName, string hospitalAddress, DateTime date, int bloodRequestId, string cancellationToken) => Task.FromResult(true);

        public Task<bool> SendAcceptingNotificationEmailAsync(string toEmail, string requesterName) => Task.FromResult(true);

        public Task<bool> SendRejectingNotificationEmailAsync(string toEmail, string requesterName) => Task.FromResult(true);
    }
}

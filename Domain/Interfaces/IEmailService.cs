namespace Domain.Interfaces
{
    public interface IEmailService
    {
        bool IsConfigured { get; }
        Task<bool> SendReservationEmailAsync(string toEmail, string donorName, string hospitalName, string hospitalAddress, DateTime date, int bloodRequestId, string cancellationToken);
        Task<bool> SendCancellationEmailAsync(string toEmail, string donorName, string hospitalName, string hospitalAddress, DateTime date);
        Task<bool> SendAcceptingNotificationEmailAsync(string toEmail, string requesterName);
        Task<bool> SendRejectingNotificationEmailAsync(string toEmail, string requesterName);
    }
}

using Domain.Interfaces;
using Domain.Models;

namespace Application
{
    internal static class EmailQueueExtensions
    {
        // Avisa a los anotados que la campaña se canceló. Necesita los turnos, los donantes y la entidad cargados.
        public static void EnqueueCancellationEmails(this IEmailQueue emailQueue, BloodRequest bloodRequest)
        {
            string requesterName = bloodRequest.Requester.Name;
            string address = bloodRequest.Address;
            DateTime requestDate = bloodRequest.RequestDate;

            foreach (Appointment appointment in bloodRequest.Appointments.Where(a => !a.IsCancelled))
            {
                string donorEmail = appointment.Donor.Email;
                string donorName = appointment.Donor.Name;

                emailQueue.Enqueue(emailService => emailService.SendCancellationEmailAsync(
                    donorEmail, donorName, requesterName, address, requestDate));
            }
        }
    }
}

using Domain.Models.Enums;
using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;

namespace Domain.Models
{
    public class BloodRequest
    {
        [Key]
        [DatabaseGenerated(DatabaseGeneratedOption.Identity)]
        public int Id { get; set; }
        public int RequesterId { get; set; }
        public Requester Requester { get; set; } = null!;
        public List<BloodType>? BloodTypesNeeded { get; set; }
        public DateTime RequestDate { get; set; }
        public required string Address { get; set; }
        public int TargetUnits {  get; set; }
        public int RemainingUnits { get; set; }
        public RequestStatus RequestStatus { get; set; } = RequestStatus.Open;
        public List<Appointment> Appointments { get; set; } = new();

        public bool IsPast(DateTime utcNow) => RequestDate < utcNow;

        // RequestStatus puede estar atrasado: lo actualiza un proceso que corre cada varios minutos,
        // y que no corre mientras la API está dormida. La fecha es la que manda.
        public RequestStatus GetCurrentStatus(DateTime utcNow) =>
            RequestStatus == RequestStatus.Open && IsPast(utcNow) ? RequestStatus.Expired : RequestStatus;
    }
}

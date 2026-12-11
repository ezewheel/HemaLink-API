namespace Application.Models.Responses
{
    public class AppointBloodRequestResponseDto
    {
        public required string BloodRequesterName { get; set; }
        public required string BloodRequestAdress { get; set; }
        public required DateTime RequestDate { get; set; }
        public bool? IsCancelled { get; set; }
    }
}

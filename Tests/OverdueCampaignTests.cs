using System.Net;
using Domain.Models;
using Domain.Models.Enums;

namespace Tests
{
    // Campañas que ya pasaron pero que en la base todavía figuran como abiertas o completas.
    [Collection("Api")]
    public class OverdueCampaignTests(ApiFixture api)
    {
        private async Task<(int CampaignId, string Token)> NewOverdueCampaignAsync(int units, int booked = 0)
        {
            var (requesterId, token) = await api.CreateAccountAsync(Role.Requester);
            int campaignId = await api.CreateCampaignAsync(requesterId, units);
            for (int i = 0; i < booked; i++) await api.BookAsync(campaignId);
            await api.MakeOverdueAsync(campaignId);
            return (campaignId, token);
        }

        private async Task<int[]> ListedIdsAsync(string path, string? token = null)
        {
            ApiResponse response = await api.SendAsync(HttpMethod.Get, path, token);
            Assert.Equal(HttpStatusCode.OK, response.Status);
            return response.Body!["data"]!.AsArray().Select(c => c!["requestId"]!.GetValue<int>()).ToArray();
        }

        [Theory]
        [InlineData("api/Donor/blood-requests")]
        [InlineData("api/Donor/blood-requests?bloodTypes=O_Neg")]
        public async Task It_is_not_listed(string path)
        {
            var (overdueId, _) = await NewOverdueCampaignAsync(units: 2);
            var (requesterId, _) = await api.CreateAccountAsync(Role.Requester);
            int upcomingId = await api.CreateCampaignAsync(requesterId, units: 2);

            int[] ids = await ListedIdsAsync(path);

            Assert.DoesNotContain(overdueId, ids);
            Assert.Contains(upcomingId, ids);
        }

        [Fact]
        public async Task Its_owner_sees_it_as_expired()
        {
            var (campaignId, token) = await NewOverdueCampaignAsync(units: 2);

            Assert.Contains(campaignId, await ListedIdsAsync("api/Requester/blood-requests/own?statuses=Expired", token));
            Assert.DoesNotContain(campaignId, await ListedIdsAsync("api/Requester/blood-requests/own?statuses=Open", token));
        }

        [Fact]
        public async Task It_cannot_be_booked_edited_or_cancelled()
        {
            var (campaignId, token) = await NewOverdueCampaignAsync(units: 2);

            Assert.Equal(HttpStatusCode.BadRequest, (await api.BookAsync(campaignId)).Status);
            Assert.Equal(HttpStatusCode.BadRequest, (await api.EditCampaignAsync(campaignId, 5, token)).Status);
            Assert.Equal(HttpStatusCode.BadRequest, (await api.CancelCampaignAsync(campaignId, token)).Status);

            BloodRequest campaign = await api.GetCampaignAsync(campaignId);
            Assert.Empty(campaign.Appointments);
            Assert.Equal(2, campaign.TargetUnits);
            Assert.Equal(RequestStatus.Open, campaign.RequestStatus);
        }

        [Fact]
        public async Task Cancelling_an_appointment_does_not_reopen_it()
        {
            var (campaignId, _) = await NewOverdueCampaignAsync(units: 1, booked: 1);
            Appointment appointment = (await api.GetCampaignAsync(campaignId)).Appointments.Single();

            Assert.Equal(HttpStatusCode.BadRequest, (await api.CancelAppointmentAsync(appointment)).Status);
            Assert.Equal(RequestStatus.Completed, (await api.GetCampaignAsync(campaignId)).RequestStatus);
        }
    }
}

using System.Net;
using Domain.Models;
using Domain.Models.Enums;

namespace Tests
{
    // Pedidos simultáneos sobre una misma campaña: los cupos siempre tienen que coincidir con los anotados.
    [Collection("Api")]
    public class BookingTests(ApiFixture api)
    {
        private async Task<(int CampaignId, string Token)> NewCampaignAsync(int units)
        {
            var (requesterId, token) = await api.CreateAccountAsync(Role.Requester);
            return (await api.CreateCampaignAsync(requesterId, units), token);
        }

        private async Task<BloodRequest> AssertUnitsMatchAsync(int campaignId)
        {
            BloodRequest campaign = await api.GetCampaignAsync(campaignId);
            Assert.Equal(campaign.TargetUnits - campaign.Appointments.Count(a => !a.IsCancelled), campaign.RemainingUnits);
            return campaign;
        }

        [Fact]
        public async Task Simultaneous_bookings_never_exceed_the_units()
        {
            var (campaignId, _) = await NewCampaignAsync(units: 3);

            var responses = await Task.WhenAll(Enumerable.Range(0, 10).Select(_ => api.BookAsync(campaignId)));

            Assert.Equal(3, responses.Count(r => r.Status == HttpStatusCode.OK));
            BloodRequest campaign = await AssertUnitsMatchAsync(campaignId);
            Assert.Equal(0, campaign.RemainingUnits);
            Assert.Equal(RequestStatus.Completed, campaign.RequestStatus);
        }

        [Fact]
        public async Task The_same_donor_books_only_once()
        {
            var (campaignId, _) = await NewCampaignAsync(units: 5);
            string email = ApiFixture.NewEmail();

            var responses = await Task.WhenAll(Enumerable.Range(0, 5).Select(_ => api.BookAsync(campaignId, email)));

            Assert.Single(responses, r => r.Status == HttpStatusCode.OK);
            Assert.Equal(4, (await AssertUnitsMatchAsync(campaignId)).RemainingUnits);
        }

        [Fact]
        public async Task Simultaneous_cancellations_release_every_unit()
        {
            var (campaignId, _) = await NewCampaignAsync(units: 6);
            for (int i = 0; i < 6; i++) await api.BookAsync(campaignId);
            List<Appointment> appointments = (await api.GetCampaignAsync(campaignId)).Appointments;

            var responses = await Task.WhenAll(appointments.Select(api.CancelAppointmentAsync));

            Assert.All(responses, r => Assert.Equal(HttpStatusCode.OK, r.Status));
            BloodRequest campaign = await AssertUnitsMatchAsync(campaignId);
            Assert.Equal(6, campaign.RemainingUnits);
            Assert.Equal(RequestStatus.Open, campaign.RequestStatus);
        }

        [Fact]
        public async Task Editing_while_donors_book_keeps_the_units_right()
        {
            var (campaignId, token) = await NewCampaignAsync(units: 6);

            var bookings = Enumerable.Range(0, 4).Select(_ => api.BookAsync(campaignId));
            var edits = Enumerable.Range(0, 3).Select(_ => api.EditCampaignAsync(campaignId, 8, token));
            var responses = await Task.WhenAll(bookings.Concat(edits));

            Assert.All(responses, r => Assert.Equal(HttpStatusCode.OK, r.Status));
            Assert.Equal(4, (await AssertUnitsMatchAsync(campaignId)).RemainingUnits);
        }

        // Se repite porque el error aparece según el orden en que llegan los pedidos.
        [Theory]
        [InlineData(1)]
        [InlineData(2)]
        [InlineData(3)]
        [InlineData(4)]
        [InlineData(5)]
        public async Task A_cancelled_campaign_stays_cancelled_and_every_donor_is_notified(int round)
        {
            var (campaignId, token) = await NewCampaignAsync(units: 6);
            string[] emails = Enumerable.Range(0, 4).Select(_ => ApiFixture.NewEmail()).ToArray();

            var others = emails.Select(email => api.BookAsync(campaignId, email))
                .Concat(Enumerable.Range(0, 3).Select(_ => api.EditCampaignAsync(campaignId, 8, token)));
            var cancel = Task.Delay(round * 2).ContinueWith(_ => api.CancelCampaignAsync(campaignId, token)).Unwrap();
            var responses = await Task.WhenAll(others.Append(cancel));

            Assert.Equal(HttpStatusCode.OK, (await cancel).Status);
            Assert.Equal(RequestStatus.Cancelled, (await AssertUnitsMatchAsync(campaignId)).RequestStatus);
            Assert.Equal(HttpStatusCode.BadRequest, (await api.BookAsync(campaignId)).Status);

            string[] booked = emails.Where((_, i) => responses[i].Status == HttpStatusCode.OK).ToArray();
            Assert.Equal(booked.Order(), api.Emails.CancellationEmails.Intersect(emails).Order());
        }

        [Fact]
        public async Task Booking_does_not_reveal_the_donor_data()
        {
            var (campaignId, _) = await NewCampaignAsync(units: 6);
            string email = ApiFixture.NewEmail();
            await api.WithDbAsync(async db =>
            {
                db.Donors.Add(new Donor { Name = "Nombre Secreto", Email = email, Phone = "555123" });
                await db.SaveChangesAsync();
            });

            ApiResponse response = await api.BookAsync(campaignId, email);

            Assert.Equal(HttpStatusCode.OK, response.Status);
            Assert.DoesNotContain("Secreto", response.Text);
            Assert.DoesNotContain("555123", response.Text);
        }
    }
}

using System.Net;
using Domain.Models.Enums;

namespace Tests
{
    [Collection("Api")]
    public class PermissionTests(ApiFixture api)
    {
        // Los ids no existen: solo importa si el permiso deja pasar (cualquier código salvo 401 y 403) o no.
        [Theory]
        [InlineData("GET", "api/Donor/blood-requests", true, true, true, true)]
        [InlineData("GET", "api/Requester/blood-requests/own", false, true, false, false)]
        [InlineData("POST", "api/Requester/blood-requests", false, true, false, false)]
        [InlineData("PUT", "api/Requester/blood-requests/999999", false, true, false, false)]
        [InlineData("PUT", "api/Requester/blood-requests/cancel/999999", false, true, false, false)]
        [InlineData("GET", "api/Requester/donors?bloodRequestId=999999", false, true, false, false)]
        [InlineData("GET", "api/Requester/all-donors", false, true, false, false)]
        [InlineData("PUT", "api/Moderator/accept?id=999999", false, false, true, true)]
        [InlineData("PUT", "api/Moderator/reject?id=999999", false, false, true, true)]
        [InlineData("GET", "api/Moderator/pending-requesters", false, false, true, true)]
        [InlineData("GET", "api/Moderator/requesters", false, false, true, true)]
        [InlineData("POST", "api/Moderator/blood-requests?requesterId=999999", false, false, true, true)]
        [InlineData("PUT", "api/Moderator/blood-requests/999999", false, false, true, true)]
        [InlineData("DELETE", "api/Moderator/blood-requests/999999", false, false, true, true)]
        [InlineData("GET", "api/Moderator/donors?bloodRequestId=999999", false, false, true, true)]
        [InlineData("GET", "api/Moderator/all-donors", false, false, true, true)]
        [InlineData("POST", "api/admin/moderator", false, false, false, true)]
        [InlineData("PUT", "api/admin/moderator/promote", false, false, false, true)]
        [InlineData("GET", "api/admin/users", false, false, false, true)]
        [InlineData("GET", "api/admin/user/999999", false, false, false, true)]
        [InlineData("GET", "api/admin/user/email?email=nadie@example.com", false, false, false, true)]
        [InlineData("DELETE", "api/admin/users/999999", false, false, false, true)]
        public async Task Each_role_reaches_only_its_endpoints(string method, string path, bool anonymous, bool requester, bool moderator, bool admin)
        {
            object? body = method is "POST" or "PUT" ? new { } : null;

            async Task<HttpStatusCode> StatusAsync(string? token) =>
                (await api.SendAsync(new HttpMethod(method), path, token, body)).Status;

            HttpStatusCode anonymousStatus = await StatusAsync(null);
            if (anonymous) Assert.Equal(HttpStatusCode.OK, anonymousStatus);
            else Assert.Equal(HttpStatusCode.Unauthorized, anonymousStatus);

            foreach (var (role, allowed) in new[] { (Role.Requester, requester), (Role.Moderator, moderator), (Role.Admin, admin) })
            {
                HttpStatusCode status = await StatusAsync((await api.CreateAccountAsync(role)).Token);

                if (allowed)
                    Assert.True(status is HttpStatusCode.OK or HttpStatusCode.BadRequest or HttpStatusCode.NotFound, $"{role}: {status}");
                else
                    Assert.True(status == HttpStatusCode.Forbidden, $"{role}: {status}");
            }
        }

        [Fact]
        public async Task A_requester_cannot_touch_the_campaigns_of_another()
        {
            var (ownerId, _) = await api.CreateAccountAsync(Role.Requester);
            var (_, otherToken) = await api.CreateAccountAsync(Role.Requester);
            int campaignId = await api.CreateCampaignAsync(ownerId, units: 3);
            string donorEmail = ApiFixture.NewEmail();
            await api.BookAsync(campaignId, donorEmail);

            Assert.Equal(HttpStatusCode.BadRequest, (await api.EditCampaignAsync(campaignId, 9, otherToken)).Status);
            Assert.Equal(HttpStatusCode.BadRequest, (await api.CancelCampaignAsync(campaignId, otherToken)).Status);

            ApiResponse donors = await api.SendAsync(HttpMethod.Get, $"api/Requester/donors?bloodRequestId={campaignId}", otherToken);
            Assert.Equal(HttpStatusCode.BadRequest, donors.Status);
            Assert.DoesNotContain(donorEmail, donors.Text);
            Assert.DoesNotContain(donorEmail, (await api.SendAsync(HttpMethod.Get, "api/Requester/all-donors", otherToken)).Text);

            var campaign = await api.GetCampaignAsync(campaignId);
            Assert.Equal(3, campaign.TargetUnits);
            Assert.Equal(RequestStatus.Open, campaign.RequestStatus);
        }

        [Fact]
        public async Task A_tampered_token_is_rejected()
        {
            var (_, token) = await api.CreateAccountAsync(Role.Admin);
            string[] parts = token.Split('.');
            string[] other = (await api.CreateAccountAsync(Role.Admin)).Token.Split('.');

            ApiResponse response = await api.SendAsync(HttpMethod.Get, "api/admin/users", $"{parts[0]}.{parts[1]}.{other[2]}");

            Assert.Equal(HttpStatusCode.Unauthorized, response.Status);
        }

        [Theory]
        [InlineData(Role.Requester, "api/Requester/blood-requests/own")]
        [InlineData(Role.Moderator, "api/Moderator/requesters")]
        [InlineData(Role.Admin, "api/admin/users")]
        public async Task A_deleted_account_loses_access_at_once(Role role, string path)
        {
            var (_, adminToken) = await api.CreateAccountAsync(Role.Admin);
            var (id, token) = await api.CreateAccountAsync(role);
            Assert.Equal(HttpStatusCode.OK, (await api.SendAsync(HttpMethod.Get, path, token)).Status);

            Assert.Equal(HttpStatusCode.OK, (await api.SendAsync(HttpMethod.Delete, $"api/admin/users/{id}", adminToken)).Status);

            Assert.Equal(HttpStatusCode.Unauthorized, (await api.SendAsync(HttpMethod.Get, path, token)).Status);
        }

        [Fact]
        public async Task Deleting_a_requester_cancels_its_campaigns_and_notifies_the_donors()
        {
            var (_, adminToken) = await api.CreateAccountAsync(Role.Admin);
            var (id, _) = await api.CreateAccountAsync(Role.Requester);
            int openId = await api.CreateCampaignAsync(id, units: 3);
            int completedId = await api.CreateCampaignAsync(id, units: 1);
            int pastId = await api.CreateCampaignAsync(id, units: 1);
            string[] emails = [ApiFixture.NewEmail(), ApiFixture.NewEmail(), ApiFixture.NewEmail()];
            await api.BookAsync(openId, emails[0]);
            await api.BookAsync(completedId, emails[1]);
            await api.BookAsync(pastId, emails[2]);
            await api.MakeOverdueAsync(pastId);

            await api.SendAsync(HttpMethod.Delete, $"api/admin/users/{id}", adminToken);

            Assert.Equal(RequestStatus.Cancelled, (await api.GetCampaignAsync(openId)).RequestStatus);
            Assert.Equal(RequestStatus.Cancelled, (await api.GetCampaignAsync(completedId)).RequestStatus);
            Assert.Equal(RequestStatus.Completed, (await api.GetCampaignAsync(pastId)).RequestStatus);
            Assert.Equal(emails[..2].Order(), api.Emails.CancellationEmails.Intersect(emails).Order());
        }
    }
}

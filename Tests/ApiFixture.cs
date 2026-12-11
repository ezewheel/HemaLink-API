using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json.Nodes;
using Domain.Interfaces;
using Domain.Models;
using Domain.Models.Enums;
using Infrastructure;
using Infrastructure.BackgroundServices;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Hosting;
using Npgsql;

namespace Tests
{
    // Una sola API y una sola base para todas las pruebas, que corren de a una.
    [CollectionDefinition("Api")]
    public class ApiCollection : ICollectionFixture<ApiFixture> { }

    // Levanta la API en memoria contra un PostgreSQL real: los bloqueos de filas no se pueden probar con una base simulada.
    public class ApiFixture : WebApplicationFactory<Program>, IAsyncLifetime
    {
        // Se BORRA y se vuelve a crear en cada corrida. El nombre es fijo para no borrar nunca otra base.
        private const string DatabaseName = "HemaLinkTests";
        private const string Password = "Clave1234!";
        private static readonly string PasswordHash = BCrypt.Net.BCrypt.HashPassword(Password, workFactor: 4);
        private static int _sequence;

        public RecordingEmailQueue Emails { get; } = new();

        protected override void ConfigureWebHost(IWebHostBuilder builder)
        {
            // El mismo servidor que usa la API en local; en CI se puede cambiar con la variable de entorno.
            var configuration = new ConfigurationBuilder()
                .AddJsonFile("appsettings.json")
                .AddEnvironmentVariables()
                .Build();

            var connection = new NpgsqlConnectionStringBuilder(configuration["ConnectionStrings:DbConnectionString"])
            {
                Database = DatabaseName
            };

            builder.UseEnvironment("Testing");
            builder.UseSetting("ConnectionStrings:DbConnectionString", connection.ConnectionString);
            builder.UseSetting("Authentication:SecretForKey", "tests-only-key-0123456789-0123456789-0123456789");
            builder.UseSetting("DemoData:Enabled", "false");

            builder.ConfigureServices(services =>
            {
                // Ningún email sale de verdad.
                services.RemoveAll<IEmailQueue>();
                services.AddSingleton<IEmailQueue>(Emails);

                // Sin el proceso que marca las campañas vencidas: se prueba que la API no dependa de él.
                services.Remove(services.Single(s => s.ImplementationType == typeof(BloodRequestExpirationWorker)));
            });
        }

        public async Task InitializeAsync()
        {
            await WithDbAsync(async db =>
            {
                await db.Database.EnsureDeletedAsync();
                await db.Database.MigrateAsync();
            });
        }

        Task IAsyncLifetime.DisposeAsync() => base.DisposeAsync().AsTask();

        public async Task WithDbAsync(Func<DonationsDbContext, Task> action)
        {
            using var scope = Services.CreateScope();
            await action(scope.ServiceProvider.GetRequiredService<DonationsDbContext>());
        }

        public async Task<T> WithDbAsync<T>(Func<DonationsDbContext, Task<T>> action)
        {
            using var scope = Services.CreateScope();
            return await action(scope.ServiceProvider.GetRequiredService<DonationsDbContext>());
        }

        public static string NewEmail() => $"user{Interlocked.Increment(ref _sequence)}@example.com";

        public async Task<(int Id, string Token)> CreateAccountAsync(Role role)
        {
            string email = NewEmail();
            string name = $"Cuenta {email}";

            Account account = role == Role.Requester
                ? new Requester { Name = name, Email = email, Password = PasswordHash, Role = role, AdmissionStatus = AdmissionStatus.Accepted }
                : new Staff { Name = name, Email = email, Password = PasswordHash, Role = role };

            await WithDbAsync(async db =>
            {
                db.Accounts.Add(account);
                await db.SaveChangesAsync();
            });

            var login = await SendAsync(HttpMethod.Post, "api/auth/login", body: new { email, password = Password });
            Assert.Equal(HttpStatusCode.OK, login.Status);

            return (account.Id, login.Body!["data"]!.GetValue<string>());
        }

        public Task<int> CreateCampaignAsync(int requesterId, int units, DateTime? date = null) =>
            WithDbAsync(async db =>
            {
                var campaign = new BloodRequest
                {
                    RequesterId = requesterId,
                    Address = "Calle 1",
                    BloodTypesNeeded = [BloodType.O_Neg],
                    RequestDate = date ?? DateTime.UtcNow.AddDays(7),
                    TargetUnits = units,
                    RemainingUnits = units
                };
                db.BloodRequests.Add(campaign);
                await db.SaveChangesAsync();
                return campaign.Id;
            });

        public Task<BloodRequest> GetCampaignAsync(int id) =>
            WithDbAsync(db => db.BloodRequests.AsNoTracking().Include(br => br.Appointments).SingleAsync(br => br.Id == id));

        // Pasa la campaña al pasado sin tocar su estado, como queda hasta que corre el proceso de vencimiento.
        public Task MakeOverdueAsync(int id) =>
            WithDbAsync(db => db.BloodRequests
                .Where(br => br.Id == id)
                .ExecuteUpdateAsync(s => s.SetProperty(br => br.RequestDate, DateTime.UtcNow.AddMinutes(-1))));

        public Task<ApiResponse> BookAsync(int campaignId, string? email = null) =>
            SendAsync(HttpMethod.Post, "api/Donor/blood-requests", body: new
            {
                bloodRequestId = campaignId,
                donorName = "Donante",
                donorEmail = email ?? NewEmail(),
                donorPhone = "3410000000"
            });

        public Task<ApiResponse> CancelAppointmentAsync(Appointment appointment) =>
            SendAsync(HttpMethod.Put, $"api/Donor/appointment/cancel/{appointment.BloodRequestId}?cancellationToken={appointment.CancellationToken}");

        public Task<ApiResponse> EditCampaignAsync(int campaignId, int units, string token) =>
            SendAsync(HttpMethod.Put, $"api/Requester/blood-requests/{campaignId}", token, CampaignBody(units));

        public Task<ApiResponse> CancelCampaignAsync(int campaignId, string token) =>
            SendAsync(HttpMethod.Put, $"api/Requester/blood-requests/cancel/{campaignId}", token);

        public static object CampaignBody(int units) => new
        {
            address = "Calle 1",
            bloodTypesNeeded = new[] { 0 },
            requestDate = DateTime.UtcNow.AddDays(7),
            targetUnits = units
        };

        public async Task<ApiResponse> SendAsync(HttpMethod method, string path, string? token = null, object? body = null)
        {
            using var request = new HttpRequestMessage(method, path);

            // Una IP distinta por pedido, para que no actúe el límite de reservas.
            int n = Interlocked.Increment(ref _sequence);
            request.Headers.Add("X-Forwarded-For", $"10.{n >> 16 & 255}.{n >> 8 & 255}.{n & 255}");

            if (token != null) request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
            if (body != null) request.Content = JsonContent.Create(body);

            using var client = CreateClient();
            using var response = await client.SendAsync(request);

            string text = await response.Content.ReadAsStringAsync();
            bool isJson = response.Content.Headers.ContentType?.MediaType == "application/json";
            return new ApiResponse(response.StatusCode, isJson ? JsonNode.Parse(text) : null, text);
        }
    }

    public record ApiResponse(HttpStatusCode Status, JsonNode? Body, string Text);
}

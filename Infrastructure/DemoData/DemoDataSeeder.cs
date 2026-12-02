using Domain.Models;
using Domain.Models.Enums;
using Microsoft.AspNetCore.WebUtilities;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using System.Security.Cryptography;

namespace Infrastructure.DemoData
{
    // Carga datos demo y los regenera cuando pasaron más de 24 h desde la última carga.
    // Regenerar BORRA todos los datos de la base. Se activa con DemoData:Enabled.
    public class DemoDataSeeder : BackgroundService
    {
        public const string DemoPassword = "Demo1234!";

        private static readonly TimeSpan ResetInterval = TimeSpan.FromHours(24);
        private static readonly TimeSpan CheckInterval = TimeSpan.FromHours(1);

        private readonly IServiceProvider _serviceProvider;
        private readonly ILogger<DemoDataSeeder> _logger;

        public DemoDataSeeder(IServiceProvider serviceProvider, ILogger<DemoDataSeeder> logger)
        {
            _serviceProvider = serviceProvider;
            _logger = logger;
        }

        protected override async Task ExecuteAsync(CancellationToken stoppingToken)
        {
            using var timer = new PeriodicTimer(CheckInterval);
            do
            {
                try
                {
                    await SeedIfStaleAsync(stoppingToken);
                }
                catch (Exception ex) when (!stoppingToken.IsCancellationRequested)
                {
                    _logger.LogError(ex, "Demo data seeding failed.");
                }
            }
            while (await timer.WaitForNextTickAsync(stoppingToken));
        }

        private async Task SeedIfStaleAsync(CancellationToken cancellationToken)
        {
            using var scope = _serviceProvider.CreateScope();
            var dbContext = scope.ServiceProvider.GetRequiredService<DonationsDbContext>();

            DateTime? lastSeededAt = await dbContext.DemoDataSeeds
                .MaxAsync(s => (DateTime?)s.SeededAt, cancellationToken);

            if (lastSeededAt > DateTime.UtcNow - ResetInterval)
                return;

            await using var transaction = await dbContext.Database.BeginTransactionAsync(cancellationToken);

            await dbContext.Database.ExecuteSqlRawAsync(
                "TRUNCATE \"Appointments\", \"BloodRequests\", \"Donors\", \"Accounts\", \"DemoDataSeeds\" RESTART IDENTITY",
                cancellationToken);

            AddDemoData(dbContext, DateTime.UtcNow);

            await dbContext.SaveChangesAsync(cancellationToken);
            await transaction.CommitAsync(cancellationToken);

            _logger.LogInformation("Demo data loaded.");
        }

        private static void AddDemoData(DonationsDbContext dbContext, DateTime now)
        {
            string passwordHash = BCrypt.Net.BCrypt.HashPassword(DemoPassword);

            // Fechas relativas a hoy, con la hora de Argentina (UTC-3).
            DateTime DaysFromNow(int days, int argentinaHour = 9) => now.Date.AddDays(days).AddHours(argentinaHour + 3);

            dbContext.Staff.AddRange(
                new Staff { Name = "Admin", Email = "admin@example.com", Password = passwordHash, Role = Role.Admin },
                new Staff { Name = "Moderador", Email = "mod@example.com", Password = passwordHash, Role = Role.Moderator });

            Requester NewRequester(string name, string email, AdmissionStatus admissionStatus) => new Requester
            {
                Name = name,
                Email = email,
                Password = passwordHash,
                Role = Role.Requester,
                AdmissionStatus = admissionStatus
            };

            var heca = NewRequester("Hospital Emergencias Clemente Álvarez", "heca@example.com", AdmissionStatus.Accepted);
            var italiano = NewRequester("Hospital Italiano", "italiano@example.com", AdmissionStatus.Accepted);
            var parque = NewRequester("Sanatorio Parque", "parque@example.com", AdmissionStatus.Accepted);
            var clinica = NewRequester("Clínica de la Mujer", "clinica@example.com", AdmissionStatus.Accepted);
            var centenario = NewRequester("Hospital Centenario", "centenario@example.com", AdmissionStatus.Pending);
            dbContext.Requesters.AddRange(heca, italiano, parque, clinica, centenario);

            var juan = new Donor { Name = "Juan Pérez", Email = "juan.perez@example.com", Phone = "3411234567" };
            var maria = new Donor { Name = "María García", Email = "maria.garcia@example.com", Phone = "3417654321" };
            var carlos = new Donor { Name = "Carlos López", Email = "carlos.lopez@example.com", Phone = "1198765432" };
            var ana = new Donor { Name = "Ana Martínez", Email = "ana.mtz@example.com", Phone = "3415554443" };
            var lucia = new Donor { Name = "Lucía Fernández", Email = "lucia.f@example.com", Phone = "3410009998" };
            dbContext.Donors.AddRange(juan, maria, carlos, ana, lucia);

            var campaigns = new List<BloodRequest>();

            BloodRequest NewCampaign(Requester requester, DateTime date, string address, int targetUnits, params BloodType[] bloodTypes)
            {
                var campaign = new BloodRequest
                {
                    Requester = requester,
                    RequestDate = date,
                    Address = address,
                    TargetUnits = targetUnits,
                    BloodTypesNeeded = bloodTypes.ToList()
                };
                campaigns.Add(campaign);
                return campaign;
            }

            void Appoint(BloodRequest campaign, Donor donor, bool isCancelled = false) =>
                campaign.Appointments.Add(new Appointment
                {
                    Donor = donor,
                    IsCancelled = isCancelled,
                    CancellationToken = WebEncoders.Base64UrlEncode(RandomNumberGenerator.GetBytes(32))
                });

            const string hecaAddress = "Pellegrini 3205, Rosario";
            const string italianoAddress = "Virasoro 1249, Rosario";
            const string parqueAddress = "Bv. Oroño 860, Rosario";
            const string clinicaAddress = "San Luis 2450, Rosario";

            NewCampaign(heca, DaysFromNow(1, argentinaHour: 12), hecaAddress, 2, BloodType.O_Neg);

            var c = NewCampaign(heca, DaysFromNow(2), hecaAddress, 5, BloodType.O_Neg, BloodType.O_Pos);
            Appoint(c, juan);
            Appoint(c, maria);

            c = NewCampaign(heca, DaysFromNow(4), hecaAddress, 2, BloodType.A_Pos);
            Appoint(c, ana);
            Appoint(c, lucia);

            NewCampaign(heca, DaysFromNow(-10), hecaAddress, 8, BloodType.AB_Pos);

            c = NewCampaign(italiano, DaysFromNow(5), italianoAddress, 10, BloodType.B_Neg, BloodType.AB_Neg);
            Appoint(c, juan, isCancelled: true);

            c = NewCampaign(italiano, DaysFromNow(-5), italianoAddress, 3, BloodType.B_Pos);
            Appoint(c, lucia);

            c = NewCampaign(parque, DaysFromNow(1), parqueAddress, 3, BloodType.O_Pos);
            Appoint(c, carlos);
            Appoint(c, maria, isCancelled: true);

            c = NewCampaign(parque, DaysFromNow(3), parqueAddress, 6, BloodType.O_Pos, BloodType.A_Pos);
            Appoint(c, maria);

            NewCampaign(clinica, DaysFromNow(10), clinicaAddress, 4, BloodType.A_Neg);

            c = NewCampaign(clinica, DaysFromNow(15), clinicaAddress, 2, BloodType.O_Neg);
            Appoint(c, ana);

            // Cupos y estado coherentes con los turnos, igual que los calcula RequestService.
            foreach (var campaign in campaigns)
            {
                campaign.RemainingUnits = campaign.TargetUnits - campaign.Appointments.Count(a => !a.IsCancelled);
                campaign.RequestStatus = campaign.RemainingUnits == 0 ? RequestStatus.Completed
                    : campaign.RequestDate < now ? RequestStatus.Expired
                    : RequestStatus.Open;
            }

            dbContext.BloodRequests.AddRange(campaigns);
            dbContext.DemoDataSeeds.Add(new DemoDataSeed { SeededAt = now });
        }
    }
}

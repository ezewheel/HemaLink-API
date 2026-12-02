using Domain.Models;
using Infrastructure.DemoData;
using Microsoft.EntityFrameworkCore;

namespace Infrastructure
{
    public class DonationsDbContext : DbContext
    {
        public DonationsDbContext(DbContextOptions<DonationsDbContext> options) : base(options)
        {

        }
        public DbSet<Account> Accounts { get; set;}
        public DbSet<Staff> Staff { get; set;}
        public DbSet<Requester> Requesters { get; set;}
        public DbSet<BloodRequest> BloodRequests { get; set;}
		public DbSet<Appointment> Appointments { get; set; }
        public DbSet<Donor> Donors { get; set; }
        public DbSet<DemoDataSeed> DemoDataSeeds { get; set; }


		protected override void OnModelCreating(ModelBuilder modelBuilder)
        {
            modelBuilder.Entity<Account>()
                .HasDiscriminator<string>("AccountType")
                .HasValue<Staff>("Staff")
                .HasValue<Requester>("Requester");

            modelBuilder.Entity<Account>()
                .Property(a => a.Role)
                .HasConversion<string>();

            modelBuilder.Entity<Appointment>()
                .HasOne(a => a.Donor)
                .WithMany(d => d.Appointments)
                .HasForeignKey(a => a.DonorId);

            modelBuilder.Entity<Appointment>()
                .HasOne(a => a.BloodRequest)
                .WithMany(br => br.Appointments)
                .HasForeignKey(a => a.BloodRequestId);

			base.OnModelCreating(modelBuilder);
        }
    }
}
using Domain.Interfaces.Repositories;
using Domain.Models;
using Domain.Models.Enums;
using Infrastructure.Repository;
using Microsoft.EntityFrameworkCore;

namespace Infrastructure.Repositories
{
    public class BloodRequestRepository : BaseRepository<BloodRequest>, IBloodRequestRepository
    {
        public BloodRequestRepository(DonationsDbContext dbContext) : base(dbContext)
        {

        }

        public async Task<List<BloodRequest>> GetActiveAsync()
        {
            DateTime now = DateTime.UtcNow;
            return await _dbContext.Set<BloodRequest>()
                .Include(br => br.Requester)
                .Where(br => br.RequestStatus == RequestStatus.Open && br.RequestDate >= now)
                .OrderBy(br => br.RequestDate)
                .ToListAsync();
        }

        public async Task<BloodRequest?> GetByIdWithRequesterAsync(int id)
        {
            return await _dbContext.Set<BloodRequest>()
                .Include(br => br.Requester)
                .FirstOrDefaultAsync(br => br.Id == id);
        }

        public async Task<BloodRequest?> GetByIdWithDonorsAndRequesterAsync(int id)
        {
            return await _dbContext.Set<BloodRequest>()
                .Include(br => br.Appointments)
                    .ThenInclude(a => a.Donor)
                .Include(br => br.Requester)
                .FirstOrDefaultAsync(br => br.Id == id);
        }

        public async Task<List<BloodRequest>> GetActiveByBloodTypeAsync(List<BloodType> bloodTypes)
        {
            DateTime now = DateTime.UtcNow;
            return await _dbContext.Set<BloodRequest>()
                .Include(br => br.Requester)
                .Where(br => br.RequestStatus == RequestStatus.Open && br.RequestDate >= now)
                .Where(br => br.BloodTypesNeeded!.Any(btn => bloodTypes.Contains(btn)) || br.BloodTypesNeeded!.Count() == 0)
                .ToListAsync();
        }

        public async Task<List<BloodRequest>> GetByRequesterIdAsync(int requesterId, List<RequestStatus> statuses)
        {
            var query = _dbContext.BloodRequests
                .Include(br => br.Requester)
                .Where(br => br.RequesterId == requesterId);

            if (statuses != null && statuses.Any())
            {
                // Mismo criterio que BloodRequest.GetCurrentStatus: una campaña abierta y pasada cuenta como vencida.
                DateTime now = DateTime.UtcNow;
                query = query.Where(br => statuses.Contains(
                    br.RequestStatus == RequestStatus.Open && br.RequestDate < now ? RequestStatus.Expired : br.RequestStatus));
            }

            return await query
                .OrderByDescending(br => br.RequestDate)
                .ToListAsync();
        }

        public async Task<BloodRequest?> GetByIdWithDonorsAsync(int id)
        {
            return await _dbContext.Set<BloodRequest>()
                .Include(br => br.Appointments)
                    .ThenInclude(a => a.Donor)
                .FirstOrDefaultAsync(br => br.Id == id);
        }

        // Un solo UPDATE que cambia nada más el estado: no carga entidades, así que no puede
        // pisar filas que otro proceso (por ejemplo, el seeder de datos demo) reescribió en el medio.
        public async Task<int> ExpireOverdueAsync()
        {
            DateTime now = DateTime.UtcNow;
            return await _dbContext.Set<BloodRequest>()
                .Where(br => br.RequestStatus == RequestStatus.Open && br.RequestDate < now)
                .ExecuteUpdateAsync(setters => setters.SetProperty(br => br.RequestStatus, RequestStatus.Expired));
        }

        // Bloquea la fila de la campaña hasta el fin de la transacción: las operaciones sobre una misma
        // campaña se hacen de a una. Hay que llamarlo antes de leer la campaña, para ver lo que guardó la anterior.
        public async Task LockForUpdateAsync(int id)
        {
            await _dbContext.Database.ExecuteSqlInterpolatedAsync(
                $"SELECT 1 FROM \"BloodRequests\" WHERE \"Id\" = {id} FOR UPDATE");
        }

        // Bloquea las campañas de una entidad y devuelve las que todavía se pueden cancelar:
        // abiertas o completas, y que no pasaron.
        public async Task<List<BloodRequest>> LockUpcomingByRequesterAsync(int requesterId)
        {
            await _dbContext.Database.ExecuteSqlInterpolatedAsync(
                $"SELECT 1 FROM \"BloodRequests\" WHERE \"RequesterId\" = {requesterId} ORDER BY \"Id\" FOR UPDATE");

            DateTime now = DateTime.UtcNow;
            return await _dbContext.Set<BloodRequest>()
                .Include(br => br.Appointments)
                    .ThenInclude(a => a.Donor)
                .Include(br => br.Requester)
                .Where(br => br.RequesterId == requesterId && br.RequestDate >= now)
                .Where(br => br.RequestStatus == RequestStatus.Open || br.RequestStatus == RequestStatus.Completed)
                .ToListAsync();
        }

        public async Task<List<BloodRequest>> GetByStatusAsync(RequestStatus status)
        {
            return await _dbContext.Set<BloodRequest>()
                .Where(br => br.RequestStatus == status)
                .ToListAsync();

        }
    }
}

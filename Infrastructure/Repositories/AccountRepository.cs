using Domain.Interfaces.Repositories;
using Domain.Models;
using Domain.Models.Enums;
using Infrastructure.Repository;
using Microsoft.EntityFrameworkCore;

namespace Infrastructure.Repositories
{
    public class AccountRepository<T> : BaseRepository<T>, IAccountRepository<T> where T : Account
    {
        public AccountRepository(DonationsDbContext dbContext) : base(dbContext)
        {

        }

        public override async Task<T?> GetAsync(int id)
        {
            return await _dbContext.Set<T>()
                .Where(u => u.IsActive)
                .FirstOrDefaultAsync(u => u.Id == id);
        }

        public async Task<T?> GetAsync(string email)
        {
            return await _dbContext.Set<T>()
                .Where(u => u.IsActive)
                .FirstOrDefaultAsync(u => u.Email == email);
        }

        public override async Task<List<T>> GetAllAsync()
        {
            return await _dbContext.Set<T>()
                .Where(u => u.IsActive)
                .ToListAsync();
        }

        public async Task<List<T>> GetAllAsync(Role role)
        {
            return await _dbContext.Set<T>()
                .Where(u => u.IsActive)
                .Where(u => u.Role == role)
                .ToListAsync();
        }

        // Se compara también el email: al reiniciarse los datos demo, los ids se vuelven a usar.
        public async Task<bool> IsActiveAsync(int id, string email)
        {
            return await _dbContext.Set<T>()
                .AnyAsync(u => u.Id == id && u.Email == email && u.IsActive);
        }

        // Bloquea la cuenta hasta el fin de la transacción. Hay que llamarlo antes de leerla.
        public async Task LockForUpdateAsync(int id)
        {
            await _dbContext.Database.ExecuteSqlInterpolatedAsync(
                $"SELECT 1 FROM \"Accounts\" WHERE \"Id\" = {id} FOR UPDATE");
        }
    }
}

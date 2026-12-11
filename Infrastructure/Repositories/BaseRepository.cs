using Domain.Interfaces.Repositories;
using Microsoft.EntityFrameworkCore;

namespace Infrastructure.Repository
{
    public abstract class BaseRepository<T> : IBaseRepository<T> where T : class
    {
        public readonly DonationsDbContext _dbContext;

        public BaseRepository(DonationsDbContext dbContext)
        {
            _dbContext = dbContext;
        }

        public async Task<T> AddAsync(T entity)
        {
            await _dbContext.Set<T>().AddAsync(entity);
            await _dbContext.SaveChangesAsync();
            return entity;
        }

        public async Task<T> AddWithoutSavingAsync(T entity)
        {
            await _dbContext.Set<T>().AddAsync(entity);
            return entity;
        }

        public virtual async Task<T?> GetAsync(int id)
        {
            return await _dbContext.Set<T>().FindAsync(id);
        }

        public virtual async Task<List<T>> GetAllAsync()
        {
            return await _dbContext.Set<T>().ToListAsync();
        }

        public async Task<T> UpdateAsync(T entity)
        {
            await UpdateWithoutSavingAsync(entity);
            await _dbContext.SaveChangesAsync();
            return entity;
        }

        // Si la entidad se leyó de la base, EF ya sabe qué campos cambiaron y guarda solo esos.
        // Update() marcaría todos los campos, también los de sus relaciones, y podría pisar
        // con datos viejos lo que guardó otra operación.
        public Task UpdateWithoutSavingAsync(T entity)
        {
            if (_dbContext.Entry(entity).State == EntityState.Detached)
                _dbContext.Set<T>().Update(entity);

            return Task.CompletedTask;
        }
    }
}

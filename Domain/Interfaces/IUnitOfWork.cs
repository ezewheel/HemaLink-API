namespace Domain.Interfaces
{
    public interface IUnitOfWork
    {
        // Usar con "await using": al salir sin CommitAsync (por un return o una excepción) se hace rollback.
        Task<IAsyncDisposable> BeginTransactionAsync();
        Task CommitAsync();
        Task<int> SaveChangesAsync();
    }
}

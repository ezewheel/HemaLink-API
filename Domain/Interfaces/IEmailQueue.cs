namespace Domain.Interfaces
{
    // Cola en memoria: el email se manda en segundo plano y la API responde sin esperarlo.
    public interface IEmailQueue
    {
        void Enqueue(Func<IEmailService, Task> sendEmail);
    }
}

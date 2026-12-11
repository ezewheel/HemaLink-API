namespace Domain.Interfaces
{
    // Cola en memoria: el email se manda en segundo plano y la API responde sin esperarlo.
    // Encolar copias de los valores, no entidades: el envío corre después de la request que lo pidió.
    public interface IEmailQueue
    {
        void Enqueue(Func<IEmailService, Task> sendEmail);
    }
}

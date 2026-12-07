using Domain.Interfaces;
using System.Threading.Channels;

namespace Infrastructure.Services
{
    public class EmailQueue : IEmailQueue
    {
        private readonly Channel<Func<IEmailService, Task>> _channel =
            Channel.CreateUnbounded<Func<IEmailService, Task>>(new UnboundedChannelOptions { SingleReader = true });

        public void Enqueue(Func<IEmailService, Task> sendEmail)
        {
            _channel.Writer.TryWrite(sendEmail);
        }

        public IAsyncEnumerable<Func<IEmailService, Task>> ReadAllAsync(CancellationToken cancellationToken)
        {
            return _channel.Reader.ReadAllAsync(cancellationToken);
        }
    }
}

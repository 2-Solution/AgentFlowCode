namespace AgentFlowCode.Infrastructure.Agents;

using System.Net.Sockets;

internal static class UnixSocketClient
{
    public static HttpClient Create(string socket) => new(new SocketsHttpHandler
    {
        ConnectCallback = async (_, cancellationToken) =>
        {
            var connection = new Socket(AddressFamily.Unix, SocketType.Stream, ProtocolType.Unspecified);
            try
            {
                await connection.ConnectAsync(new UnixDomainSocketEndPoint(socket), cancellationToken);
                return new NetworkStream(connection, ownsSocket: true);
            }
            catch
            {
                connection.Dispose();
                throw;
            }
        },
    })
    {
        BaseAddress = new Uri("http://host"),
        Timeout = Timeout.InfiniteTimeSpan, // The caller limits the time.
    };
}

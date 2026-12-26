using System;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace UnlimitedDevConnect
{
    // Browsers using WinINet need a local HTTP proxy without a password prompt.
    // Check the caller's Windows account before forwarding to the authenticated core.
    internal sealed class UserProxy : IDisposable
    {
        private readonly TcpListener listener = new TcpListener(IPAddress.Loopback, 0);
        private readonly CancellationTokenSource stopped = new CancellationTokenSource();
        private readonly SemaphoreSlim slots = new SemaphoreSlim(256);
        // Publish the process, port and credentials as a single snapshot.
        private sealed class Upstream
        {
            internal readonly int Pid, Port;
            internal readonly byte[] Authorization;

            internal Upstream(int pid, int port, string password)
            {
                Pid = pid;
                Port = port;
                string token = Convert.ToBase64String(Encoding.ASCII.GetBytes("local:" + password));
                Authorization = Encoding.ASCII.GetBytes("Proxy-Authorization: Basic " + token + "\r\nProxy-Connection: close\r\n");
            }
        }
        private volatile Upstream upstream;
        private readonly Task acceptLoop;
        internal int Port { get; private set; }
        internal bool IsListening { get { return !acceptLoop.IsCompleted; } }

        internal UserProxy(int pid, int port, string password)
        {
            upstream = new Upstream(pid, port, password);
            listener.ExclusiveAddressUse = true;
            listener.Start();
            Port = ((IPEndPoint)listener.LocalEndpoint).Port;
            acceptLoop = Task.Run(new Func<Task>(AcceptAsync));
        }

        internal void RouteTo(UserProxy tested)
        {
            upstream = tested.upstream;
        }

        private async Task AcceptAsync()
        {
            try
            {
                while (!stopped.IsCancellationRequested)
                {
                    await slots.WaitAsync(stopped.Token).ConfigureAwait(false);
                    var client = await listener.AcceptTcpClientAsync().ConfigureAwait(false);
                    Dispatch(client);
                }
            }
            catch (ObjectDisposedException) { }
            catch (SocketException) { }
            catch (OperationCanceledException) { }
        }

        private void Dispatch(TcpClient client)
        {
            HandleAsync(client).ContinueWith(task =>
            {
                if (task.IsFaulted) task.Exception.Handle(error => true);
                slots.Release();
            }, TaskScheduler.Default);
        }

        private async Task HandleAsync(TcpClient client)
        {
            using (client)
            using (var core = new TcpClient())
            using (stopped.Token.Register(client.Close))
            using (stopped.Token.Register(core.Close))
            {
                var peer = (IPEndPoint)client.Client.RemoteEndPoint;
                if (!peer.Address.Equals(IPAddress.Loopback) || !NativeCore.IsLocalUser(peer.Port, Port)) return;
                NetworkStream source = client.GetStream();
                NetworkStream destination;
                using (var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(15)))
                using (timeout.Token.Register(client.Close))
                using (timeout.Token.Register(core.Close))
                {
                    // Insert credentials after the request line, keeping any buffered body bytes.
                    byte[] buffer = new byte[16384];
                    int size = 0;
                    int lineEnd = -1;
                    while (size < buffer.Length && lineEnd < 0)
                    {
                        int count = await source.ReadAsync(buffer, size, buffer.Length - size).ConfigureAwait(false);
                        if (count == 0) return;
                        lineEnd = Array.IndexOf(buffer, (byte)'\n', size, count);
                        size += count;
                    }
                    if (lineEnd < 2 || buffer[lineEnd - 1] != '\r') return;
                    var target = upstream;
                    await core.ConnectAsync(IPAddress.Loopback, target.Port).ConfigureAwait(false);
                    if (!NativeCore.OwnsLoopbackListener(target.Pid, target.Port)) return;
                    destination = core.GetStream();
                    await destination.WriteAsync(buffer, 0, lineEnd + 1).ConfigureAwait(false);
                    await destination.WriteAsync(target.Authorization, 0, target.Authorization.Length).ConfigureAwait(false);
                    await destination.WriteAsync(buffer, lineEnd + 1, size - lineEnd - 1).ConfigureAwait(false);
                }
                Task upload = source.CopyToAsync(destination, 32768);
                Task download = destination.CopyToAsync(source, 32768);
                Task first = await Task.WhenAny(upload, download).ConfigureAwait(false);
                if (first == upload && !upload.IsFaulted)
                {
                    try { core.Client.Shutdown(SocketShutdown.Send); }
                    catch (SocketException) { }
                    await Task.WhenAny(download, Task.Delay(30000)).ConfigureAwait(false);
                }
                client.Close();
                core.Close();
                await Task.WhenAll(upload, download).ConfigureAwait(false);
            }
        }

        public void Dispose()
        {
            stopped.Cancel();
            listener.Stop();
        }
    }
}

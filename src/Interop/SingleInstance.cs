using System;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using LiveAlbum.Core;

namespace LiveAlbum.Interop
{
    /// <summary>
    /// One running instance only. A second launch forwards its argument (folder
    /// or .livp) over a named pipe to the running window, which brings itself to
    /// the front and navigates there.
    /// </summary>
    public sealed class SingleInstance : IDisposable
    {
        private const string MutexName = "Local\\LiveAlbum.SingleInstance.v1";
        private const string PipeName = "LiveAlbum.Instance.Pipe.v1";

        private readonly Mutex _mutex;
        private readonly CancellationTokenSource _cts = new CancellationTokenSource();
        private Thread? _listener;
        private bool _ownsMutex;

        private SingleInstance(Mutex mutex, bool ownsMutex)
        {
            _mutex = mutex;
            _ownsMutex = ownsMutex;
        }

        /// <summary>Raised on a listener thread with the forwarded argument.</summary>
        public event Action<string>? ArgumentReceived;

        public bool IsPrimary => _ownsMutex;

        public static SingleInstance Acquire()
        {
            var mutex = new Mutex(initiallyOwned: true, MutexName, out bool created);
            var instance = new SingleInstance(mutex, created);
            return instance;
        }

        /// <summary>Primary instance: accept forwarded arguments.</summary>
        public void StartListening()
        {
            if (!_ownsMutex) return;

            _listener = new Thread(ListenLoop) { IsBackground = true, Name = "LiveAlbum.Pipe" };
            _listener.Start();
        }

        private void ListenLoop()
        {
            while (!_cts.IsCancellationRequested)
            {
                try
                {
                    using var server = new System.IO.Pipes.NamedPipeServerStream(
                        PipeName,
                        System.IO.Pipes.PipeDirection.In,
                        1,
                        System.IO.Pipes.PipeTransmissionMode.Byte,
                        System.IO.Pipes.PipeOptions.None);

                    server.WaitForConnection();
                    using var reader = new System.IO.StreamReader(server, System.Text.Encoding.UTF8);
                    string? payload = reader.ReadLine();
                    if (!string.IsNullOrWhiteSpace(payload))
                        ArgumentReceived?.Invoke(payload);
                }
                catch (Exception ex)
                {
                    if (_cts.IsCancellationRequested) return;
                    Logger.Current.Warn("命名管道监听异常: " + ex.Message);
                    Thread.Sleep(200);
                }
            }
        }

        /// <summary>Secondary instance: hand the argument over and exit.</summary>
        public static bool TryForward(string argument, int timeoutMs = 2000)
        {
            try
            {
                using var client = new System.IO.Pipes.NamedPipeClientStream(".", PipeName, System.IO.Pipes.PipeDirection.Out);
                using var cts = new CancellationTokenSource(timeoutMs);
                client.Connect(timeoutMs);

                using var writer = new System.IO.StreamWriter(client, System.Text.Encoding.UTF8) { AutoFlush = true };
                writer.WriteLine(argument ?? string.Empty);
                return true;
            }
            catch (Exception)
            {
                return false;
            }
        }

        public void Dispose()
        {
            try { _cts.Cancel(); } catch (Exception) { }

            if (_ownsMutex)
            {
                try { _mutex.ReleaseMutex(); } catch (Exception) { }
            }

            _mutex.Dispose();
            _cts.Dispose();
        }
    }
}
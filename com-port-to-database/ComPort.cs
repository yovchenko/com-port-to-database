using System;
using System.IO;
using System.Threading;
using System.Threading.Tasks;

namespace com_port_to_database
{
    public sealed class ComPort : IDisposable
    {
        private static readonly log4net.ILog Log = log4net.LogManager.GetLogger(typeof(ComPort));

        private readonly ICommandRepository repository;
        private readonly ISerialPortFactory serialPortFactory;
        private readonly TimeSpan idleDelay;
        private readonly object stateLock = new object();

        private CancellationTokenSource cancellation;
        private ISerialPortConnection connection;
        private Task workerTask;
        private bool disposed;

        public ComPort(
            PortConfig config,
            ICommandRepository repository,
            ISerialPortFactory serialPortFactory,
            TimeSpan idleDelay)
        {
            Config = config ?? throw new ArgumentNullException(nameof(config));
            this.repository = repository ?? throw new ArgumentNullException(nameof(repository));
            this.serialPortFactory = serialPortFactory ?? throw new ArgumentNullException(nameof(serialPortFactory));
            if (idleDelay <= TimeSpan.Zero)
            {
                throw new ArgumentOutOfRangeException(nameof(idleDelay));
            }

            this.idleDelay = idleDelay;
        }

        public PortConfig Config { get; }

        public bool IsRunning
        {
            get
            {
                lock (stateLock)
                {
                    return workerTask != null && !workerTask.IsCompleted;
                }
            }
        }

        public bool Start()
        {
            lock (stateLock)
            {
                ThrowIfDisposed();
                if (workerTask != null && !workerTask.IsCompleted)
                {
                    return true;
                }

                cancellation?.Dispose();
                cancellation = new CancellationTokenSource();
                connection = serialPortFactory.Create(Config);
                try
                {
                    connection.Open();
                }
                catch (Exception exception)
                {
                    Log.Error($"Could not open serial port {Config.PortName}.", exception);
                    CloseConnection();
                    cancellation.Dispose();
                    cancellation = null;
                    return false;
                }

                var token = cancellation.Token;
                var workerConnection = connection;
                workerTask = Task.Factory.StartNew(
                    () => Run(workerConnection, token),
                    token,
                    TaskCreationOptions.LongRunning,
                    TaskScheduler.Default);
                Log.Info($"Serial port {Config.PortName} is open.");
                return true;
            }
        }

        public void Stop(TimeSpan timeout)
        {
            Task task;
            lock (stateLock)
            {
                cancellation?.Cancel();
                task = workerTask;
            }

            // Disposing the port interrupts a blocking read immediately.
            CloseConnection();

            if (task != null && !task.IsCompleted)
            {
                try
                {
                    if (!task.Wait(timeout))
                    {
                        Log.Warn($"Timed out waiting for serial port {Config.PortName} to stop.");
                    }
                }
                catch (AggregateException exception)
                {
                    var flattened = exception.Flatten();
                    if (!(flattened.InnerExceptions.Count == 1
                        && flattened.InnerException is OperationCanceledException))
                    {
                        Log.Error($"Serial port {Config.PortName} stopped with an error.", flattened);
                    }
                }
            }

            lock (stateLock)
            {
                workerTask = null;
                cancellation?.Dispose();
                cancellation = null;
            }
        }

        public void Dispose()
        {
            lock (stateLock)
            {
                if (disposed)
                {
                    return;
                }

                disposed = true;
            }

            Stop(AppSettings.ShutdownTimeout);
        }

        private void Run(ISerialPortConnection workerConnection, CancellationToken token)
        {
            try
            {
                while (!token.IsCancellationRequested)
                {
                    PortCommand command;
                    try
                    {
                        command = repository.TryClaimNextCommand(Config.PortName);
                    }
                    catch (Exception exception)
                    {
                        Log.Error($"Could not claim a command for {Config.PortName}.", exception);
                        return;
                    }

                    if (command == null)
                    {
                        if (token.WaitHandle.WaitOne(idleDelay))
                        {
                            return;
                        }

                        continue;
                    }

                    try
                    {
                        if (!string.IsNullOrEmpty(command.SendData))
                        {
                            workerConnection.WriteLine(command.SendData);
                        }

                        var response = workerConnection.ReadLine();
                        repository.CompleteCommand(command.Id, response);
                    }
                    catch (TimeoutException exception)
                    {
                        FailCommand(command.Id, exception);
                    }
                    catch (Exception exception) when (
                        exception is IOException
                        || exception is InvalidOperationException
                        || exception is UnauthorizedAccessException
                        || exception is ObjectDisposedException)
                    {
                        if (!token.IsCancellationRequested)
                        {
                            FailCommand(command.Id, exception);
                            Log.Error($"Serial port {Config.PortName} disconnected.", exception);
                        }

                        return;
                    }
                    catch (Exception exception)
                    {
                        FailCommand(command.Id, exception);
                        Log.Error($"Command {command.Id} failed on {Config.PortName}.", exception);
                    }
                }
            }
            finally
            {
                CloseConnection();
                Log.Info($"Serial port {Config.PortName} is closed.");
            }
        }

        private void FailCommand(int commandId, Exception exception)
        {
            try
            {
                repository.FailCommand(commandId, exception.Message);
            }
            catch (Exception repositoryException)
            {
                Log.Error($"Could not record failure for command {commandId}.", repositoryException);
            }
        }

        private void CloseConnection()
        {
            var port = Interlocked.Exchange(ref connection, null);
            if (port == null)
            {
                return;
            }

            try
            {
                port.Dispose();
            }
            catch (Exception exception)
            {
                Log.Warn($"Could not dispose serial port {Config.PortName} cleanly.", exception);
            }
        }

        private void ThrowIfDisposed()
        {
            if (disposed)
            {
                throw new ObjectDisposedException(nameof(ComPort));
            }
        }
    }
}

using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace com_port_to_database
{
    public sealed class Service
    {
        private static readonly log4net.ILog Log = log4net.LogManager.GetLogger(typeof(Service));

        private readonly ICommandRepository repository;
        private readonly ISerialPortFactory serialPortFactory;
        private readonly IPortDiscovery portDiscovery;
        private readonly TimeSpan configurationRefreshInterval;
        private readonly TimeSpan commandPollInterval;
        private readonly TimeSpan shutdownTimeout;
        private readonly TimeSpan abandonedCommandTimeout;
        private readonly ConcurrentDictionary<string, ComPort> workers =
            new ConcurrentDictionary<string, ComPort>(StringComparer.OrdinalIgnoreCase);

        private CancellationTokenSource cancellation;
        private Task managerTask;
        private int stopping;

        public Service()
            : this(
                SqlData.FromConfiguration(),
                new SerialPortFactory(),
                new WindowsPortDiscovery(),
                AppSettings.ConfigurationRefreshInterval,
                AppSettings.CommandPollInterval,
                AppSettings.ShutdownTimeout,
                AppSettings.AbandonedCommandTimeout)
        {
        }

        public Service(
            ICommandRepository repository,
            ISerialPortFactory serialPortFactory,
            IPortDiscovery portDiscovery,
            TimeSpan configurationRefreshInterval,
            TimeSpan commandPollInterval,
            TimeSpan shutdownTimeout,
            TimeSpan abandonedCommandTimeout)
        {
            this.repository = repository ?? throw new ArgumentNullException(nameof(repository));
            this.serialPortFactory = serialPortFactory ?? throw new ArgumentNullException(nameof(serialPortFactory));
            this.portDiscovery = portDiscovery ?? throw new ArgumentNullException(nameof(portDiscovery));
            this.configurationRefreshInterval = RequirePositive(configurationRefreshInterval, nameof(configurationRefreshInterval));
            this.commandPollInterval = RequirePositive(commandPollInterval, nameof(commandPollInterval));
            this.shutdownTimeout = RequirePositive(shutdownTimeout, nameof(shutdownTimeout));
            this.abandonedCommandTimeout = RequirePositive(abandonedCommandTimeout, nameof(abandonedCommandTimeout));
        }

        public void OnStart()
        {
            if (managerTask != null && !managerTask.IsCompleted)
            {
                return;
            }

            Interlocked.Exchange(ref stopping, 0);
            cancellation?.Dispose();
            cancellation = new CancellationTokenSource();
            var token = cancellation.Token;
            managerTask = Task.Factory.StartNew(
                () => ManagePorts(token),
                token,
                TaskCreationOptions.LongRunning,
                TaskScheduler.Default);
            Log.Info("COM-port database service started.");
        }

        public void OnStop()
        {
            Interlocked.Exchange(ref stopping, 1);
            cancellation?.Cancel();
            if (managerTask != null && !managerTask.IsCompleted)
            {
                try
                {
                    if (!managerTask.Wait(shutdownTimeout))
                    {
                        Log.Warn("Timed out waiting for the port manager to stop.");
                    }
                }
                catch (AggregateException exception)
                {
                    var flattened = exception.Flatten();
                    if (!(flattened.InnerExceptions.Count == 1
                        && flattened.InnerException is OperationCanceledException))
                    {
                        Log.Error("Port manager stopped with an error.", flattened);
                    }
                }
            }

            StopAllWorkers();
            managerTask = null;
            cancellation?.Dispose();
            cancellation = null;
            Log.Info("COM-port database service stopped.");
        }

        private void ManagePorts(CancellationToken token)
        {
            try
            {
                repository.RecoverAbandonedCommands(abandonedCommandTimeout);
            }
            catch (Exception exception)
            {
                Log.Error("Could not recover interrupted commands during startup.", exception);
            }

            while (!token.IsCancellationRequested)
            {
                try
                {
                    ReconcileWorkers();
                }
                catch (Exception exception)
                {
                    Log.Error("Could not refresh COM-port configuration.", exception);
                }

                if (token.WaitHandle.WaitOne(configurationRefreshInterval))
                {
                    return;
                }
            }
        }

        private void ReconcileWorkers()
        {
            if (Volatile.Read(ref stopping) != 0)
            {
                return;
            }

            var configuredPorts = new Dictionary<string, PortConfig>(StringComparer.OrdinalIgnoreCase);
            foreach (var config in repository.GetPortConfigurations())
            {
                if (string.IsNullOrWhiteSpace(config.PortName))
                {
                    Log.Warn("Ignoring a database configuration with an empty port name.");
                    continue;
                }

                if (configuredPorts.ContainsKey(config.PortName))
                {
                    Log.Warn($"Ignoring duplicate configuration for {config.PortName}.");
                    continue;
                }

                configuredPorts.Add(config.PortName, config);
            }

            var availablePorts = new HashSet<string>(
                portDiscovery.GetPortNames(),
                StringComparer.OrdinalIgnoreCase);

            foreach (var pair in workers.ToArray())
            {
                var shouldRemove = !configuredPorts.TryGetValue(pair.Key, out var config)
                    || !availablePorts.Contains(pair.Key)
                    || !pair.Value.Config.Equals(config)
                    || !pair.Value.IsRunning;

                if (shouldRemove && workers.TryRemove(pair.Key, out var removed))
                {
                    removed.Stop(shutdownTimeout);
                }
            }

            foreach (var config in configuredPorts.Values)
            {
                if (Volatile.Read(ref stopping) != 0)
                {
                    return;
                }

                if (!availablePorts.Contains(config.PortName))
                {
                    Log.Debug($"Configured serial port {config.PortName} is not currently available.");
                    continue;
                }

                if (workers.ContainsKey(config.PortName))
                {
                    continue;
                }

                var worker = new ComPort(config, repository, serialPortFactory, commandPollInterval);
                if (!worker.Start())
                {
                    worker.Dispose();
                    continue;
                }

                if (Volatile.Read(ref stopping) != 0
                    || !workers.TryAdd(config.PortName, worker))
                {
                    worker.Stop(shutdownTimeout);
                }
            }
        }

        private void StopAllWorkers()
        {
            foreach (var portName in workers.Keys.ToArray())
            {
                if (workers.TryRemove(portName, out var worker))
                {
                    worker.Stop(shutdownTimeout);
                }
            }
        }

        private static TimeSpan RequirePositive(TimeSpan value, string parameterName)
        {
            if (value <= TimeSpan.Zero)
            {
                throw new ArgumentOutOfRangeException(parameterName);
            }

            return value;
        }
    }
}

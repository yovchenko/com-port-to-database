using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Threading;
using com_port_to_database;

namespace com_port_to_database_unit_tests
{
    internal sealed class FakeRepository : ICommandRepository, IDisposable
    {
        private readonly ConcurrentQueue<PortCommand> commands = new ConcurrentQueue<PortCommand>();

        public FakeRepository()
        {
            Completed = new ManualResetEventSlim();
            Failed = new ManualResetEventSlim();
            Recovered = new ManualResetEventSlim();
            Configurations = new List<PortConfig>();
        }

        public IList<PortConfig> Configurations { get; }
        public ManualResetEventSlim Completed { get; }
        public ManualResetEventSlim Failed { get; }
        public ManualResetEventSlim Recovered { get; }
        public int CompletedCommandId { get; private set; }
        public string CompletedResponse { get; private set; }
        public int FailedCommandId { get; private set; }
        public string FailureMessage { get; private set; }

        public void Enqueue(PortCommand command)
        {
            commands.Enqueue(command);
        }

        public IReadOnlyCollection<PortConfig> GetPortConfigurations()
        {
            return new List<PortConfig>(Configurations);
        }

        public PortCommand TryClaimNextCommand(string portName)
        {
            commands.TryDequeue(out var command);
            return command;
        }

        public void CompleteCommand(int commandId, string response)
        {
            CompletedCommandId = commandId;
            CompletedResponse = response;
            Completed.Set();
        }

        public void FailCommand(int commandId, string error)
        {
            FailedCommandId = commandId;
            FailureMessage = error;
            Failed.Set();
        }

        public void RecoverAbandonedCommands(TimeSpan processingTimeout)
        {
            Recovered.Set();
        }

        public void Dispose()
        {
            Completed.Dispose();
            Failed.Dispose();
            Recovered.Dispose();
        }
    }

    internal sealed class FakeSerialPortFactory : ISerialPortFactory
    {
        private readonly FakeSerialPortConnection connection;

        public FakeSerialPortFactory(FakeSerialPortConnection connection)
        {
            this.connection = connection;
        }

        public ISerialPortConnection Create(PortConfig config)
        {
            connection.CreatedFor = config;
            return connection;
        }
    }

    internal sealed class FakeSerialPortConnection : ISerialPortConnection
    {
        public PortConfig CreatedFor { get; set; }
        public bool IsOpen { get; private set; }
        public bool ThrowWhenOpening { get; set; }
        public Exception ReadException { get; set; }
        public string Response { get; set; } = "OK";
        public string WrittenValue { get; private set; }

        public void Open()
        {
            if (ThrowWhenOpening)
            {
                throw new UnauthorizedAccessException("Port is busy.");
            }

            IsOpen = true;
        }

        public string ReadLine()
        {
            if (ReadException != null)
            {
                throw ReadException;
            }

            return Response;
        }

        public void WriteLine(string value)
        {
            WrittenValue = value;
        }

        public void Dispose()
        {
            IsOpen = false;
        }
    }

    internal sealed class FakePortDiscovery : IPortDiscovery
    {
        private readonly IReadOnlyCollection<string> names;

        public FakePortDiscovery(params string[] names)
        {
            this.names = names;
        }

        public IReadOnlyCollection<string> GetPortNames()
        {
            return names;
        }
    }

    internal static class TestConfig
    {
        public static PortConfig Create(string portName = "COM1")
        {
            return new PortConfig
            {
                PortName = portName,
                BaudRate = 9600,
                DataBits = 8,
                StopBits = System.IO.Ports.StopBits.One,
                Parity = System.IO.Ports.Parity.None,
                Handshake = System.IO.Ports.Handshake.None,
                TimeoutMilliseconds = 500
            };
        }
    }
}

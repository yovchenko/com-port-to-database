using System;
using System.Collections.Generic;

namespace com_port_to_database
{
    public interface ICommandRepository
    {
        IReadOnlyCollection<PortConfig> GetPortConfigurations();
        PortCommand TryClaimNextCommand(string portName);
        void CompleteCommand(int commandId, string response);
        void FailCommand(int commandId, string error);
        void RecoverAbandonedCommands(TimeSpan processingTimeout);
    }

    public interface ISerialPortConnection : IDisposable
    {
        bool IsOpen { get; }
        void Open();
        string ReadLine();
        void WriteLine(string value);
    }

    public interface ISerialPortFactory
    {
        ISerialPortConnection Create(PortConfig config);
    }

    public interface IPortDiscovery
    {
        IReadOnlyCollection<string> GetPortNames();
    }
}

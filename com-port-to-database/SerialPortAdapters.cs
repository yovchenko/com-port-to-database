using System;
using System.Collections.Generic;
using System.IO.Ports;

namespace com_port_to_database
{
    public sealed class SerialPortFactory : ISerialPortFactory
    {
        public ISerialPortConnection Create(PortConfig config)
        {
            if (config == null)
            {
                throw new ArgumentNullException(nameof(config));
            }

            return new SerialPortConnection(new SerialPort
            {
                PortName = config.PortName,
                BaudRate = config.BaudRate,
                DataBits = config.DataBits,
                StopBits = config.StopBits,
                Parity = config.Parity,
                Handshake = config.Handshake,
                ReadTimeout = config.TimeoutMilliseconds,
                WriteTimeout = config.TimeoutMilliseconds
            });
        }
    }

    public sealed class WindowsPortDiscovery : IPortDiscovery
    {
        public IReadOnlyCollection<string> GetPortNames()
        {
            return SerialPort.GetPortNames();
        }
    }

    internal sealed class SerialPortConnection : ISerialPortConnection
    {
        private readonly SerialPort serialPort;

        public SerialPortConnection(SerialPort serialPort)
        {
            this.serialPort = serialPort ?? throw new ArgumentNullException(nameof(serialPort));
        }

        public bool IsOpen => serialPort.IsOpen;

        public void Open()
        {
            serialPort.Open();
        }

        public string ReadLine()
        {
            return serialPort.ReadLine();
        }

        public void WriteLine(string value)
        {
            serialPort.WriteLine(value);
        }

        public void Dispose()
        {
            if (serialPort.IsOpen)
            {
                serialPort.Close();
            }

            serialPort.Dispose();
        }
    }
}

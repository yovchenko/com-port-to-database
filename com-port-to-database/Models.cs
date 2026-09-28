using System;
using System.IO.Ports;

namespace com_port_to_database
{
    public sealed class PortCommand
    {
        public int Id { get; set; }
        public string SendData { get; set; }
    }

    public sealed class PortConfig : IEquatable<PortConfig>
    {
        public string PortName { get; set; }
        public int BaudRate { get; set; }
        public int DataBits { get; set; }
        public StopBits StopBits { get; set; }
        public Parity Parity { get; set; }
        public Handshake Handshake { get; set; }
        public int TimeoutMilliseconds { get; set; }

        public bool Equals(PortConfig other)
        {
            return other != null
                && string.Equals(PortName, other.PortName, StringComparison.OrdinalIgnoreCase)
                && BaudRate == other.BaudRate
                && DataBits == other.DataBits
                && StopBits == other.StopBits
                && Parity == other.Parity
                && Handshake == other.Handshake
                && TimeoutMilliseconds == other.TimeoutMilliseconds;
        }

        public override bool Equals(object obj)
        {
            return Equals(obj as PortConfig);
        }

        public override int GetHashCode()
        {
            unchecked
            {
                var hash = StringComparer.OrdinalIgnoreCase.GetHashCode(PortName ?? string.Empty);
                hash = (hash * 397) ^ BaudRate;
                hash = (hash * 397) ^ DataBits;
                hash = (hash * 397) ^ (int)StopBits;
                hash = (hash * 397) ^ (int)Parity;
                hash = (hash * 397) ^ (int)Handshake;
                return (hash * 397) ^ TimeoutMilliseconds;
            }
        }
    }
}

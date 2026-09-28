using System;
using com_port_to_database;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace com_port_to_database_unit_tests
{
    [TestClass]
    public class ServiceTests
    {
        [TestMethod]
        public void ServiceDiscoversAConfiguredPortAndProcessesNewWork()
        {
            using (var repository = new FakeRepository())
            {
                repository.Configurations.Add(TestConfig.Create());
                var connection = new FakeSerialPortConnection { Response = "PONG" };
                var service = new Service(
                    repository,
                    new FakeSerialPortFactory(connection),
                    new FakePortDiscovery("COM1"),
                    TimeSpan.FromMilliseconds(10),
                    TimeSpan.FromMilliseconds(5),
                    TimeSpan.FromSeconds(2),
                    TimeSpan.FromMinutes(1));

                try
                {
                    service.OnStart();
                    Assert.IsTrue(repository.Recovered.Wait(TimeSpan.FromSeconds(2)));
                    repository.Enqueue(new PortCommand { Id = 11, SendData = "PING" });
                    Assert.IsTrue(repository.Completed.Wait(TimeSpan.FromSeconds(2)));
                    Assert.AreEqual("PING", connection.WrittenValue);
                    Assert.AreEqual("PONG", repository.CompletedResponse);
                }
                finally
                {
                    service.OnStop();
                }

                Assert.IsFalse(connection.IsOpen);
            }
        }

        [TestMethod]
        public void PortConfigurationEqualityDetectsAChangedBaudRate()
        {
            var first = TestConfig.Create();
            var second = TestConfig.Create();
            second.BaudRate = 115200;

            Assert.AreNotEqual(first, second);
        }
    }
}

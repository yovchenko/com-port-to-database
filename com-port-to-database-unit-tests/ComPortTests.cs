using System;
using com_port_to_database;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace com_port_to_database_unit_tests
{
    [TestClass]
    public class ComPortTests
    {
        [TestMethod]
        public void WorkerProcessesAClaimedCommandAndStoresItsResponse()
        {
            using (var repository = new FakeRepository())
            {
                repository.Enqueue(new PortCommand { Id = 42, SendData = "STATUS" });
                var connection = new FakeSerialPortConnection { Response = "READY" };
                using (var worker = new ComPort(
                    TestConfig.Create(),
                    repository,
                    new FakeSerialPortFactory(connection),
                    TimeSpan.FromMilliseconds(5)))
                {
                    Assert.IsTrue(worker.Start());
                    Assert.IsTrue(repository.Completed.Wait(TimeSpan.FromSeconds(2)));

                    Assert.AreEqual("STATUS", connection.WrittenValue);
                    Assert.AreEqual(42, repository.CompletedCommandId);
                    Assert.AreEqual("READY", repository.CompletedResponse);
                }
            }
        }

        [TestMethod]
        public void WorkerRecordsATimeoutAsACommandFailure()
        {
            using (var repository = new FakeRepository())
            {
                repository.Enqueue(new PortCommand { Id = 7, SendData = "READ" });
                var connection = new FakeSerialPortConnection
                {
                    ReadException = new TimeoutException("No response.")
                };

                using (var worker = new ComPort(
                    TestConfig.Create(),
                    repository,
                    new FakeSerialPortFactory(connection),
                    TimeSpan.FromMilliseconds(5)))
                {
                    Assert.IsTrue(worker.Start());
                    Assert.IsTrue(repository.Failed.Wait(TimeSpan.FromSeconds(2)));

                    Assert.AreEqual(7, repository.FailedCommandId);
                    StringAssert.Contains(repository.FailureMessage, "No response");
                }
            }
        }

        [TestMethod]
        public void StartReturnsFalseWhenThePortCannotBeOpened()
        {
            using (var repository = new FakeRepository())
            using (var worker = new ComPort(
                TestConfig.Create(),
                repository,
                new FakeSerialPortFactory(new FakeSerialPortConnection { ThrowWhenOpening = true }),
                TimeSpan.FromMilliseconds(5)))
            {
                Assert.IsFalse(worker.Start());
                Assert.IsFalse(worker.IsRunning);
            }
        }
    }
}

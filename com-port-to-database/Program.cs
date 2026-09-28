using System;
using System.Configuration;
using System.IO;
using log4net;
using log4net.Config;
using Topshelf;

namespace com_port_to_database
{
    internal static class Program
    {
        private static void Main()
        {
            ConfigureLogging();
            XmlConfigurator.Configure();

            var exitCode = HostFactory.Run(hostConfig =>
            {
                hostConfig.UseAssemblyInfoForServiceInfo();
                hostConfig.RunAsNetworkService();
                hostConfig.Service<Service>(serviceConfig =>
                {
                    serviceConfig.ConstructUsing(() => new Service());
                    serviceConfig.WhenStarted(service => service.OnStart());
                    serviceConfig.WhenStopped(service => service.OnStop());
                });
            });

            Environment.ExitCode = (int)Convert.ChangeType(exitCode, exitCode.GetTypeCode());
        }

        private static void ConfigureLogging()
        {
            var configuredPath = ConfigurationManager.AppSettings["LogDirectory"];
            var logDirectory = string.IsNullOrWhiteSpace(configuredPath)
                ? Path.Combine(
                    Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData),
                    "ComPortToDatabase",
                    "Logs")
                : Environment.ExpandEnvironmentVariables(configuredPath);

            Directory.CreateDirectory(logDirectory);
            GlobalContext.Properties["LogDirectory"] = logDirectory;
        }
    }
}

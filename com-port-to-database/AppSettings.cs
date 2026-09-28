using System;
using System.Configuration;

namespace com_port_to_database
{
    internal static class AppSettings
    {
        public static TimeSpan ConfigurationRefreshInterval =>
            TimeSpan.FromMilliseconds(ReadPositiveInt("ConfigurationRefreshMilliseconds", 5000));

        public static TimeSpan CommandPollInterval =>
            TimeSpan.FromMilliseconds(ReadPositiveInt("CommandPollMilliseconds", 250));

        public static TimeSpan ShutdownTimeout =>
            TimeSpan.FromMilliseconds(ReadPositiveInt("ShutdownTimeoutMilliseconds", 10000));

        public static TimeSpan AbandonedCommandTimeout =>
            TimeSpan.FromMinutes(ReadPositiveInt("AbandonedCommandTimeoutMinutes", 5));

        public static int MaximumCommandAttempts =>
            ReadPositiveInt("MaximumCommandAttempts", 3);

        private static int ReadPositiveInt(string key, int defaultValue)
        {
            var rawValue = ConfigurationManager.AppSettings[key];
            if (string.IsNullOrWhiteSpace(rawValue))
            {
                return defaultValue;
            }

            if (!int.TryParse(rawValue, out var parsed) || parsed <= 0)
            {
                throw new ConfigurationErrorsException(
                    $"App setting '{key}' must be a positive integer.");
            }

            return parsed;
        }
    }
}

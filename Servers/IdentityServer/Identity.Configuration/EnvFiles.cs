using System;
using System.Collections;
using System.Collections.Generic;
using DotNetEnv;

namespace Viking.Identity.Server
{
    /// <summary>
    /// Loads the .env files every Identity app reads at startup, the same way in all three.
    /// </summary>
    public static class EnvFiles
    {
        /// <summary>
        /// Loads <c>.env</c>, then <c>.env.{ASPNETCORE_ENVIRONMENT}</c>, then <c>.env.{HOSTING_ENVIRONMENT}</c> (each found
        /// by walking up from the working directory), a later file overriding an earlier one. A variable that was already
        /// set in the process (the shell, the container) is never replaced: DotNetEnv's Load replaces it, so a committed
        /// .env.Development used to override what a developer set in the shell.
        /// </summary>
        /// <returns>The ASP.NET Core environment (default Production) and the hosting environment (default Local).</returns>
        public static (string AspNetCoreEnvironment, string HostingEnvironment) Load()
        {
            var processVariables = new Dictionary<string, string>(StringComparer.Ordinal);
            foreach (DictionaryEntry e in Environment.GetEnvironmentVariables())
                processVariables[(string)e.Key] = (string)e.Value;

            Env.TraversePath().Load(".env");
            string aspNetCoreEnvironment = ValueOf("ASPNETCORE_ENVIRONMENT", processVariables) ?? "Production";
            Env.TraversePath().Load($".env.{aspNetCoreEnvironment}");
            string hostingEnvironment = ValueOf("HOSTING_ENVIRONMENT", processVariables) ?? "Local";
            Env.TraversePath().Load($".env.{hostingEnvironment}");

            foreach (KeyValuePair<string, string> v in processVariables)
                Environment.SetEnvironmentVariable(v.Key, v.Value);

            return (aspNetCoreEnvironment, hostingEnvironment);
        }

        /// <summary>The process's own value when it had one, else what the files loaded so far set.</summary>
        private static string ValueOf(string name, IReadOnlyDictionary<string, string> processVariables) =>
            processVariables.TryGetValue(name, out string value) ? value : Environment.GetEnvironmentVariable(name);
    }
}

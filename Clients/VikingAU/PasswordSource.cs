using System;
using System.Text;

namespace Viking.AU
{
    /// <summary>
    /// Where VikingAU's password comes from, so it need not be typed on the command line (where it lands in shell history and
    /// the process list): <c>-p</c> if given, else the <see cref="EnvironmentVariable"/> environment variable, else the
    /// anonymous password for the Anonymous user, else a hidden prompt when the console is interactive (q000972, 2026-12-07).
    /// </summary>
    static class PasswordSource
    {
        /// <summary>No password could be found; Main prints the message alone and exits with <see cref="ExitCode"/>.</summary>
        public sealed class MissingPasswordException(string message) : Exception(message) { }

        public const int ExitCode = 1;

        public const string EnvironmentVariable = "VIKING_PASSWORD";
        public const string AnonymousUser = "Anonymous";
        public const string AnonymousPassword = "connectome";

        public static string Resolve(string commandLine, string username) =>
            Resolve(commandLine, username, Environment.GetEnvironmentVariable(EnvironmentVariable),
                interactive: !Console.IsInputRedirected, prompt: () => ReadHidden($"Password for {username}: "));

        /// <summary>The testable rule; throws <see cref="MissingPasswordException"/> when a named user has no password and no console.</summary>
        public static string Resolve(string commandLine, string username, string environment, bool interactive, Func<string> prompt)
        {
            if (commandLine is not null)
                return commandLine;
            if (!string.IsNullOrEmpty(environment))
                return environment;
            if (string.IsNullOrEmpty(username) || string.Equals(username, AnonymousUser, StringComparison.OrdinalIgnoreCase))
                return AnonymousPassword;
            if (interactive)
                return prompt();

            throw new MissingPasswordException($"No password for {username}: set {EnvironmentVariable}, or run VikingAU in a console to be asked for it.");
        }

        /// <summary>Reads a line from the console without echoing it.</summary>
        static string ReadHidden(string prompt)
        {
            Console.Write(prompt);
            StringBuilder text = new();
            while (true)
            {
                ConsoleKeyInfo key = Console.ReadKey(intercept: true);
                if (key.Key == ConsoleKey.Enter)
                    break;
                if (key.Key == ConsoleKey.Backspace)
                {
                    if (text.Length > 0)
                        text.Length--;
                    continue;
                }

                if (!char.IsControl(key.KeyChar))
                    text.Append(key.KeyChar);
            }

            Console.WriteLine();
            return text.ToString();
        }
    }
}

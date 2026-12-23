using CommandLine;
using Hamr.Core;

namespace Hamr
{
    /// <summary>
    /// Hamr's command line: the meshing options shared with MonogameTestbed's BajajTest, plus what the window and
    /// the headless run need.
    /// </summary>
    public sealed class HamrOptions : MeshingOptions
    {
        /// <summary>Folder for the COLLADA files and the failed-slice report.</summary>
        [Option('o', "output", Required = false, HelpText = "Output folder for the COLLADA files (.dae) and the failed-slice report", Separator = ' ', Default = null)]
        public string OutputPath { get; set; }

        /// <summary>Mesh, save and exit without opening a window.</summary>
        [Option('q', "quiet", Required = false,
            HelpText = "Mesh and save without opening a window, then exit", Separator = ' ', Default = false)]
        public bool Quiet { get; set; }

        [Option('v', "verbose", Required = false,
            HelpText = "Print additional information to the console", Separator = ' ', Default = false)]
        public bool Verbose { get; set; }

        [Option('l', "log", Required = false,
            HelpText = "Write a log file", Separator = ' ', Default = false)]
        public bool Log { get; set; }

        /// <summary>
        /// Identity name of the volume picked in the window, for viking:// links; null when an endpoint was typed or
        /// came from the command line.
        /// </summary>
        public string VolumeName { get; set; }
    }
}

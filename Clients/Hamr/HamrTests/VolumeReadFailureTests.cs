using Hamr.Core;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using System;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Threading.Tasks;

namespace HamrTests
{
    /// <summary>What the window says when a volume cannot be read, from the errors the real loader throws.</summary>
    [TestClass]
    public class VolumeReadFailureTests
    {
        const string Page = "<html>server page</html>";

        [DataTestMethod]
        [DataRow(401, "does not let Hamr read")]
        [DataRow(403, "does not let Hamr read")]
        [DataRow(404, "no annotations at the address")]
        [DataRow(500, "reported an error (HTTP 500)")]
        [DataRow(200, "something other than annotations")]
        public async Task AServersAnswerIsSaidInPlainWords(int status, string expected)
        {
            using HttpListener server = new();
            string address = $"http://localhost:{FreePort()}/";
            server.Prefixes.Add(address);
            server.Start();
            Task answering = AnswerAsync(server, status);

            await AssertSaysAsync(new Uri(address + "OData/"), expected);

            server.Stop();
            await answering;
        }

        [TestMethod]
        public Task AServerThatCannotBeReachedIsSaidInPlainWords() =>
            AssertSaysAsync(new Uri($"http://localhost:{FreePort()}/OData/"), "could not reach the server");

        [TestMethod]
        public void OtherErrorsAreLeftToTheCaller() =>
            Assert.IsNull(VolumeReadFailure.Message(new InvalidOperationException("x", new ArgumentException("y")), "RC1"));

        /// <summary>A script sees exit code 1 and a sentence, not a crash.</summary>
        [TestMethod]
        [DoNotParallelize] //It redirects the console.
        public async Task ACommandLineRunSaysWhyItStopped()
        {
            System.IO.TextWriter console = Console.Error;
            using System.IO.StringWriter said = new();
            Console.SetError(said);
            int exitCode;
            try
            {
                Hamr.HamrOptions options = new() { EndpointParam = $"http://localhost:{FreePort()}/RC1/OData", StructureIDs = { 180 } };
                Hamr.Program.UseOptions(options);
                exitCode = await Hamr.Program.RunHeadlessAsync(options);
            }
            finally
            {
                Console.SetError(console);
                Hamr.Program.UseOptions(null);
            }

            Assert.AreEqual(1, exitCode);
            StringAssert.Contains(said.ToString(), "could not reach the server of RC1");
        }

        /// <summary>Meshing by ID and searching by label both fail with a message for the person at the window.</summary>
        static async Task AssertSaysAsync(Uri endpoint, string expected)
        {
            MeshingOptions options = new() { EndpointParam = endpoint.ToString(), StructureIDs = { 180 } };
            foreach (Func<Task> read in new Func<Task>[] { () => StructureLoader.LoadAsync(options), () => StructureSearch.LoadLabelsAsync(endpoint) })
            {
                Exception error = null;
                try
                {
                    await read();
                }
                catch (Exception ex)
                {
                    error = ex;
                }

                Assert.IsNotNull(error, "The volume was read.");
                string message = VolumeReadFailure.Message(error, "RC1");
                Assert.IsNotNull(message, error.ToString());
                StringAssert.Contains(message, expected);
                StringAssert.Contains(message, "RC1");
                Assert.IsFalse(message.Contains(Page) || message.Contains("System.") || message.Contains('\n'), message);
            }
        }

        static async Task AnswerAsync(HttpListener server, int status)
        {
            byte[] body = Encoding.UTF8.GetBytes(Page);
            try
            {
                while (true)
                {
                    HttpListenerContext request = await server.GetContextAsync();
                    request.Response.StatusCode = status;
                    request.Response.ContentType = "text/html";
                    request.Response.Close(body, false);
                }
            }
            catch (Exception ex) when (ex is HttpListenerException or ObjectDisposedException)
            {
                //The test is over and stopped the server.
            }
        }

        static int FreePort()
        {
            using TcpListener listener = new(IPAddress.Loopback, 0);
            listener.Start();
            return ((IPEndPoint)listener.LocalEndpoint).Port;
        }
    }
}

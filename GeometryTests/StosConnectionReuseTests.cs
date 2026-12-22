using Geometry.Transforms;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using System;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Xml.Linq;

namespace GeometryTests
{
    /// <summary>Pins that .stos downloads from one server share connections, so a volume load cannot use up the machine's ports.</summary>
    [TestClass]
    public class StosConnectionReuseTests
    {
        [TestMethod]
        [Timeout(60000)]
        public async Task SequentialDownloads_ReuseOneConnection()
        {
            int connections = 0;
            int requests = 0;
            TcpListener listener = new(IPAddress.Loopback, 0);
            listener.Start();
            int port = ((IPEndPoint)listener.LocalEndpoint).Port;

            Task server = Task.Run(async () =>
            {
                while (true)
                {
                    TcpClient connection;
                    try { connection = await listener.AcceptTcpClientAsync(); }
                    catch (Exception e) when (e is ObjectDisposedException or SocketException) { return; } // stopped below
                    Interlocked.Increment(ref connections);
                    _ = AnswerNotFoundAsync(connection);
                }
            });

            async Task AnswerNotFoundAsync(TcpClient connection)
            {
                using (connection)
                {
                    using StreamReader reader = new(connection.GetStream(), Encoding.ASCII);
                    while (await reader.ReadLineAsync() is { } requestLine)
                    {
                        while (await reader.ReadLineAsync() is { Length: > 0 }) { }
                        Interlocked.Increment(ref requests);
                        // A body the caller never reads: the response must still give its connection back.
                        byte[] answer = Encoding.ASCII.GetBytes("HTTP/1.1 404 Not Found\r\nContent-Length: 4\r\n\r\nnone");
                        await connection.GetStream().WriteAsync(answer, 0, answer.Length);
                    }
                }
            }

            const int downloads = 10;
            XElement stos = XElement.Parse("<stos pixelSpacing=\"1\" mappedSection=\"2\" controlSection=\"1\" />");
            for (int i = 0; i < downloads; i++)
                Assert.IsNull(await TransformFactory.ParseStos(new Uri($"http://127.0.0.1:{port}/{i}.stos"), stos, null));

            listener.Stop();
            await server;
            Assert.AreEqual(downloads, requests);
            Assert.AreEqual(1, connections, "each .stos download opened its own connection");
        }
    }
}

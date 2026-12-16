using Microsoft.VisualStudio.TestTools.UnitTesting;
using System;
using System.Net.Http;
using System.Threading.Tasks;
using Viking.Tokens;

namespace WebAnnotationTests
{
    /// <summary>
    /// Pins <see cref="TokenErrorHelper.ToExceptionMessage"/>, which turns sign-in failures into the text shown in the
    /// login window. On .NET Framework an <see cref="HttpRequestException"/> for an unreachable server carries a generic
    /// outer message and the real cause on the inner exception. Only a real timeout says "did not respond in time", and a
    /// <see cref="ServerRequestException"/> names the server that failed (a user overseas was told the identity server
    /// timed out when it had answered every request).
    /// </summary>
    [TestClass]
    public class TokenErrorHelperTests
    {
        private const string CheckNetwork = "Check your network and VPN connection, then try again.";

        /// <summary>The .NET Framework shape of a refused or unreachable connection: generic outer message, cause inside.</summary>
        [TestMethod]
        public void ToExceptionMessage_HttpRequestExceptionWithConnectInner_SaysCouldNotConnectWithCause()
        {
            var ex = new HttpRequestException("An error occurred while sending the request.",
                new Exception("Unable to connect to the remote server"));
            Assert.AreEqual($"Could not connect to the server (Unable to connect to the remote server). {CheckNetwork}",
                TokenErrorHelper.ToExceptionMessage(ex));
        }

        /// <summary>The cause is the innermost exception's, several levels down.</summary>
        [TestMethod]
        public void ToExceptionMessage_ClosedConnection_UsesInnermostCause()
        {
            var ex = new HttpRequestException("An error occurred while sending the request.",
                new Exception("The underlying connection was closed: An unexpected error occurred on a send.",
                    new Exception("Unable to read data from the transport connection: An existing connection was forcibly closed by the remote host.")));
            Assert.AreEqual(
                "Could not connect to the server (Unable to read data from the transport connection: An existing connection was " +
                $"forcibly closed by the remote host). {CheckNetwork}",
                TokenErrorHelper.ToExceptionMessage(ex));
        }

        /// <summary>A TLS failure has no connection keyword in its innermost cause but is still a failed connection.</summary>
        [TestMethod]
        public void ToExceptionMessage_TlsFailure_IsConnectionFailure()
        {
            var ex = new HttpRequestException("An error occurred while sending the request.",
                new Exception("The underlying connection was closed: Could not establish trust relationship for the SSL/TLS secure channel.",
                    new Exception("The remote certificate is invalid according to the validation procedure.")));
            Assert.AreEqual(
                $"Could not connect to the server (The remote certificate is invalid according to the validation procedure). {CheckNetwork}",
                TokenErrorHelper.ToExceptionMessage(ex));
        }

        /// <summary>A generic send failure with no inner cause is still a connection failure.</summary>
        [TestMethod]
        public void ToExceptionMessage_GenericSendFailure_IsConnectionFailure()
        {
            var ex = new HttpRequestException("An error occurred while sending the request.");
            Assert.AreEqual($"Could not connect to the server (An error occurred while sending the request). {CheckNetwork}",
                TokenErrorHelper.ToExceptionMessage(ex));
        }

        /// <summary>An HTTP status failure has no inner exception and keeps its status text.</summary>
        [TestMethod]
        public void ToExceptionMessage_HttpStatusFailure_KeepsStatus()
        {
            const string status = "Response status code does not indicate success: 404 (Not Found).";
            Assert.AreEqual(status, TokenErrorHelper.ToExceptionMessage(new HttpRequestException(status)));
        }

        /// <summary>Message-only connectivity failures (.NET Core style) are connection failures, not timeouts.</summary>
        [TestMethod]
        public void ToExceptionMessage_RefusedConnection_IsNotATimeout()
        {
            var ex = new HttpRequestException("No connection could be made because the target machine actively refused it.");
            Assert.AreEqual(
                $"Could not connect to the server (No connection could be made because the target machine actively refused it). {CheckNetwork}",
                TokenErrorHelper.ToExceptionMessage(ex));
        }

        /// <summary>A canceled request (HttpClient's timeout) and a "timed out" cause are reported as timeouts.</summary>
        [TestMethod]
        public void ToExceptionMessage_Timeouts()
        {
            string expected = $"The server did not respond in time. {CheckNetwork}";
            Assert.AreEqual(expected, TokenErrorHelper.ToExceptionMessage(new TaskCanceledException()));
            Assert.AreEqual(expected, TokenErrorHelper.ToExceptionMessage(new HttpRequestException(
                "An error occurred while sending the request.", new Exception("The operation has timed out."))));
        }

        /// <summary>A <see cref="ServerRequestException"/> names its server in every kind of message.</summary>
        [TestMethod]
        public void ToExceptionMessage_ServerRequestException_NamesTheServer()
        {
            var volumeHost = new Uri("https://volumes.example.edu/RC1/VolumeData.VikingXML");
            var refused = new HttpRequestException("An error occurred while sending the request.",
                new Exception("Unable to connect to the remote server"));

            Assert.AreEqual(
                $"Could not connect to the volume host (volumes.example.edu) (Unable to connect to the remote server). {CheckNetwork}",
                TokenErrorHelper.ToExceptionMessage(ServerRequestException.For("the volume host", volumeHost, refused)));

            Assert.AreEqual(
                $"The identity server (identity.example.edu) did not respond in time. {CheckNetwork}",
                TokenErrorHelper.ToExceptionMessage(ServerRequestException.For(
                    "the identity server", new Uri("https://identity.example.edu:6001/"), new TaskCanceledException())));

            Assert.AreEqual("The volume host (volumes.example.edu): Volume element not found in XML",
                TokenErrorHelper.ToExceptionMessage(ServerRequestException.For(
                    "the volume host", volumeHost, new Exception("Volume element not found in XML"))));
        }

        /// <summary>Other exceptions keep their own message; null gets a generic text.</summary>
        [TestMethod]
        public void ToExceptionMessage_OtherAndNull()
        {
            Assert.AreEqual("bad token", TokenErrorHelper.ToExceptionMessage(new InvalidOperationException("bad token")));
            Assert.AreEqual("An unexpected error occurred.", TokenErrorHelper.ToExceptionMessage(null));
        }
    }
}

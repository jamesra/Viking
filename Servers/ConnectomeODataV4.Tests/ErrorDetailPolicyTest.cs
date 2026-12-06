using Microsoft.VisualStudio.TestTools.UnitTesting;
using System;
using System.Collections.Generic;
using System.Net;
using System.Net.Http;
using System.Web.Http;
using System.Web.Http.Dependencies;

namespace ConnectomeODataV4.Tests
{
    /// <summary>
    /// The Release build (what the public volume apps run) sends no exception details: a failing request answers 500
    /// with no message, type or stack trace from the exception. Only meaningful in Release; run
    /// <c>dotnet test -c Release</c>.
    /// </summary>
    [TestClass]
    public class ErrorDetailPolicyTest
    {
        [TestMethod]
        public void ReleaseErrorRepliesCarryNoExceptionDetail()
        {
#if DEBUG
            Assert.Inconclusive("The Debug build keeps the default error detail policy; run the tests with -c Release.");
#else
            // The test sets Always, as the other tests do, to show that WebApiConfig.Register overrides it in Release.
            HttpConfiguration config = new()
            {
                DependencyResolver = new NoControllers(),
                IncludeErrorDetailPolicy = IncludeErrorDetailPolicy.Always,
            };
            WebApiConfig.Register(config);
            using HttpClient client = new(new HttpServer(config), disposeHandler: true) { BaseAddress = new Uri("http://localhost/") };

            // No resolver entry: Web API cannot construct StructuresController (its constructor needs a context) and throws.
            using HttpResponseMessage response = client.GetAsync("Structures").Result;
            string body = response.Content?.ReadAsStringAsync().Result ?? "";

            Assert.AreEqual(HttpStatusCode.InternalServerError, response.StatusCode, body);
            StringAssert.DoesNotMatch(body, new System.Text.RegularExpressions.Regex("stacktrace|innererror|ExceptionMessage|StackTrace"));
#endif
        }

        /// <summary>Resolves no controller, so every controller with constructor arguments fails to activate.</summary>
        private sealed class NoControllers : IDependencyResolver
        {
            public IDependencyScope BeginScope() => this;
            public object GetService(Type serviceType) => null;
            public IEnumerable<object> GetServices(Type serviceType) => [];
            public void Dispose() { }
        }
    }
}

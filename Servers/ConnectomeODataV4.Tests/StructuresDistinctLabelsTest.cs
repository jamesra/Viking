using ConnectomeDataModel;
using ConnectomeODataV4.Controllers;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Newtonsoft.Json.Linq;
using System;
using System.Collections.Generic;
using System.Data.Entity;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Web.Http;
using System.Web.Http.Dependencies;

namespace ConnectomeODataV4.Tests
{
    /// <summary>
    /// GET Structures/ConnectomeODataV4.DistinctLabels() through the service's own EDM model and routing (an in-memory
    /// <see cref="HttpServer"/>) over in-memory structures. It answered 415 while the action took ODataActionParameters.
    /// </summary>
    [TestClass]
    public class StructuresDistinctLabelsTest
    {
        private static readonly Structure[] Rows =
        [
            new() { ID = 1, TypeID = 1, Label = "CBb5" },
            new() { ID = 2, TypeID = 1, Label = "CBb5" },
            new() { ID = 3, TypeID = 1, Label = "AII" },
            new() { ID = 4, TypeID = 34, Label = null },
        ];

        [TestMethod]
        [DataRow("Structures/ConnectomeODataV4.DistinctLabels()")]
        [DataRow("Structures/ConnectomeODataV4.DistinctLabels")]
        public void GetReturnsEachLabelOnce(string url)
        {
            HttpConfiguration config = new()
            {
                DependencyResolver = new FakeDbResolver(Rows),
                IncludeErrorDetailPolicy = IncludeErrorDetailPolicy.Always, // a failure shows its exception in the assert message
            };
            WebApiConfig.Register(config);
            using HttpClient client = new(new HttpServer(config), disposeHandler: true) { BaseAddress = new Uri("http://localhost/") };

            using HttpResponseMessage response = client.GetAsync(url).Result;
            string body = response.Content?.ReadAsStringAsync().Result;
            Assert.AreEqual(HttpStatusCode.OK, response.StatusCode, body);

            string[] labels = [.. ((JArray)JObject.Parse(body)["value"]).Select(v => (string)v).OrderBy(l => l)];
            CollectionAssert.AreEqual(new[] { null, "AII", "CBb5" }, labels);
        }

        /// <summary>Hands the controller a context whose Structures set is in memory.</summary>
        private sealed class FakeDbResolver(IEnumerable<Structure> rows) : IDependencyResolver
        {
            public IDependencyScope BeginScope() => this;

            public object GetService(Type serviceType) =>
                serviceType == typeof(StructuresController)
                    ? new StructuresController(new FakeEntities(rows), NullLogger<StructuresController>.Instance)
                    : null;

            public IEnumerable<object> GetServices(Type serviceType) => [];

            public void Dispose() { }
        }

        /// <summary>A context that never connects: its connection string is only parsed, never opened.</summary>
        private sealed class FakeEntities(IEnumerable<Structure> rows) : ConnectomeEntities("Data Source=(none);Initial Catalog=none")
        {
            private readonly InMemoryDbSet<Structure> _structures = new(rows);

            public override DbSet<Structure> Structures
            {
                get => _structures;
                set { } // EF assigns its own sets in the base constructor; keep the in-memory one.
            }
        }
    }
}

using ConnectomeDataModel;
using ConnectomeODataV4.Controllers;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Newtonsoft.Json.Linq;
using System;
using System.Collections;
using System.Collections.Generic;
using System.Data.Entity;
using System.Linq;
using System.Linq.Expressions;
using System.Net;
using System.Net.Http;
using System.Web.Http;
using System.Web.Http.Dependencies;

namespace ConnectomeODataV4.Tests
{
    /// <summary>
    /// Sends real OData requests through the service's own EDM model and routing (an in-memory <see cref="HttpServer"/>)
    /// to <see cref="PermittedStructureLinksController"/> over in-memory rows; no database or web host needed.
    /// </summary>
    [TestClass]
    public class PermittedStructureLinksControllerTest
    {
        private static readonly StructureType Cell = new() { ID = 1, Name = "Cell" };
        private static readonly StructureType Synapse = new() { ID = 34, Name = "Ribbon Synapse" };
        private static readonly StructureType Gap = new() { ID = 28, Name = "Gap Junction" };

        private static readonly PermittedStructureLink[] Rows =
        [
            new() { SourceTypeID = 34, TargetTypeID = 35, Bidirectional = false, SourceType = Synapse },
            new() { SourceTypeID = 28, TargetTypeID = 28, Bidirectional = true, SourceType = Gap, TargetType = Gap },
            new() { SourceTypeID = 1, TargetTypeID = 34, Bidirectional = false, SourceType = Cell, TargetType = Synapse },
        ];

        private static HttpClient _client;

        [ClassInitialize]
        public static void StartServer(TestContext _) => _client = StartClient(Rows);

        [ClassCleanup]
        public static void StopServer() => _client?.Dispose();

        /// <summary>The service's own configuration (<see cref="WebApiConfig.Register"/>) in memory, serving <paramref name="rows"/>.</summary>
        private static HttpClient StartClient(IEnumerable<PermittedStructureLink> rows)
        {
            HttpConfiguration config = new()
            {
                DependencyResolver = new FakeDbResolver(rows),
                IncludeErrorDetailPolicy = IncludeErrorDetailPolicy.Always, // a failure shows its exception in the assert message
            };
            WebApiConfig.Register(config);
            return new HttpClient(new HttpServer(config), disposeHandler: true) { BaseAddress = new Uri("http://localhost/") };
        }

        private static JObject GetJson(string relativeUrl, HttpStatusCode expected = HttpStatusCode.OK) =>
            GetJson(_client, relativeUrl, expected);

        private static JObject GetJson(HttpClient client, string relativeUrl, HttpStatusCode expected = HttpStatusCode.OK)
        {
            using HttpResponseMessage response = client.GetAsync(relativeUrl).Result;
            string body = response.Content?.ReadAsStringAsync().Result;
            Assert.AreEqual(expected, response.StatusCode, body);
            return expected == HttpStatusCode.OK ? JObject.Parse(body) : null;
        }

        /// <summary>The set answers with every row, each carrying both key parts and Bidirectional.</summary>
        [TestMethod]
        public void GetSetReturnsEveryRowWithKeysAndBidirectional()
        {
            JArray value = (JArray)GetJson("PermittedStructureLinks")["value"];

            var actual = value.Select(r => ((long)r["SourceTypeID"], (long)r["TargetTypeID"], (bool)r["Bidirectional"]))
                              .OrderBy(t => t).ToArray();
            var expected = Rows.Select(r => (r.SourceTypeID, r.TargetTypeID, r.Bidirectional)).OrderBy(t => t).ToArray();
            CollectionAssert.AreEqual(expected, actual);
        }

        /// <summary><c>$count=true</c> reports the row count, and <c>$filter</c> is applied before counting.</summary>
        [TestMethod]
        public void CountAndFilterAreSupported()
        {
            Assert.AreEqual(Rows.Length, (long)GetJson("PermittedStructureLinks?$count=true")["@odata.count"]);

            JObject filtered = GetJson("PermittedStructureLinks?$count=true&$filter=Bidirectional eq true");
            Assert.AreEqual(1L, (long)filtered["@odata.count"]);
            Assert.AreEqual(28L, (long)filtered["value"][0]["SourceTypeID"]);
        }

        /// <summary>The composite key picks one row; a pair with no row answers 404.</summary>
        [TestMethod]
        public void GetByCompositeKeyReturnsOneRowOrNotFound()
        {
            JObject row = GetJson("PermittedStructureLinks(SourceTypeID=1,TargetTypeID=34)");
            Assert.AreEqual(1L, (long)row["SourceTypeID"]);
            Assert.AreEqual(34L, (long)row["TargetTypeID"]);

            // The reverse pair is a different key, not the same row.
            GetJson("PermittedStructureLinks(SourceTypeID=34,TargetTypeID=1)", HttpStatusCode.NotFound);
            // Both key parts must match the same row: source 28 and target 34 each appear, but never together.
            GetJson("PermittedStructureLinks(SourceTypeID=28,TargetTypeID=34)", HttpStatusCode.NotFound);
        }

        /// <summary>The set is paged at <see cref="WebApiConfig.PageSize"/> rows like the other sets, with a next link.</summary>
        [TestMethod]
        public void LargeSetIsPagedAtPageSize()
        {
            PermittedStructureLink[] many = [.. Enumerable.Range(1, WebApiConfig.PageSize + 1)
                                                         .Select(i => new PermittedStructureLink { SourceTypeID = i, TargetTypeID = 1 })];
            using HttpClient client = StartClient(many);

            JObject page = GetJson(client, "PermittedStructureLinks?$count=true");
            Assert.AreEqual(WebApiConfig.PageSize, ((JArray)page["value"]).Count);
            Assert.AreEqual(many.Length, (long)page["@odata.count"]);
            Assert.IsNotNull(page["@odata.nextLink"]);
        }

        /// <summary>The navigation properties name the source and target types of the keyed row.</summary>
        [TestMethod]
        public void SourceAndTargetTypeNavigate()
        {
            Assert.AreEqual("Cell", (string)GetJson("PermittedStructureLinks(SourceTypeID=1,TargetTypeID=34)/SourceType")["Name"]);
            Assert.AreEqual("Ribbon Synapse", (string)GetJson("PermittedStructureLinks(SourceTypeID=1,TargetTypeID=34)/TargetType")["Name"]);
        }

        /// <summary>The set is read-only: a POST is not routed to any action.</summary>
        [TestMethod]
        public void PostIsNotSupported()
        {
            using StringContent content = new("{\"SourceTypeID\":5,\"TargetTypeID\":6,\"Bidirectional\":false}",
                                              System.Text.Encoding.UTF8, "application/json");
            using HttpResponseMessage response = _client.PostAsync("PermittedStructureLinks", content).Result;
            Assert.IsFalse(response.IsSuccessStatusCode, response.StatusCode.ToString());
        }

        /// <summary>The keyed row is read-only too: PUT, PATCH and DELETE are not routed to any action, and the row stays.</summary>
        [TestMethod]
        [DataRow("PUT")]
        [DataRow("PATCH")]
        [DataRow("DELETE")]
        public void WriteVerbOnKeyedRowIsNotSupported(string verb)
        {
            const string url = "PermittedStructureLinks(SourceTypeID=1,TargetTypeID=34)";
            using HttpRequestMessage request = new(new HttpMethod(verb), url);
            if (verb != "DELETE")
                request.Content = new StringContent("{\"Bidirectional\":true}", System.Text.Encoding.UTF8, "application/json");

            using HttpResponseMessage response = _client.SendAsync(request).Result;
            Assert.IsFalse(response.IsSuccessStatusCode, response.StatusCode.ToString());
            Assert.IsFalse((bool)GetJson(url)["Bidirectional"]);
        }

        /// <summary>Hands the controller a context whose PermittedStructureLink set is in memory.</summary>
        private sealed class FakeDbResolver(IEnumerable<PermittedStructureLink> rows) : IDependencyResolver
        {
            public IDependencyScope BeginScope() => this;

            public object GetService(Type serviceType) =>
                serviceType == typeof(PermittedStructureLinksController)
                    ? new PermittedStructureLinksController(new FakeEntities(rows), NullLogger<PermittedStructureLinksController>.Instance)
                    : null;

            public IEnumerable<object> GetServices(Type serviceType) => [];

            public void Dispose() { }
        }

        /// <summary>A context that never connects: its connection string is only parsed, never opened.</summary>
        private sealed class FakeEntities(IEnumerable<PermittedStructureLink> rows) : ConnectomeEntities("Data Source=(none);Initial Catalog=none")
        {
            private readonly InMemoryDbSet<PermittedStructureLink> _links = new(rows);

            public override DbSet<PermittedStructureLink> PermittedStructureLink
            {
                get => _links;
                set { } // EF assigns its own sets in the base constructor; keep the in-memory one.
            }
        }

        /// <summary>EF6 test double: a <see cref="DbSet{T}"/> that queries a list with LINQ to Objects.</summary>
        private sealed class InMemoryDbSet<T>(IEnumerable<T> rows) : DbSet<T>, IQueryable<T> where T : class
        {
            private readonly IQueryable<T> _rows = rows.ToList().AsQueryable();

            Type IQueryable.ElementType => _rows.ElementType;
            Expression IQueryable.Expression => _rows.Expression;
            IQueryProvider IQueryable.Provider => _rows.Provider;
            IEnumerator<T> IEnumerable<T>.GetEnumerator() => _rows.GetEnumerator();
            IEnumerator IEnumerable.GetEnumerator() => _rows.GetEnumerator();
        }
    }
}

using System.Text;
using DataExport.Controllers;
using Microsoft.Extensions.Primitives;

namespace DataExport.Tests;

[TestClass]
public class RequestVariablesTest
{
    /// <summary>
    /// OData queries are not resolved yet. They must be refused with 501: returning no IDs made the caller export
    /// the whole volume instead of the subset the query asked for.
    /// </summary>
    [TestMethod]
    public async Task TestODataQueryParametersAsync()
    {
        Uri endpoint = new("http://webdev.connectomes.utah.edu/RC1Test/OData", UriKind.Absolute);

        IdRequestException ex = await Assert.ThrowsExactlyAsync<IdRequestException>(
            () => RequestVariables.GetIDsFromQueryAsync(endpoint, "Structures?$filter=ID eq 180"));

        Assert.AreEqual(StatusCodes.Status501NotImplemented, ex.StatusCode);
    }

    /// <inheritdoc cref="TestODataQueryParametersAsync"/>
    [TestMethod]
    [DataRow("Network(IDs=[172]Hops=0)")]
    [DataRow("Structures?$filter=ID eq 180")]
    public void TestODataQueryParameters(string query)
    {
        Uri endpoint = new("http://webdev.connectomes.utah.edu/RC1Test/OData", UriKind.Absolute);

        IdRequestException ex = Assert.ThrowsExactly<IdRequestException>(() => RequestVariables.GetIDsFromQuery(endpoint, query));

        Assert.AreEqual(StatusCodes.Status501NotImplemented, ex.StatusCode);
    }

    /// <summary>The 501 names the rejected text, cut to 32 characters, and says how to send IDs instead.</summary>
    [TestMethod]
    [DataRow(31, false)]
    [DataRow(32, false)]
    [DataRow(33, true)]
    public void QueryNotSupportedMessageNamesTheQuery(int length, bool truncated)
    {
        Uri endpoint = new("http://localhost/OData", UriKind.Absolute);
        string query = "Structures?$filter=" + new string('x', length - "Structures?$filter=".Length);

        IdRequestException ex = Assert.ThrowsExactly<IdRequestException>(() => RequestVariables.GetIDsFromQuery(endpoint, query));

        StringAssert.Contains(ex.Message, truncated ? $"'{query[..32]}...'" : $"'{query}'");
        StringAssert.Contains(ex.Message, "semicolons, commas or newlines");
    }

    [TestMethod]
    public void OutOfRangeIdMessageNamesTheId()
    {
        Uri endpoint = new("http://localhost/OData", UriKind.Absolute);

        IdRequestException ex = Assert.ThrowsExactly<IdRequestException>(() => RequestVariables.ParseIDString("180;-5", endpoint));

        StringAssert.Contains(ex.Message, "'-5' is not a valid structure ID");
    }

    /// <summary>
    /// A filter the server cannot apply is a 501, not a silent whole-volume export: <c>query</c>, <c>$query</c>,
    /// and an ID entry that is not a number all need an OData query.
    /// </summary>
    [TestMethod]
    [DataRow("query", "Structures?$filter=TypeID eq 1")]
    [DataRow("$query", "Structures?$filter=TypeID eq 1")]
    [DataRow("id", "180;Structures")]
    [DataRow("ids", "abc")]
    [DataRow("ids", "180 476")]
    public void QueryDataThatNeedsODataIsRefusedWith501(string parameter, string value)
    {
        Uri endpoint = new("http://localhost/OData", UriKind.Absolute);
        QueryCollection query = new(new Dictionary<string, StringValues> { { parameter, value } });

        IdRequestException ex = Assert.ThrowsExactly<IdRequestException>(() => RequestVariables.GetIDsFromQueryData(query, endpoint));

        Assert.AreEqual(StatusCodes.Status501NotImplemented, ex.StatusCode);
    }

    /// <summary>
    /// The export help page documents comma-separated IDs, and a repeated parameter arrives comma-joined; blank
    /// entries such as a CRLF file's empty lines are skipped rather than refused.
    /// </summary>
    [TestMethod]
    [DataRow("180,476,514")]
    [DataRow("180, 476 ;514")]
    [DataRow("180\r\n476\r\n\r\n514\r\n")]
    [DataRow(" ;180;\t;476,,514; ")]
    public void ParseIDStringAcceptsCommasAndSkipsBlankEntries(string text)
    {
        Uri endpoint = new("http://localhost/OData", UriKind.Absolute);

        ICollection<long> ids = RequestVariables.ParseIDString(text, endpoint);

        CollectionAssert.AreEqual(new long[] { 180, 476, 514 }, ids.ToArray());
    }

    [TestMethod]
    public void RepeatedIdParameterIsParsed()
    {
        Uri endpoint = new("http://localhost/OData", UriKind.Absolute);
        QueryCollection query = new(new Dictionary<string, StringValues> { { "id", new StringValues(["476", "180"]) } });

        ICollection<long> ids = RequestVariables.GetIDsFromQueryData(query, endpoint);

        CollectionAssert.AreEqual(new long[] { 180, 476 }, ids.ToArray());
    }

    private static HttpRequest PostedIds(string body, string queryString = "")
    {
        byte[] bytes = Encoding.UTF8.GetBytes(body);
        DefaultHttpContext context = new();
        context.Request.ContentType = "text/plain";
        context.Request.Body = new MemoryStream(bytes);
        context.Request.ContentLength = bytes.Length;
        context.Request.QueryString = new QueryString(queryString);
        return context.Request;
    }

    /// <summary>
    /// A posted entry that is not a number is refused with 501, alone or beside valid IDs. Before, the mixed body
    /// exported only its numeric IDs, and a body with no number at all was a 400.
    /// </summary>
    [TestMethod]
    [DataRow("abc")]
    [DataRow("180\nabc")]
    [DataRow("180\r\nStructures?$filter=TypeID eq 1\r\n476\r\n")]
    public async Task PostedEntryThatNeedsODataIsRefusedWith501(string body)
    {
        Uri endpoint = new("http://localhost/OData", UriKind.Absolute);

        IdRequestException ex = await Assert.ThrowsExactlyAsync<IdRequestException>(
            () => RequestVariables.GetIDsFromRequestAsync(PostedIds(body), endpoint));

        Assert.AreEqual(StatusCodes.Status501NotImplemented, ex.StatusCode);
    }

    /// <summary>Body IDs take the same separators as the query string and are merged with the query's IDs.</summary>
    [TestMethod]
    public async Task PostedIdsAreMergedWithQueryIds()
    {
        Uri endpoint = new("http://localhost/OData", UriKind.Absolute);

        ICollection<long> ids = await RequestVariables.GetIDsFromRequestAsync(
            PostedIds("514\r\n\r\n180,476\r\n", "?id=7;180"), endpoint);

        CollectionAssert.AreEqual(new long[] { 7, 180, 476, 514 }, ids.ToArray());
    }

    /// <summary>
    /// A body of separators alone names no structure. It is a 400 that lists the separators, not a whole-volume
    /// export, even when the query string names IDs.
    /// </summary>
    [TestMethod]
    [DataRow("")]
    [DataRow("?id=180")]
    public async Task PostedBodyWithoutIdsIsRefusedWith400(string queryString)
    {
        Uri endpoint = new("http://localhost/OData", UriKind.Absolute);

        IdRequestException ex = await Assert.ThrowsExactlyAsync<IdRequestException>(
            () => RequestVariables.GetIDsFromRequestAsync(PostedIds(";,\r\n;", queryString), endpoint));

        Assert.AreEqual(StatusCodes.Status400BadRequest, ex.StatusCode);
        StringAssert.Contains(ex.Message, "No structure IDs could be read from the request body");
        StringAssert.Contains(ex.Message, "semicolons, commas or newlines");
    }

    /// <summary>Exactly <see cref="RequestBodyIds.MaxIdCount"/> distinct IDs, spread across the query string so the
    /// list does not also have to fit inside <see cref="RequestBodyIds.MaxBodyBytes"/>, is accepted.</summary>
    [TestMethod]
    public async Task GetIDsFromRequestAsync_AcceptsExactlyMaxIdCount()
    {
        Uri endpoint = new("http://localhost/OData", UriKind.Absolute);
        string queryString = "?ids=" + string.Join(",", Enumerable.Range(0, RequestBodyIds.MaxIdCount));

        ICollection<long> ids = await RequestVariables.GetIDsFromRequestAsync(PostedIds("", queryString), endpoint);

        Assert.AreEqual(RequestBodyIds.MaxIdCount, ids.Count);
    }

    /// <summary>One more than <see cref="RequestBodyIds.MaxIdCount"/> is refused with 400, naming both the
    /// request's actual count and the limit.</summary>
    [TestMethod]
    public async Task GetIDsFromRequestAsync_RejectsMaxIdCountPlusOne()
    {
        Uri endpoint = new("http://localhost/OData", UriKind.Absolute);
        string queryString = "?ids=" + string.Join(",", Enumerable.Range(0, RequestBodyIds.MaxIdCount + 1));

        IdRequestException ex = await Assert.ThrowsExactlyAsync<IdRequestException>(
            () => RequestVariables.GetIDsFromRequestAsync(PostedIds("", queryString), endpoint));

        Assert.AreEqual(StatusCodes.Status400BadRequest, ex.StatusCode);
        StringAssert.Contains(ex.Message, (RequestBodyIds.MaxIdCount + 1).ToString());
        StringAssert.Contains(ex.Message, RequestBodyIds.MaxIdCount.ToString());
    }

    /// <summary>An ID named in both the query string and the body counts once toward the limit, because both
    /// sources merge into one <see cref="SortedSet{T}"/>: a request whose raw term count exceeds
    /// <see cref="RequestBodyIds.MaxIdCount"/> but whose distinct count does not is still accepted.</summary>
    [TestMethod]
    public async Task GetIDsFromRequestAsync_DedupesAcrossQueryAndBodyAtTheLimit()
    {
        Uri endpoint = new("http://localhost/OData", UriKind.Absolute);
        string queryString = "?ids=" + string.Join(",", Enumerable.Range(0, RequestBodyIds.MaxIdCount));

        ICollection<long> ids = await RequestVariables.GetIDsFromRequestAsync(PostedIds("0;1;2", queryString), endpoint);

        Assert.AreEqual(RequestBodyIds.MaxIdCount, ids.Count);
    }

    [TestMethod]
    public void TestRequestParametersForODataQueries()
    {
        DefaultHttpContext context = new();
        Uri endpoint = new("http://webdev.connectomes.utah.edu/RC1Test/OData", UriKind.Absolute);

        // Set up query parameters for DefaultHttpContext (use semicolon as separator)
        QueryCollection query = new(new Dictionary<string, StringValues> { { "id", "180;476" } });
        context.Request.QueryString = new QueryString("?id=180;476");
        context.Request.Query = query;

        ICollection<long> ids = RequestVariables.GetIDsFromQueryData(context.Request.Query, endpoint);

        // The current implementation should parse both 180 and 476
        Assert.AreEqual(2, ids.Count);
        Assert.IsTrue(ids.Contains(180));
        Assert.IsTrue(ids.Contains(476));
    }

    /// <summary>A negative or Int64-overflowing ID is a 400 for the caller, not an unhandled OverflowException.</summary>
    [TestMethod]
    [DataRow("-5")]
    [DataRow("180;-1")]
    [DataRow("9223372036854775808")]
    [DataRow("99999999999999999999999")]
    public void ParseIDStringRejectsOutOfRangeIdsWith400(string text)
    {
        Uri endpoint = new("http://localhost/OData", UriKind.Absolute);

        IdRequestException ex = Assert.ThrowsExactly<IdRequestException>(() => RequestVariables.ParseIDString(text, endpoint));

        Assert.AreEqual(StatusCodes.Status400BadRequest, ex.StatusCode);
    }

    /// <summary>The largest valid ID and ordinary lists still parse.</summary>
    [TestMethod]
    public void ParseIDStringAcceptsLargestInt64()
    {
        Uri endpoint = new("http://localhost/OData", UriKind.Absolute);

        ICollection<long> ids = RequestVariables.ParseIDString("9223372036854775807;7\n8", endpoint);

        CollectionAssert.AreEqual(new long[] { long.MaxValue, 7, 8 }, ids.ToArray());
    }

    /// <summary>Missing, malformed and negative hops fall back to 1; huge values cap at Int32.MaxValue.</summary>
    [TestMethod]
    [DataRow(null, 1u)]
    [DataRow("abc", 1u)]
    [DataRow("-1", 1u)]
    [DataRow("0", 0u)]
    [DataRow("3", 3u)]
    [DataRow("3000000000", 2147483647u)]
    public void GetNumHopsParsesAndCaps(string? value, uint expected)
    {
        Dictionary<string, StringValues> values = [];
        if (value is not null)
        {
            values["hops"] = value;
        }

        uint hops = RequestVariables.GetNumHops(new Microsoft.AspNetCore.Http.QueryCollection(values));

        Assert.AreEqual(expected, hops);
        Assert.IsTrue((int)hops >= 0);
    }
}

using System;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Web.Http.Controllers;
using System.Web.Http.Filters;

namespace ConnectomeODataV4
{
    /// <summary>
    /// Answers 400 to a query that combines $apply with $select. Web API OData (Microsoft.AspNet.OData 7) cannot
    /// project an aggregated result: the SelectExpandBinder fails with ArgumentNullException ("property") and the
    /// client got a 500. groupby already names the returned properties, so $select adds nothing.
    /// </summary>
    public sealed class RejectSelectWithApplyFilter : ActionFilterAttribute
    {
        public const string Message =
            "$select cannot be combined with $apply: groupby((...)) already names the properties returned. Remove $select.";

        public override void OnActionExecuting(HttpActionContext actionContext)
        {
            if (HasBoth(actionContext.Request.RequestUri))
                actionContext.Response = actionContext.Request.CreateErrorResponse(HttpStatusCode.BadRequest, Message);
        }

        /// <summary>True when the query string has both $apply and $select (names compared without case).</summary>
        public static bool HasBoth(Uri uri)
        {
            var names = uri.Query.TrimStart('?')
                .Split(new[] { '&' }, StringSplitOptions.RemoveEmptyEntries)
                .Select(p => Uri.UnescapeDataString(p.Split('=')[0]).Trim())
                .ToList();
            return names.Any(n => string.Equals(n, "$apply", StringComparison.OrdinalIgnoreCase)) &&
                   names.Any(n => string.Equals(n, "$select", StringComparison.OrdinalIgnoreCase));
        }
    }
}

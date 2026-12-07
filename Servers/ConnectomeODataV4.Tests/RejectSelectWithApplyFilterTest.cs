using System;
using System.Net;
using System.Net.Http;
using System.Web.Http;
using System.Web.Http.Controllers;
using ConnectomeODataV4;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace ConnectomeODataV4.Tests
{
    /// <summary>$apply with $select answers 400 instead of the library's 500 (ArgumentNullException).</summary>
    [TestClass]
    public class RejectSelectWithApplyFilterTest
    {
        private static HttpResponseMessage Run(string url)
        {
            var request = new HttpRequestMessage(HttpMethod.Get, url);
            request.SetConfiguration(new HttpConfiguration());
            var context = new HttpActionContext { ControllerContext = new HttpControllerContext { Request = request } };
            new RejectSelectWithApplyFilter().OnActionExecuting(context);
            return context.Response;
        }

        [TestMethod]
        public void ApplyWithSelect_Is400()
        {
            var response = Run("https://x/RC1/OData/Structures(180)/Locations?$apply=groupby((Z))&$select=Z");
            Assert.IsNotNull(response);
            Assert.AreEqual(HttpStatusCode.BadRequest, response.StatusCode);
        }

        [TestMethod]
        public void EncodedNames_AreRecognised()
        {
            Assert.IsTrue(RejectSelectWithApplyFilter.HasBoth(new Uri("https://x/L?%24apply=groupby((Z))&%24select=Z")));
        }

        [TestMethod]
        public void ApplyOrSelectAlone_PassesThrough()
        {
            Assert.IsNull(Run("https://x/L?$apply=groupby((Z))"));
            Assert.IsNull(Run("https://x/L?$select=ID&$filter=Z eq 1"));
        }
    }
}

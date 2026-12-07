using System.Linq;
using System.Reflection;
using Microsoft.AspNetCore.Mvc.Routing;
using Viking.Identity.Server.Standalone.Controllers;
using Xunit;

namespace TestIdentityModel
{
    /// <summary>The issuer's error page, which UseExceptionHandler re-executes failed requests against.</summary>
    public class IdentityErrorPageTests
    {
        [Fact]
        public void ErrorAction_AcceptsEveryMethod()
        {
            // The exception handler keeps the failed request's method: a GET-only action answers a failed POST with 405.
            var error = typeof(HomeController).GetMethod(nameof(HomeController.Error));
            Assert.NotNull(error);
            Assert.Empty(error.GetCustomAttributes<HttpMethodAttribute>(inherit: true).ToList());
        }
    }
}

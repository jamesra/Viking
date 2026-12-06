using System;
using System.Collections.Generic;
using System.Linq;
using Duende.IdentityServer;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace DevTest.Controllers
{
    /// <summary>
    /// Test-only stand-in for the Identity WebApi's Permissions routes
    /// (Viking.Identity.Server.WebApi/Controllers/PermissionsController.cs) that Viking and VikingAU call after sign-in
    /// (Viking.Tokens IdentityApiHelper). Every signed-in test user holds <see cref="Config.TestVolumePermissions"/> on
    /// <see cref="Config.TestVolumeName"/> and nothing else. Served under /webapi/, the real server's path layout, because
    /// the clients rewrite an IdentityApi URL on the issuer's host and port to port 6001 unless its path starts with
    /// /webapi (Clients/Common/IdentityEndpoints.cs).
    /// The caller authenticates with an access token this server issued that carries Viking.Annotation (Startup).
    /// </summary>
    [ApiController]
    [Route("webapi/Permissions")]
    [Authorize(Policy = Startup.PermissionsPolicy)]
    public class PermissionsController : ControllerBase
    {
        const long TestVolumeId = 1;

        /// <summary>The caller's rights on one resource (volume / annotation server) by scope name; 404 for any other name.</summary>
        [HttpGet("resource/{resourceId}")]
        public ActionResult<List<string>> UserPermissions(string resourceId)
        {
            if (!HasUser())
                return Unauthorized();

            if (!string.Equals(resourceId, Config.TestVolumeName, StringComparison.OrdinalIgnoreCase))
                return NotFound();

            return Config.TestVolumePermissions.ToList();
        }

        /// <summary>
        /// The annotation contexts the caller can open, keyed by id, in the real response's shape. The test volume is its own
        /// annotation server; no endpoints are given, so the clients take the annotation URL from the VikingXML.
        /// </summary>
        [HttpGet("AccessibleAnnotationContexts")]
        [HttpGet("AccessibleVolumes")]
        public ActionResult<Dictionary<long, object>> UserAccessibleAnnotationContexts()
        {
            if (!HasUser())
                return Unauthorized();

            return new Dictionary<long, object>
            {
                [TestVolumeId] = new
                {
                    Id = TestVolumeId,
                    Name = Config.TestVolumeName,
                    Description = "Local annotation test stack (AnnotationTest database)",
                    AnnotationServerName = Config.TestVolumeName,
                    permissions = Config.TestVolumePermissions
                }
            };
        }

        /// <summary>
        /// The volume picker's tree (real route: WebApi UserAccessibleVolumeTree, same shape): one organization holding
        /// the test volume, whose Endpoint metadata is the VikingXML this server serves (<see cref="VolumeXml"/>).
        /// </summary>
        [HttpGet("UserAccessibleVolumeTree")]
        public ActionResult<List<object>> UserAccessibleVolumeTree()
        {
            if (!HasUser())
                return Unauthorized();

            const long organizationId = 1;
            var volumeXmlUrl = $"{Request.Scheme}://{Request.Host}/{VolumeXmlRoute}";
            return new List<object>
            {
                new
                {
                    Id = organizationId,
                    Name = "Local test stack",
                    ParentId = (long?)null,
                    ResourceType = "OrganizationalUnit",
                    Volumes = new[]
                    {
                        new
                        {
                            Id = TestVolumeId,
                            Name = Config.TestVolumeName,
                            ResourceType = "Volume",
                            Permissions = Config.TestVolumePermissions,
                            ParentId = (long?)organizationId,
                            Metadata = new Dictionary<string, object>
                            {
                                ["Endpoint"] = volumeXmlUrl,
                                ["Description"] = "Local annotation test stack (AnnotationTest database)",
                                ["AnnotationDatabaseName"] = Config.TestVolumeName
                            }
                        }
                    },
                    Children = Array.Empty<object>()
                }
            };
        }

        const string VolumeXmlRoute = "volumes/AnnotationTest.VikingXML";

        /// <summary>The test volume's VikingXML (AnnotationTest.VikingXML, copied next to the app). Public, like a real volume file.</summary>
        [AllowAnonymous]
        [HttpGet("/" + VolumeXmlRoute)]
        public IActionResult VolumeXml()
            => PhysicalFile(System.IO.Path.Combine(AppContext.BaseDirectory, "AnnotationTest.VikingXML"), "application/xml");

        /// <summary>No segmentation services on the test stack.</summary>
        [HttpGet("AccessibleSegmentationServices")]
        public ActionResult<Dictionary<long, object>> UserAccessibleSegmentationServices()
        {
            if (!HasUser())
                return Unauthorized();

            return new Dictionary<long, object>();
        }

        /// <summary>A user token, not a client-credentials one: the real routes answer 401 when no user is found.</summary>
        bool HasUser() => !string.IsNullOrEmpty(User.FindFirst("sub")?.Value);
    }
}

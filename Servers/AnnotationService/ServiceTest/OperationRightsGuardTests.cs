using System;
using System.Collections.Generic;
using System.Linq;
using System.Security.Permissions;
using System.ServiceModel;
using Annotation;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace ServiceTest
{
    /// <summary>
    /// Every WCF operation of <see cref="AnnotateService"/> checks the caller's rights: a
    /// <see cref="PrincipalPermissionAttribute"/> on the implementing method, or a Demand in its body (listed below by
    /// name). A new operation without either reads or writes with no rights check (Viking Server audit, 2026-12-07:
    /// GetNetworkedStructures had none).
    /// </summary>
    [TestClass]
    public class OperationRightsGuardTests
    {
        /// <summary>
        /// Operations whose rights depend on the request (who owns the row, what changed), so they call
        /// <c>new PrincipalPermission(...).Demand()</c> or a <c>Demand*</c> helper in the body instead of an attribute.
        /// </summary>
        private static readonly HashSet<string> DemandInBody = new HashSet<string>(StringComparer.Ordinal)
        {
            // DemandWritePermissions() first thing in the body.
            "CreateStructureType", "UpdateStructureTypes", "CreateStructure", "CreateStructureLink", "UpdateStructures",
            "UpdateStructureLinks", "CreateLocation", "Update", "CreateLocationLink", "DeleteLocationLink",
            "AnnotationService.Interfaces.ICredentials.CanWrite",
            // Open on purpose: reports the caller's own roles ("" when not signed in), so a client can tell what it may do.
            "AnnotationService.Interfaces.ICredentials.Roles",
        };

        [TestMethod]
        public void EveryOperationChecksRights()
        {
            Type service = typeof(AnnotateService);
            List<string> unchecked_ = new List<string>();

            foreach (Type contract in service.GetInterfaces().Where(i => i.IsDefined(typeof(ServiceContractAttribute), false)))
            {
                var map = service.GetInterfaceMap(contract);
                for (int i = 0; i < map.InterfaceMethods.Length; i++)
                {
                    if (!map.InterfaceMethods[i].IsDefined(typeof(OperationContractAttribute), false))
                        continue;

                    var target = map.TargetMethods[i];
                    bool attributed = target.GetCustomAttributes(typeof(PrincipalPermissionAttribute), true).Length > 0;
                    if (!attributed && !DemandInBody.Contains(target.Name))
                        unchecked_.Add($"{contract.Name}.{target.Name}");
                }
            }

            Assert.AreEqual(0, unchecked_.Count, "Operations with no rights check: " + string.Join(", ", unchecked_.Distinct()));
        }
    }
}

using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

#pragma warning disable CA1814 // Prefer jagged arrays over multidimensional

namespace Viking.Identity.Data.Migrations
{
    /// <summary>
    /// James, 2026-12-14 (review q001991-q001993): the OrganizationalUnit permission "Domain Expert"; the site-defined
    /// groups "Domain Experts" (-3, stored members) and "Administrators" (-4, derived from the Administrator role); and
    /// the volume registration group renamed from "Capture watcher units". Holders of the Domain Expert role join the
    /// Domain Experts group so they keep the right once the review site asks the Permissions API; the role stays until
    /// then.
    /// </summary>
    public partial class SiteDefinedDomainExpertsAndAdministratorsGroups : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.InsertData(
                table: "Permissions",
                columns: new[] { "PermissionId", "ResourceTypeId", "Description" },
                values: new object[] { "Domain Expert", "OrganizationalUnit", "An individual the AI can turn to for expert guidance on this unit and the units below it; may respond to the AI's questions about them on the review site" });

            migrationBuilder.InsertData(
                table: "Resource",
                columns: new[] { "Id", "Description", "Name", "ParentID", "ResourceTypeId" },
                values: new object[,]
                {
                    { -4L, "Everyone in the site Administrator role. Read-only: members come from the role (User Role Assignments).", "Administrators", null, "Group" },
                    { -3L, "Site-wide domain experts: members are Domain Experts on every organizational unit and may respond to the AI's questions on the review site. Site administrators edit the members.", "Domain Experts", null, "Group" }
                });

            migrationBuilder.Sql(@"
INSERT INTO [UserToGroupAssignments] ([GroupId], [UserId])
SELECT -3, ur.[UserId]
FROM [AspNetUserRoles] ur
JOIN [AspNetRoles] r ON r.[Id] = ur.[RoleId]
WHERE r.[NormalizedName] = N'DOMAIN EXPERT'
  AND NOT EXISTS (SELECT 1 FROM [UserToGroupAssignments] a WHERE a.[GroupId] = -3 AND a.[UserId] = ur.[UserId]);

UPDATE [Resource] SET [Name] = N'Units created by volume registration'
WHERE [ResourceTypeId] = N'Group' AND [ParentID] IS NULL AND [Name] = N'Capture watcher units';");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(@"
UPDATE [Resource] SET [Name] = N'Capture watcher units'
WHERE [ResourceTypeId] = N'Group' AND [ParentID] IS NULL AND [Name] = N'Units created by volume registration';

DELETE FROM [UserToGroupAssignments] WHERE [GroupId] IN (-3, -4);
DELETE FROM [GroupToGroupAssignments] WHERE [ContainerGroupId] IN (-3, -4) OR [MemberGroupId] IN (-3, -4);
DELETE FROM [ResourceToGroupAssignments] WHERE [GroupId] IN (-3, -4) OR [ResourceId] IN (-3, -4);
DELETE FROM [GrantedGroupPermissions] WHERE [GroupId] IN (-3, -4) OR [ResourceId] IN (-3, -4);
DELETE FROM [GrantedUserPermissions] WHERE [ResourceId] IN (-3, -4) OR [PermissionId] = N'Domain Expert';
DELETE FROM [GrantedGroupPermissions] WHERE [PermissionId] = N'Domain Expert';");

            migrationBuilder.DeleteData(
                table: "Permissions",
                keyColumns: new[] { "PermissionId", "ResourceTypeId" },
                keyValues: new object[] { "Domain Expert", "OrganizationalUnit" });

            migrationBuilder.DeleteData(
                table: "Resource",
                keyColumn: "Id",
                keyValue: -4L);

            migrationBuilder.DeleteData(
                table: "Resource",
                keyColumn: "Id",
                keyValue: -3L);
        }
    }
}

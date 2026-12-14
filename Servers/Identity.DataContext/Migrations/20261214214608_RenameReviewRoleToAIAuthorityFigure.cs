using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Viking.Identity.Data.Migrations
{
    /// <summary>
    /// Renames the "Review" role (made by hand on the Roles page; the review site admits its members) to
    /// Special.Roles.AIAuthorityFigure, keeping its Id so every user's assignment stays (James, 2026-12-14). A
    /// database without either role gets the new one, so the management site's checkbox always has a role to set.
    /// Data only: the model does not change.
    /// </summary>
    public partial class RenameReviewRoleToAIAuthorityFigure : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(@"
IF NOT EXISTS (SELECT 1 FROM [AspNetRoles] WHERE [NormalizedName] = N'AI AUTHORITY FIGURE')
BEGIN
    IF EXISTS (SELECT 1 FROM [AspNetRoles] WHERE [NormalizedName] = N'REVIEW')
        UPDATE [AspNetRoles]
        SET [Name] = N'AI Authority Figure', [NormalizedName] = N'AI AUTHORITY FIGURE', [ConcurrencyStamp] = CONVERT(nvarchar(36), NEWID())
        WHERE [NormalizedName] = N'REVIEW';
    ELSE
        INSERT INTO [AspNetRoles] ([Id], [Discriminator], [Name], [NormalizedName], [ConcurrencyStamp])
        VALUES (CONVERT(nvarchar(36), NEWID()), N'ApplicationRole', N'AI Authority Figure', N'AI AUTHORITY FIGURE', CONVERT(nvarchar(36), NEWID()));
END");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(@"
IF NOT EXISTS (SELECT 1 FROM [AspNetRoles] WHERE [NormalizedName] = N'REVIEW')
    UPDATE [AspNetRoles]
    SET [Name] = N'Review', [NormalizedName] = N'REVIEW', [ConcurrencyStamp] = CONVERT(nvarchar(36), NEWID())
    WHERE [NormalizedName] = N'AI AUTHORITY FIGURE';");
        }
    }
}

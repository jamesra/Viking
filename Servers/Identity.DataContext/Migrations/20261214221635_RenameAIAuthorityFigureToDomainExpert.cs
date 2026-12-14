using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Viking.Identity.Data.Migrations
{
    /// <summary>
    /// Renames the "AI Authority Figure" role (the review site's role) to Special.Roles.DomainExpert, keeping its Id so
    /// every user's assignment stays (James, 2026-12-14). A database without either role gets the new one. Data only:
    /// the model does not change.
    /// </summary>
    public partial class RenameAIAuthorityFigureToDomainExpert : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(@"
IF NOT EXISTS (SELECT 1 FROM [AspNetRoles] WHERE [NormalizedName] = N'DOMAIN EXPERT')
BEGIN
    IF EXISTS (SELECT 1 FROM [AspNetRoles] WHERE [NormalizedName] = N'AI AUTHORITY FIGURE')
        UPDATE [AspNetRoles]
        SET [Name] = N'Domain Expert', [NormalizedName] = N'DOMAIN EXPERT', [ConcurrencyStamp] = CONVERT(nvarchar(36), NEWID())
        WHERE [NormalizedName] = N'AI AUTHORITY FIGURE';
    ELSE
        INSERT INTO [AspNetRoles] ([Id], [Discriminator], [Name], [NormalizedName], [ConcurrencyStamp])
        VALUES (CONVERT(nvarchar(36), NEWID()), N'ApplicationRole', N'Domain Expert', N'DOMAIN EXPERT', CONVERT(nvarchar(36), NEWID()));
END");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(@"
IF NOT EXISTS (SELECT 1 FROM [AspNetRoles] WHERE [NormalizedName] = N'AI AUTHORITY FIGURE')
    UPDATE [AspNetRoles]
    SET [Name] = N'AI Authority Figure', [NormalizedName] = N'AI AUTHORITY FIGURE', [ConcurrencyStamp] = CONVERT(nvarchar(36), NEWID())
    WHERE [NormalizedName] = N'DOMAIN EXPERT';");
        }
    }
}

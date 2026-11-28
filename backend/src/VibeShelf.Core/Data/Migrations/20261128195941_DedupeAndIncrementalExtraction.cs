using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace VibeShelf.Core.Data.Migrations
{
    /// <inheritdoc />
    public partial class DedupeAndIncrementalExtraction : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<long>(
                name: "ExtractedAt",
                table: "Comments",
                type: "INTEGER",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "TitleKey",
                table: "Books",
                type: "TEXT",
                nullable: true);

            migrationBuilder.CreateIndex(
                name: "IX_Books_TitleKey",
                table: "Books",
                column: "TitleKey");

            // Comments of posts that are currently extracted count as extracted, so the first incremental
            // run doesn't send every thread again. (A post that got new comments since then has
            // ExtractedAt = NULL, so its comments stay pending.)
            migrationBuilder.Sql("""
                UPDATE "Comments"
                SET "ExtractedAt" = (SELECT "ExtractedAt" FROM "Posts" WHERE "Posts"."Id" = "Comments"."PostId");
                """);

            // Lookup keys used to drop leading articles, so "The Secret History" could be answered with
            // the cached results for "A Secret History". Keys now keep articles; start the cache over.
            migrationBuilder.Sql("""DELETE FROM "BookLookups";""");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_Books_TitleKey",
                table: "Books");

            migrationBuilder.DropColumn(
                name: "ExtractedAt",
                table: "Comments");

            migrationBuilder.DropColumn(
                name: "TitleKey",
                table: "Books");
        }
    }
}

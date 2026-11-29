using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace VibeShelf.Core.Data.Migrations
{
    /// <inheritdoc />
    public partial class AddSearchIndex : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            // Full-text search (SQLite FTS5) over vibes and books, filled from the existing data.
            // The ingest pipeline rebuilds it after every run (SearchIndex.RebuildAsync).
            migrationBuilder.Sql("""
                CREATE VIRTUAL TABLE IF NOT EXISTS "PostSearch" USING fts5(
                title, flair, body, content='', tokenize='porter unicode61 remove_diacritics 2');
                CREATE VIRTUAL TABLE IF NOT EXISTS "BookSearch" USING fts5(
                title, author, content='', tokenize='porter unicode61 remove_diacritics 2');
                """);
            migrationBuilder.Sql("""
                INSERT INTO "PostSearch"("PostSearch") VALUES('delete-all');
                INSERT INTO "PostSearch"(rowid, title, flair, body)
                SELECT p.rowid, p."Title", coalesce(p."Flair", ''),
                coalesce(p."SelfText", '') || ' ' || coalesce(
                (SELECT group_concat(i."Caption", ' ') FROM "PostImages" i WHERE i."PostId" = p."Id" AND i."Caption" IS NOT NULL), '')
                FROM "Posts" p;
                INSERT INTO "BookSearch"("BookSearch") VALUES('delete-all');
                INSERT INTO "BookSearch"(rowid, title, author)
                SELECT b."Id", b."Title", coalesce(b."Author", '')
                FROM "Books" b
                WHERE EXISTS (SELECT 1 FROM "Recommendations" r WHERE r."BookId" = b."Id");
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("""DROP TABLE IF EXISTS "PostSearch"; DROP TABLE IF EXISTS "BookSearch";""");
        }
    }
}

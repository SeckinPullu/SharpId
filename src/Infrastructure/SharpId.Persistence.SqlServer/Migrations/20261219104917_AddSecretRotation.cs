using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace SharpId.Persistence.SqlServer.Migrations
{
    /// <inheritdoc />
    public partial class AddSecretRotation : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "SecretRotations",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false),
                    TargetKeyId = table.Column<string>(type: "nchar(8)", fixedLength: true, maxLength: 8, nullable: false),
                    EntityType = table.Column<string>(type: "nvarchar(128)", maxLength: 128, nullable: true),
                    LastId = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    StartedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                    CompletedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true),
                    CoveredKeyIds = table.Column<string>(type: "nvarchar(512)", maxLength: 512, nullable: true),
                    Version = table.Column<Guid>(type: "uniqueidentifier", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_SecretRotations", x => x.Id);
                });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "SecretRotations");
        }
    }
}

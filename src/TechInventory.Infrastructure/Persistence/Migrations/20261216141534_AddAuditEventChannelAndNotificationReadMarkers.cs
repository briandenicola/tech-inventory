using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace TechInventory.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddAuditEventChannelAndNotificationReadMarkers : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            // Spec 008 §4.1: both columns are nullable. Rows written before this migration
            // have no recorded channel and stay NULL; they never appear in the bell.
            migrationBuilder.AddColumn<string>(
                name: "ApiKeySelector",
                table: "AuditEvents",
                type: "TEXT",
                maxLength: 64,
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "Channel",
                table: "AuditEvents",
                type: "INTEGER",
                nullable: true);

            migrationBuilder.CreateTable(
                name: "NotificationReadMarkers",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "TEXT", nullable: false),
                    PrincipalId = table.Column<string>(type: "TEXT", maxLength: 256, nullable: false, collation: "NOCASE"),
                    LastSeenAt = table.Column<DateTimeOffset>(type: "TEXT", nullable: false),
                    CreatedAt = table.Column<DateTimeOffset>(type: "TEXT", nullable: false),
                    CreatedBy = table.Column<string>(type: "TEXT", maxLength: 256, nullable: true),
                    ModifiedAt = table.Column<DateTimeOffset>(type: "TEXT", nullable: false),
                    ModifiedBy = table.Column<string>(type: "TEXT", maxLength: 256, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_NotificationReadMarkers", x => x.Id);
                });

            // Serves the notification feed (spec 008 §5.1), which filters on exactly these
            // three columns on every bell poll. Without it each poll scans the append-only,
            // never-pruned AuditEvents table.
            migrationBuilder.CreateIndex(
                name: "IX_AuditEvents_Channel_EntityType_Action",
                table: "AuditEvents",
                columns: new[] { "Channel", "EntityType", "Action" });

            // One marker per principal (unique), and the lookup key on every feed request.
            migrationBuilder.CreateIndex(
                name: "IX_NotificationReadMarkers_PrincipalId",
                table: "NotificationReadMarkers",
                column: "PrincipalId",
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "NotificationReadMarkers");

            migrationBuilder.DropIndex(
                name: "IX_AuditEvents_Channel_EntityType_Action",
                table: "AuditEvents");

            migrationBuilder.DropColumn(
                name: "ApiKeySelector",
                table: "AuditEvents");

            migrationBuilder.DropColumn(
                name: "Channel",
                table: "AuditEvents");
        }
    }
}

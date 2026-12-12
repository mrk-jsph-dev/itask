using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace ITask.Api.Migrations
{
    /// <inheritdoc />
    public partial class AddWipDoorways : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            // Each list WIP limit becomes a warn-mode enter doorway whose only requirement is wip.room,
            // owned by the board's earliest Owner. JSON matches AutomationSpec's web-style serialization.
            migrationBuilder.Sql(
                """
                INSERT INTO [AutomationRules] ([Id], [BoardId], [Kind], [Name], [ListId], [Direction], [Mode], [Trigger], [Conditions], [Actions], [Enabled], [CreatedById], [CreatedAt])
                SELECT NEWID(), l.[BoardId], N'Doorway', LEFT(l.[Name] + N' WIP limit', 80), l.[Id], N'Enter', N'Warn',
                       N'{"type":"card.entered","listId":"' + LOWER(CONVERT(nvarchar(36), l.[Id])) + N'"}',
                       N'[{"type":"wip.room","max":' + CONVERT(nvarchar(10), l.[WipLimit]) + N'}]',
                       N'[]', 1, firstOwner.[UserId], SYSDATETIMEOFFSET()
                FROM [Lists] l
                CROSS APPLY (
                    SELECT TOP 1 m.[UserId] FROM [BoardMembers] m
                    WHERE m.[BoardId] = l.[BoardId] AND m.[Role] = N'Owner'
                    ORDER BY m.[JoinedAt]
                ) firstOwner
                WHERE l.[WipLimit] BETWEEN 1 AND 999;
                """);

            migrationBuilder.DropColumn(
                name: "WipLimit",
                table: "Lists");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<int>(
                name: "WipLimit",
                table: "Lists",
                type: "int",
                nullable: true);

            migrationBuilder.Sql(
                """
                UPDATE l SET [WipLimit] = TRY_CONVERT(int, JSON_VALUE(r.[Conditions], '$[0].max'))
                FROM [Lists] l
                JOIN [AutomationRules] r ON r.[ListId] = l.[Id] AND r.[Kind] = N'Doorway' AND JSON_VALUE(r.[Conditions], '$[0].type') = N'wip.room';

                DELETE FROM [AutomationRules] WHERE [Kind] = N'Doorway' AND JSON_VALUE([Conditions], '$[0].type') = N'wip.room';
                """);
        }
    }
}

using ITask.Api.Common.Activity;
using ITask.Api.Common.Auth;
using ITask.Api.Common.Automations;
using ITask.Api.Common.Cards;
using ITask.Api.Common.Endpoints;
using ITask.Api.Common.Persistence;
using ITask.Api.Domain;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.EntityFrameworkCore;

namespace ITask.Api.Features.Lists.RemoveWipLimit;

/// <summary>Removes a list's WIP limit. Editor or above; idempotent (204 when there is none).</summary>
public static class RemoveWipLimit
{
    internal sealed class Endpoint : IEndpoint
    {
        public void Map(IEndpointRouteBuilder app) =>
            app.MapDelete("/boards/{boardId:guid}/lists/{listId:guid}/wip-limit", Handle)
                .WithTags("Lists")
                .RequireAuthorization();

        private static async Task<Results<NoContent, ProblemHttpResult>> Handle(
            Guid boardId, Guid listId, AppDbContext db, IBoardAccess access, IActivityRecorder activity, CancellationToken ct)
        {
            if (await AutomationGuard.CheckAsync(boardId, BoardRole.Editor, true, db, access, ct) is { } denied)
            {
                return denied;
            }

            if (!await db.Lists.AnyAsync(l => l.Id == listId && l.BoardId == boardId, ct))
            {
                return CardGuard.NotFound();
            }

            if (await WipLimits.FindAsync(db, boardId, listId, ct) is { } rule)
            {
                db.AutomationRules.Remove(rule);
                activity.Record(ActivityTypes.AutomationDeleted, boardId, null, new { rule = rule.Name, kind = rule.Kind.ToString() });
                await db.SaveChangesAsync(ct);
            }

            return TypedResults.NoContent();
        }
    }
}

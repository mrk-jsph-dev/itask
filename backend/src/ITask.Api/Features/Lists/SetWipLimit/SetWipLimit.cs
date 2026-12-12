using FluentValidation;
using ITask.Api.Common.Activity;
using ITask.Api.Common.Auth;
using ITask.Api.Common.Automations;
using ITask.Api.Common.Cards;
using ITask.Api.Common.Endpoints;
using ITask.Api.Common.Persistence;
using ITask.Api.Common.Validation;
using ITask.Api.Domain;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.EntityFrameworkCore;

namespace ITask.Api.Features.Lists.SetWipLimit;

/// <summary>
/// Sets a list's WIP limit: an enter doorway that warns or blocks once the list holds
/// <c>Max</c> open cards. Editor or above. Creates the doorway or updates (and re-enables) the existing one.
/// </summary>
public static class SetWipLimit
{
    public sealed record Request(int Max, DoorwayMode Mode);

    public sealed class Validator : AbstractValidator<Request>
    {
        public Validator()
        {
            RuleFor(r => r.Max).InclusiveBetween(1, AutomationCatalog.MaxWipLimit);
            RuleFor(r => r.Mode).IsInEnum()
                .Must(m => m is DoorwayMode.Warn or DoorwayMode.Block)
                .WithMessage("A WIP limit can warn or block.");
        }
    }

    internal sealed class Endpoint : IEndpoint
    {
        public void Map(IEndpointRouteBuilder app) =>
            app.MapPut("/boards/{boardId:guid}/lists/{listId:guid}/wip-limit", Handle)
                .WithTags("Lists")
                .RequireAuthorization()
                .WithValidation<Request>();

        private static async Task<Results<Ok<AutomationView>, ProblemHttpResult>> Handle(
            Guid boardId, Guid listId, Request request, AppDbContext db, IBoardAccess access, ICurrentUser user,
            IActivityRecorder activity, TimeProvider clock, CancellationToken ct)
        {
            if (await AutomationGuard.CheckAsync(boardId, BoardRole.Editor, true, db, access, ct) is { } denied)
            {
                return denied;
            }

            var list = await db.Lists.AsNoTracking()
                .FirstOrDefaultAsync(l => l.Id == listId && l.BoardId == boardId && l.ArchivedAt == null, ct);
            if (list is null)
            {
                return CardGuard.NotFound();
            }

            var rule = await WipLimits.FindAsync(db, boardId, listId, ct);
            if (rule is null)
            {
                if (await db.AutomationRules.CountAsync(r => r.BoardId == boardId, ct) >= AutomationRule.MaxPerBoard)
                {
                    return BoardResults.Conflict($"A board can have up to {AutomationRule.MaxPerBoard} automations. Delete one you no longer use first.");
                }

                rule = WipLimits.Create(boardId, listId, list.Name, request.Max, request.Mode, user.Id, clock.GetUtcNow());
                db.AutomationRules.Add(rule);
                activity.Record(ActivityTypes.AutomationCreated, boardId, null, new { rule = rule.Name, kind = rule.Kind.ToString() });
            }
            else
            {
                var unchanged = rule.Enabled && rule.Mode == request.Mode
                    && AutomationCatalog.WipMax(AutomationSpec.Of(rule).Conditions) == request.Max;
                if (!unchanged)
                {
                    WipLimits.Apply(rule, listId, request.Max, request.Mode);
                    rule.Enabled = true;
                    activity.Record(ActivityTypes.AutomationUpdated, boardId, null, new { rule = rule.Name, kind = rule.Kind.ToString() });
                }
            }

            await db.SaveChangesAsync(ct);
            var board = await AutomationBoards.LoadAsync(db, boardId, ct);
            return TypedResults.Ok(AutomationView.From(rule, board));
        }
    }
}

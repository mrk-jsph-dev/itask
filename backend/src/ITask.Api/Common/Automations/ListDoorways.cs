using ITask.Api.Common.Persistence;
using ITask.Api.Domain;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.EntityFrameworkCore;

namespace ITask.Api.Common.Automations;

/// <summary>Open cards in a list against its WIP limit.</summary>
public sealed record WipCount(int Open, int Max);

/// <summary>
/// A block-mode doorway that refused a card, with the requirements it didn't meet.
/// <paramref name="Wip"/> is set when the refusal comes from a full WIP limit.
/// </summary>
public sealed record DoorwayBlock(AutomationRule Rule, string ListName, bool Leaving, IReadOnlyList<string> Unmet, WipCount? Wip = null)
{
    /// <summary>Saves the refusal as a blocked run (for the receipt) and returns the 409 to send.</summary>
    public async Task<ProblemHttpResult> RecordAsync(AppDbContext db, Guid cardId, Guid actorId, DateTimeOffset now, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(db);
        db.AutomationRuns.Add(new AutomationRun
        {
            RuleId = Rule.Id,
            BoardId = Rule.BoardId,
            CardId = cardId,
            TriggeredById = actorId,
            CreatedAt = now,
            Outcome = AutomationOutcome.Blocked,
        });
        await db.SaveChangesAsync(ct);
        return ToProblem();
    }

    /// <summary>409 ProblemDetails with <c>code: "doorway"</c> and the unmet requirements.</summary>
    public ProblemHttpResult ToProblem()
    {
        var extensions = new Dictionary<string, object?>
        {
            ["code"] = "doorway",
            ["ruleId"] = Rule.Id,
            ["rule"] = Rule.Name,
            ["unmet"] = Unmet,
        };
        if (Wip is not null)
        {
            extensions["wip"] = new { open = Wip.Open, max = Wip.Max };
        }

        return TypedResults.Problem(
            title: Wip is not null
                ? $"{ListName} is full ({Wip.Open}/{Wip.Max} open cards)."
                : Leaving
                    ? $"Cards leaving {ListName} need {string.Join(", ", Unmet)} first."
                    : $"{ListName} needs {string.Join(", ", Unmet)} first.",
            statusCode: StatusCodes.Status409Conflict,
            extensions: extensions);
    }
}

/// <summary>Checks block-mode doorways before a card is put in or taken out of a list.</summary>
public static class ListDoorways
{
    /// <summary>Requirement text shown when a WIP limit refuses a card.</summary>
    public const string WipUnmet = "room under the WIP limit";

    /// <summary>Open cards (not completed, not archived) in <paramref name="listId"/>, not counting <paramref name="exceptCardId"/>.</summary>
    public static Task<int> CountOpenAsync(AppDbContext db, Guid listId, Guid exceptCardId, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(db);
        return db.Cards.CountAsync(
            c => c.ListId == listId && c.Id != exceptCardId && c.CompletedAt == null && c.ArchivedAt == null, ct);
    }

    /// <summary>
    /// The first block-mode doorway <paramref name="card"/> fails when it goes from
    /// <paramref name="fromListId"/> (null for a new card) to <paramref name="toListId"/>, or null.
    /// Doorways that refer to something gone are inert.
    /// </summary>
    public static async Task<DoorwayBlock?> CheckAsync(
        AppDbContext db, Card card, Guid? fromListId, Guid toListId, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(db);
        ArgumentNullException.ThrowIfNull(card);
        if (fromListId == toListId)
        {
            return null;
        }

        var doorways = await db.AutomationRules.AsNoTracking()
            .Where(r => r.BoardId == card.BoardId && r.Enabled && r.Kind == AutomationKind.Doorway && r.Mode == DoorwayMode.Block
                && ((r.ListId == toListId && r.Direction == DoorwayDirection.Enter)
                    || (fromListId != null && r.ListId == fromListId && r.Direction == DoorwayDirection.Leave)))
            .ToListAsync(ct);
        if (doorways.Count == 0)
        {
            return null;
        }

        var board = await AutomationBoards.LoadAsync(db, card.BoardId, ct);
        var state = fromListId is null ? CardState.Empty(card) : await CardState.LoadAsync(db, card, ct);
        foreach (var rule in doorways.OrderBy(r => r.CreatedAt))
        {
            var spec = AutomationSpec.Of(rule);
            if (AutomationCatalog.Validate(rule.Kind, rule.ListId, rule.Direction, rule.Mode, spec, board).Count > 0)
            {
                continue;
            }

            if (AutomationCatalog.WipMax(spec.Conditions) is { } max)
            {
                // A completed card doesn't add to the open count, so it always fits.
                if (card.CompletedAt is not null)
                {
                    continue;
                }

                var open = await CountOpenAsync(db, toListId, card.Id, ct);
                if (open >= max)
                {
                    return new DoorwayBlock(rule, board.Lists[toListId], false, [WipUnmet], new WipCount(open, max));
                }

                continue;
            }

            var unmet = spec.Conditions.Where(c => !state.Meets(c)).Select(c => CardState.Describe(c, board)).ToList();
            if (unmet.Count > 0)
            {
                return new DoorwayBlock(rule, board.Lists[rule.ListId!.Value], rule.Direction == DoorwayDirection.Leave, unmet);
            }
        }

        return null;
    }
}

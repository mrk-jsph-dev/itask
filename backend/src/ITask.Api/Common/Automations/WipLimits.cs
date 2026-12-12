using ITask.Api.Common.Persistence;
using ITask.Api.Domain;
using Microsoft.EntityFrameworkCore;

namespace ITask.Api.Common.Automations;

/// <summary>A list's WIP limit: its open-card cap and whether going over warns or blocks.</summary>
public sealed record WipLimit(Guid RuleId, Guid ListId, int Max, DoorwayMode Mode, bool Enabled);

/// <summary>
/// WIP limits are enter doorways whose only requirement is <c>wip.room</c>. These helpers build and
/// find them so slices, templates and the demo seed agree on the shape.
/// </summary>
public static class WipLimits
{
    /// <summary>Name given to a WIP-limit doorway, e.g. "In progress WIP limit".</summary>
    public static string NameFor(string listName)
    {
        ArgumentNullException.ThrowIfNull(listName);
        var name = $"{listName} WIP limit";
        return name.Length <= AutomationRule.NameMaxLength ? name : name[..AutomationRule.NameMaxLength];
    }

    /// <summary>Writes the WIP-limit shape (enter doorway, single <c>wip.room</c> requirement) onto <paramref name="rule"/>.</summary>
    public static void Apply(AutomationRule rule, Guid listId, int max, DoorwayMode mode)
    {
        ArgumentNullException.ThrowIfNull(rule);
        rule.Kind = AutomationKind.Doorway;
        rule.ListId = listId;
        rule.Direction = DoorwayDirection.Enter;
        rule.Mode = mode;
        new AutomationSpec(
            AutomationSpec.DoorwayTrigger(listId, DoorwayDirection.Enter),
            [new ConditionSpec(AutomationCatalog.IfWipRoom, Max: max)],
            []).WriteTo(rule);
    }

    /// <summary>A new WIP-limit doorway for <paramref name="listId"/>.</summary>
    public static AutomationRule Create(
        Guid boardId, Guid listId, string listName, int max, DoorwayMode mode, Guid createdById, DateTimeOffset now)
    {
        var rule = new AutomationRule
        {
            BoardId = boardId,
            Name = NameFor(listName),
            CreatedById = createdById,
            CreatedAt = now,
        };
        Apply(rule, listId, max, mode);
        return rule;
    }

    /// <summary>The tracked WIP-limit doorway of <paramref name="listId"/>, or null.</summary>
    public static async Task<AutomationRule?> FindAsync(AppDbContext db, Guid boardId, Guid listId, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(db);
        var doorways = await db.AutomationRules
            .Where(r => r.BoardId == boardId && r.Kind == AutomationKind.Doorway && r.ListId == listId
                && r.Conditions.Contains(AutomationCatalog.IfWipRoom))
            .ToListAsync(ct);
        return doorways.FirstOrDefault(r => AutomationCatalog.IsWip(AutomationSpec.Of(r).Conditions));
    }

    /// <summary>Every WIP limit on the board, by list id (enabled or not).</summary>
    public static async Task<IReadOnlyDictionary<Guid, WipLimit>> ForBoardAsync(AppDbContext db, Guid boardId, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(db);
        var doorways = await db.AutomationRules.AsNoTracking()
            .Where(r => r.BoardId == boardId && r.Kind == AutomationKind.Doorway && r.ListId != null
                && r.Conditions.Contains(AutomationCatalog.IfWipRoom))
            .ToListAsync(ct);
        var limits = new Dictionary<Guid, WipLimit>();

        // SQLite can't order by DateTimeOffset, so the oldest-first order is applied in memory.
        foreach (var rule in doorways.OrderBy(r => r.CreatedAt))
        {
            if (AutomationCatalog.WipMax(AutomationSpec.Of(rule).Conditions) is { } max && rule.Mode is { } mode)
            {
                limits.TryAdd(rule.ListId!.Value, new WipLimit(rule.Id, rule.ListId.Value, max, mode, rule.Enabled));
            }
        }

        return limits;
    }
}

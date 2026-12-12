namespace ITask.Api.Domain;

/// <summary>
/// A named view filter a user saved: a board view's URL query (<see cref="BoardId"/> set) or My work's
/// (<see cref="BoardId"/> null). Private to its owner; up to <see cref="MaxPerUser"/>, <see cref="MaxPinned"/> pinned.
/// </summary>
public class SavedFilter
{
    public const int NameMaxLength = 60;

    public const int QueryMaxLength = 1_000;

    public const int MaxPerUser = 20;

    public const int MaxPinned = 5;

    public Guid Id { get; set; } = Guid.CreateVersion7();

    public Guid UserId { get; set; }

    public required string Name { get; set; }

    /// <summary>The board whose view it filters, or null for My work.</summary>
    public Guid? BoardId { get; set; }

    public Board? Board { get; set; }

    /// <summary>URL query string of the view (known keys only, see <c>Common/SavedFilters/FilterQuery</c>).</summary>
    public string Query { get; set; } = "";

    /// <summary>When it was pinned to the sidebar; null when not pinned. Pinned filters show oldest pin first.</summary>
    public DateTimeOffset? PinnedAt { get; set; }

    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.UtcNow;
}

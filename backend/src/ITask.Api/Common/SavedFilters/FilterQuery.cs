using Microsoft.AspNetCore.WebUtilities;

namespace ITask.Api.Common.SavedFilters;

/// <summary>
/// The URL query a saved filter stores. Only the view keys the client understands are allowed, each once,
/// so a saved filter can't carry anything else into a link.
/// </summary>
public static class FilterQuery
{
    public static readonly IReadOnlySet<string> Keys = new HashSet<string>(StringComparer.Ordinal)
    {
        "view", "labels", "assignees", "due", "priority", "q", "completed", "blocked", "sort", "group", "zoom",
    };

    public const int MaxValueLength = 400;

    /// <summary>The query without a leading <c>?</c>, or null when it has unknown, repeated or overlong keys.</summary>
    public static string? Normalize(string? query)
    {
        var text = (query ?? "").Trim().TrimStart('?');
        if (text.Length == 0)
        {
            return "";
        }

        var parsed = QueryHelpers.ParseQuery(text);
        foreach (var (key, values) in parsed)
        {
            if (!Keys.Contains(key) || values.Count != 1 || (values[0]?.Length ?? 0) > MaxValueLength)
            {
                return null;
            }
        }

        return text;
    }
}

/// <summary>A saved filter as the API returns it; board fields are null for My work.</summary>
public sealed record SavedFilterView(
    Guid Id,
    string Name,
    Guid? BoardId,
    string? BoardName,
    string? BoardEmoji,
    string Query,
    bool Pinned,
    DateTimeOffset? PinnedAt,
    DateTimeOffset CreatedAt)
{
    public static SavedFilterView From(Domain.SavedFilter filter, string? boardName, string? boardEmoji)
    {
        ArgumentNullException.ThrowIfNull(filter);
        return new SavedFilterView(
            filter.Id, filter.Name, filter.BoardId, boardName, boardEmoji, filter.Query, filter.PinnedAt is not null,
            filter.PinnedAt, filter.CreatedAt);
    }
}

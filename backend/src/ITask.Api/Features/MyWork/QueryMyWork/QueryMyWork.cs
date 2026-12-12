using System.Globalization;
using FluentValidation;
using ITask.Api.Common.Auth;
using ITask.Api.Common.Cards;
using ITask.Api.Common.Endpoints;
using ITask.Api.Common.Persistence;
using ITask.Api.Common.Security;
using ITask.Api.Common.Validation;
using ITask.Api.Domain;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.EntityFrameworkCore;

namespace ITask.Api.Features.MyWork.QueryMyWork;

/// <summary>
/// Cards assigned to the caller across every active board they are a member of (active lists, not
/// archived), in exclusive sections: overdue, due this week, blocked, other open work, and recently
/// completed. Without <c>section</c> it returns the first page of each section and their counts; with
/// <c>section</c> and <c>cursor</c> the next page of one. Filters match <c>QueryCards</c>, except that
/// labels are names (label ids belong to one board). Week and today use the <c>tz</c> time zone.
/// </summary>
public static class QueryMyWork
{
    public const int FirstPage = 10;

    public const int MaxLimit = 50;

    public const int MaxValues = 20;

    public const int MaxQueryLength = 100;

    /// <summary>How far back the completed section reaches.</summary>
    public static readonly TimeSpan CompletedWindow = TimeSpan.FromDays(14);

    public static readonly string[] Sections = ["overdue", "week", "blocked", "assigned", "completed"];

    public sealed record Request(
        string? Section,
        string? Cursor,
        int? Limit,
        string? Labels,
        string? Due,
        string? Priority,
        string? Q,
        bool? Completed,
        string? Blocked,
        string? Tz);

    public sealed record Item(
        Guid Id,
        Guid BoardId,
        string BoardName,
        string? BoardEmoji,
        string Key,
        Guid ListId,
        string ListName,
        string Title,
        string? Emoji,
        DateTimeOffset? DueAt,
        CardPriority Priority,
        DateTimeOffset? CompletedAt,
        IReadOnlyList<LabelChip> Labels,
        bool Blocked,
        int BlockerCount);

    public sealed record Page(IReadOnlyList<Item> Items, string? NextCursor);

    /// <summary>First pages and counts, keyed by section name.</summary>
    public sealed record Summary(IReadOnlyDictionary<string, int> Counts, IReadOnlyDictionary<string, Page> Sections);

    public sealed class Validator : AbstractValidator<Request>
    {
        public Validator()
        {
            RuleFor(r => r.Section).Must(s => s is null || Sections.Contains(s)).WithMessage("Unknown section.");
            RuleFor(r => r.Cursor).Null().When(r => r.Section is null).WithMessage("A cursor needs a section.");
            RuleFor(r => r.Limit).InclusiveBetween(1, MaxLimit);
            RuleFor(r => r.Q).MaximumLength(MaxQueryLength);
            RuleFor(r => r.Labels).Must(v => Split(v).Length <= MaxValues).WithMessage($"Use at most {MaxValues} labels.");
            RuleFor(r => r.Due).Must(v => TryEnums<DueBucket>(v, out _)).WithMessage("Use overdue, today, week or none.");
            RuleFor(r => r.Priority).Must(v => TryEnums<CardPriority>(v, out _)).WithMessage("Unknown priority.");
            RuleFor(r => r.Blocked).Must(v => v is null or "yes" or "no").WithMessage("Use yes or no.");
        }
    }

    internal sealed class Endpoint : IEndpoint
    {
        public void Map(IEndpointRouteBuilder app) =>
            app.MapGet("/me/work", Handle)
                .WithTags("My work")
                .RequireAuthorization()
                .RequireRateLimiting(RateLimits.Search)
                .WithValidation<Request>();

        private static async Task<Results<Ok<Summary>, Ok<Page>, ProblemHttpResult>> Handle(
            [AsParameters] Request request, ICurrentUser user, AppDbContext db, TimeProvider clock, CancellationToken ct)
        {
            Cursor? cursor = null;
            if (request.Cursor is not null)
            {
                if (!Cursor.TryParse(request.Cursor, out var parsed))
                {
                    return TypedResults.Problem(title: "Invalid cursor.", statusCode: StatusCodes.Status400BadRequest);
                }

                cursor = parsed;
            }

            var now = clock.GetUtcNow();
            var zone = request.Tz is { } tz && TimeZoneInfo.TryFindSystemTimeZoneById(tz, out var z) ? z : TimeZoneInfo.Utc;
            var context = new Context(db, user.Id, now, DueBuckets.Week(now, zone).To, now - CompletedWindow);
            var mine = Filter(context.Mine(), request, context, zone);
            var sections = request.Completed == false ? Sections[..^1] : Sections;

            if (request.Section is { } name)
            {
                if (!sections.Contains(name))
                {
                    return TypedResults.Ok(new Page([], null));
                }

                return TypedResults.Ok(await PageAsync(context, mine, name, cursor, request.Limit ?? MaxLimit, ct));
            }

            var counts = new Dictionary<string, int>();
            var pages = new Dictionary<string, Page>();
            foreach (var section in sections)
            {
                counts[section] = await context.Section(mine, section).CountAsync(ct);
                pages[section] = counts[section] == 0
                    ? new Page([], null)
                    : await PageAsync(context, mine, section, null, FirstPage, ct);
            }

            return TypedResults.Ok(new Summary(counts, pages));
        }
    }

    /// <summary>The caller, the clock and the section boundaries for one request.</summary>
    private sealed record Context(AppDbContext Db, Guid UserId, DateTimeOffset Now, DateTimeOffset WeekEnd, DateTimeOffset CompletedSince)
    {
        /// <summary>Cards assigned to the caller on active lists of active boards they are a member of.</summary>
        public IQueryable<Card> Mine()
        {
            // Starts from the caller's assignments (IX_CardAssignees_UserId_CardId seek), not from all cards.
            var userId = UserId;
            return Db.CardAssignees.AsNoTracking()
                .Where(a => a.UserId == userId)
                .Select(a => a.Card!)
                .Where(c =>
                    c.ArchivedAt == null
                    && c.List!.ArchivedAt == null
                    && c.Board!.ArchivedAt == null
                    && Db.BoardMembers.Any(m => m.BoardId == c.BoardId && m.UserId == userId));
        }

        public IQueryable<Card> Blocked(IQueryable<Card> cards, bool blocked) =>
            cards.Where(c => Db.CardDependencies.Any(d => d.CardId == c.Id && d.BlockedBy!.CompletedAt == null && d.BlockedBy.ArchivedAt == null) == blocked);

        /// <summary>The cards of one section; sections don't overlap.</summary>
        public IQueryable<Card> Section(IQueryable<Card> mine, string section)
        {
            var (now, weekEnd, since) = (Now, WeekEnd, CompletedSince);
            var open = mine.Where(c => c.CompletedAt == null);
            var later = open.Where(c => c.DueAt == null || c.DueAt >= weekEnd);
            return section switch
            {
                "overdue" => open.Where(c => c.DueAt < now),
                "week" => open.Where(c => c.DueAt >= now && c.DueAt < weekEnd),
                "blocked" => Blocked(later, true),
                "assigned" => Blocked(later, false),
                "completed" => mine.Where(c => c.CompletedAt >= since),
                _ => mine.Where(c => false),
            };
        }
    }

    private static IQueryable<Card> Filter(IQueryable<Card> cards, Request request, Context context, TimeZoneInfo zone)
    {
        if (TryEnums<DueBucket>(request.Due, out var buckets) && buckets.Count > 0)
        {
            var now = context.Now;
            var (todayFrom, todayTo) = DueBuckets.Today(now, zone);
            var (weekFrom, weekTo) = DueBuckets.Week(now, zone);
            var (overdue, today, week, none) = (
                buckets.Contains(DueBucket.Overdue), buckets.Contains(DueBucket.Today),
                buckets.Contains(DueBucket.Week), buckets.Contains(DueBucket.None));
            cards = cards.Where(c =>
                (overdue && c.DueAt < now && c.CompletedAt == null)
                || (today && c.DueAt >= todayFrom && c.DueAt < todayTo)
                || (week && c.DueAt >= weekFrom && c.DueAt < weekTo)
                || (none && c.DueAt == null));
        }

        if (TryEnums<CardPriority>(request.Priority, out var priorities) && priorities.Count > 0)
        {
            cards = cards.Where(c => priorities.Contains(c.Priority));
        }

        if (!string.IsNullOrWhiteSpace(request.Q))
        {
            var q = request.Q.Trim().ToLowerInvariant();
            cards = cards.Where(c => c.SearchTitle.Contains(q));
        }

        var labels = Split(request.Labels).Select(l => l.ToLowerInvariant()).Distinct().ToList();
        if (labels.Count > 0)
        {
            // Translated to SQL LOWER(); culture-specific overloads have no translation.
#pragma warning disable CA1304, CA1311
            cards = cards.Where(c => c.Labels.Any(l => labels.Contains(l.Label!.Name.ToLower())));
#pragma warning restore CA1304, CA1311
        }

        if (request.Blocked is { } blocked)
        {
            cards = context.Blocked(cards, blocked == "yes");
        }

        return cards;
    }

    private static async Task<Page> PageAsync(
        Context context, IQueryable<Card> mine, string section, Cursor? cursor, int limit, CancellationToken ct)
    {
        var query = context.Section(mine, section);
        if (section == "completed")
        {
            if (cursor is { At: { } at, Id: var id })
            {
                query = query.Where(c => c.CompletedAt < at || (c.CompletedAt == at && c.Id.CompareTo(id) < 0));
            }

            query = query.OrderByDescending(c => c.CompletedAt).ThenByDescending(c => c.Id);
        }
        else
        {
            if (cursor is { At: { } due, Id: var id })
            {
                query = query.Where(c => c.DueAt == null || c.DueAt > due || (c.DueAt == due && c.Id.CompareTo(id) > 0));
            }
            else if (cursor is { At: null, Id: var undatedId })
            {
                query = query.Where(c => c.DueAt == null && c.Id.CompareTo(undatedId) > 0);
            }

            query = query.OrderBy(c => c.DueAt == null).ThenBy(c => c.DueAt).ThenBy(c => c.Id);
        }

        var rows = await query
            .Take(limit + 1)
            .Select(c => new
            {
                c.Id,
                c.BoardId,
                BoardName = c.Board!.Name,
                BoardEmoji = c.Board.Emoji,
                c.Board.KeyPrefix,
                c.Number,
                c.ListId,
                ListName = c.List!.Name,
                c.Title,
                c.Emoji,
                c.DueAt,
                c.Priority,
                c.CompletedAt,
            })
            .ToListAsync(ct);

        var page = rows.Take(limit).ToList();
        var ids = page.Select(r => r.Id).ToList();
        var db = context.Db;
        var labels = (await db.CardLabels.AsNoTracking()
                .Where(cl => ids.Contains(cl.CardId))
                .Select(cl => new { cl.CardId, Chip = new LabelChip(cl.Label!.Id, cl.Label.Name, cl.Label.Color, cl.Label.Emoji) })
                .ToListAsync(ct))
            .ToLookup(x => x.CardId, x => x.Chip);
        var blockers = await db.CardDependencies.AsNoTracking()
            .Where(d => ids.Contains(d.CardId) && d.BlockedBy!.CompletedAt == null && d.BlockedBy.ArchivedAt == null)
            .GroupBy(d => d.CardId)
            .Select(g => new { CardId = g.Key, Count = g.Count() })
            .ToDictionaryAsync(x => x.CardId, x => x.Count, ct);

        var items = page
            .Select(r => new Item(
                r.Id, r.BoardId, r.BoardName, r.BoardEmoji, Card.Key(r.KeyPrefix, r.Number), r.ListId, r.ListName,
                r.Title, r.Emoji, r.DueAt, r.Priority, r.CompletedAt,
                [.. labels[r.Id].OrderBy(l => l.Name, StringComparer.OrdinalIgnoreCase)],
                blockers.GetValueOrDefault(r.Id) > 0, blockers.GetValueOrDefault(r.Id)))
            .ToList();

        string? next = null;
        if (rows.Count > limit)
        {
            var last = page[^1];
            next = Cursor.Format(section == "completed" ? last.CompletedAt : last.DueAt, last.Id);
        }

        return new Page(items, next);
    }

    /// <summary>Keyset position: the sort time of the last card (null for undated) and its id.</summary>
    private sealed record Cursor(DateTimeOffset? At, Guid Id)
    {
        public static string Format(DateTimeOffset? at, Guid id) =>
            $"{(at is { } a ? a.UtcTicks.ToString(CultureInfo.InvariantCulture) : "n")}_{id:N}";

        public static bool TryParse(string value, out Cursor cursor)
        {
            cursor = new Cursor(null, Guid.Empty);
            var parts = value.Split('_');
            if (parts.Length != 2 || !Guid.TryParseExact(parts[1], "N", out var id))
            {
                return false;
            }

            if (parts[0] == "n")
            {
                cursor = new Cursor(null, id);
                return true;
            }

            if (!long.TryParse(parts[0], NumberStyles.None, CultureInfo.InvariantCulture, out var ticks)
                || ticks > DateTimeOffset.MaxValue.UtcTicks)
            {
                return false;
            }

            cursor = new Cursor(new DateTimeOffset(ticks, TimeSpan.Zero), id);
            return true;
        }
    }

    private static string[] Split(string? value) =>
        (value ?? "").Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);

    private static bool TryEnums<T>(string? value, out List<T> values)
        where T : struct, Enum
    {
        values = [];
        foreach (var part in Split(value))
        {
            if (!Enum.TryParse<T>(part, true, out var parsed) || !Enum.IsDefined(parsed))
            {
                return false;
            }

            values.Add(parsed);
        }

        return true;
    }
}

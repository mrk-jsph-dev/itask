using ITask.Api.Common.Auth;
using ITask.Api.Common.Endpoints;
using ITask.Api.Common.Persistence;
using ITask.Api.Common.SavedFilters;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.EntityFrameworkCore;

namespace ITask.Api.Features.SavedFilters.ListSavedFilters;

/// <summary>
/// The caller's saved filters: pinned first (oldest pin first), then by name. Filters for boards the caller
/// is no longer a member of are left out, so board names never leak.
/// </summary>
public static class ListSavedFilters
{
    internal sealed class Endpoint : IEndpoint
    {
        public void Map(IEndpointRouteBuilder app) =>
            app.MapGet("/me/filters", Handle)
                .WithTags("Saved filters")
                .RequireAuthorization();

        private static async Task<Ok<List<SavedFilterView>>> Handle(ICurrentUser user, AppDbContext db, CancellationToken ct)
        {
            var userId = user.Id;
            var rows = await db.SavedFilters.AsNoTracking()
                .Where(f => f.UserId == userId
                    && (f.BoardId == null || db.BoardMembers.Any(m => m.BoardId == f.BoardId && m.UserId == userId)))
                .Select(f => new { Filter = f, BoardName = f.Board == null ? null : f.Board.Name, BoardEmoji = f.Board == null ? null : f.Board.Emoji })
                .ToListAsync(ct);

            // SQLite can't order by DateTimeOffset, so the pin order is applied in memory (at most 20 rows).
            return TypedResults.Ok(rows
                .OrderBy(r => r.Filter.PinnedAt is null)
                .ThenBy(r => r.Filter.PinnedAt)
                .ThenBy(r => r.Filter.Name, StringComparer.OrdinalIgnoreCase)
                .Select(r => SavedFilterView.From(r.Filter, r.BoardName, r.BoardEmoji))
                .ToList());
        }
    }
}

using FluentValidation;
using ITask.Api.Common.Auth;
using ITask.Api.Common.Cards;
using ITask.Api.Common.Endpoints;
using ITask.Api.Common.Persistence;
using ITask.Api.Common.SavedFilters;
using ITask.Api.Common.Validation;
using ITask.Api.Domain;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.EntityFrameworkCore;

namespace ITask.Api.Features.SavedFilters.CreateSavedFilter;

/// <summary>
/// Saves a filter of a board view (any member; non-members 404) or of My work (<c>BoardId</c> null).
/// At most <see cref="SavedFilter.MaxPerUser"/> per user and <see cref="SavedFilter.MaxPinned"/> pinned (409);
/// names are unique per user ignoring case (409).
/// </summary>
public static class CreateSavedFilter
{
    public sealed record Request(string Name, Guid? BoardId, string? Query, bool Pinned = false);

    public sealed class Validator : AbstractValidator<Request>
    {
        public Validator()
        {
            RuleFor(r => r.Name).NotEmpty().MaximumLength(SavedFilter.NameMaxLength);
            RuleFor(r => r.Query).MaximumLength(SavedFilter.QueryMaxLength)
                .Must(q => FilterQuery.Normalize(q) is not null)
                .WithMessage("The filter has keys a view doesn't use.");
        }
    }

    internal sealed class Endpoint : IEndpoint
    {
        public void Map(IEndpointRouteBuilder app) =>
            app.MapPost("/me/filters", Handle)
                .WithTags("Saved filters")
                .RequireAuthorization()
                .WithValidation<Request>();

        private static async Task<Results<Created<SavedFilterView>, ProblemHttpResult>> Handle(
            Request request, ICurrentUser user, AppDbContext db, IBoardAccess access, TimeProvider clock, CancellationToken ct)
        {
            string? boardName = null;
            string? boardEmoji = null;
            if (request.BoardId is { } boardId)
            {
                if (await access.GetRoleAsync(boardId, ct) is null)
                {
                    return CardGuard.NotFound();
                }

                var board = await db.Boards.AsNoTracking().Where(b => b.Id == boardId).Select(b => new { b.Name, b.Emoji }).FirstAsync(ct);
                (boardName, boardEmoji) = (board.Name, board.Emoji);
            }

            var userId = user.Id;
            var name = request.Name.Trim();
            var existing = await db.SavedFilters.AsNoTracking()
                .Where(f => f.UserId == userId)
                .Select(f => new { f.Name, Pinned = f.PinnedAt != null })
                .ToListAsync(ct);
            if (existing.Count >= SavedFilter.MaxPerUser)
            {
                return BoardResults.Conflict($"You can save up to {SavedFilter.MaxPerUser} filters. Delete one you no longer use first.");
            }

            if (existing.Any(f => string.Equals(f.Name, name, StringComparison.OrdinalIgnoreCase)))
            {
                return BoardResults.Conflict("You already have a saved filter with this name.");
            }

            if (request.Pinned && existing.Count(f => f.Pinned) >= SavedFilter.MaxPinned)
            {
                return BoardResults.Conflict($"You can pin up to {SavedFilter.MaxPinned} filters.");
            }

            var now = clock.GetUtcNow();
            var filter = new SavedFilter
            {
                UserId = userId,
                Name = name,
                BoardId = request.BoardId,
                Query = FilterQuery.Normalize(request.Query)!,
                PinnedAt = request.Pinned ? now : null,
                CreatedAt = now,
            };
            db.SavedFilters.Add(filter);
            await db.SaveChangesAsync(ct);

            return TypedResults.Created($"/api/me/filters/{filter.Id}", SavedFilterView.From(filter, boardName, boardEmoji));
        }
    }
}

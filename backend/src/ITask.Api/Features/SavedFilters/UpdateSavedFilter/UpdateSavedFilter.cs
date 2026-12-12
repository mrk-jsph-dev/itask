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

namespace ITask.Api.Features.SavedFilters.UpdateSavedFilter;

/// <summary>Renames and/or pins or unpins one of the caller's saved filters. Absent fields are kept.</summary>
public static class UpdateSavedFilter
{
    public sealed record Request(string? Name, bool? Pinned);

    public sealed class Validator : AbstractValidator<Request>
    {
        public Validator()
        {
            RuleFor(r => r.Name).NotEmpty().MaximumLength(SavedFilter.NameMaxLength).When(r => r.Name is not null);
        }
    }

    internal sealed class Endpoint : IEndpoint
    {
        public void Map(IEndpointRouteBuilder app) =>
            app.MapPatch("/me/filters/{filterId:guid}", Handle)
                .WithTags("Saved filters")
                .RequireAuthorization()
                .WithValidation<Request>();

        private static async Task<Results<Ok<SavedFilterView>, ProblemHttpResult>> Handle(
            Guid filterId, Request request, ICurrentUser user, AppDbContext db, TimeProvider clock, CancellationToken ct)
        {
            var userId = user.Id;
            var filter = await db.SavedFilters.Include(f => f.Board)
                .FirstOrDefaultAsync(f => f.Id == filterId && f.UserId == userId, ct);
            if (filter is null)
            {
                return CardGuard.NotFound();
            }

            if (request.Name is { } raw)
            {
                var name = raw.Trim();
                if (await db.SavedFilters.Where(f => f.UserId == userId && f.Id != filterId).Select(f => f.Name).ToListAsync(ct)
                    is var names && names.Any(n => string.Equals(n, name, StringComparison.OrdinalIgnoreCase)))
                {
                    return BoardResults.Conflict("You already have a saved filter with this name.");
                }

                filter.Name = name;
            }

            if (request.Pinned is { } pinned && pinned != (filter.PinnedAt is not null))
            {
                if (pinned && await db.SavedFilters.CountAsync(f => f.UserId == userId && f.PinnedAt != null, ct) >= SavedFilter.MaxPinned)
                {
                    return BoardResults.Conflict($"You can pin up to {SavedFilter.MaxPinned} filters.");
                }

                filter.PinnedAt = pinned ? clock.GetUtcNow() : null;
            }

            await db.SaveChangesAsync(ct);
            return TypedResults.Ok(SavedFilterView.From(filter, filter.Board?.Name, filter.Board?.Emoji));
        }
    }
}

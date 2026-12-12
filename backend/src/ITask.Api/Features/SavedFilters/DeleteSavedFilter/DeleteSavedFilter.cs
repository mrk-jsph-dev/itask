using ITask.Api.Common.Auth;
using ITask.Api.Common.Cards;
using ITask.Api.Common.Endpoints;
using ITask.Api.Common.Persistence;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.EntityFrameworkCore;

namespace ITask.Api.Features.SavedFilters.DeleteSavedFilter;

/// <summary>Deletes one of the caller's saved filters; another user's is not found.</summary>
public static class DeleteSavedFilter
{
    internal sealed class Endpoint : IEndpoint
    {
        public void Map(IEndpointRouteBuilder app) =>
            app.MapDelete("/me/filters/{filterId:guid}", Handle)
                .WithTags("Saved filters")
                .RequireAuthorization();

        private static async Task<Results<NoContent, ProblemHttpResult>> Handle(
            Guid filterId, ICurrentUser user, AppDbContext db, CancellationToken ct)
        {
            var userId = user.Id;
            var deleted = await db.SavedFilters.Where(f => f.Id == filterId && f.UserId == userId).ExecuteDeleteAsync(ct);
            return deleted == 0 ? CardGuard.NotFound() : TypedResults.NoContent();
        }
    }
}

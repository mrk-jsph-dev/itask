using ITask.Api.Common.Activity;
using ITask.Api.Common.Auth;
using ITask.Api.Common.Endpoints;
using ITask.Api.Common.Persistence;
using ITask.Api.Domain;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.EntityFrameworkCore;

namespace ITask.Api.Features.Boards.RemoveMember;

/// <summary>
/// Removes a member (Owner) or leaves the board (any member removing themselves).
/// The last Owner can't be removed or leave. Leaving also clears the caller's star and their card and checklist assignments on the board.
/// </summary>
public static class RemoveMember
{
    internal sealed class Endpoint : IEndpoint
    {
        public void Map(IEndpointRouteBuilder app) =>
            app.MapDelete("/boards/{boardId:guid}/members/{userId:guid}", Handle)
                .WithTags("Boards")
                .RequireAuthorization();

        private static async Task<Results<NoContent, NotFound, ProblemHttpResult>> Handle(
            Guid boardId, Guid userId, AppDbContext db, IBoardAccess access, ICurrentUser user, IActivityRecorder activity, CancellationToken ct)
        {
            var role = await access.GetRoleAsync(boardId, ct);
            if (role is null)
            {
                return TypedResults.NotFound();
            }

            if (role < BoardRole.Owner && userId != user.Id)
            {
                return BoardResults.Forbidden();
            }

            var member = await db.BoardMembers.FirstOrDefaultAsync(m => m.BoardId == boardId && m.UserId == userId, ct);
            if (member is null)
            {
                return TypedResults.NotFound();
            }

            if (member.Role == BoardRole.Owner
                && await db.BoardMembers.CountAsync(m => m.BoardId == boardId && m.Role == BoardRole.Owner, ct) == 1)
            {
                return BoardResults.Conflict("A board needs at least one Owner.");
            }

            db.BoardMembers.Remove(member);
            db.BoardStars.RemoveRange(
                await db.BoardStars.Where(s => s.BoardId == boardId && s.UserId == userId).ToListAsync(ct));
            db.CardAssignees.RemoveRange(
                await db.CardAssignees.Where(a => a.UserId == userId && a.Card!.BoardId == boardId).ToListAsync(ct));
            db.SavedFilters.RemoveRange(
                await db.SavedFilters.Where(f => f.UserId == userId && f.BoardId == boardId).ToListAsync(ct));
            var name = await db.Users.Where(u => u.Id == userId).Select(u => u.DisplayName).FirstAsync(ct);
            activity.Record(
                userId == user.Id ? ActivityTypes.MemberLeft : ActivityTypes.MemberRemoved,
                boardId,
                null,
                new { member = new { id = userId, name } });
            await db.SaveChangesAsync(ct);
            await db.ChecklistItems
                .Where(i => i.AssigneeId == userId && i.Card!.BoardId == boardId)
                .ExecuteUpdateAsync(set => set.SetProperty(i => i.AssigneeId, (Guid?)null), ct);

            return TypedResults.NoContent();
        }
    }
}

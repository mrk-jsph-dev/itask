using System.Net;
using System.Net.Http.Json;
using ITask.Api.Common.SavedFilters;
using ITask.Api.Domain;
using ITask.Api.Tests.Infrastructure;

namespace ITask.Api.Tests.Features.SavedFilters;

public sealed class SavedFilterTests(ApiFactory factory) : IClassFixture<ApiFactory>
{
    private const string Filters = "/api/me/filters";

    private static async Task<SavedFilterView> SaveAsync(HttpClient client, string name, Guid? boardId = null, string query = "due=overdue", bool pinned = false)
    {
        var response = await client.PostAsJsonAsync(Filters, new { name, boardId, query, pinned });
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        return (await response.Content.ReadFromJsonAsync<SavedFilterView>())!;
    }

    private static async Task<List<SavedFilterView>> ListAsync(HttpClient client) =>
        (await client.GetFromJsonAsync<List<SavedFilterView>>(Filters))!;

    private static Uri Url(Guid id) => new($"{Filters}/{id}", UriKind.Relative);

    [Fact]
    public async Task A_saved_board_filter_loads_back_with_the_same_query_and_board()
    {
        var me = await factory.CreateSignedInClientAsync();
        var boardId = await me.CreateBoardAsync("Roadmap");
        const string query = "view=list&labels=a,b&due=overdue,week&priority=High&q=login&completed=false&blocked=yes&sort=due&group=label";

        var saved = await SaveAsync(me, "Hot bugs", boardId, "?" + query);
        var mine = await SaveAsync(me, "My overdue", null, "due=overdue");

        var listed = await ListAsync(me);
        var hot = listed.Single(f => f.Id == saved.Id);
        Assert.Equal((query, boardId, "Roadmap", false), (hot.Query, hot.BoardId, hot.BoardName, hot.Pinned));
        var work = listed.Single(f => f.Id == mine.Id);
        Assert.Equal((null, null), (work.BoardId, work.BoardName));
        Assert.Equal(2, listed.Count);
    }

    [Fact]
    public async Task Filters_are_private_to_their_owner()
    {
        var me = await factory.CreateSignedInClientAsync();
        var other = await factory.CreateSignedInClientAsync();
        var saved = await SaveAsync(me, "Mine");

        Assert.Empty(await ListAsync(other));
        Assert.Equal(HttpStatusCode.NotFound, (await other.PatchAsJsonAsync(Url(saved.Id), new { name = "Taken" })).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await other.DeleteAsync(Url(saved.Id))).StatusCode);
        Assert.Single(await ListAsync(me));
    }

    [Fact]
    public async Task Board_filters_need_membership_and_disappear_when_it_ends()
    {
        var board = await factory.CreateBoardWithMembersAsync();
        var editorId = await board.Editor.GetUserIdAsync();

        var stranger = await board.Stranger.PostAsJsonAsync(Filters, new { name = "Peek", boardId = board.BoardId, query = "" });
        Assert.Equal(HttpStatusCode.NotFound, stranger.StatusCode);
        await SaveAsync(board.Viewer, "Viewer's", board.BoardId);
        await SaveAsync(board.Editor, "Editor's", board.BoardId);
        (await board.Owner.DeleteAsync(new Uri($"/api/boards/{board.BoardId}/members/{editorId}", UriKind.Relative))).EnsureSuccessStatusCode();

        Assert.Empty(await ListAsync(board.Editor));
        Assert.Single(await ListAsync(board.Viewer));
    }

    [Fact]
    public async Task Deleting_the_board_deletes_its_filters()
    {
        var me = await factory.CreateSignedInClientAsync();
        var boardId = await me.CreateBoardAsync("Short lived");
        await SaveAsync(me, "Gone soon", boardId);
        (await me.PostEmptyAsync($"/api/boards/{boardId}/archive")).EnsureSuccessStatusCode();

        (await me.DeleteAsync(new Uri($"/api/boards/{boardId}", UriKind.Relative))).EnsureSuccessStatusCode();

        Assert.Empty(await ListAsync(me));
    }

    [Fact]
    public async Task Rename_pin_unpin_and_delete()
    {
        var me = await factory.CreateSignedInClientAsync();
        var first = await SaveAsync(me, "First");
        var second = await SaveAsync(me, "Second");

        var renamed = await me.PatchAsJsonAsync(Url(first.Id), new { name = "Renamed" });
        (await me.PatchAsJsonAsync(Url(second.Id), new { pinned = true })).EnsureSuccessStatusCode();

        renamed.EnsureSuccessStatusCode();
        var listed = await ListAsync(me);
        Assert.Equal(["Second", "Renamed"], listed.Select(f => f.Name));
        Assert.True(listed[0].Pinned);
        (await me.PatchAsJsonAsync(Url(second.Id), new { pinned = false })).EnsureSuccessStatusCode();
        Assert.False((await ListAsync(me)).Single(f => f.Id == second.Id).Pinned);
        Assert.Equal(HttpStatusCode.NoContent, (await me.DeleteAsync(Url(first.Id))).StatusCode);
        Assert.Equal(["Second"], (await ListAsync(me)).Select(f => f.Name));
    }

    [Fact]
    public async Task Names_are_unique_per_user_ignoring_case()
    {
        var me = await factory.CreateSignedInClientAsync();
        var other = await factory.CreateSignedInClientAsync();
        var first = await SaveAsync(me, "Overdue");
        var second = await SaveAsync(me, "Second");
        await SaveAsync(other, "Overdue");

        var duplicate = await me.PostAsJsonAsync(Filters, new { name = "OVERDUE", query = "" });
        var rename = await me.PatchAsJsonAsync(Url(second.Id), new { name = "overdue" });
        var keepOwn = await me.PatchAsJsonAsync(Url(first.Id), new { name = "Overdue" });

        Assert.Equal(HttpStatusCode.Conflict, duplicate.StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, rename.StatusCode);
        keepOwn.EnsureSuccessStatusCode();
    }

    [Fact]
    public async Task At_most_20_saved_and_5_pinned()
    {
        var me = await factory.CreateSignedInClientAsync();
        for (var i = 0; i < SavedFilter.MaxPinned; i++)
        {
            await SaveAsync(me, $"Pinned {i}", pinned: true);
        }

        var sixthPin = await me.PostAsJsonAsync(Filters, new { name = "Pinned 6", query = "", pinned = true });
        var unpinned = await SaveAsync(me, "Loose");
        var pinLater = await me.PatchAsJsonAsync(Url(unpinned.Id), new { pinned = true });
        for (var i = (await ListAsync(me)).Count; i < SavedFilter.MaxPerUser; i++)
        {
            await SaveAsync(me, $"Filter {i}");
        }

        var tooMany = await me.PostAsJsonAsync(Filters, new { name = "One more", query = "" });

        Assert.Equal(HttpStatusCode.Conflict, sixthPin.StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, pinLater.StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, tooMany.StatusCode);
        Assert.Equal(SavedFilter.MaxPerUser, (await ListAsync(me)).Count);
    }

    [Theory]
    [InlineData("month=2026-12")]
    [InlineData("due=overdue&due=week")]
    [InlineData("redirect=https://example.com")]
    public async Task Queries_with_keys_a_view_does_not_use_are_rejected(string query)
    {
        var me = await factory.CreateSignedInClientAsync();

        var response = await me.PostAsJsonAsync(Filters, new { name = "Bad", query });

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Theory]
    [InlineData("")]
    [InlineData("This name is far too long for a saved filter because it goes past sixty")]
    public async Task Names_must_be_1_to_60_characters(string name)
    {
        var me = await factory.CreateSignedInClientAsync();

        var response = await me.PostAsJsonAsync(Filters, new { name, query = "" });

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Fact]
    public async Task Signed_out_callers_get_401()
    {
        var response = await factory.CreateHttpsClient().GetAsync(new Uri(Filters, UriKind.Relative));

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }
}

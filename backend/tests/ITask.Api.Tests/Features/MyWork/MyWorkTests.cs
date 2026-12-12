using System.Net;
using System.Net.Http.Json;
using ITask.Api.Common.Cards;
using ITask.Api.Domain;
using ITask.Api.Features.MyWork.QueryMyWork;
using ITask.Api.Tests.Infrastructure;

namespace ITask.Api.Tests.Features.MyWork;

public sealed class MyWorkTests(ApiFactory factory) : IClassFixture<ApiFactory>
{
    private const string Work = "/api/me/work";

    /// <summary>A board owned by <c>Me</c> with its default lists, and a helper to add assigned cards.</summary>
    private sealed record Setup(HttpClient Me, Guid MyId, Guid BoardId, List<Guid> Lists)
    {
        public string CardUrl(Guid id) => $"{CardTestKit.Cards(BoardId)}/{id}";

        public async Task<Guid> CardAsync(string title, DateTimeOffset? due = null, bool assign = true, int list = 0, HttpClient? by = null, Guid? board = null)
        {
            var client = by ?? Me;
            var boardId = board ?? BoardId;
            var lists = board is null ? Lists : (await client.GetListsAsync(boardId)).Select(l => l.Id).ToList();
            var card = await client.CreateCardAsync(boardId, lists[list], title);
            var url = $"{CardTestKit.Cards(boardId)}/{card.Id}";
            if (due is not null)
            {
                (await client.PatchAsJsonAsync(url, new { dueAt = due })).EnsureSuccessStatusCode();
            }

            if (assign)
            {
                (await client.PutAsJsonAsync($"{url}/assignees", new { userIds = new[] { MyId } })).EnsureSuccessStatusCode();
            }

            return card.Id;
        }
    }

    private async Task<Setup> SetupAsync()
    {
        var me = await factory.CreateSignedInClientAsync();
        var boardId = await me.CreateBoardAsync("Mine");
        var lists = (await me.GetListsAsync(boardId)).Select(l => l.Id).ToList();
        return new Setup(me, await me.GetUserIdAsync(), boardId, lists);
    }

    private static async Task<QueryMyWork.Summary> SummaryAsync(HttpClient client, string query = "")
    {
        var response = await client.GetAsync(new Uri($"{Work}{query}", UriKind.Relative));
        response.EnsureSuccessStatusCode();
        return (await response.Content.ReadFromJsonAsync<QueryMyWork.Summary>())!;
    }

    private static List<string> Titles(QueryMyWork.Summary summary, string section) =>
        [.. summary.Sections[section].Items.Select(i => i.Title)];

    [Fact]
    public async Task Cards_land_in_exactly_one_section_in_order()
    {
        var s = await SetupAsync();
        var now = DateTimeOffset.UtcNow;
        var weekEnd = DueBuckets.Week(now, TimeZoneInfo.Utc).To;
        await s.CardAsync("Late older", now.AddDays(-3));
        await s.CardAsync("Late newer", now.AddDays(-1));
        await s.CardAsync("This week", weekEnd.AddMinutes(-1));
        var blocker = await s.CardAsync("Blocker", null, assign: false);
        var blocked = await s.CardAsync("Waiting", weekEnd.AddDays(3));
        (await s.Me.PutAsync(new Uri($"{s.CardUrl(blocked)}/blocked-by/{blocker}", UriKind.Relative), null)).EnsureSuccessStatusCode();
        await s.CardAsync("Later", weekEnd.AddDays(2));
        await s.CardAsync("Someday");
        var done = await s.CardAsync("Shipped");
        (await s.Me.PostEmptyAsync($"{s.CardUrl(done)}/complete")).EnsureSuccessStatusCode();
        await s.CardAsync("Not mine", now.AddDays(-1), assign: false);

        var summary = await SummaryAsync(s.Me, "?tz=UTC");

        Assert.Equal(["Late older", "Late newer"], Titles(summary, "overdue"));
        Assert.Equal(["This week"], Titles(summary, "week"));
        Assert.Equal(["Waiting"], Titles(summary, "blocked"));
        Assert.Equal(["Later", "Someday"], Titles(summary, "assigned"));
        Assert.Equal(["Shipped"], Titles(summary, "completed"));
        Assert.Equal(new Dictionary<string, int> { ["overdue"] = 2, ["week"] = 1, ["blocked"] = 1, ["assigned"] = 2, ["completed"] = 1 }, summary.Counts);
        var waiting = summary.Sections["blocked"].Items.Single();
        Assert.Equal((true, 1, "Mine", "To do"), (waiting.Blocked, waiting.BlockerCount, waiting.BoardName, waiting.ListName));
        Assert.Matches("^[A-Z]{2,5}-[0-9]+$", waiting.Key);
    }

    [Fact]
    public async Task Only_cards_on_active_boards_and_lists_the_caller_belongs_to_count()
    {
        var s = await SetupAsync();
        await s.CardAsync("Visible");
        var archivedCard = await s.CardAsync("Archived card");
        (await s.Me.PostEmptyAsync($"{s.CardUrl(archivedCard)}/archive")).EnsureSuccessStatusCode();
        await s.CardAsync("On archived list", list: 3);
        (await s.Me.PostEmptyAsync($"/api/boards/{s.BoardId}/lists/{s.Lists[3]}/archive")).EnsureSuccessStatusCode();

        var archivedBoard = await s.Me.CreateBoardAsync("Old");
        await s.CardAsync("On archived board", board: archivedBoard);
        (await s.Me.PostEmptyAsync($"/api/boards/{archivedBoard}/archive")).EnsureSuccessStatusCode();

        // Someone else's board: I'm a member, get assigned, then leave.
        var other = await factory.CreateSignedInClientAsync();
        var theirs = await other.CreateBoardAsync("Theirs");
        var asEditor = await factory.JoinAsAsync(other, theirs, BoardRole.Editor);
        var editorId = await asEditor.GetUserIdAsync();
        var theirLists = (await other.GetListsAsync(theirs)).Select(l => l.Id).ToList();
        var shared = await other.CreateCardAsync(theirs, theirLists[0], "Left behind");
        (await other.PutAsJsonAsync($"{CardTestKit.Cards(theirs)}/{shared.Id}/assignees", new { userIds = new[] { editorId } })).EnsureSuccessStatusCode();
        Assert.Contains("Left behind", Titles(await SummaryAsync(asEditor), "assigned"));
        (await other.DeleteAsync(new Uri($"/api/boards/{theirs}/members/{editorId}", UriKind.Relative))).EnsureSuccessStatusCode();

        var summary = await SummaryAsync(s.Me);
        var stranger = await SummaryAsync(await factory.CreateSignedInClientAsync());

        Assert.Equal(["Visible"], summary.Sections.Values.SelectMany(p => p.Items).Select(i => i.Title));
        Assert.Empty((await SummaryAsync(asEditor)).Sections.Values.SelectMany(p => p.Items));
        Assert.All(stranger.Counts.Values, c => Assert.Equal(0, c));
    }

    [Fact]
    public async Task Another_members_cards_never_show_even_on_a_shared_board()
    {
        var board = await factory.CreateBoardWithMembersAsync();
        var lists = (await board.Owner.GetListsAsync(board.BoardId)).Select(l => l.Id).ToList();
        var ownerId = await board.Owner.GetUserIdAsync();
        var card = await board.Owner.CreateCardAsync(board.BoardId, lists[0], "Owner's");
        (await board.Owner.PutAsJsonAsync($"{CardTestKit.Cards(board.BoardId)}/{card.Id}/assignees", new { userIds = new[] { ownerId } })).EnsureSuccessStatusCode();

        Assert.Equal(1, (await SummaryAsync(board.Owner)).Counts["assigned"]);
        Assert.Equal(0, (await SummaryAsync(board.Editor)).Counts["assigned"]);
        Assert.Equal(0, (await SummaryAsync(board.Stranger)).Counts["assigned"]);
    }

    [Fact]
    public async Task Sections_page_with_a_cursor_without_gaps_or_repeats()
    {
        var s = await SetupAsync();
        var start = DateTimeOffset.UtcNow.AddDays(30);
        var expected = new List<string>();
        for (var i = 0; i < 5; i++)
        {
            var title = $"Dated {i}";
            await s.CardAsync(title, start.AddDays(i));
            expected.Add(title);
        }

        // Same due date: ties break by id.
        await s.CardAsync("Tie A", start.AddDays(10));
        await s.CardAsync("Tie B", start.AddDays(10));
        for (var i = 0; i < 3; i++)
        {
            await s.CardAsync($"Undated {i}");
        }

        var seen = new List<string>();
        string? cursor = null;
        do
        {
            var url = $"{Work}?section=assigned&limit=2{(cursor is null ? "" : $"&cursor={cursor}")}";
            var page = (await s.Me.GetFromJsonAsync<QueryMyWork.Page>(url))!;
            Assert.True(page.Items.Count <= 2);
            seen.AddRange(page.Items.Select(i => i.Title));
            cursor = page.NextCursor;
        }
        while (cursor is not null);

        Assert.Equal(10, seen.Count);
        Assert.Equal(seen.Count, seen.Distinct().Count());
        Assert.Equal(expected, seen.Take(5));
        Assert.Equal(["Tie A", "Tie B"], seen.Skip(5).Take(2).Order());
        Assert.All(seen.Skip(7), t => Assert.StartsWith("Undated", t, StringComparison.Ordinal));
    }

    [Fact]
    public async Task Filters_match_due_priority_text_label_names_and_blocked()
    {
        var s = await SetupAsync();
        var now = DateTimeOffset.UtcNow;
        var urgent = await s.CardAsync("Fix login", now.AddDays(20));
        (await s.Me.PatchAsJsonAsync(s.CardUrl(urgent), new { priority = "Urgent" })).EnsureSuccessStatusCode();
        await s.CardAsync("Write docs", now.AddDays(-1));

        var other = await s.Me.CreateBoardAsync("Second");
        var labelled = await s.CardAsync("Tag me", board: other);
        var label = await s.Me.PostAsJsonAsync($"/api/boards/{other}/labels", new { name = "Bug", color = "#E11D48" });
        var labelId = (await label.Content.ReadFromJsonAsync<System.Text.Json.JsonElement>()).GetProperty("id").GetGuid();
        (await s.Me.PutAsJsonAsync($"{CardTestKit.Cards(other)}/{labelled}/labels", new { labelIds = new[] { labelId } })).EnsureSuccessStatusCode();

        static IEnumerable<string> All(QueryMyWork.Summary summary) => summary.Sections.Values.SelectMany(p => p.Items).Select(i => i.Title);

        Assert.Equal(["Write docs"], All(await SummaryAsync(s.Me, "?due=overdue")));
        Assert.Equal(["Fix login"], All(await SummaryAsync(s.Me, "?priority=Urgent")));
        Assert.Equal(["Write docs"], All(await SummaryAsync(s.Me, "?q=DOCS")));
        Assert.Equal(["Tag me"], All(await SummaryAsync(s.Me, "?labels=bug")));
        Assert.Empty(All(await SummaryAsync(s.Me, "?blocked=yes")));
        Assert.Equal(3, All(await SummaryAsync(s.Me, "?blocked=no")).Count());
        var hidden = await SummaryAsync(s.Me, "?completed=false");
        Assert.DoesNotContain("completed", hidden.Counts.Keys);
    }

    [Fact]
    public async Task The_week_ends_on_sunday_in_the_given_time_zone()
    {
        var s = await SetupAsync();
        var now = DateTimeOffset.UtcNow;
        var kiritimati = TimeZoneInfo.FindSystemTimeZoneById("Pacific/Kiritimati");
        var due = DueBuckets.Week(now, kiritimati).To.AddHours(1);
        await s.CardAsync("Edge", due);

        var east = await SummaryAsync(s.Me, "?tz=Pacific/Kiritimati");
        var utc = await SummaryAsync(s.Me, "?tz=UTC");

        Assert.Equal(["Edge"], Titles(east, "assigned"));
        var utcSection = due < DueBuckets.Week(now, TimeZoneInfo.Utc).To ? "week" : "assigned";
        Assert.Equal(["Edge"], Titles(utc, utcSection));
    }

    [Theory]
    [InlineData("?section=nope")]
    [InlineData("?cursor=1_abc")]
    [InlineData("?section=assigned&cursor=garbage")]
    [InlineData("?section=assigned&limit=51")]
    [InlineData("?due=soon")]
    public async Task Bad_parameters_are_rejected(string query)
    {
        var me = await factory.CreateSignedInClientAsync();

        var response = await me.GetAsync(new Uri($"{Work}{query}", UriKind.Relative));

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Fact]
    public async Task Signed_out_callers_get_401()
    {
        var response = await factory.CreateHttpsClient().GetAsync(new Uri(Work, UriKind.Relative));

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }
}

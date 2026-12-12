using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using ITask.Api.Common.Automations;
using ITask.Api.Common.Cards;
using ITask.Api.Common.Templates;
using ITask.Api.Domain;
using ITask.Api.Features.Templates.CreateBoardFromTemplate;
using ITask.Api.Tests.Infrastructure;
using Microsoft.EntityFrameworkCore;
using static ITask.Api.Tests.Infrastructure.AutomationTestKit;

namespace ITask.Api.Tests.Features.Lists;

public sealed class WipLimitTests(ApiFactory factory) : IClassFixture<ApiFactory>
{
    /// <summary>A board with members and two open cards in In progress (the second list).</summary>
    private sealed record Setup(BoardTestKit.BoardWithMembers Board, Guid Todo, Guid Doing, CardSummary Waiting, IReadOnlyList<CardSummary> InProgress)
    {
        public Guid BoardId => Board.BoardId;

        public HttpClient Owner => Board.Owner;

        public string Wip => $"/api/boards/{BoardId}/lists/{Doing}/wip-limit";

        public string CardUrl(Guid id) => $"{CardTestKit.Cards(BoardId)}/{id}";
    }

    private async Task<Setup> SetupAsync()
    {
        var board = await factory.CreateBoardWithMembersAsync();
        var lists = (await board.Owner.GetListsAsync(board.BoardId)).Select(l => l.Id).ToList();
        var waiting = await board.Owner.CreateCardAsync(board.BoardId, lists[0], "Waiting");
        var a = await board.Owner.CreateCardAsync(board.BoardId, lists[1], "A");
        var b = await board.Owner.CreateCardAsync(board.BoardId, lists[1], "B");
        return new Setup(board, lists[0], lists[1], waiting, [a, b]);
    }

    private static async Task<AutomationView> SetAsync(HttpClient client, Setup s, int max, string mode)
    {
        var response = await client.PutAsJsonAsync(s.Wip, new { max, mode });
        response.EnsureSuccessStatusCode();
        return (await response.Content.ReadFromJsonAsync<AutomationView>())!;
    }

    private static async Task<GetBoardListsWip?> WipOfAsync(Setup s)
    {
        var lists = await s.Owner.GetFromJsonAsync<JsonElement>($"/api/boards/{s.BoardId}/lists");
        var doing = lists.EnumerateArray().Single(l => l.GetProperty("id").GetGuid() == s.Doing);
        var wip = doing.GetProperty("wip");
        return wip.ValueKind == JsonValueKind.Null
            ? null
            : new GetBoardListsWip(wip.GetProperty("max").GetInt32(), wip.GetProperty("mode").GetString()!);
    }

    private sealed record GetBoardListsWip(int Max, string Mode);

    [Fact]
    public async Task An_editor_sets_a_limit_that_shows_on_the_list_and_as_a_doorway()
    {
        var s = await SetupAsync();

        var rule = await SetAsync(s.Board.Editor, s, 3, "Block");

        Assert.Equal(("Doorway", "Enter", "Block", true), (rule.Kind.ToString(), rule.Direction.ToString(), rule.Mode.ToString(), rule.Enabled));
        Assert.Equal("In progress WIP limit", rule.Name);
        Assert.Equal(3, Assert.Single(rule.Conditions).Max);
        Assert.Equal(new GetBoardListsWip(3, "Block"), await WipOfAsync(s));
        var listed = await s.Board.Viewer.GetFromJsonAsync<List<AutomationView>>(AutomationTestKit.Automations(s.BoardId));
        Assert.Equal(rule.Id, Assert.Single(listed!).Id);
        Assert.Contains("automation.created", await factory.ActivityTypesAsync(s.BoardId));
    }

    [Fact]
    public async Task Setting_again_updates_the_same_doorway_and_remove_deletes_it()
    {
        var s = await SetupAsync();
        var first = await SetAsync(s.Owner, s, 3, "Warn");

        var second = await SetAsync(s.Board.Editor, s, 5, "Block");

        Assert.Equal(first.Id, second.Id);
        Assert.Equal(new GetBoardListsWip(5, "Block"), await WipOfAsync(s));
        Assert.Equal(HttpStatusCode.NoContent, (await s.Board.Editor.DeleteAsync(new Uri(s.Wip, UriKind.Relative))).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await s.Board.Editor.DeleteAsync(new Uri(s.Wip, UriKind.Relative))).StatusCode);
        Assert.Null(await WipOfAsync(s));
        Assert.Contains("automation.deleted", await factory.ActivityTypesAsync(s.BoardId));
    }

    [Theory]
    [InlineData("Viewer", HttpStatusCode.Forbidden)]
    [InlineData("Stranger", HttpStatusCode.NotFound)]
    public async Task Only_editors_and_owners_set_or_remove_limits(string role, HttpStatusCode expected)
    {
        var s = await SetupAsync();
        await SetAsync(s.Owner, s, 3, "Block");
        var client = s.Board.For(role);

        Assert.Equal(expected, (await client.PutAsJsonAsync(s.Wip, new { max = 4, mode = "Warn" })).StatusCode);
        Assert.Equal(expected, (await client.DeleteAsync(new Uri(s.Wip, UriKind.Relative))).StatusCode);
    }

    [Theory]
    [InlineData(0, "Block")]
    [InlineData(1000, "Warn")]
    [InlineData(3, "Fix")]
    public async Task Limits_must_be_1_to_999_and_warn_or_block(int max, string mode)
    {
        var s = await SetupAsync();

        var response = await s.Owner.PutAsJsonAsync(s.Wip, new { max, mode });

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Fact]
    public async Task The_general_automation_endpoints_cannot_create_wip_requirements()
    {
        var s = await SetupAsync();

        var doorway = await s.Owner.PostAutomationAsync(s.BoardId, Doorway(s.Doing, "Enter", "Block", [new { type = "wip.room", max = 2 }]));
        var rule = await s.Owner.PostAutomationAsync(s.BoardId,
            Rule(new { type = "card.completed" }, [new { type = "complete" }], [new { type = "wip.room", max = 2 }]));

        Assert.Equal(HttpStatusCode.BadRequest, doorway.StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, rule.StatusCode);
    }

    [Fact]
    public void The_catalog_rejects_wip_combined_with_other_parts_or_on_leave_and_fix()
    {
        var list = Guid.NewGuid();
        var board = new BoardContext(new Dictionary<Guid, string> { [list] = "Doing" }, new Dictionary<Guid, string>(), new Dictionary<Guid, (string, BoardRole)>());
        AutomationSpec Spec(params ConditionSpec[] conditions) =>
            new(AutomationSpec.DoorwayTrigger(list, DoorwayDirection.Enter), conditions, []);
        var wip = new ConditionSpec(AutomationCatalog.IfWipRoom, Max: 3);

        Assert.Empty(AutomationCatalog.Validate(AutomationKind.Doorway, list, DoorwayDirection.Enter, DoorwayMode.Warn, Spec(wip), board));
        Assert.NotEmpty(AutomationCatalog.Validate(AutomationKind.Doorway, list, DoorwayDirection.Enter, DoorwayMode.Block,
            Spec(wip, new ConditionSpec(AutomationCatalog.IfAssigneeSet)), board));
        Assert.NotEmpty(AutomationCatalog.Validate(AutomationKind.Doorway, list, DoorwayDirection.Leave, DoorwayMode.Block, Spec(wip), board));
        Assert.NotEmpty(AutomationCatalog.Validate(AutomationKind.Doorway, list, DoorwayDirection.Enter, DoorwayMode.Fix, Spec(wip), board));
    }

    [Fact]
    public async Task A_warn_limit_lets_cards_in_over_the_limit()
    {
        var s = await SetupAsync();
        await SetAsync(s.Owner, s, 2, "Warn");

        var moved = await s.Board.Editor.MoveCardAsync(s.BoardId, s.Waiting, s.Doing);
        var created = await s.Board.Editor.PostAsJsonAsync($"/api/boards/{s.BoardId}/lists/{s.Doing}/cards", new { title = "C" });

        moved.EnsureSuccessStatusCode();
        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
    }

    [Fact]
    public async Task A_block_limit_refuses_moves_and_new_cards_into_a_full_list()
    {
        var s = await SetupAsync();
        await SetAsync(s.Owner, s, 2, "Block");

        var moved = await s.Board.Editor.MoveCardAsync(s.BoardId, s.Waiting, s.Doing);
        var created = await s.Owner.PostAsJsonAsync($"/api/boards/{s.BoardId}/lists/{s.Doing}/cards", new { title = "C" });

        Assert.Equal(HttpStatusCode.Conflict, moved.StatusCode);
        var problem = await moved.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal("doorway", problem.GetProperty("code").GetString());
        Assert.Equal("In progress is full (2/2 open cards).", problem.GetProperty("title").GetString());
        Assert.Equal((2, 2), (problem.GetProperty("wip").GetProperty("open").GetInt32(), problem.GetProperty("wip").GetProperty("max").GetInt32()));
        Assert.Equal(HttpStatusCode.Conflict, created.StatusCode);
        var lists = await s.Owner.GetListsAsync(s.BoardId);
        Assert.Equal(2, lists.Single(l => l.Id == s.Doing).Cards.Count);

        // Moving within the full list is not entering it.
        var top = s.InProgress[1];
        (await s.Board.Editor.MoveCardAsync(s.BoardId, top, s.Doing, afterId: s.InProgress[0].Id)).EnsureSuccessStatusCode();
    }

    [Fact]
    public async Task Completed_and_archived_cards_do_not_count()
    {
        var s = await SetupAsync();
        await SetAsync(s.Owner, s, 2, "Block");
        (await s.Owner.PostEmptyAsync($"{s.CardUrl(s.InProgress[0].Id)}/complete")).EnsureSuccessStatusCode();

        (await s.Board.Editor.MoveCardAsync(s.BoardId, s.Waiting, s.Doing)).EnsureSuccessStatusCode();
        var full = await s.Owner.PostAsJsonAsync($"/api/boards/{s.BoardId}/lists/{s.Doing}/cards", new { title = "C" });
        Assert.Equal(HttpStatusCode.Conflict, full.StatusCode);

        (await s.Owner.PostEmptyAsync($"{s.CardUrl(s.InProgress[1].Id)}/archive")).EnsureSuccessStatusCode();
        var created = await s.Owner.PostAsJsonAsync($"/api/boards/{s.BoardId}/lists/{s.Doing}/cards", new { title = "C" });
        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
    }

    [Fact]
    public async Task A_completed_card_fits_into_a_full_list()
    {
        var s = await SetupAsync();
        await SetAsync(s.Owner, s, 2, "Block");
        (await s.Owner.PostEmptyAsync($"{s.CardUrl(s.Waiting.Id)}/complete")).EnsureSuccessStatusCode();
        var waiting = (await s.Owner.GetListsAsync(s.BoardId)).SelectMany(l => l.Cards).Single(c => c.Id == s.Waiting.Id);

        (await s.Board.Editor.MoveCardAsync(s.BoardId, waiting, s.Doing)).EnsureSuccessStatusCode();
    }

    [Fact]
    public async Task Only_owners_move_a_card_into_a_full_list_anyway_and_it_is_recorded()
    {
        var s = await SetupAsync();
        await SetAsync(s.Owner, s, 2, "Block");
        var body = new { listId = s.Doing, rowVersion = s.Waiting.RowVersion, overrideDoorway = true };

        var editor = await s.Board.Editor.PutAsJsonAsync($"{s.CardUrl(s.Waiting.Id)}/position", body);
        Assert.Equal(HttpStatusCode.Conflict, editor.StatusCode);
        Assert.DoesNotContain("doorway.overridden", await factory.ActivityTypesAsync(s.BoardId));

        var owner = await s.Owner.PutAsJsonAsync($"{s.CardUrl(s.Waiting.Id)}/position", body);

        owner.EnsureSuccessStatusCode();
        Assert.Equal(3, (await s.Owner.GetListsAsync(s.BoardId)).Single(l => l.Id == s.Doing).Cards.Count);
        string? data = null;
        await factory.WithDbAsync(async db => data = await db.Activity
            .Where(a => a.BoardId == s.BoardId && a.Type == "doorway.overridden")
            .Select(a => a.Data)
            .SingleAsync());
        Assert.Contains("In progress WIP limit", data);
        Assert.Contains(ListDoorways.WipUnmet, data);
    }

    [Fact]
    public async Task A_disabled_limit_does_not_block_or_show()
    {
        var s = await SetupAsync();
        var rule = await SetAsync(s.Owner, s, 2, "Block");

        (await s.Owner.PutAsJsonAsync($"{AutomationTestKit.Automations(s.BoardId)}/{rule.Id}/enabled", new { enabled = false })).EnsureSuccessStatusCode();

        Assert.Null(await WipOfAsync(s));
        (await s.Board.Editor.MoveCardAsync(s.BoardId, s.Waiting, s.Doing)).EnsureSuccessStatusCode();
    }

    [Fact]
    public async Task Templates_create_warn_limits_and_saving_a_board_keeps_the_limit()
    {
        var client = await factory.CreateSignedInClientAsync();
        var response = await client.PostAsJsonAsync("/api/templates/kanban/boards", new CreateBoardFromTemplate.Request("Flow"));
        var board = (await response.Content.ReadFromJsonAsync<CreateBoardFromTemplate.Response>())!;

        var lists = await client.GetFromJsonAsync<JsonElement>($"/api/boards/{board.Id}/lists");
        var doing = lists.EnumerateArray().Single(l => l.GetProperty("name").GetString() == "In progress");
        Assert.Equal(3, doing.GetProperty("wip").GetProperty("max").GetInt32());
        Assert.Equal("Warn", doing.GetProperty("wip").GetProperty("mode").GetString());

        var saved = await client.PostAsJsonAsync($"/api/boards/{board.Id}/templates", new { name = "WIP template round trip", includeCards = false });
        Assert.Equal(HttpStatusCode.Created, saved.StatusCode);
        TemplateContent? content = null;
        await factory.WithDbAsync(async db =>
        {
            var json = await db.BoardTemplates.Where(t => t.Name == "WIP template round trip").Select(t => t.Content).FirstAsync();
            content = TemplateContent.Parse(json);
        });
        Assert.Equal(3, content!.Lists.Single(l => l.Name == "In progress").WipLimit);
    }
}

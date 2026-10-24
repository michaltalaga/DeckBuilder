using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using DeckBuilder.Api.Data;
using DeckBuilder.Contracts;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace DeckBuilder.Api.Tests;

public class DeckChatEndpointTests : IClassFixture<ClaudeApiFactory>
{
    private const string Collection = "4 Doom Blade\n4 Viscera Seer\n4 Blood Artist";

    private readonly ClaudeApiFactory _factory;

    public DeckChatEndpointTests(ClaudeApiFactory factory)
    {
        _factory = factory;
    }

    private HttpClient Client(bool signedIn = false)
    {
        var client = _factory.CreateClient();
        client.DefaultRequestHeaders.Add("X-Requested-With", "XMLHttpRequest");
        if (signedIn) client.DefaultRequestHeaders.Add(TestAuthHandler.Header, "Tester");
        return client;
    }

    private static DeckChatRequest Ask(string message, IReadOnlyList<ChatMessageDto>? conversation = null)
        => new(Collection, null, null, "en", "", [new("Doom Blade", 4)], ["Doom Blade"], null, conversation, message);

    private static async Task<ChatResponse> PostAsync(HttpClient client, DeckChatRequest request)
    {
        using var message = await client.PostAsync("/api/decks/chat", JsonContent.Create(request, ContractsJsonContext.Default.DeckChatRequest));
        Assert.True(message.IsSuccessStatusCode, $"{(int)message.StatusCode} {await message.Content.ReadAsStringAsync()}");
        return (await message.Content.ReadFromJsonAsync(ContractsJsonContext.Default.ChatResponse))!;
    }

    private static async Task<ChatReplyDto> ReplyAsync(HttpClient client, DeckChatRequest request)
    {
        var started = await PostAsync(client, request);
        Assert.Equal("running", started.Status);
        for (var i = 0; i < 200; i++)
        {
            var job = (await client.GetFromJsonAsync($"/api/ai/jobs/{started.JobId}", ContractsJsonContext.Default.AiJobDto))!;
            if (job.Status != "running")
            {
                Assert.True(job.Status == "done", job.Error);
                Assert.Equal("chat", job.Kind);
                return job.Chat!;
            }
            await Task.Delay(50);
        }
        throw new TimeoutException("the job did not finish");
    }

    [Fact]
    public async Task AQuestionGetsAnAnswerAndTheChangesItLeadsToAreChecked()
    {
        using var client = Client();
        // A deck the local account keeps: asking about it changes nothing.
        CustomDeckDto deck;
        using (var post = await client.PostAsync("/api/custom-decks", JsonContent.Create(new SaveCustomDeckRequest("Sacrifice", "", [new("Doom Blade", 4)], ["Doom Blade"]),
                   ContractsJsonContext.Default.SaveCustomDeckRequest)))
            deck = (await post.Content.ReadFromJsonAsync(ContractsJsonContext.Default.CustomDeckDto))!;

        _factory.Claude.Answer = (schema, input) =>
        {
            Assert.Contains("\"reply\"", schema);
            Assert.Contains("4 in deck, pinned, 4 owned · Doom Blade", input);
            // The player's other cards come with the deck, so the reply can recommend them.
            Assert.Contains("· Blood Artist", input);
            Assert.DoesNotContain("The conversation so far", input);
            Assert.EndsWith("The player's new message, to reply to:\nWhy is Doom Blade here?\n", input);
            return JsonDocument.Parse($$"""{"reply":"[[{{FakeClaude.IdOf(input, "Doom Blade")}}]] kills the creature that matters.","changes":[]}""").RootElement;
        };
        var calls = _factory.Claude.Calls;
        var question = Ask("Why is Doom Blade here?");
        var answer = await ReplyAsync(client, question);
        Assert.Equal("[[Doom Blade]] kills the creature that matters.", answer.Text);
        Assert.Empty(answer.Changes);
        Assert.Equal(calls + 1, _factory.Claude.Calls);

        // The same question about the same deck: the reply kept, no new question (a reload picks the reply up this way).
        var again = await PostAsync(client, question);
        Assert.Equal(("ready", answer.Text), (again.Status, again.Reply!.Text));
        Assert.Equal(calls + 1, _factory.Claude.Calls);

        // The next message carries the conversation so far; the changes the reply proposes are checked: the pinned card stays.
        _factory.Claude.Answer = (_, input) =>
        {
            var blade = FakeClaude.IdOf(input, "Doom Blade");
            Assert.Contains($"Player: Why is Doom Blade here?\nYou: [[{blade}]] kills the creature that matters.\n", input);
            Assert.EndsWith("The player's new message, to reply to:\nAdd a sacrifice engine.\n", input);
            return JsonDocument.Parse($$"""
                {"reply":"[[{{FakeClaude.IdOf(input, "Blood Artist")}}]] drains on every death.",
                 "changes":[
                   {"add":"{{FakeClaude.IdOf(input, "Blood Artist")}}","copies":4,"remove":[],"roles":["engine"],"why":"Drains on every death."},
                   {"add":"{{FakeClaude.IdOf(input, "Viscera Seer")}}","copies":4,"remove":[{"card":"{{blade}}","copies":2}],"roles":["engine"],"why":"The outlet."}]}
                """).RootElement;
        };
        var conversation = new List<ChatMessageDto>
        {
            new(ChatRoles.Player, "Why is Doom Blade here?", DateTime.UtcNow),
            new(ChatRoles.Claude, answer.Text, answer.CreatedAt, answer.Changes, answer.Free, answer.Dropped, [new("Doom Blade", 4)]),
        };
        var proposed = await ReplyAsync(client, Ask("Add a sacrifice engine.", conversation));
        Assert.Equal("[[Blood Artist]] drains on every death.", proposed.Text);
        Assert.Equal([("Blood Artist", 4, 4), ("Viscera Seer", 4, 4)], proposed.Changes.Select(c => (c.Card.Name, c.Copies, c.Owned)));
        Assert.All(proposed.Changes, c => Assert.Empty(c.Out));
        Assert.Equal("Drains on every death.", proposed.Changes[0].Why);
        Assert.Contains("Doom Blade stays: it is pinned.", proposed.Dropped);
        Assert.True(proposed.Free > 0);

        // Nothing changed: the deck is as it was kept.
        var kept = (await client.GetFromJsonAsync("/api/custom-decks", ContractsJsonContext.Default.IReadOnlyListCustomDeckDto))!.Single(d => d.Id == deck.Id);
        Assert.Equal([new DeckCardDto("Doom Blade", 4)], kept.Cards);
    }

    [Fact]
    public async Task AMessageIsNeededAndAskingWithoutClaudeSaysSo()
    {
        using var client = Client();
        foreach (var bad in new[] { Ask(""), Ask(new string('x', 1001)), Ask("Why?") with { Cards = [] } })
        {
            using var response = await client.PostAsync("/api/decks/chat", JsonContent.Create(bad, ContractsJsonContext.Default.DeckChatRequest));
            Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        }

        using var factory = new ClaudeApiFactory();
        await ((IAsyncLifetime)factory).InitializeAsync();
        factory.Claude.Available = false;
        using var off = factory.CreateClient();
        off.DefaultRequestHeaders.Add("X-Requested-With", "XMLHttpRequest");
        Assert.Equal("unavailable", (await PostAsync(off, Ask("Why?"))).Status);
        Assert.Equal(0, factory.Claude.Calls);
        await ((IAsyncLifetime)factory).DisposeAsync();
    }

    [Fact]
    public async Task ADeckKeepsItsConversationUntilANewOneOrTheDeckIsDeleted()
    {
        using var client = Client();
        CustomDeckDto deck;
        using (var post = await client.PostAsync("/api/custom-decks", JsonContent.Create(new SaveCustomDeckRequest("Deck", "", [new("Doom Blade", 4)], []),
                   ContractsJsonContext.Default.SaveCustomDeckRequest)))
            deck = (await post.Content.ReadFromJsonAsync(ContractsJsonContext.Default.CustomDeckDto))!;
        var path = $"/api/custom-decks/{deck.Id}/chat";
        async Task<IReadOnlyList<ChatMessageDto>> GetAsync() => (await client.GetFromJsonAsync(path, ContractsJsonContext.Default.DeckChatDto))!.Messages;
        async Task PutAsync(params ChatMessageDto[] messages)
        {
            using var put = await client.PutAsync(path, JsonContent.Create(new DeckChatDto(messages), ContractsJsonContext.Default.DeckChatDto));
            Assert.Equal(HttpStatusCode.OK, put.StatusCode);
        }

        Assert.Empty(await GetAsync());
        var change = new ChangeDto(new CardRefDto("Viscera Seer", "{B}", "Creature — Vampire Wizard", null, null, null), 2, 4, 0, "common", [], ["engine"], "The outlet.");
        var question = new ChatMessageDto(ChatRoles.Player, "  Add an outlet. ", DateTime.UtcNow);
        var reply = new ChatMessageDto(ChatRoles.Claude, "[[Viscera Seer]] is the outlet.", DateTime.UtcNow, [change], 32, [], [new("Doom Blade", 4)], [0, 0, 5]);
        await PutAsync(question, reply, new ChatMessageDto("system", "Not a message of the conversation.", DateTime.UtcNow));
        var kept = await GetAsync();
        // Texts trimmed, made changes once each and only ones the message has; only the player's and Claude's messages.
        Assert.Equal([ChatRoles.Player, ChatRoles.Claude], kept.Select(m => m.Role));
        Assert.Equal("Add an outlet.", kept[0].Text);
        Assert.Equal([0], kept[1].Applied);
        Assert.Equal(("Viscera Seer", 2), (kept[1].Changes!.Single().Card.Name, kept[1].Changes!.Single().Copies));
        Assert.Equal([new DeckCardDto("Doom Blade", 4)], kept[1].Deck);

        // A new conversation: none kept.
        using (var delete = await client.DeleteAsync(path))
            Assert.Equal(HttpStatusCode.NoContent, delete.StatusCode);
        Assert.Empty(await GetAsync());
        await PutAsync(question);
        await PutAsync();
        Assert.Empty(await GetAsync());

        // Only the user's own deck; a visitor from another machine has its decks on its device.
        await _factory.EnsureTestUserAsync();
        using (var other = Client(signedIn: true))
        using (var denied = await other.GetAsync(path))
            Assert.Equal(HttpStatusCode.NotFound, denied.StatusCode);
        using (var remote = _factory.FromAnotherMachine())
        using (var anonymous = remote.CreateClient())
        using (var denied = await anonymous.GetAsync(path))
            Assert.Equal(HttpStatusCode.Unauthorized, denied.StatusCode);

        // Deleting the deck deletes its conversation.
        await PutAsync(question, reply);
        using (var delete = await client.DeleteAsync($"/api/custom-decks/{deck.Id}"))
            Assert.Equal(HttpStatusCode.NoContent, delete.StatusCode);
        using (var gone = await client.GetAsync(path))
            Assert.Equal(HttpStatusCode.NotFound, gone.StatusCode);
        using var scope = _factory.Services.CreateScope();
        Assert.False(await scope.ServiceProvider.GetRequiredService<AppDbContext>().DeckChats.AnyAsync(c => c.DeckId == deck.Id));
    }
}

using System.Text.Json;
using DeckBuilder.Core.Claude;

namespace DeckBuilder.Core.Tests;

public class ClaudeCliTests
{
    [Fact]
    public void ReadsTheStructuredAnswer()
    {
        var answer = ClaudeCli.Parse("""{"type":"result","is_error":false,"result":"","structured_output":{"cards":[]}}""", "");
        Assert.Equal(JsonValueKind.Array, answer.GetProperty("cards").ValueKind);
    }

    [Fact]
    public void FallsBackToJsonInTheResultText()
    {
        var answer = ClaudeCli.Parse("""{"type":"result","is_error":false,"result":"```json\n{\"cards\":[{\"name\":\"Opt\"}]}\n```"}""", "");
        Assert.Equal("Opt", answer.GetProperty("cards")[0].GetProperty("name").GetString());
    }

    [Fact]
    public void SignInAndUsageErrorsAreFatal()
    {
        var auth = Assert.Throws<ClaudeCliException>(() => ClaudeCli.Parse("""{"is_error":true,"result":"Failed to authenticate: OAuth session expired and could not be refreshed"}""", ""));
        Assert.True(auth.Fatal);
        var other = Assert.Throws<ClaudeCliException>(() => ClaudeCli.Parse("""{"is_error":true,"result":"Overloaded"}""", ""));
        Assert.False(other.Fatal);
        Assert.False(Assert.Throws<ClaudeCliException>(() => ClaudeCli.Parse("not json", "boom")).Fatal);
    }
}

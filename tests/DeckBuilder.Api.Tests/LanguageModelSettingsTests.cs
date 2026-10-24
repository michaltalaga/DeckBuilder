using System.Net.Http.Json;
using DeckBuilder.Api.Ai;
using DeckBuilder.Contracts;
using DeckBuilder.Core.Llm;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

namespace DeckBuilder.Api.Tests;

public class LanguageModelSettingsTests
{
    [Fact]
    public async Task TheSettingsPickTheModelAndTheStatusSaysWhetherItCanBeAsked()
    {
        using var api = new ApiFactory();
        using var factory = api.WithWebHostBuilder(builder =>
        {
            builder.UseSetting("LanguageModel:Provider", "claude-code");
            builder.UseSetting("LanguageModel:Command", Path.Combine(Path.GetTempPath(), "no-such-folder", "claude"));
        });
        using var client = factory.CreateClient();

        var status = await client.GetFromJsonAsync("/api/status", ContractsJsonContext.Default.StatusDto);

        Assert.False(status!.Ai);
        var model = factory.Services.GetRequiredService<ILanguageModel>();
        Assert.Equal("claude-code/opus/xhigh", model.Name);
        Assert.Contains("was not found", model.Unavailable);
    }

    [Fact]
    public void TheAnthropicApiTakesItsKeyAndEffortFromTheSettings()
    {
        using var api = new ApiFactory();
        using var factory = api.WithWebHostBuilder(builder =>
        {
            builder.UseSetting("LanguageModel:Provider", "anthropic");
            builder.UseSetting("LanguageModel:ApiKey", "test-key");
            builder.UseSetting("LanguageModel:Effort", "high");
        });

        var model = factory.Services.GetRequiredService<ILanguageModel>();

        Assert.Equal("anthropic/claude-opus-5-5/high", model.Name);
        Assert.True(model.Available);
    }

    [Fact]
    public async Task TurnedOffItAsksNothing()
    {
        ILanguageModel model = new AiModel(Options.Create(new AiOptions { Enabled = false, Provider = "anthropic", ApiKey = "test-key" }), NullLogger<AiModel>.Instance);

        Assert.False(model.Available);
        Assert.True((await Assert.ThrowsAsync<LanguageModelException>(() => model.AskAsync("system", "{}", "input", CancellationToken.None))).Fatal);
    }
}

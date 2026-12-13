using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.DependencyInjection;
using SentenceStudio.Api.Tests.Infrastructure;
using SentenceStudio.Services;

namespace SentenceStudio.Api.Tests.Ai;

/// <summary>
/// The stand-in AI (scripts/session-stack.sh) must never answer on a host that did not ask for it:
/// the real API with an AI endpoint and no AI:StandIn registers the real Foundry client.
/// </summary>
public sealed class StandInChatClientRegistrationTests : IClassFixture<JwtBearerApiFactory>
{
    private const string Endpoint = "https://example.invalid/openai/v1";
    private readonly JwtBearerApiFactory _factory;

    public StandInChatClientRegistrationTests(JwtBearerApiFactory factory) => _factory = factory;

    [Fact]
    public void WithoutTheSetting_TheApiRegistersTheRealClient()
    {
        using var host = _factory.WithWebHostBuilder(builder =>
            builder.UseSetting("AI:OpenAI:Endpoint", Endpoint));

        foreach (var client in ResolveAll(host.Services))
        {
            client.Should().NotBeOfType<StandInChatClient>();
            client.GetService<OpenAI.Chat.ChatClient>().Should().NotBeNull(
                "the registered client must be the OpenAI SDK client pointed at Foundry");
        }
    }

    [Fact]
    public void WithTheSettingOff_TheApiRegistersTheRealClient()
    {
        using var host = _factory.WithWebHostBuilder(builder =>
        {
            builder.UseSetting("AI:OpenAI:Endpoint", Endpoint);
            builder.UseSetting(AiClientRegistration.StandInSettingKey, "false");
        });

        ResolveAll(host.Services).Should().AllSatisfy(client => client.Should().NotBeOfType<StandInChatClient>());
    }

    [Fact]
    public void WithTheSettingOnInDevelopment_EveryTierIsTheStandIn()
    {
        using var host = _factory.WithWebHostBuilder(builder =>
        {
            builder.UseSetting("AI:OpenAI:Endpoint", Endpoint);
            builder.UseSetting(AiClientRegistration.StandInSettingKey, "true");
        });

        ResolveAll(host.Services).Should().AllSatisfy(client => client.Should().BeOfType<StandInChatClient>());
    }

    private static IChatClient[] ResolveAll(IServiceProvider services) =>
    [
        services.GetRequiredService<IChatClient>(),
        services.GetRequiredKeyedService<IChatClient>(AiTier.Fast.ToKey()),
        services.GetRequiredKeyedService<IChatClient>(AiTier.Reasoning.ToKey())
    ];
}

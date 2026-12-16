using System.Text.Json;
using System.Text.RegularExpressions;
using System.Threading.Channels;
using FluentAssertions;
using Majik.Core.Api.Commands;
using Majik.Core.Api.Dtos;
using Majik.Core.Api.Tests.DeckCardBehaviour;
using Majik.Core.Players.Agents;
using Majik.Core.Random;
using Majik.Core.Simulation;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Simulation;

/// <summary>
/// #5822 — a saved game, restored by replaying it, is copied for the bot's
/// search with the same continuous effects, replacements and handlers as the
/// game it was saved from. Three seats, through the facade.
/// </summary>
[Trait("Category", "DeckCardBehaviour")]
[Trait("NotAGuard", "plays one game; the reflection is in the inventory it compares it by")]
public sealed partial class ACopyOfARestoredGameTests
{
    [Fact]
    public async Task ACopyOfTheRestoredGameHasTheRegistrationsOfACopyOfTheOriginal()
    {
        static GameFacade Position()
        {
            var table = LiveTable.Create(
                new Seat(Hand: ["Monastery Swiftspear"], Battlefield: ["Leyline of the Void", "Mountain"]),
                new Seat(Battlefield: ["Blood Moon", "Breeding Pool"]),
                new Seat(Battlefield: ["Laboratory Maniac", "Bloodsoaked Champion"]));
            return table.Facade;
        }

        using var game = Position();
        var prompts = Channel.CreateUnbounded<PromptDto>();
        using var sub = game.SubscribePrompts(p => prompts.Writer.TryWrite(p));
        var swiftspear = game.Alice.Zones.Hand.GetCards().Single(c => c.Name == "Monastery Swiftspear");
        await game.StartFullGameAsync(firstPlayerSlot: 0, rng: new GameRandom(3)).WaitAsync(HangGuard.Bound);
        var cast = false;
        while (swiftspear.Zone != ZoneType.Battlefield)
        {
            var prompt = await prompts.Reader.ReadAsync().AsTask().WaitAsync(HangGuard.Bound);
            GameCommand answer;
            if (prompt.ExpectedKinds.Contains(nameof(MulliganCommand))) answer = new MulliganCommand(true);
            else if (prompt.ExpectedKinds.Contains(nameof(ChooseManaCommand))) answer = new ChooseManaCommand([]);
            else if (!cast && prompt.PlayerId == game.Alice.Id
                && prompt.LegalActions?.CastableCardIds.Contains(swiftspear.InstanceId) == true)
            {
                cast = true;
                answer = LiveTable.Cast(swiftspear);
            }
            else answer = new PassPriorityCommand();
            await game.SubmitAsync(answer with { PlayerId = prompt.PlayerId }).WaitAsync(HangGuard.Bound);
        }

        var saved = JsonSerializer.Deserialize<GameSnapshot>(JsonSerializer.Serialize(game.SaveSnapshot()))!;
        using var restored = await GameFacade.FromSnapshot(saved, Position).WaitAsync(HangGuard.Bound);

        var original = InACopy(game);
        original.Should().Contain(line => line.StartsWith("effect ", StringComparison.Ordinal))
            .And.Contain(line => line.StartsWith("replacement ", StringComparison.Ordinal))
            .And.Contain(line => line.StartsWith("handler ", StringComparison.Ordinal));
        InACopy(restored).Should().BeEquivalentTo(original);
    }

    /// <summary>The registrations of a copy, its cards and players named
    /// (the restored game's ids are its own).</summary>
    private static List<string> InACopy(GameFacade game)
    {
        var sandbox = SandboxGame.From(game.Seats, new GameRandom(1), _ => new ScriptedAgent { PlainAnswers = true },
            cardRepo: game.Game.Services.Cards);
        var names = sandbox.State.Players.SelectMany(p =>
                p.Zones.Battlefield.GetCards().Concat(p.Zones.Hand.GetCards()).Concat(p.Zones.Library.GetCards())
                    .Concat(p.Zones.Graveyard.GetCards())
                    .Select(c => (Id: $"card:{c.InstanceId}", Name: $"card:{p.Name}/{c.Name}"))
                    .Append((Id: $"card:{p.Id}", Name: p.Name))
                    .Append((Id: $"player:{p.Id}", Name: $"player:{p.Name}")))
            .ToDictionary(x => x.Id, x => x.Name);
        return RegistrationInventory.Of(sandbox.Game.Services)
            .Select(line => Ids().Replace(line, m => names.GetValueOrDefault(m.Value, m.Value.Split(':')[0] + ":elsewhere")))
            .Select(line => Stamp().Replace(line, m => ""))
            // A source id outside the card: prefix, as the effect lines write it.
            .Select(line => Bare().Replace(line, m => names.GetValueOrDefault("card:" + m.Value, "elsewhere")))
            .ToList();
    }

    [GeneratedRegex("(card|player):[0-9a-f-]{36}")]
    private static partial Regex Ids();

    [GeneratedRegex("[0-9a-f]{8}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{12}")]
    private static partial Regex Bare();

    [GeneratedRegex(" @\\d+$")]
    private static partial Regex Stamp();
}

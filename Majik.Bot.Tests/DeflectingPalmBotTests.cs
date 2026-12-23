using FluentAssertions;
using Majik.Core.Cards;
using Majik.Core.Effects;
using Majik.Core.Players;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Bot.Tests;

/// <summary>
/// #5873 — the bot that holds a Deflecting Palm shield and then taps Battlefield Forge for its Lightning Bolt (the
/// AureliaAggro deck holds both cards): the Forge's 1 damage to the bot is prevented, and the Palm's rider deals that 1
/// to the bot as a new event (CR 615.5). Before the fix the game died of a stack overflow at the tap.
/// </summary>
public sealed class DeflectingPalmBotTests : IDisposable
{
    private readonly TestGame _game = new(alice: new(Deck: ["Mountain"]), bob: new(Deck: ["Mountain"]));

    public void Dispose() => _game.Dispose();

    [Fact]
    public async Task TheBotWithAPalmShieldTapsItsForgeForABolt_TheShieldIsUsedOnce_AndTheTurnEnds()
    {
        var alice = _game.Alice;
        _game.Services.Replacements.RegisterSuppressor(new DamageRecursionGuard());
        var dealt = _game.Record<Majik.Core.Domain.DomainEvents.DamageDealtEvent>();
        // The Forge is there as Palm resolves, so it can be the chosen source (CR 609.7).
        _game.Place(alice, "Battlefield Forge");
        var palm = _game.Place(alice, "Deflecting Palm", ZoneType.Hand);
        _game.AddMana(alice, "RW");
        (await _game.CastAsync(alice, palm)).Should().BeTrue();
        await _game.ResolveAsync();
        _game.Services.Replacements.Registered<DamageIntent>().Should().ContainSingle();
        _game.Place(alice, "Lightning Bolt", ZoneType.Hand);
        _game.SetAgent(alice, BotSeat.Create(alice, BotSeat.ConfigFor("Default", seed: 1, "heuristic")));

        await _game.RunTurnAsync(alice);

        _game.Services.Replacements.Registered<DamageIntent>().Should().BeEmpty("the shield saw the Forge's damage, was used up and did not recurse");
        alice.LifeTotal.Should().Be(19);
        dealt.Should().ContainSingle(hit => hit.SourceCard == palm && hit.TargetPlayer == alice && hit.Amount == 1);
    }
}

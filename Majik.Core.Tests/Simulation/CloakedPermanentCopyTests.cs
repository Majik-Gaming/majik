using FluentAssertions;
using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Players.Agents;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Tests.Simulation;

public sealed class CloakedPermanentCopyTests
{
    [Fact]
    public async Task ATrustedCopyKeepsCloakWardThroughTwoCopies()
    {
        using var game = new TestGame(alice: new(Deck: ["Grizzly Bears"]));
        var live = await Cloak(game);
        WardOn(live);

        using var first = new GameCopy(game);
        WardOn(first.Of(live));
        using var second = first.Fork();
        WardOn(second.Of(first.Of(live)));
    }

    [Fact]
    public async Task TurningTheCopyFaceUpDropsItsCloakWard()
    {
        using var game = new TestGame(alice: new(Deck: ["Grizzly Bears"]));
        var live = await Cloak(game);
        using var copy = new GameCopy(game);
        var copied = copy.Of(live);
        WardOn(copied);

        StartingMana.AddManaToPool(copy.Of(game.Alice), Majik.Core.ValueObjects.ManaCost.Parse("{1}{G}"));
        (await copy.ActAsync(game.Alice, new PriorityAction.TurnFaceUp(copied))).Should().BeTrue();
        var turnedUp = (Permanent)copied.UnderlyingCard;
        copy.Of(game.Alice).Zones.Battlefield.GetCards().Should().Contain(turnedUp).And.NotContain(copied);
        turnedUp.EffectiveAbilities.OfType<KeywordAbility>().Should().NotContain(a => a.Keyword == "Ward");
        WardOn(live);
    }

    private static async Task<ManifestedCreature> Cloak(TestGame game)
    {
        await game.EnterAsync(game.Alice, "Cryptic Coat");
        await game.ResolveAsync();
        return game.Alice.Zones.Battlefield.GetCards().OfType<ManifestedCreature>().Single();
    }

    // CR 701.58a, 708.2: ward belongs to this face-down object.
    private static void WardOn(Permanent permanent)
    {
        var ward = permanent.EffectiveAbilities.OfType<KeywordAbility>()
            .Should().ContainSingle(a => a.Keyword == "Ward").Subject;
        ward.Arg.Should().Be(2);
        ward.Source.Should().BeSameAs(permanent);
    }
}

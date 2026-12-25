using FluentAssertions;
using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Events;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

/// <summary>Sai, Master Thopterist, whole: the Thopter its own trigger makes is one of the two artifacts its cost takes.</summary>
[Trait("NotAGuard", "games of one card's two abilities together")]
public sealed class SaiMasterThopteristInAGameTests
{
    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task ItsThopterPaysItsOwnCost(int seats)
    {
        using var game = new TestGame(carol: seats > 2 ? new() : null, dave: seats > 3 ? new() : null);
        game.SetTurn(game.Alice);
        var sai = (Permanent)game.Place(game.Alice, "Sai, Master Thopterist");
        for (var i = 0; i < 3; i++) game.Place(game.Alice, "Island");
        game.Place(game.Bob, "Forest");
        var card = game.Place(game.Alice, "Hill Giant", ZoneType.Library);
        var memnite = game.Place(game.Alice, "Memnite", ZoneType.Hand);
        var bobs = game.Place(game.Bob, "Memnite", ZoneType.Hand);
        Permanent[] Thopters() => [.. game.Players.SelectMany(p => p.Zones.Battlefield.GetCards()).OfType<Permanent>()
            .Where(p => p.HasSubtype(CardSubtype.Thopter))];
        var draw = sai.Abilities.OfType<ActivatedAbility>().Single();

        game.Enter(game.Alice, "Ornithopter").Zone.Should().Be(ZoneType.Battlefield);
        await game.ResolveAsync();
        Thopters().Where(p => p.IsToken).Should().BeEmpty("an artifact that enters was not cast");
        game.Leave(Thopters().Single(), ZoneType.Exile);

        (await game.CastAsync(game.Alice, memnite)).Should().BeTrue();
        await game.ResolveAsync();
        var thopter = Thopters().Should().ContainSingle().Subject;
        (thopter.IsToken, thopter.Controller, thopter.HasType(CardType.Artifact), thopter.HasType(CardType.Creature))
            .Should().Be((true, game.Alice, true, true));
        (((Creature)thopter).GetEffectivePower(), ((Creature)thopter).GetEffectiveToughness()).Should().Be((1, 1));
        thopter.Abilities.OfType<KeywordAbility>().Should().ContainSingle(k => k.Keyword == "Flying");

        game.SetTurn(game.Bob);
        (await game.CastAsync(game.Bob, bobs)).Should().BeTrue();
        await game.ResolveAsync();
        Thopters().Should().ContainSingle("another player cast it");

        game.SetTurn(game.Alice);
        var sacrificed = game.Record<PermanentSacrificedEvent>();
        (await game.ActivateAsync(game.Alice, draw)).Should().BeTrue("the Thopter and Memnite are two artifacts");
        sacrificed.Should().HaveCount(2).And.OnlyContain(e => e.SacrificingPlayer == game.Alice);
        (thopter.Zone, memnite.Zone, bobs.Zone, sai.Zone).Should()
            .Be((ZoneType.Graveyard, ZoneType.Graveyard, ZoneType.Battlefield, ZoneType.Battlefield));
        card.Zone.Should().Be(ZoneType.Library, "the draw is on the stack");
        await game.ResolveAsync();
        card.Zone.Should().Be(ZoneType.Hand);
        Thopters().Should().BeEmpty();
    }
}

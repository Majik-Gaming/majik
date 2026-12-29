using FluentAssertions;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Rules;
using Majik.Core.StateMachine;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

public sealed class SpitefulPranksterInAGameTests
{
    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task TheCastPranksterStrikesOnItsTurnAndPunishesAnotherCreaturesDeath(int seats)
    {
        using var game = new TestGame(format: GameFormat.Legacy,
            carol: seats == 4 ? new TestSeat() : null, dave: seats == 4 ? new TestSeat() : null);
        game.SetTurn(game.Alice);
        var card = (Creature)game.Place(game.Alice, "Spiteful Prankster", ZoneType.Hand);
        game.AddMana(game.Alice, "RRR");
        (await game.CastAsync(game.Alice, card)).Should().BeTrue();
        await game.ResolveAsync();

        card.IsPresentOnBattlefield.Should().BeTrue();
        card.BasePower.Should().Be(3);
        card.BaseToughness.Should().Be(2);
        card.HasSubtype(CardSubtype.Devil).Should().BeTrue();
        card.HasEffectiveKeyword("First strike").Should().BeTrue();
        game.SetTurn(game.Bob, StepStateType.PreCombatMain);
        card.HasEffectiveKeyword("First strike").Should().BeFalse();
        game.SetTurn(game.Alice);
        card.HasEffectiveKeyword("First strike").Should().BeTrue();

        game.Script(game.Alice).OtherTargets = request => [request.LegalCandidates.Single(p => ReferenceEquals(p, game.Bob))];
        var life = game.Bob.LifeTotal;
        var artifact = game.Place(game.Alice, "Sol Ring");
        var exile = game.Place(game.Bob, "Grizzly Bears");
        game.Leave(artifact, ZoneType.Graveyard);
        game.Leave(exile, ZoneType.Exile);
        await game.ResolveAsync();
        game.Bob.LifeTotal.Should().Be(life);

        var creature = game.Place(game.Bob, "Grizzly Bears");
        game.Leave(creature, ZoneType.Graveyard);
        await game.ResolveAsync();
        game.Bob.LifeTotal.Should().Be(life - 1);
        game.Leave(card, ZoneType.Graveyard);
        await game.ResolveAsync();
        game.Bob.LifeTotal.Should().Be(life - 1);
    }
}

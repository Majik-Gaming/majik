using Majik.Core.CardData;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Players.Agents;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

public sealed partial class MyrBattlesphereInAGameTests
{
    private const string Name = "Myr Battlesphere";

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task TheWholeCardMakesFourMyrAndCountsOnlyTheTwoChosen(int seats)
    {
        using var game = Table(seats);
        var source = (Permanent)await game.EnterAsync(game.Alice, Name);
        await game.ResolveAsync();
        var tokens = game.Alice.Zones.Battlefield.CardsView.OfType<Permanent>()
            .Where(p => p.IsToken && p.GetEffectiveSubtypes().Contains(CardSubtype.Myr)).ToArray();
        Assert.Equal(4, tokens.Length);
        Assert.All(tokens, myr =>
        {
            Assert.True(myr.HasType(CardType.Artifact));
            Assert.True(myr.IsEffectivelyCreature());
            Assert.Equal((1, 1), (myr.GetEffectivePower(), myr.GetEffectiveToughness()));
            Assert.Empty(CardColors.GetColors(myr));
        });
        var spare = (Permanent)game.Place(game.Alice, "Myr Retriever");
        var foe = game.Players[^1];
        var hits = game.Record<DamageDealtEvent>();
        var combat = game.Record<CombatDamageDealtEvent>();
        game.Script(game.Alice).QueueChoice(_ => [tokens[0], tokens[1]]);

        await Attack(game, source, foe);

        Assert.True(tokens[0].IsTapped);
        Assert.True(tokens[1].IsTapped);
        Assert.False(tokens[2].IsTapped);
        Assert.False(tokens[3].IsTapped);
        Assert.False(spare.IsTapped);
        Assert.Contains(hits, hit => hit.SourceCard == source && hit.TargetPlayer == foe
            && hit.DamageType == DamageType.Ability && hit.Amount == 2);
        Assert.Contains(combat, hit => hit.SourceCard == source && hit.TargetPlayer == foe && hit.Amount == 6);
        Assert.Null(CardImplementation.RefusalOf(Name));
    }

    private static TestGame Table(int seats) => seats == 2 ? new TestGame() : new TestGame(carol: new(), dave: new());

    private static Task Attack(TestGame game, Permanent source, object defender)
    {
        var player = source.Controller!;
        game.SetTurn(player, turn: 5);
        source.ClearSummoningSickness();
        game.Script(player).QueueAttackers(new CombatPlan([new(source, defender)]));
        return game.PlayOnAsync(player, 5, 5);
    }
}

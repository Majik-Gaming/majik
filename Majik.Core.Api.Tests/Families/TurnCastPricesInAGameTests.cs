using Majik.Core.Cards;
using Majik.Core.Abilities;
using Majik.Core.Api.Tests.DeckValidation;
using Majik.Core.Costs;
using Majik.Core.Keywords;
using Majik.Core.Players.Agents;
using Majik.Core.StateMachine;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

public sealed class TurnCastPricesInAGameTests
{
    [Fact]
    [ProvesKeywordMechanism(KeywordEnforcement.CastOption, "Boulder Salvo", "Surge")]
    public async Task SurgeOpensAfterYourSpellAndClosesOnTheNextTurn()
    {
        // CR 702.117a. The Oath of the Gatewatch ruling counts spells before they resolve.
        using var game = new TestGame(new TestSeat(Deck: ["Island", "Island"]), new TestSeat(Deck: ["Island", "Island"]));
        var you = game.Alice;
        game.SetTurn(you);
        var card = game.Place(you, "Boulder Salvo", ZoneType.Hand);
        var target = game.Place(game.Bob, "Grizzly Bears");
        var damage = game.Record<Majik.Core.Domain.DomainEvents.DamageDealtEvent>();
        game.AddMana(you, "1R");
        Assert.Empty(For("surge"));
        await ScenarioKit.Cast(game, game.Bob, "Opt", "U");
        await game.ResolveAsync();
        Assert.Empty(For("surge"));
        await ScenarioKit.Cast(game, you, "Opt", "U");
        Assert.Equal(1, game.Services.Stack.Count);
        Assert.Empty(For("surge")); // Boulder Salvo still has sorcery timing.
        await game.ResolveAsync();
        game.Script(you).OtherTargets = request => request.LegalCandidates.Take(request.MinTargets).ToArray();
        Assert.True(await game.ActAsync(you, Assert.Single(For("surge"))));
        Assert.True(you.ManaPool.IsEmpty);
        await game.ResolveAsync();
        var hit = Assert.Single(damage);
        Assert.Same(target, hit.TargetCard);
        Assert.Equal(4, hit.Amount);
        await game.RunTurnAsync(game.Bob);
        game.SetTurn(you, turn: 3);
        game.AddMana(you, "1R");
        game.Place(game.Bob, "Grizzly Bears");
        card = game.Place(you, "Boulder Salvo", ZoneType.Hand);
        Assert.Empty(For("surge"));

        IEnumerable<PriorityAction.CastSpell> For(string id) => OfferedPriorityActions.For(game.Context())
            .OfType<PriorityAction.CastSpell>().Where(c => ReferenceEquals(c.Card, card) && c.PermissionOfferId == id);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ASpellStillOnTheStackOpensSurgeUnderAnUnpricedExilePermission(bool fourSeats)
    {
        // CR 118.9a, 702.117a. The permission and surge answer different questions.
        var seat = new TestSeat(Deck: ScenarioKit.Library);
        var extra = fourSeats ? seat : null;
        using var game = new TestGame(seat, seat, extra, dave: extra);
        var you = game.Alice;
        game.SetTurn(you);
        var card = game.Place(you, "Comparative Analysis", ZoneType.Exile);
        game.AddMana(you, "2U");
        await ScenarioKit.Cast(game, you, "Opt", "U");
        Assert.Empty(Surge());
        var revoke = ExilePlayPermission.Grant(card, you, PermittedCastPrice.WithoutPayingItsManaCost);
        Assert.Empty(Surge());
        revoke();
        ExilePlayPermission.Grant(card, you, PermittedCastPrice.ItsManaCost);

        Assert.True(await game.ActAsync(you, Assert.Single(Surge())));
        Assert.Equal(2, game.Services.Stack.Count);
        Assert.True(you.ManaPool.IsEmpty);
        await game.ResolveAsync();
        Assert.Equal(ZoneType.Graveyard, card.Zone);
        Assert.Equal(3, you.Zones.Hand.CardsView.Count);

        IEnumerable<PriorityAction.CastSpell> Surge() => OfferedPriorityActions.For(game.Context())
            .OfType<PriorityAction.CastSpell>().Where(c => ReferenceEquals(c.Card, card) && c.AlternativeCost is SurgeAlternativeCost);
    }

    [Theory]
    [ProvesKeywordMechanism(KeywordEnforcement.CastOption, "Leonardo, Big Brother", "Sneak")]
    [InlineData(false)]
    [InlineData(true)]
    public async Task LeonardoCanSneakAfterAnEmptyBlockDeclaration(bool fourSeats)
    {
        // CR 702.190a–b; TMNT release notes: even when no blockers were declared.
        var extra = fourSeats ? new TestSeat() : null;
        using var game = new TestGame(carol: extra, dave: extra);
        var caster = game.Alice;
        var defender = game.Players[^1];
        game.SetTurn(caster, StepStateType.DeclareAttackers);
        var card = game.Place(caster, "Leonardo, Big Brother", ZoneType.Hand);
        var attacker = (Permanent)game.Place(caster, "Grizzly Bears");
        LiveAttack.Declare(caster, defender, attacker);
        game.AddMana(caster, "W");
        Assert.Empty(Sneak());

        LiveAttack.NoBlocks(caster);
        game.SetTurn(caster, StepStateType.DeclareBlockers);
        Assert.True(await game.ActAsync(caster, Assert.Single(Sneak())));
        Assert.Equal(ZoneType.Hand, attacker.Zone);
        Assert.True(caster.ManaPool.IsEmpty);
        await game.ResolveAsync();

        var leonardo = Assert.IsAssignableFrom<Permanent>(card);
        Assert.Equal(ZoneType.Battlefield, leonardo.Zone);
        Assert.True(leonardo.IsTapped);
        Assert.Same(defender, LiveAttack.DefenderOf(leonardo));

        IEnumerable<PriorityAction.CastSpell> Sneak() => OfferedPriorityActions.For(game.Context())
            .OfType<PriorityAction.CastSpell>().Where(cast => ReferenceEquals(cast.Card, card)
                && cast.PermissionOfferId == "sneak");
    }
}

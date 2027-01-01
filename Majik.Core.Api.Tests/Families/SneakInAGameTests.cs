using Majik.Core.Cards;
using Majik.Core.Combat;
using Majik.Core.Costs;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Game;
using Majik.Core.Keywords;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.Services;
using Majik.Core.StateMachine;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

/// <summary>CR 702.190. When sneak is offered, what it returns, and what the permanent attacks.</summary>
public sealed partial class SneakInAGameTests
{
    private const string Saki = "Oroku Saki, Shredder Rising";

    private static TestGame NewGame(int seats)
    {
        var seat = new TestSeat(Deck: ScenarioKit.Library);
        return new TestGame(seat, seat, seats > 2 ? seat : null, dave: seats > 3 ? seat : null);
    }

    private static PriorityAction.CastSpell? Offer(GameContext context, ICard card, string id = "sneak") =>
        OfferedPriorityActions.For(context, context.Self.Game!.Services.Effects).OfType<PriorityAction.CastSpell>()
            .SingleOrDefault(cast => ReferenceEquals(cast.Card, card)
                && cast.AlternativeCost is PrintedAlternativeCost price && TurnCastPrice.Of(price.Spec.Keyword)?.Id == id);

    // One attacker nobody blocked, in the caster's declare blockers step.
    private static Permanent Unblocked(TestGame game, object defender, string name = "Grizzly Bears")
    {
        var attacker = (Permanent)game.Place(game.Alice, name);
        LiveAttack.Declare(game.Alice, defender, attacker);
        LiveAttack.NoBlocks(game.Alice);
        game.SetTurn(game.Alice, StepStateType.DeclareBlockers);
        return attacker;
    }

    private static async Task<Permanent> Sneak(TestGame game, string name, string mana)
    {
        var card = game.Place(game.Alice, name, ZoneType.Hand);
        game.AddMana(game.Alice, mana);
        Assert.True(await game.ActAsync(game.Alice, Offer(game.Context(), card)!), string.Join(" ", game.Script(game.Alice).ActionsReversed));
        return (Permanent)card;
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task AWholeTurnOffersItOnlyAfterBlocks_AndTheNewAttackerDealsTheDamage(int seats)
    {
        // CR 508.4, 508.4d, 702.190a-b. The creature that comes in was never declared.
        using var game = NewGame(seats);
        var (you, defender) = (game.Alice, game.Players[^1]);
        var stolen = ControlledNotOwned.Put(game, game.Bob, you, "Grizzly Bears");
        var card = (Permanent)game.Place(you, Saki, ZoneType.Hand);
        foreach (var land in new[] { "Swamp", "Swamp" }) game.Place(you, land);
        var attacks = game.Record<CreatureAttacksEvent>();
        var script = game.Script(you);
        script.QueueAttackers(new CombatPlan([new(stolen, defender)]));
        var seen = new List<(StepStateType Step, bool Offered)>();
        foreach (var step in new[] { StepStateType.BeginningOfCombat, StepStateType.DeclareAttackers, StepStateType.DeclareBlockers,
            StepStateType.CombatDamage, StepStateType.PostCombatMain })
            script.QueuePriorityAt(step, context =>
            {
                var offer = Offer(context, card);
                seen.Add((step, offer is not null));
                return offer ?? PriorityAction.Pass;
            });

        await game.RunTurnAsync(you);

        Assert.Equal(StepStateType.DeclareBlockers, Assert.Single(seen, at => at.Offered).Step);
        Assert.Contains(seen, at => at.Step == StepStateType.DeclareAttackers);
        Assert.Equal(ZoneType.Battlefield, card.Zone);
        Assert.True(card.IsTapped);
        Assert.Contains(stolen, game.Bob.Zones.Hand.CardsView); // its owner's hand
        Assert.Same(stolen, Assert.Single(attacks).Attacker);
        Assert.Equal(17, defender.LifeTotal);
        Assert.All(game.Players.Where(p => p != you && p != defender), p => Assert.Equal(20, p.LifeTotal));
        Assert.Equal(19, you.LifeTotal); // Saki's own combat damage trigger
        Assert.Equal(2, you.Zones.Hand.Count);
    }

    [Theory]
    [InlineData("stays", true)]
    [InlineData("leaves", false)]
    [InlineData("changes to another opponent", true)]
    [InlineData("changes to the caster", false)]
    public async Task ItAttacksTheSamePlaneswalkerWhileThatIsStillAnOpponents(string what, bool attacking)
    {
        // CR 508.4a, 702.190b.
        using var game = NewGame(4);
        var walker = (Permanent)game.Place(game.Players[3], "Liliana of the Veil");
        Unblocked(game, walker);
        var card = await Sneak(game, Saki, "1B");
        if (what == "leaves") ScenarioKit.Leave(game, walker);
        if (what.StartsWith("changes", StringComparison.Ordinal))
        {
            var taker = what.EndsWith("caster", StringComparison.Ordinal) ? game.Alice : game.Carol;
            using var scope = game.Game.EnterScope();
            game.Services.Effects.Register(Majik.Core.Effects.ControlEffects.Gain(walker, taker));
        }

        await game.ResolveAsync();

        Assert.Equal(ZoneType.Battlefield, card.Zone);
        Assert.True(card.IsTapped);
        Assert.Equal(attacking, card.IsAttacking());
        if (attacking) Assert.Same(walker, LiveAttack.DefenderOf(card));
    }

    [Fact]
    public async Task ItEntersTappedAndAttacksNobodyWhenTheDefenderHasLeft()
    {
        // CR 508.4a.
        using var game = NewGame(4);
        Unblocked(game, game.Players[3]);
        var card = await Sneak(game, Saki, "1B");
        game.Game.Leave(game.Players[3], LeaveReason.Conceded);

        await game.ResolveAsync();

        Assert.Equal(ZoneType.Battlefield, card.Zone);
        Assert.True(card.IsTapped);
        Assert.False(card.IsAttacking());
    }

    [Fact]
    public async Task ACounteredSpellLeavesTheReturnedCreatureInTheHand()
    {
        // CR 601.2h, 701.6a. The price is paid as the spell is cast.
        using var game = NewGame(2);
        var bears = Unblocked(game, game.Bob);
        var card = await Sneak(game, Saki, "1B");
        await ScenarioKit.Cast(game, game.Bob, "Counterspell", "UU", game.Services.Stack.GetAll().Single());

        await game.ResolveAsync();

        Assert.Equal(ZoneType.Graveyard, card.Zone);
        Assert.Equal(ZoneType.Hand, bears.Zone);
        Assert.Empty(CombatStatus.AttackingCreatures(game.Alice));
    }

    [Theory]
    [InlineData(2, false)]
    [InlineData(4, false)]
    [InlineData(4, true)]
    public async Task ACopyOfTheSpellAlsoArrivesTappedAndAttacksForTheAttackingPlayer(int seats, bool opponentsCopy)
    {
        // CR 707.10 copies the decision about the alternative cost, and what the original returned is what the copy
        // reads. CR 702.190b asks only whether the spell's sneak cost was paid, so the token (CR 707.10f) attacks too.
        // CR 506.3b. Under a player who isn't attacking it is only tapped.
        using var game = NewGame(seats);
        var defender = game.Players[^1];
        Unblocked(game, defender);
        var card = await Sneak(game, "Foot Ninjas", "3B");
        var copier = opponentsCopy ? game.Bob : game.Alice;
        using (game.Game.EnterScope())
            SpellCopier.PushCopyOfTopSpell(game.Services.Stack, (Majik.Core.Spells.Spell)game.Services.Stack.Top!, copier);

        await game.ResolveAsync();

        var token = Assert.Single(copier.Zones.Battlefield.CardsView.OfType<Permanent>(), p => p.IsToken);
        Assert.Equal("Foot Ninjas", token.Name);
        Assert.True(token.IsTapped);
        Assert.Same(opponentsCopy ? null : defender, LiveAttack.DefenderOf(token));
        Assert.Same(defender, LiveAttack.DefenderOf(card));
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task ACopiedGameNamesItsOwnDefender(int seats)
    {
        // A planeswalker keeps its identity in a copy of the game; a player gets a new one.
        foreach (var atWalker in new[] { false, true })
        {
            using var game = NewGame(seats);
            var defender = game.Players[^1];
            Unblocked(game, atWalker ? game.Place(defender, "Liliana of the Veil") : defender);
            var card = await Sneak(game, Saki, "1B");
            var (copy, fork) = GameBuilder.BuildCopy(game.Players, game.Services.Stack, game.Services.TurnState, game.Services.Cards);
            using var scope = copy.EnterScope();
            var spell = Assert.IsType<Majik.Core.Spells.Spell>(Assert.Single(fork.Stack!.GetAll()));
            var target = Assert.NotNull(spell.Program!.Alternative.SneakTarget);
            Assert.Equal(fork.PlayerMap[defender].Id, target.DefendingPlayer);
            Assert.Equal(spell.Program.Alternative, spell.PaidAlternative);
            Assert.Equal(atWalker, target.Permanent is not null);
            Assert.Equal(ZoneType.Stack, card.Zone);
        }
    }

    [Fact]
    public void ABlockedAttackerNeverPays_EvenAfterItsBlockerLeft()
    {
        // CR 509.1h.
        using var game = NewGame(2);
        var attacker = (Permanent)game.Place(game.Alice, "Grizzly Bears");
        var blocker = (Permanent)game.Place(game.Bob, "Grizzly Bears");
        var card = game.Place(game.Alice, Saki, ZoneType.Hand);
        game.AddMana(game.Alice, "1B");
        LiveAttack.Declare(game.Alice, game.Bob, attacker);
        LiveAttack.Block(blocker, attacker);
        game.SetTurn(game.Alice, StepStateType.DeclareBlockers);
        Assert.Null(Offer(game.Context(), card));

        ScenarioKit.Leave(game, blocker);

        Assert.Null(Offer(game.Context(), card));
    }

    [Theory]
    [InlineData(null, true)]
    [InlineData("Teferi, Time Raveler", false)]
    [InlineData("Void Winnower", false)]
    public async Task ASpellOnTheStackDoesntCloseIt_ButWhatForbidsTheCastDoes(string? hindrance, bool offered)
    {
        // CR 101.2, 118.9c, 601.3, 702.190a. Its mana value stays 2, an even one, whatever is paid.
        using var game = NewGame(2);
        if (hindrance is not null) await game.EnterAsync(game.Bob, hindrance);
        Unblocked(game, game.Bob);
        var card = game.Place(game.Alice, "Leonardo, Cutting Edge", ZoneType.Hand);
        game.AddMana(game.Alice, "W");
        game.PushSpell(game.Bob, game.Place(game.Bob, "Opt", ZoneType.Hand));

        Assert.Equal(offered, Offer(game.Context(), card) is not null);
    }

    [Fact]
    public async Task TheReturnedCreatureMayMakeTheManaFirst()
    {
        // CR 601.2g-h. Mana abilities come before the costs are paid, and a vigilant attacker is still untapped.
        using var game = NewGame(2);
        var pilgrim = Unblocked(game, game.Bob, "Avacyn's Pilgrim");
        var card = game.Place(game.Alice, "Leonardo, Cutting Edge", ZoneType.Hand);
        game.Script(game.Alice).QueueManaFrom(pilgrim);

        var offer = Offer(game.Context(), card);

        Assert.NotNull(offer);
        Assert.True(await game.ActAsync(game.Alice, offer), string.Join(" ", game.Script(game.Alice).ActionsReversed));
        Assert.Equal(ZoneType.Hand, pilgrim.Zone);
        await game.ResolveAsync();
        Assert.True(((Permanent)card).IsAttacking());
    }

    [Theory]
    [InlineData(ZoneType.Exile, true)]
    [InlineData(ZoneType.Graveyard, true)]
    [InlineData(ZoneType.Library, true)]
    [InlineData(ZoneType.Exile, false)]
    public async Task APermissionFromAnotherZoneOpensItUnlessItNamesItsOwnPrice(ZoneType zone, bool unpriced)
    {
        // CR 118.9a, 601.3, 702.190a.
        using var game = new TestGame(); // empty libraries, so the card is on top
        if (zone == ZoneType.Graveyard) await game.EnterAsync(game.Alice, "Lurrus of the Dream-Den");
        if (zone == ZoneType.Library) await game.EnterAsync(game.Alice, "Garruk's Horde");
        var bears = Unblocked(game, game.Bob);
        var card = (Permanent)game.Place(game.Alice, "Leonardo, Cutting Edge", zone);
        if (zone == ZoneType.Exile)
            ExilePlayPermission.Grant(card, game.Alice,
                unpriced ? PermittedCastPrice.ItsManaCost : PermittedCastPrice.WithoutPayingItsManaCost);
        game.AddMana(game.Alice, "W");

        var offer = Offer(game.Context(), card);

        Assert.Equal(unpriced, offer is not null);
        if (offer is null) return;
        Assert.True(await game.ActAsync(game.Alice, offer), string.Join(" ", game.Script(game.Alice).ActionsReversed));
        Assert.Equal(ZoneType.Hand, bears.Zone);
        await game.ResolveAsync();
        Assert.True(card.IsTapped);
        Assert.Same(game.Bob, LiveAttack.DefenderOf(card));
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task AnArrivalWithDoubleStrikeDealsDamageInBothSteps(int seats)
    {
        // CR 508.4, 702.4b. Raphael gives every attacker double strike, and he is one from the moment he arrives.
        using var game = NewGame(seats);
        var (you, defender) = (game.Alice, game.Players[^1]);
        var goes = (Permanent)game.Place(you, "Memnite");
        var stays = (Permanent)game.Place(you, "Grizzly Bears");
        foreach (var _ in new int[3]) game.Place(you, "Mountain");
        var card = (Permanent)game.Place(you, "Raphael, the Nightwatcher", ZoneType.Hand);
        var script = game.Script(you);
        script.QueueAttackers(new CombatPlan([new(goes, defender), new(stays, defender)]));
        script.QueuePriorityAt(StepStateType.DeclareBlockers, context => Offer(context, card) ?? PriorityAction.Pass);

        await game.RunTurnAsync(you);

        Assert.Equal(ZoneType.Battlefield, card.Zone);
        var hand = goes.Zone == ZoneType.Hand ? goes : stays;
        Assert.Equal(ZoneType.Hand, hand.Zone);
        Assert.Equal(20 - (2 * 2) - (2 * (ReferenceEquals(hand, goes) ? 2 : 1)), defender.LifeTotal);
    }
}

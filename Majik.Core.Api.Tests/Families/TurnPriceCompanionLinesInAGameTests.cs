using Majik.Core.Cards;
using Majik.Core.Combat;
using Majik.Core.Costs;
using Majik.Core.Effects;
using Majik.Core.Game;
using Majik.Core.Keywords;
using Majik.Core.Players.Agents;
using Majik.Core.Rules;
using Majik.Core.StateMachine;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

/// <summary>The other line of two cards whose price the turn opens, in the same game as that price.</summary>
public sealed class TurnPriceCompanionLinesInAGameTests
{
    private static PriorityAction.CastSpell Offer(GameContext context, ICard card, string id) =>
        OfferedPriorityActions.For(context, context.Self.Game!.Services.Effects).OfType<PriorityAction.CastSpell>()
            .Single(cast => ReferenceEquals(cast.Card, card) && cast.PermissionOfferId == id);

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task TheBanditPumpsOnlyYourRoguesNobodyBlocked_AndTheirHitOpensTheNextBandit(int seats)
    {
        // CR 509.1h, 702.76a. A changeling is a Rogue; a blocked Rogue and another type get nothing.
        var seat = new TestSeat(Deck: ScenarioKit.Library);
        using var game = new TestGame(seat, seat, seats > 2 ? seat : null, dave: seats > 3 ? seat : null);
        var (you, defender) = (game.Alice, game.Players[^1]);
        game.Place(you, "Stinkdrinker Bandit");
        var open = (Permanent)game.Place(you, "Woodland Changeling");
        var blocked = (Permanent)game.Place(you, "Woodland Changeling");
        var other = (Permanent)game.Place(you, "Grizzly Bears");
        var blocker = (Permanent)game.Place(defender, "Wall of Stone");
        var next = game.Place(you, "Stinkdrinker Bandit", ZoneType.Hand);
        foreach (var _ in new int[2]) game.Place(you, "Swamp");
        var script = game.Script(you);
        script.QueueAttackers(new CombatPlan([new(open, defender), new(blocked, defender), new(other, defender)]));
        game.Script(defender).QueueBlockers(new BlockPlan([new(blocker, blocked)]));
        (int, int)[]? sizes = null;
        script.QueuePriorityAt(StepStateType.CombatDamage, _ =>
        {
            sizes = [.. new[] { open, blocked, other }.Select(p => (p.GetEffectivePower(), p.GetEffectiveToughness()))];
            return PriorityAction.Pass;
        });
        script.QueuePriorityAt(StepStateType.PostCombatMain, context => Offer(context, next, "prowl"));

        await game.RunTurnAsync(you);

        Assert.Equal([(4, 3), (2, 2), (2, 2)], sizes!);
        Assert.Equal(20 - 4 - 2, defender.LifeTotal);
        Assert.Equal(ZoneType.Battlefield, next.Zone);
        Assert.Equal((2, 2), (open.GetEffectivePower(), open.GetEffectiveToughness()));
    }

    private static readonly string[] Top = ["Forest", "Hill Giant", "Shock", "Grizzly Bears", "Gray Ogre", "Opt", "Craw Wurm", "Forest"];

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task TheTechniqueTakesTwoCreaturesWithinSixManaValueAndTheRestGoesUnderTheLibrary(int seats)
    {
        // CR 202.3, 401.4, 702.190a. The ninth card was never looked at.
        using var game = Table(seats);
        var you = game.Alice;

        var offered = await SneakTheTechnique(game, "Hill Giant", "Grizzly Bears");

        Assert.Equal(["Craw Wurm", "Gray Ogre", "Grizzly Bears", "Hill Giant"], offered.Order());
        Assert.Equal(["Grizzly Bears", "Hill Giant"], you.Zones.Battlefield.CardsView.Select(found => found.Name).Order());
        var library = you.Zones.Library.CardsView.Select(found => found.Name).ToList();
        Assert.Equal(["Llanowar Elves", "Plains"], library.Take(2));
        Assert.Equal(["Craw Wurm", "Forest", "Forest", "Gray Ogre", "Opt", "Shock"], library.Skip(2).Order());
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    [ExpectsContainedFault]
    public async Task TheTechniqueRefusesTwoCreaturesWorthSeven(int seats)
    {
        // CR 202.3. The two cards share one limit.
        using var game = Table(seats);

        await SneakTheTechnique(game, "Hill Giant", "Gray Ogre");

        Assert.True(game.Alice.Zones.Battlefield.CardsView.OfType<Card>().Sum(card => card.ManaCostValue.TotalValue) <= 6);
    }

    private static TestGame Table(int seats) => new(new TestSeat(Deck: [.. Top, "Llanowar Elves", "Plains"]), new TestSeat(),
        seats > 2 ? new TestSeat() : null, dave: seats > 3 ? new TestSeat() : null);

    private static async Task<string[]> SneakTheTechnique(TestGame game, params string[] picks)
    {
        var you = game.Alice;
        var attacker = (Permanent)game.Place(you, "Memnite");
        LiveAttack.Declare(you, game.Players[^1], attacker);
        LiveAttack.NoBlocks(you);
        game.SetTurn(you, StepStateType.DeclareBlockers);
        var card = game.Place(you, "Michelangelo's Technique", ZoneType.Hand);
        game.AddMana(you, "3G");
        string[] offered = [];
        game.Script(you).OtherDeclarativeChoice = request =>
        {
            if (request.Kind != ChoiceKind.PickN || !request.Candidates.OfType<ICard>().Any(found => found.Zone == ZoneType.Library)) return null;
            offered = [.. request.Candidates.Cast<ICard>().Select(found => found.Name)];
            return [.. request.Candidates.Cast<ICard>().Where(found => picks.Contains(found.Name))];
        };

        Assert.True(await game.ActAsync(you, Offer(game.Context(), card, "sneak")));
        Assert.Equal(ZoneType.Hand, attacker.Zone);
        await game.ResolveAsync();
        return offered;
    }
}

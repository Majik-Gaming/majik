using FluentAssertions;
using Majik.Core.Abilities;
using Majik.Core.CardData;
using Majik.Core.Definitions;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Costs;
using Majik.Core.Effects;
using Majik.Core.Events;
using Majik.Core.Game.Offering;
using Majik.Core.Layers;
using Majik.Core.Payments;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.Rules;
using Majik.Core.Services;
using Majik.Core.StateMachine;
using Majik.Core.Tokens;
using Majik.Core.ValueObjects;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

/// <summary>
/// Brightcap Badger // Fungus Frolic: each Fungus and Saproling its controller has gains "{T}: Add {G}." (CR 611.3a,
/// 605.1a, 302.6), its controller's end step creates a Saproling (CR 513.1), and the Adventure creates two and leaves
/// the card castable from exile (CR 715.3d).
/// </summary>
[Trait("Category", "DeckCardBehaviour")]
[Trait("Category", "Guard")]
public sealed class BrightcapBadgerInAGameTests
{
    private const string Card = "Brightcap Badger // Fungus Frolic";

    [Fact]
    public async Task ItsFungiAndSaprolingsTapForGreen_ANewNoncreatureToo_AndNooneElsesOrANewCreature()
    {
        using var game = NewGame();
        var you = game.Alice;
        var theirs = Saproling(game, game.Bob);
        theirs.ClearSummoningSickness();
        var fungus = (Permanent)game.Enter(you, game.Game.CreateCard(you, "Spore Crawler"));
        var saproling = Saproling(game, you);
        // A noncreature Fungus: no printed one is at hand, so a definition stands for it.
        var relic = (Card)DefinitionBuild.Build(CardDefinition.Artifact("Fungal Relic", "{0}")
            .WithSubtypes(CardSubtype.Fungus).Build(), you);
        var gear = (Permanent)game.Place(you, relic);
        game.Services.Effects.Register(TypeEffects.AddType(gear, CardType.Kindred));
        game.Services.Effects.Register(TypeEffects.AddSubtype(gear, CardSubtype.Fungus));
        var bear = (Permanent)game.Place(you, "Grizzly Bears");
        bear.ClearSummoningSickness();
        Green(game, fungus).Should().Be(0, "nothing grants it yet");

        game.Place(you, Card);

        Green(game, fungus).Should().Be(1);
        Green(game, saproling).Should().Be(1);
        Green(game, gear).Should().Be(1);
        Green(game, bear).Should().Be(0, "a Bear is neither");
        Green(game, theirs).Should().Be(0, "an opponent's Saproling is not yours (CR 109.5)");

        // CR 302.6: the two creatures arrived this turn, so only the noncreature gear can pay.
        var two = Spell(game, "{G}{G}");
        Castable(game, two).Should().BeFalse();
        Castable(game, Spell(game, "{G}")).Should().BeTrue();
        fungus.ClearSummoningSickness();
        saproling.ClearSummoningSickness();
        Castable(game, two).Should().BeTrue();
        (await game.CastAsync(you, two)).Should().BeTrue();
        new[] { fungus, saproling, gear }.Count(permanent => permanent.IsTapped).Should().Be(2);
        theirs.IsTapped.Should().BeFalse();
    }

    [Fact]
    public void APermanentThatIsBothHasOneAbilityPerSource_AndLosesItWithTheSubtypeControllerOrSource()
    {
        using var game = NewGame();
        var you = game.Alice;
        var first = (Permanent)game.Place(you, Card);
        var both = Saproling(game, you);
        game.Services.Effects.Register(TypeEffects.AddSubtype(both, CardSubtype.Fungus));

        Green(game, both).Should().Be(1);
        var second = (Permanent)game.Place(you, Card);
        Green(game, both).Should().Be(2);

        var human = TypeEffects.LoseAllCreatureTypesUntilEndOfTurn(both);
        game.Services.Effects.Register(human);
        Green(game, both).Should().Be(0);
        game.Services.Effects.Unregister(human);
        Green(game, both).Should().Be(2);

        var control = ControlEffects.Gain(both, game.Bob);
        game.Services.Effects.Register(control);
        Green(game, both).Should().Be(0);
        game.Services.Effects.Unregister(control);

        game.Leave(second, ZoneType.Graveyard);
        Green(game, both).Should().Be(1);
        game.Services.Effects.Register(ControlEffects.Gain(first, game.Bob));
        Green(game, both).Should().Be(0, "the source's controller grants to their own");
        game.Leave(first, ZoneType.Graveyard);
        Green(game, both).Should().Be(0);
    }

    [Fact]
    public async Task TheAutoPayerUsesASaproling_AndACastThatIsReversedLeavesItUntapped()
    {
        using var game = NewGame();
        var you = game.Alice;
        var badger = (Permanent)game.Place(you, Card);
        var saproling = Saproling(game, you);
        saproling.ClearSummoningSickness();
        var spell = Spell(game, "{G}");

        game.Script(you).QueueMana(_ => PaymentAnswer.Cancelled);
        await ((Func<Task>)(() => game.CastAsync(you, spell))).Should().ThrowAsync<CastCancelledException>();
        saproling.IsTapped.Should().BeFalse();
        spell.Zone.Should().Be(ZoneType.Hand);

        // CR 732.1: a payment that loses the grant part way, here because the source is sacrificed for mana first, is
        // reversed with the Saproling's tap.
        var altar = (Permanent)game.Place(you, "Phyrexian Altar");
        var two = Spell(game, "{G}{G}");
        var request = TestPayments.Request(you, two.ManaCost, two);
        var sacrifice = new ManaAbilityUse(altar.Ref, Payment.AbilitiesOf(altar, game.Services.Effects).ToList()
            .FindIndex(ability => ability.ManaGenerated == ManaCost.Parse("{G}"))) { CostObjects = [badger] };
        var invalid = request.PlanWith([sacrifice, new ManaAbilityUse(saproling.Ref, 0)]);
        (await Payment.ExecuteAsync(request.Cost, invalid, request.Context, game.Context())).Paid.Should().BeFalse();
        saproling.IsTapped.Should().BeFalse();
        badger.Zone.Should().Be(ZoneType.Battlefield);
        game.Leave(altar, ZoneType.Graveyard);

        (await game.CastAsync(you, spell)).Should().BeTrue();
        saproling.IsTapped.Should().BeTrue();
        spell.Zone.Should().Be(ZoneType.Stack);
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task YourEndStepMakesOneSaproling_AndNoOtherPlayersDoes(int seats)
    {
        using var game = NewGame(seats);
        var you = game.Alice;
        game.Place(you, Card);

        await EndStep(game, game.Players[^1]);
        Saprolings(you).Should().BeEmpty();
        await EndStep(game, you);
        Saprolings(you).Should().ContainSingle();
        game.Players.Skip(1).SelectMany(Saprolings).Should().BeEmpty();
    }

    [Fact]
    public async Task LeavingWithTheTriggerOnTheStackStillGivesTheToken_AndADoublerApplies()
    {
        using var game = NewGame(3);
        var you = game.Alice;
        var badger = (Permanent)game.Place(you, Card);
        await ScenarioKit.PutReplacement(game, you, "Doubling Season");
        game.Script(you).QueuePriorityAt(StepStateType.End, _ =>
        {
            game.Leave(badger, ZoneType.Exile);
            return PriorityAction.Pass;
        });

        await EndStep(game, you);

        Saprolings(you).Should().HaveCount(2, "CR 113.7a and 614.1a");
    }

    [Theory]
    [InlineData(2)]
    [InlineData(3)]
    public async Task FungusFrolic_MakesTwoSaprolings_AndTheCreatureIsCastFromExile(int seats)
    {
        using var game = NewGame(seats);
        var you = game.Alice;
        var held = (Card)game.Place(you, Card, ZoneType.Hand);
        game.AddMana(you, "2G");
        (await game.ActAsync(you, new PriorityAction.CastSpell(held, [],
            AlternativeCost: new AdventureAlternativeCost(held.AdventureSpec!)))).Should().BeTrue();
        await game.ResolveAsync();

        Saprolings(you).Should().HaveCount(2);
        held.Zone.Should().Be(ZoneType.Exile);
        foreach (var saproling in Saprolings(you)) Green(game, saproling).Should().Be(0, "the card is not on the battlefield");

        game.SetTurn(you);
        game.AddMana(you, "3G");
        CastOption recast;
        using (game.Game.EnterScope())
            recast = CastOptions.Candidates(you, game.Context(you)).Single(option => option.Card == held);
        (await game.ActAsync(you, new PriorityAction.CastSpell(held, [], AlternativeCost: recast.Alternative))).Should().BeTrue();
        await game.ResolveAsync();
        held.Zone.Should().Be(ZoneType.Battlefield);
        Saprolings(you).Should().OnlyContain(saproling => Green(game, saproling) == 1);
    }

    private static TestGame NewGame(int seats = 2)
    {
        var seat = new TestSeat(Deck: ["Forest", "Forest", "Forest", "Forest", "Forest"]);
        return new TestGame(seat, seat, seats > 2 ? seat : null, dave: seats > 3 ? seat : null);
    }

    private static async Task EndStep(TestGame game, Player active)
    {
        game.SetTurn(active, StepStateType.PostCombatMain);
        await game.BeginStepAsync(StepStateType.End);
        await game.ResolveAsync();
    }

    internal static Permanent Saproling(TestGame game, Player owner) => TokenFactory.CreateOnBattlefield(
        new TokenFactory.TokenSpec("Saproling", 1, 1, [CardSubtype.Saproling], Colors: [ManaColor.Green]), owner,
        game.Services.Zones);

    private static IEnumerable<Permanent> Saprolings(Player player) => player.Zones.Battlefield.CardsView.OfType<Permanent>()
        .Where(card => card.IsToken && card.GetEffectiveSubtypes().Contains(CardSubtype.Saproling));

    private static int Green(TestGame game, Permanent source) => Payment.AbilitiesOf(source, game.Services.Effects)
        .Count(ability => ability.ManaGenerated == ManaCost.Parse("{G}"));

    private static Card Spell(TestGame game, string cost)
    {
        var spell = new Artifact("Grant payment", cost);
        spell.SetController(game.Alice);
        return game.Place(game.Alice, (Card)spell, ZoneType.Hand);
    }

    private static bool Castable(TestGame game, Card spell) =>
        PriorityLegalActions.Build(game.Context(game.Alice), game.Services.Effects).CastableCardIds.Contains(spell.InstanceId);
}

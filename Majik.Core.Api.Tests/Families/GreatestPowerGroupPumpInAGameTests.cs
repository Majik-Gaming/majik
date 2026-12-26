using FluentAssertions;
using Majik.Core.Abilities;
using Majik.Core.CardData;
using Majik.Core.CardText.Families;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Counters;
using Majik.Core.Effects;
using Majik.Core.Rules;
using Majik.Core.Services;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

[Trait("Category", "DeckCardBehaviour")]
[Trait("Category", "Guard")]
[PlaysFamily(GreatestPowerGroupPumpFamily.FamilyName)]
public sealed class GreatestPowerGroupPumpInAGameTests
{
    private const string Stampede = "Overwhelming Stampede";

    public static readonly IReadOnlyDictionary<string, string> NotYet = new Dictionary<string, string>();

    public static bool Selects(CardEntity card) => card.Name == Stampede;

    [Theory]
    [InlineData(2, false)]
    [InlineData(2, true)]
    [InlineData(4, false)]
    [InlineData(4, true)]
    public async Task ResolvesOneGreatestPowerForTheControlledCreatures(int seats, bool respond)
    {
        var seat = new TestSeat(Commanders: ["Ghalta, Primal Hunger"]);
        var opposing = new TestSeat(Commanders: ["Aurelia, the Warleader"]);
        using var game = new TestGame(alice: opposing, bob: seat, carol: seats == 4 ? seat : null, dave: seats == 4 ? seat : null,
            format: GameFormat.Commander, playersGame: true);
        var caster = game.Players[^1];
        game.SetTurn(caster);
        var small = ScenarioKit.Steal(game, game.Alice, caster, "Grizzly Bears");
        var witness = (Permanent)game.Place(caster, "Grizzly Bears");
        var large = (Permanent)game.Place(caster, "Hill Giant");
        var enemy = (Permanent)game.Place(game.Alice, "Hill Giant");
        CountersService.Add(enemy, CounterType.PlusOnePlusOne, 6);

        var spell = await ScenarioKit.Cast(game, caster, Stampede, "3GG");
        if (respond)
        {
            game.Script(caster).QueueYesNo(false);
            await ScenarioKit.Cast(game, game.Alice, "Path to Exile", "W", large);
            await ScenarioKit.Cast(game, caster, "Giant Growth", "G", small);
        }
        await game.ResolveAsync();

        spell.Zone.Should().Be(ZoneType.Graveyard);
        AssertCreature(enemy, 9, 9, trample: false);
        if (respond)
        {
            large.Zone.Should().Be(ZoneType.Exile);
            AssertCreature(small, 10, 10, trample: true);
            AssertCreature(witness, 7, 7, trample: true);
        }
        else
        {
            AssertCreature(small, 5, 5, trample: true);
            AssertCreature(witness, 5, 5, trample: true);
            AssertCreature(large, 6, 6, trample: true);
        }

        var later = (Permanent)await ScenarioKit.Cast(game, caster, "Grizzly Bears", "1G");
        await game.ResolveAsync();
        AssertCreature(later, 2, 2, trample: false);
    }

    [Fact]
    public async Task NoControlledCreaturesLeavesAnEmptyGroup()
    {
        using var game = new TestGame();
        var land = (Permanent)game.Place(game.Alice, "Mutavault");
        var enemy = (Permanent)game.Place(game.Bob, "Hill Giant");

        var spell = await ScenarioKit.Cast(game, game.Alice, Stampede, "3GG");
        await game.ResolveAsync();

        spell.Zone.Should().Be(ZoneType.Graveyard);
        land.HasEffectiveKeyword("Trample").Should().BeFalse();
        AssertCreature(enemy, 3, 3, trample: false);
    }

    [Fact]
    public async Task NegativeGreatestPowerGivesZeroBonusAndStillGrantsTrample()
    {
        using var game = new TestGame(carol: new());
        var greatest = (Permanent)game.Place(game.Alice, "Grizzly Bears");
        var lesser = (Permanent)game.Place(game.Alice, "Hill Giant");
        game.Services.Effects.Register(PtEffects.PumpUntilEndOfTurn(greatest, -3, 0));
        game.Services.Effects.Register(PtEffects.PumpUntilEndOfTurn(lesser, -5, 0));
        AssertCreature(greatest, -1, 2, trample: false);
        AssertCreature(lesser, -2, 3, trample: false);

        await ScenarioKit.Cast(game, game.Alice, Stampede, "3GG");
        await game.ResolveAsync();

        AssertCreature(greatest, -1, 2, trample: true);
        AssertCreature(lesser, -2, 3, trample: true);
    }

    [Fact]
    public async Task AnimationInResponseCountsBeforeGrantingTrampleAndTheBonusStaysOnTheSameObjects()
    {
        var seat = new TestSeat(Deck: ScenarioKit.Library);
        using var game = new TestGame(alice: seat, bob: seat, carol: seat);
        var land = (Permanent)game.Place(game.Alice, "Mutavault");
        var bear = (Permanent)game.Place(game.Alice, "Grizzly Bears");
        var anthem = (Permanent)game.Place(game.Alice, "Forest");
        game.Services.Effects.Register(PtEffects.Lord(anthem, matchingSubtype: null, matchingKeyword: "Trample",
            power: 1, toughness: 0));
        CountersService.Add(land, CounterType.PlusOnePlusOne, 2);
        CurrentCharacteristics.HasType(land, CardType.Creature).Should().BeFalse();
        await ScenarioKit.Cast(game, game.Alice, Stampede, "3GG");

        game.AddMana(game.Alice, "1");
        var animation = land.Abilities.OfType<IActivatedAbility>().Single(a => a is not IManaAbility);
        (await game.ActivateAsync(game.Alice, animation)).Should().BeTrue();
        await game.ResolveAsync();

        CurrentCharacteristics.HasType(land, CardType.Creature).Should().BeTrue();
        AssertCreature(land, 9, 8, trample: true);
        AssertCreature(bear, 7, 6, trample: true);

        ScenarioKit.Leave(game, land);
        game.Services.Effects.Register(ControlEffects.Gain(bear, game.Bob));
        bear.Controller.Should().BeSameAs(game.Bob);
        AssertCreature(bear, 6, 6, trample: true);
        await game.RunTurnAsync(game.Bob);
        AssertCreature(bear, 2, 2, trample: false);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ASorceryCopyMeasuresAtItsOwnResolutionForItsController(bool sameController)
    {
        using var game = new TestGame(carol: new(), dave: new());
        game.SetTurn(game.Alice);
        var caster = game.Alice;
        var opponent = game.Players[^1];
        var large = (Permanent)game.Place(caster, "Hill Giant");
        var small = (Permanent)game.Place(caster, "Grizzly Bears");
        var enemy = (Permanent)game.Place(opponent, "Hill Giant");
        CountersService.Add(enemy, CounterType.PlusOnePlusOne, 3);

        await ScenarioKit.CastAndCopy(game, caster, sameController ? caster : opponent, Stampede, "3GG");

        AssertCreature(large, sameController ? 12 : 6, sameController ? 12 : 6, trample: true);
        AssertCreature(small, sameController ? 11 : 5, sameController ? 11 : 5, trample: true);
        AssertCreature(enemy, sameController ? 6 : 12, sameController ? 6 : 12, trample: !sameController);
    }

    private static void AssertCreature(Permanent card, int power, int toughness, bool trample)
    {
        card.GetEffectivePower().Should().Be(power);
        card.GetEffectiveToughness().Should().Be(toughness);
        card.HasEffectiveKeyword("Trample").Should().Be(trample);
    }
}

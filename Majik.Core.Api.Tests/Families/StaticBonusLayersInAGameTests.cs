using FluentAssertions;
using Majik.Core.CardData;
using Majik.Core.CardText;
using Majik.Core.CardText.Families;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Combat;
using Majik.Core.Counters;
using Majik.Core.Definitions;
using Majik.Core.Effects;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Players;
using Majik.Core.Services;
using Majik.Core.ValueObjects;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;
using static Majik.Core.Api.Tests.Families.CombatKeywordLinesInAGameTests;

namespace Majik.Core.Api.Tests.Families;

/// <summary>
/// A static bonus for a group where another effect decides who is in the group (CR 613.6, 613.8), where its source changes
/// (CR 613.2, 708.2), and where it kills (CR 704.3). Siege Mastodon is a white 3/5, Grizzly Bears a green 2/2.
/// </summary>
[Trait("Category", "Guard")]
public sealed class StaticBonusLayersInAGameTests
{
    private const string Dread = "Dread of Night";
    private const string Shambler = "Urborg Shambler";
    private const string Devil = "Devil Dinosaur";
    private const string Mastodon = "Siege Mastodon";
    private const string Bears = "Grizzly Bears";

    private static (int, int) Stats(Permanent p) => (p.GetEffectivePower(), p.GetEffectiveToughness());

    private static TestGame Seats(int seats)
    {
        var seat = new TestSeat(Deck: ScenarioKit.Library);
        return seats == 4 ? new TestGame(seat, seat, seat, dave: seat) : new TestGame(seat, seat);
    }

    private static Permanent Put(TestGame game, Player player, string name) => (Permanent)game.Place(player, name);

    // Puts an enchantment with these printed static lines onto the battlefield.
    private static Permanent Anthem(TestGame game, Player player, params string[] parameters)
    {
        using var scope = game.Game.EnterScope();
        var definition = CardDefinition.Enchantment("Fixture Anthem", "{2}");
        foreach (var line in parameters)
            foreach (var ability in new StaticBonusFamily().Define(new LineReading("static-bonus", line))!)
                definition.WithAbility(ability);
        return game.Place(player, (Permanent)DefinitionBuild.Build(definition.Build(), player));
    }

    // CR 613.8a: whether the ability exists at all depends on the effect that removes it, whatever the timestamps, so
    // neither part of a two-part line applies, and both are back when the removal ends.
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ASourceThatLosesItsAbilitiesGivesNeitherPart(bool removalFirst)
    {
        using var game = Seats(2);
        var raptor = Put(game, game.Alice, "Raptor Companion");
        var plain = Stats(raptor);
        var source = Put(game, game.Alice, Devil);
        if (removalFirst)
        {
            // Every creature loses its abilities before a second source comes (CR 613.7): that one keeps nothing either.
            game.Services.Effects.Register(AbilityEffects.LoseAll(source));
            var second = Put(game, game.Alice, Devil);
            Stats(raptor).Should().Be((plain.Item1 + 1, plain.Item2 + 1), "the second source still has its ability");
            raptor.HasEffectiveKeyword("Hexproof").Should().BeTrue();
            game.Services.Effects.Register(AbilityEffects.LoseAll(second));
        }
        else game.Services.Effects.Register(AbilityEffects.LoseAll(source));

        Stats(raptor).Should().Be(plain);
        raptor.HasEffectiveKeyword("Hexproof").Should().BeFalse();
    }

    // CR 613.6: the group is settled before the source of the type or the colour loses the ability that gave it.
    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public void ACreatureThatLosesItsAbilitiesKeepsTheChangeOfSize(int seats)
    {
        using var game = Seats(seats);
        var kobold = Put(game, game.Alice, "Hill Giant");
        game.Services.Effects.Register(TypeEffects.AddSubtype(kobold, CardSubtype.Kobold));
        Put(game, game.Alice, "Kobold Drill Sergeant");
        Stats(kobold).Should().Be((3, 4));
        kobold.HasEffectiveKeyword("Trample").Should().BeTrue();

        game.Services.Effects.Register(AbilityEffects.LoseAll(kobold));
        kobold.HasEffectiveKeyword("Trample").Should().BeFalse("it was given before the abilities were lost (CR 613.7)");
        Stats(kobold).Should().Be((3, 4), "the size part of the same effect applies in layer 7c (CR 613.6)");
    }

    // CR 613.8: a bonus held to a keyword waits for the effect that gives it, in either order, and for the one that takes it.
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ABonusHeldToAKeywordSeesTheKeywordAnotherSourceGives(bool bonusFirst)
    {
        using var game = Seats(2);
        var bears = Put(game, game.Alice, Bears);
        if (bonusFirst) Anthem(game, game.Alice, "of creatures_with_flying +1/+1");
        var wings = Anthem(game, game.Bob, "of green_creatures flying");
        if (!bonusFirst) Anthem(game, game.Alice, "of creatures_with_flying +1/+1");

        Stats(bears).Should().Be((3, 3));
        game.Services.Effects.Register(ColorEffects.BecomesColors(bears, [ManaColor.Red], untilEndOfTurn: true));
        Stats(bears).Should().Be((2, 2), "a red creature has no flying to be counted");
        game.Services.Effects.ExpireEndOfTurn();
        Stats(bears).Should().Be((3, 3));
        ScenarioKit.Leave(game, wings);
        Stats(bears).Should().Be((2, 2));
    }

    // CR 109.5, 613: two sources that are each in the other's group: each read uses the layers below, so there is no circle.
    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public void TwoSourcesInEachOthersGroups(int seats)
    {
        using var game = Seats(seats);
        var foe = game.Players[^1];
        var shambler = Put(game, game.Alice, Shambler);     // other black creatures get -1/-1; 4/3
        var taskmaster = Put(game, foe, "Stronghold Taskmaster"); // the same; 4/3
        Stats(shambler).Should().Be((3, 2));
        Stats(taskmaster).Should().Be((3, 2));

        game.Services.Effects.Register(ColorEffects.BecomesColors(shambler, [ManaColor.White], untilEndOfTurn: false));
        Stats(shambler).Should().Be((4, 3), "it is not black now");
        Stats(taskmaster).Should().Be((3, 2), "its own bonus does not ask its colour");
    }

    // CR 707.2, 109.5: a creature that becomes a copy of the source has the ability, and each leaves only itself out.
    [Fact]
    public void ACreatureThatBecomesACopyOfTheSourceIsASourceToo()
    {
        using var game = Seats(2);
        var source = Put(game, game.Alice, Devil);
        var bears = Put(game, game.Alice, Bears);
        Stats(source).Should().Be((5, 5));
        using (game.Game.EnterScope()) CopyEffects.RegisterCopy(game.Services.Effects, bears, source);

        Stats(source).Should().Be((6, 6));
        Stats(bears).Should().Be((6, 6));
        source.HasEffectiveKeyword("Hexproof").Should().BeTrue();
        bears.HasEffectiveKeyword("Hexproof").Should().BeTrue();
        ScenarioKit.Leave(game, source);
        Stats(bears).Should().Be((5, 5));
        bears.HasEffectiveKeyword("Hexproof").Should().BeFalse();
    }

    // CR 708.2: a face-down permanent has no colour, type or abilities of its card: it leaves every group and gives nothing.
    [Fact]
    public void AFaceDownSourceGivesNothingAndAFaceDownCreatureIsInNoColourGroup()
    {
        using var game = Seats(2);
        Put(game, game.Alice, Dread);
        var white = Put(game, game.Bob, Mastodon);
        Stats(white).Should().Be((2, 4));
        using (game.Game.EnterScope()) white.MarkFaceDown();
        Stats(white).Should().Be((2, 2), "a colourless 2/2");

        var source = Put(game, game.Alice, Devil);
        var raptor = Put(game, game.Alice, "Raptor Companion");
        var (power, toughness) = Stats(raptor); // white: -1/-1, and +1/+1
        raptor.HasEffectiveKeyword("Hexproof").Should().BeTrue();
        using (game.Game.EnterScope()) source.MarkFaceDown();
        Stats(raptor).Should().Be((power - 1, toughness - 1));
        raptor.HasEffectiveKeyword("Hexproof").Should().BeFalse();
    }

    // CR 704.3: every creature left without toughness goes at once, and a source that dies with them has done its part.
    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public void EveryCreatureWithoutToughnessDiesAtOnce(int seats)
    {
        using var game = Seats(seats);
        var weak = game.Players.Select(p => Put(game, p, "Walking Corpse")).ToList(); // a black 2/2
        var first = Put(game, game.Alice, Shambler);
        CountersService.Add(first, CounterType.MinusOneMinusOne, 2); // 2/1 before the second source
        var second = Put(game, game.Players[1], Shambler);
        foreach (var corpse in weak) corpse.GetEffectiveToughness().Should().Be(0);
        first.GetEffectiveToughness().Should().Be(0);

        game.CheckStateBasedActions();
        weak.Should().OnlyContain(c => c.Zone == ZoneType.Graveyard, "the source that dies with them does not save them");
        first.Zone.Should().Be(ZoneType.Graveyard);
        second.Zone.Should().Be(ZoneType.Battlefield);
        Stats(second).Should().Be((4, 3));
    }

    // CR 509.1h, 702.7c: flying and trample that come after blocks change no block; trample counts as damage is dealt.
    [Fact]
    public async Task AKeywordGivenAfterBlocksDoesNotUndoTheBlock()
    {
        using var game = NewGame();
        var giant = Put(game, game.Alice, "Hill Giant");
        var blocker = Put(game, game.Bob, Bears);
        game.Services.EventBus.Subscribe<CreatureBlocksEvent>(_ =>
            Anthem(game, game.Alice, "of creatures_you_control +1/+0 flying|trample"));
        var fought = await Fight(game, game.Alice, [giant], (blocker, giant));
        fought.Blocked(blocker, giant).Should().BeTrue();
        fought.DealtBy(giant, game.Bob).Should().Be(2, "a 4/3 with trample over a 2/2");
        blocker.Zone.Should().Be(ZoneType.Graveyard);
    }

    // The effects of one pass share what they read of its object: its colours and its keywords are worked out once.
    [Theory]
    [InlineData("of green_creatures +1/+1", 1, 0)]
    [InlineData("of creatures_with_flying +1/+1", 0, 1)]
    public void ManySourcesReadACreatureOnceInAPass(string line, int colours, int keywords)
    {
        using var game = Seats(4);
        var creature = Put(game, game.Bob, Bears);
        for (var i = 0; i < 6; i++) Anthem(game, game.Alice, line);
        var effects = game.Services.Effects;
        CountersService.Add(creature, CounterType.PlusOnePlusOne, 1);
        var (colorPasses, keywordPasses) = (effects.ColorPasses, effects.KeywordPasses);

        creature.GetEffectivePower().Should().Be(line.Contains("green") ? 9 : 3);
        (effects.ColorPasses - colorPasses).Should().Be(colours);
        (effects.KeywordPasses - keywordPasses).Should().Be(keywords);

        // The answer goes with the generation: a change is seen at once.
        game.Services.Effects.Register(line.Contains("green")
            ? ColorEffects.BecomesColors(creature, [ManaColor.Red], untilEndOfTurn: false)
            : AbilityEffects.AnimatedKeyword(creature, "Flying", untilEndOfTurn: false));
        creature.GetEffectivePower().Should().Be(line.Contains("green") ? 3 : 9);
    }
}

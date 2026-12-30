using FluentAssertions;
using Majik.Core.Abilities;
using Majik.Core.Api.Tests.NodePilot;
using Majik.Core.CardData;
using Majik.Core.CardText;
using Majik.Core.CardText.Families;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Definitions;
using Majik.Core.Effects;
using Majik.Core.Game;
using Majik.Core.Layers;
using Majik.Core.Players.Agents;
using Majik.Core.Simulation;
using Majik.Core.Targeting;
using Majik.Core.Tokens;
using Majik.Core.ValueObjects;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

[Trait("Category", "Guard")]
public sealed class StaticControlInAGameTests
{
    internal static bool IsSoleCreature(ObjectFilter? filter) => filter is ObjectFilter.And(
        ObjectFilter.YouControlOne(ObjectFilter.HasCardType { Type: CardType.Creature }),
        ObjectFilter.Not(ObjectFilter.YouControlSeveral(2, ObjectFilter.HasCardType { Type: CardType.Creature })));

    internal static void PlayCommanderBonus(string name, Variant variant, FoundLine line, StaticBonusFamily.Parts group)
    {
        string[] commander = ["Isamaru, Hound of Konda"];
        string[] otherCommander = ["Yargle, Glutton of Urborg"];
        using var game = Table.New(variant, commanders: [commander, otherCommander, otherCommander, otherCommander, otherCommander]);
        var table = Table.Of(game);
        var source = table.Arrive(name);
        PlayCommanderBonus(game, table, source, line.Parameters, line.Text, group);
    }

    internal static void PlayReading(LineReading expected, IEnumerable<AbilityDef> installed)
    {
        var family = StaticBonusLinesInAGameTests.Family;
        var parts = StaticBonusFamily.Parse(expected.Parameters)!;
        var pair = StaticBonusFamily.IsControlPair(expected.Parameters);
        string[] commander = ["Isamaru, Hound of Konda"];
        string[] otherCommander = ["Yargle, Glutton of Urborg"];
        using var game = Table.New(commanders: pair ? [commander, otherCommander] : null);
        var table = Table.Of(game);
        var definition = pair ? CardDefinition.Creature("Fixture Captain", "{4}", 3, 5)
            : CardDefinition.Enchantment("Fixture Banner", "{4}");
        foreach (var ability in installed) definition.WithAbility(ability);
        var source = game.Place(table.You, (Permanent)DefinitionBuild.Build(definition.Build(), table.You));
        var marker = source.Abilities.Should().ContainSingle("the card has exactly the printed static ability").Subject;
        marker.Should().BeOfType<FrameBuildContext.StaticAbility>();
        ContinuousEffectDef[] printedEffects = family.Define(expected)!.Value[0] switch
        {
            StaticBonusPair bonuses => [bonuses.SourceBonus.Effect, bonuses.GroupBonus.Effect],
            AbilityDef.Static single => [single.Effect],
            _ => throw new InvalidOperationException("The reading must define a static bonus."),
        };
        var effects = game.Services.Effects.RegisteredEffects.OfType<DefinedStaticEffect>()
            .Where(effect => effect.Anchor == source).ToArray();
        effects.Select(effect => effect.Def).Should().Equal(printedEffects, "each effect has exactly the printed selectors and parts");
        effects.Should().AllSatisfy(effect =>
        {
            var (boundSource, boundMarker) = effect.RequiredAbility.GetValueOrDefault();
            boundSource.Should().BeSameAs(source);
            boundMarker.Should().BeSameAs(marker);
        });
        if (pair) PlayCommanderBonus(game, table, source, expected.Parameters, family.TryRender(expected)!, parts);
        else PlaySoleCreature(game, table, source, parts);
    }

    private static void PlayCommanderBonus(TestGame game, Table table, Permanent source, string parameters, string line,
        StaticBonusFamily.Parts group)
    {
        var ally = (Permanent)game.Place(table.You, StaticBonusLinesInAGameTests.Host);
        var foe = (Permanent)game.Place(table.Foe, StaticBonusLinesInAGameTests.Host);
        var (power, toughness) = StaticBonusProof.Stats(source);
        var startsWith = StaticBonusProof.Keywords(source).ToArray();
        var frame = (StaticBonusPair)StaticBonusLinesInAGameTests.Family
            .Define(new LineReading(StaticBonusFamily.FamilyName, parameters))!.Value[0];
        var pt = (LayerPart.PtModify)frame.SourceBonus.Effect.Parts.Single();
        var (powerChange, toughnessChange) = (pt.Delta.Power?.Fixed, pt.Delta.Toughness?.Fixed);
        var includesSource = !line.Contains("other creatures you control", StringComparison.Ordinal);

        var stolen = (Permanent)game.Place(table.Foe, game.CommandersOf(table.Foe).Single());
        game.Services.Effects.Register(ControlEffects.Gain(stolen, table.You));
        StaticBonusProof.Stats(source).Should().Be((power, toughness), "a stolen commander is not yours");
        StaticBonusLinesInAGameTests.Expect(ally, group, false, "a stolen commander is not yours");

        var own = game.Place(table.You, game.CommandersOf(table.You).Single());
        StaticBonusProof.Stats(source).Should().Be((power + powerChange!.Value, toughness + toughnessChange!.Value));
        StaticBonusProof.Keywords(source).Should().BeEquivalentTo(startsWith
            .Union(includesSource ? StaticBonusProof.Shown(group) : []));
        StaticBonusLinesInAGameTests.Expect(ally, group, true, "the controller has their commander");
        StaticBonusLinesInAGameTests.Expect(foe, group, false, "the grant is to the controller's creatures");

        game.Script(table.You).QueueYesNo(false);
        game.Leave(own, ZoneType.Exile);
        StaticBonusProof.Stats(source).Should().Be((power, toughness));
        StaticBonusProof.Keywords(source).Should().Equal(startsWith);
        StaticBonusLinesInAGameTests.Expect(ally, group, false, "both bonuses end when the commander leaves");
    }

    internal static void PlaySoleCreature(string name, Variant variant, StaticBonusFamily.Parts parts)
    {
        using var game = Table.New(variant);
        var table = Table.Of(game);
        var source = table.Arrive(name);
        PlaySoleCreature(game, table, source, parts);
    }

    private static void PlaySoleCreature(TestGame game, Table table, Permanent source, StaticBonusFamily.Parts parts)
    {
        var opponent = (Permanent)game.Place(table.Foe, StaticBonusLinesInAGameTests.Host);
        var first = (Permanent)game.Place(table.You, StaticBonusLinesInAGameTests.Host);
        StaticBonusLinesInAGameTests.Expect(first, parts, true, "the only creature receives the bonus");
        StaticBonusLinesInAGameTests.Expect(opponent, parts, false, "the source does not count an opponent's creature");

        var second = (Permanent)game.Place(table.You, StaticBonusLinesInAGameTests.Host);
        StaticBonusLinesInAGameTests.Expect(first, parts, false, "the controller has two creatures");
        StaticBonusLinesInAGameTests.Expect(second, parts, false, "neither of two creatures receives the bonus");
        game.Leave(first, ZoneType.Exile);
        StaticBonusLinesInAGameTests.Expect(second, parts, true, "the bonus follows the sole creature");
        game.Leave(source, ZoneType.Exile);
        StaticBonusLinesInAGameTests.Expect(second, parts, false, "the source left");
    }

    [Fact]
    public void EitherAlternativeTurnsOnTheSameBonus()
    {
        const string line = "This creature gets +1/+1 as long as you control another Merfolk or an Island.";
        var row = new CardEntity { Name = "Reef Scout", TypeLine = "Creature — Merfolk", OracleText = line };
        var family = new ConditionalSelfStaticFamily();
        var reading = family.Read(row, PrintedLines.Of(row)[1]);
        reading.Should().NotBeNull();
        family.TryRender(reading!).Should().Be(line);
        var extra = new CardEntity { Name = row.Name, TypeLine = row.TypeLine,
            OracleText = line[..^1] + " and the moon is blue." };
        family.Read(extra, PrintedLines.Of(extra)[1]).Should().BeNull();

        using var game = Table.New(atLeast: 4);
        var definition = CardDefinition.Creature(row.Name, "{G}", 1, 1).WithSubtype(CardSubtype.Merfolk);
        foreach (var ability in family.DefineOn(row, reading!)!)
            definition.WithAbility(ability);
        var scout = game.Place(game.Alice, (Permanent)DefinitionBuild.Build(definition.Build(), game.Alice));
        StaticBonusProof.Stats(scout).Should().Be((1, 1));

        var island = game.Place(game.Alice, "Island");
        StaticBonusProof.Stats(scout).Should().Be((2, 2));
        var merfolk = game.Place(game.Alice, "Merfolk Looter");
        StaticBonusProof.Stats(scout).Should().Be((2, 2));
        game.Leave(island, ZoneType.Exile);
        StaticBonusProof.Stats(scout).Should().Be((2, 2));
        game.Leave(merfolk, ZoneType.Exile);
        StaticBonusProof.Stats(scout).Should().Be((1, 1));
    }

    [Fact]
    public async Task TheLastUntappedLandChangesTheBonusWhileASpellWaits()
    {
        using var game = Table.New(atLeast: 4);
        var creature = (Permanent)game.Place(game.Alice, "Scoria Cat");
        var land = (Permanent)game.Place(game.Alice, "Mountain");
        var spell = game.Place(game.Alice, "Shock", ZoneType.Hand);
        game.AddMana(game.Alice, "R");
        (await game.CastAsync(game.Alice, spell, game.Bob)).Should().BeTrue();
        StaticBonusProof.Stats(creature).Should().Be((3, 3));

        var mana = land.Abilities.OfType<IManaAbility>().Single();
        (await game.ActAsync(game.Alice, new PriorityAction.ActivateManaAbility(land, mana))).Should().BeTrue();
        StaticBonusProof.Stats(creature).Should().Be((6, 6));
        land.Untap();
        StaticBonusProof.Stats(creature).Should().Be((3, 3));
        await game.ResolveAsync();
    }

    [Fact]
    public async Task TappingTheLastLandInResponseTakesTheSpellsTargetAway()
    {
        using var game = Table.New(atLeast: 4);
        var creature = (Permanent)game.Place(game.Alice, "Vintara Snapper");
        var land = (Permanent)game.Place(game.Alice, "Forest");
        var spell = game.Place(game.Bob, "Shock", ZoneType.Hand);
        game.AddMana(game.Bob, "R");
        (await game.CastAsync(game.Bob, spell, creature)).Should().BeTrue();

        var mana = land.Abilities.OfType<IManaAbility>().Single();
        (await game.ActAsync(game.Alice, new PriorityAction.ActivateManaAbility(land, mana))).Should().BeTrue();
        await game.ResolveAsync();
        creature.IsPresentOnBattlefield.Should().BeTrue("a creature with shroud is no legal target (CR 608.2b, 702.18a)");
        spell.Zone.Should().Be(ZoneType.Graveyard);
    }

    [Fact]
    public void EitherOfTwoOpponentsCanKeepTheConditionFalse()
    {
        using var game = Table.New(atLeast: 4);
        var scout = (Permanent)game.Place(game.Alice, "Skittish Kavu");
        var blue = (Permanent)game.Place(game.Carol, "Merfolk Looter");
        var white = (Permanent)game.Place(game.Players[3], "Siege Mastodon");
        StaticBonusProof.Stats(scout).Should().Be((1, 1));

        game.Services.Effects.Register(ColorEffects.BecomesColors(blue, [ManaColor.Black]));
        StaticBonusProof.Stats(scout).Should().Be((1, 1), "the other opponent still has a white creature");
        game.Services.Effects.Register(ControlEffects.Gain(white, game.Alice));
        StaticBonusProof.Stats(scout).Should().Be((2, 2), "the white creature is no longer an opponent's");
    }

    [Fact]
    public void TheLastOpposingIslandCanDisappearWhenItsControllerConcedes()
    {
        using var game = Table.New(atLeast: 4);
        var wurm = (Permanent)game.Place(game.Alice, "Water Wurm");
        var initial = StaticBonusProof.Stats(wurm);
        var first = game.Place(game.Carol, "Island");
        game.Place(game.Players[3], "Irrigated Farmland");
        StaticBonusProof.Stats(wurm).Should().Be((initial.Power, initial.Toughness + 1));

        game.Leave(first, ZoneType.Exile);
        StaticBonusProof.Stats(wurm).Should().Be((initial.Power, initial.Toughness + 1));
        game.Game.Leave(game.Players[3], LeaveReason.Conceded);
        StaticBonusProof.Stats(wurm).Should().Be(initial);
    }

    [Fact]
    public void TheTwoSoleCreatureBonusesStackAndWithdrawTogether()
    {
        using var game = Table.New(atLeast: 4);
        game.Place(game.Alice, "Deadly Wanderings");
        game.Place(game.Alice, "Homicidal Seclusion");
        var first = (Permanent)game.Place(game.Alice, "Siege Mastodon");
        StaticBonusProof.Stats(first).Should().Be((8, 6));
        first.HasEffectiveKeyword("Deathtouch").Should().BeTrue();
        first.HasEffectiveKeyword("Lifelink").Should().BeTrue();

        var second = game.Place(game.Alice, "Merfolk Looter");
        StaticBonusProof.Stats(first).Should().Be((3, 5));
        first.HasEffectiveKeyword("Deathtouch").Should().BeFalse();
        first.HasEffectiveKeyword("Lifelink").Should().BeFalse();
        game.Leave(second, ZoneType.Exile);
        StaticBonusProof.Stats(first).Should().Be((8, 6));
    }

    [Fact]
    public void ASecondCopyCountsWhileItsColorAndControlMatch()
    {
        using var game = Table.New(atLeast: 4);
        var original = (Permanent)game.Place(game.Alice, "Bant Sureblade");
        original.HasEffectiveKeyword("First strike").Should().BeFalse();
        using var scope = game.Game.EnterScope();
        var copy = TokenFactory.CreateCopies(original, game.Alice, 1, game.Services.Zones).Single();
        original.HasEffectiveKeyword("First strike").Should().BeTrue();
        copy.HasEffectiveKeyword("First strike").Should().BeTrue();

        var fork = GameStateCloner.Clone(game.Players);
        fork.IsComplete.Should().BeTrue();
        var forked = (Permanent)fork.CardMap[original.InstanceId];

        var color = ColorEffects.BecomesColors(copy, [ManaColor.White]);
        game.Services.Effects.Register(color);
        original.HasEffectiveKeyword("First strike").Should().BeFalse();
        copy.HasEffectiveKeyword("First strike").Should().BeTrue();
        game.Services.Effects.Unregister(color);
        game.Services.Effects.Register(ControlEffects.Gain(copy, game.Carol));
        original.HasEffectiveKeyword("First strike").Should().BeFalse();
        copy.HasEffectiveKeyword("First strike").Should().BeFalse();
        forked.HasEffectiveKeyword("First strike").Should().BeTrue();
    }

    [Fact]
    public async Task LosingTheLastEnablerMakesMarkedDamageLethal()
    {
        using var game = Table.New(atLeast: 4);
        var source = (Permanent)game.Place(game.Alice, "Kumena's Speaker");
        var island = game.Place(game.Alice, "Irrigated Farmland");
        var dealer = (Permanent)game.Place(game.Bob, "Siege Mastodon");
        using var scope = game.Game.EnterScope();
        DamageFunnel.Deal(source, 1, dealer, combat: true, events: game.Services.EventBus);
        await game.ResolveAsync();
        source.IsPresentOnBattlefield.Should().BeTrue();
        game.Leave(island, ZoneType.Exile);
        await game.ResolveAsync();
        source.Zone.Should().Be(ZoneType.Graveyard);
    }

    [Fact]
    public async Task TheSharedColorNounWorksAtEntryAndAtActivation()
    {
        using var game = Table.New(atLeast: 4);
        const string noun = "a white or black permanent";
        var row = new CardEntity { Name = "Fixture Land", TypeLine = "Land",
            OracleText = "This land enters tapped unless you control " + noun + "." };
        var family = new EntersTappedUnlessYouControlFamily();
        var reading = family.Read(row, PrintedLines.Of(row)[1]);
        reading.Should().NotBeNull();
        var land = CardDefinition.Land(row.Name).WithAbility(family.Define(reading!)!.Value[0]).Build();
        var first = (Permanent)game.Enter(game.Alice, (Card)DefinitionBuild.Build(land, game.Alice));
        first.IsTapped.Should().BeTrue();

        var instruction = "{1}: Creatures you control get +7/+7 until end of turn. Activate only if you control " + noun + ".";
        var activationRow = new CardEntity { Name = "Fixture Relic", TypeLine = "Artifact", OracleText = instruction };
        var activation = Grammar.Engine.ReadLine<ActivatedAbilityDef>(instruction, activationRow, out _);
        activation.Should().NotBeNull();
        var fixture = CardDefinition.Artifact(activationRow.Name, "{1}").WithAbility(activation!).Build();
        var relic = game.Place(game.Alice, (Permanent)DefinitionBuild.Build(fixture, game.Alice));
        var bear = (Permanent)game.Place(game.Alice, "Grizzly Bears");
        var ability = relic.Abilities.OfType<ActivatedAbility>().Single();
        game.AddMana(game.Alice, "1");
        (await game.ActivateAsync(game.Alice, ability)).Should().BeFalse();

        var enabler = (Permanent)game.Place(game.Alice, "Siege Mastodon");
        game.Services.Effects.Register(ColorEffects.BecomesColors(enabler, [ManaColor.White, ManaColor.Black]));
        var second = (Permanent)game.Enter(game.Alice, (Card)DefinitionBuild.Build(land, game.Alice));
        second.IsTapped.Should().BeFalse();
        (await game.ActivateAsync(game.Alice, ability)).Should().BeTrue();
        game.Leave(enabler, ZoneType.Exile);
        await game.ResolveAsync();
        StaticBonusProof.Stats(bear).Should().Be((9, 9), "the ability was activated before the enabler left");
    }
}

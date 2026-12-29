using FluentAssertions;
using Majik.Core.CardData;
using Majik.Core.CardText;
using Majik.Core.Cards.Types;
using Majik.Core.Definitions;
using Majik.Core.Effects;
using Majik.Core.Layers;
using Majik.Core.Targeting;
using Majik.Core.ValueObjects;
using Majik.Core.Zones;
using Xunit;

namespace Majik.Core.Api.Tests.GeneratedDefinitions;

/// <summary>
/// The comparison of a card's two builds (<c>replace-factories</c>): definitions with one thing wrong, which must be
/// told apart from the card's own, and a pair that must not. When <c>MAJIK_COMPARE_CARDS</c> names a file of card
/// names, the cohort itself is compared and the report <c>--compared</c> reads is written to <c>MAJIK_COMPARE_OUT</c>.
/// </summary>
public sealed class RouteComparisonTests
{
    private const string Creature = "Grizzled Outrider";

    private static CardDefinition Own(string card) => DefinitionGenerator.GenerateReplacing(
        EmbeddedCardRepository.Shared.GetByName(card)!, typeof(RouteComparisonTests)).Card!.Definition;

    private static CardDefinition With(CardDefinition card, IEnumerable<AbilityDef> abilities, SpellDef? spell = null) =>
        new(card.Name, card.Layout, Seq.Of(new FaceDef(card.Faces[0].Printed, new Seq<AbilityDef>(abilities), spell ?? card.Faces[0].Spell)));

    private static CardDefinition As(int power, params string[] keywords)
    {
        var row = EmbeddedCardRepository.Shared.GetByName(Creature)!;
        var builder = CardDefinition.Creature(row.Name, row.ManaCost!, power, 5).WithSubtypes(CardSubtype.Elf, CardSubtype.Warrior);
        foreach (var keyword in keywords) builder.WithKeyword(keyword);
        return builder.Build();
    }

    [Fact]
    public async Task ADefinitionThatPlaysAlike_HasNoDifference()
    {
        var result = await RouteComparison.CompareAsync(Creature, null, Own(Creature));

        result.Differences.Should().BeEmpty();
        result.NotPlayed.Should().BeEmpty();
    }

    [Fact]
    public async Task ACounterspellThatExilesItsTarget_IsReported()
    {
        const string name = "Counterspell";
        var own = Own(name);
        var face = own.Faces[0];
        var exile = new SpellDef(face.Spell!.Targets, new EffectDef.CounterSpell(0, ZoneType.Exile));

        var result = await RouteComparison.CompareAsync(name, own, With(own, face.Abilities, exile));

        result.NotPlayed.Should().BeEmpty();
        result.Differences.Should().Contain(difference => difference.StartsWith("Counterspell: cast (", StringComparison.Ordinal));
    }

    [Theory]
    [InlineData(6)]
    [InlineData(5, "Flying")]
    public async Task ADefinitionWithAnotherPowerOrAnotherAbility_IsReported(int power, params string[] keywords)
    {
        (await RouteComparison.CompareAsync(Creature, null, As(power, keywords))).Differences.Should().NotBeEmpty();
    }

    /// <summary>One card for each kind of ability: a definition without any one of them plays differently.</summary>
    [Theory]
    [InlineData("Bone Saw")]
    [InlineData("Adventuring Gear")]
    [InlineData("Prophetic Prism")]
    [InlineData("Renegade Map")]
    [InlineData("Teetering Peaks")]
    [InlineData("Cave of Temptation")]
    [InlineData("Selfless Spirit")]
    [InlineData("Twisted Landscape")]
    [InlineData("Tinker's Tote")]
    [InlineData("Bloodrage Vampire")]
    [InlineData("Glistener Elf")]
    [InlineData("Pale Recluse")]
    public async Task ADefinitionWithoutOneOfItsAbilities_IsReported(string card)
    {
        var own = Own(card);
        var abilities = own.Faces[0].Abilities;
        for (var i = 0; i < abilities.Count; i++)
        {
            var result = await RouteComparison.CompareAsync(card, own, With(own, abilities.Where((_, at) => at != i)));

            result.Differences.Should().NotBeEmpty($"{card} was built without {abilities[i]}");
        }
    }

    public static TheoryData<string, string> OneThingWrong() => new()
    {
        { "Prophetic Prism", "draws two" },
        { "Teetering Peaks", "targets your creatures only" },
        { "Cave of Temptation", "at any time" },
        { "Gavony Township", "each creature" },
        { "Traveler's Amulet", "any land" },
        { "Shock", "three damage" },
        { "Tinker's Tote", "white tokens" },
    };

    [Theory]
    [MemberData(nameof(OneThingWrong))]
    public async Task ADefinitionWithOneThingWrong_IsReported(string card, string wrong)
    {
        var own = Own(card);
        var abilities = own.Faces[0].Abilities.ToList();
        var last = abilities.FindLastIndex(a => a is ActivatedAbilityDef or TriggeredAbilityDef);
        SpellDef? spell = null;
        switch (wrong)
        {
            case "draws two":
                abilities[last] = new TriggeredAbilityDef(new TriggerDef.EntersSelf(), new EffectDef.Draw(new QuantityDef.Fixed(2)));
                break;
            case "targets your creatures only":
                abilities[last] = new TriggeredAbilityDef(new TriggerDef.EntersSelf("this land"), new EffectDef.ModifyPt(
                    new Affected.Target(0), new QuantityDef.Fixed(2), new QuantityDef.Fixed(0), DurationDef.UntilEndOfTurn), Seq.Of(new TargetSpec(
                    Selector.Permanents(ObjectFilter.Is(CardType.Creature) & ObjectFilter.YouControl), 1, 1, new TargetRules())));
                break;
            case "at any time":
                var counters = (ActivatedAbilityDef)abilities[last];
                abilities[last] = new ActivatedAbilityDef(counters.Costs, counters.Targets, counters.Effect, TimingDef.AnyTime);
                break;
            case "each creature":
                var each = (ActivatedAbilityDef)abilities[last];
                abilities[last] = new ActivatedAbilityDef(each.Costs, each.Targets, new EffectDef.PutCounters(
                    new Affected.Each(Selector.Permanents(ObjectFilter.Is(CardType.Creature)), distributive: true),
                    Majik.Core.Counters.CounterType.PlusOnePlusOne, 1), each.Timing);
                break;
            case "any land":
                var search = (ActivatedAbilityDef)abilities[last];
                abilities[last] = new ActivatedAbilityDef(search.Costs, search.Targets,
                    new EffectDef.SearchForLands(ObjectFilter.Is(CardType.Land), FoundLandsGo.IntoYourHand), search.Timing);
                break;
            case "three damage":
                spell = new SpellDef(own.Faces[0].Spell!.Targets, new EffectDef.DealDamage(new Affected.Target(0), new QuantityDef.Fixed(3)));
                break;
            case "white tokens":
                abilities[abilities.FindIndex(a => a is TriggeredAbilityDef)] = new TriggeredAbilityDef(new TriggerDef.EntersSelf("this artifact"),
                    new EffectDef.CreateCreatureTokens(new QuantityDef.Fixed(2), 1, 1, Seq.Of(ManaColor.White), Seq.Of(CardSubtype.Gnome), default)
                    { ExtraTypes = Seq.Of(CardType.Artifact) });
                break;
            default: throw new ArgumentException(wrong, nameof(wrong));
        }

        (await RouteComparison.CompareAsync(card, own, With(own, abilities, spell))).Differences.Should().NotBeEmpty();
    }

    private const string CheckLand = "Clifftop Retreat";

    [Fact]
    public async Task ACheckLandBuiltAsPrinted_HasNoDifference()
    {
        var result = await RouteComparison.CompareAsync(CheckLand, null, Own(CheckLand));

        result.Differences.Should().BeEmpty();
    }

    /// <summary>An entry condition is told apart only on a board where the two builds answer differently: a board with
    /// every basic land type shows none of these.</summary>
    [Theory]
    [InlineData("another type")]
    [InlineData("two of them")]
    [InlineData("or fewer")]
    [InlineData("opponents")]
    [InlineData("any land")]
    [InlineData("basic only")]
    public async Task ACheckLandWithAWrongCondition_IsReported(string wrong)
    {
        var mountain = ObjectFilter.Is(CardSubtype.Mountain);
        var either = mountain | ObjectFilter.Is(CardSubtype.Plains);
        var condition = wrong switch
        {
            "another type" => new PermanentsControlled(CountedControl.You, 1, mountain | ObjectFilter.Is(CardSubtype.Forest)),
            "two of them" => new PermanentsControlled(CountedControl.You, 2, either),
            "or fewer" => new PermanentsControlled(CountedControl.You, 1, either, AtMost: true),
            "opponents" => new PermanentsControlled(CountedControl.YourOpponents, 1, either),
            "basic only" => new PermanentsControlled(CountedControl.You, 1, either & ObjectFilter.Is(CardSupertype.Basic)),
            _ => new PermanentsControlled(CountedControl.You, 1, ObjectFilter.Is(CardType.Land)),
        };
        var own = Own(CheckLand);
        var abilities = own.Faces[0].Abilities.Select(a => a is EntersTappedUnlessDef ? new EntersTappedUnlessDef(condition) : a);

        (await RouteComparison.CompareAsync(CheckLand, own, With(own, abilities))).Differences.Should().NotBeEmpty();
    }

    /// <summary>A count of lands one off, above or below, is told apart on both sides of the threshold.</summary>
    [Theory]
    [InlineData(1, true)]
    [InlineData(3, true)]
    [InlineData(1, false)]
    [InlineData(3, false)]
    public async Task ALandCountOneOffFromTwo_IsReported(int wrong, bool atMost)
    {
        var own = Own(CheckLand);

        (await RouteComparison.CompareAsync(CheckLand, Counting(2), Counting(wrong))).Differences.Should().NotBeEmpty();

        CardDefinition Counting(int lands) => With(own, own.Faces[0].Abilities.Select(a => a is EntersTappedUnlessDef
            ? new EntersTappedUnlessDef(new PermanentsControlled(CountedControl.You, lands, ObjectFilter.Is(CardType.Land), atMost))
            : a));
    }

    /// <summary>Two builds that both do nothing are alike, so what no game used is named.</summary>
    [Fact]
    public async Task AnAbilityNoGameUses_IsNamed()
    {
        var own = Own("Prophetic Prism");
        var abilities = own.Faces[0].Abilities.Append(new ActivatedAbilityDef(
            Seq.Of<CostDef>(new CostDef.Mana("{20}{W}{W}{W}{W}{W}{W}{W}{W}{W}")), default, new EffectDef.Draw(new QuantityDef.Fixed(1)), TimingDef.AnyTime));
        var card = With(own, abilities);

        var result = await RouteComparison.CompareAsync("Prophetic Prism", card, card);

        result.Differences.Should().BeEmpty();
        result.NotPlayed.Should().HaveCount(2).And.OnlyContain(n => n.Contains("never activated"));
    }

    /// <summary>A fast or slow land's condition one land off, turned the other way round or counting the wrong
    /// thing is told apart: every board the cohort comparison relies on for these two shapes.</summary>
    [Theory]
    [InlineData("Blackcleave Cliffs", "one less")]
    [InlineData("Blackcleave Cliffs", "one more")]
    [InlineData("Blackcleave Cliffs", "two more")]
    [InlineData("Blackcleave Cliffs", "or more")]
    [InlineData("Blackcleave Cliffs", "opponents")]
    [InlineData("Blackcleave Cliffs", "basic only")]
    [InlineData("Haunted Ridge", "one less")]
    [InlineData("Haunted Ridge", "one more")]
    [InlineData("Haunted Ridge", "or fewer")]
    [InlineData("Haunted Ridge", "opponents")]
    [InlineData("Haunted Ridge", "basic only")]
    public async Task ALandCountLandWithAWrongCondition_IsReported(string card, string wrong)
    {
        var own = Own(card);
        var lands = ObjectFilter.Is(CardType.Land);
        var printed = (PermanentsControlled)own.Faces[0].Abilities.OfType<EntersTappedUnlessDef>().Single().Condition;
        var condition = wrong switch
        {
            "one less" => printed with { Count = 1 },
            "one more" => printed with { Count = 3 },
            "two more" => printed with { Count = 4 },
            "or more" or "or fewer" => printed with { AtMost = !printed.AtMost },
            "opponents" => printed with { Whose = CountedControl.YourOpponents },
            _ => printed with { Filter = lands & ObjectFilter.Is(CardSupertype.Basic) },
        };
        var abilities = own.Faces[0].Abilities.Select(a => a is EntersTappedUnlessDef ? new EntersTappedUnlessDef(condition) : a);

        (await RouteComparison.CompareAsync(card, own, With(own, abilities))).Differences.Should().NotBeEmpty();
    }

    [Fact]
    public async Task TheCohortNamedByTheEnvironment_PlaysAlikeOnBothRoutes()
    {
        if (Environment.GetEnvironmentVariable("MAJIK_COMPARE_CARDS") is not { Length: > 0 } cards) return;

        var verdicts = new List<string>();
        var details = new List<string>();
        foreach (var card in File.ReadAllLines(cards).Select(l => l.Trim()).Where(l => l.Length > 0))
        {
            // Hand-written definitions are an old route too. After replacement both games would play the generated one.
            if (GeneratedCardInventory.Contains(card))
            {
                verdicts.Add($"not-played\t{card}\tit is built from a definition already");
                continue;
            }
            var generated = DefinitionGenerator.GenerateReplacing(EmbeddedCardRepository.Shared.GetByName(card)!, typeof(RouteComparisonTests));
            if (generated.Card is null)
            {
                verdicts.Add($"not-played\t{card}\tnot generated: {string.Join("; ", generated.Refusals)}");
                continue;
            }
            var result = await RouteComparison.CompareAsync(card, null, generated.Card.Definition);
            details.AddRange(result.Differences);
            // The step, without its seats and answers: the details have every one.
            if (result.Differences.Count > 0)
                verdicts.Add($"differs\t{card}\t" + string.Join("; ", result.Differences
                    .Select(d => d.Split('\n')[0][(card.Length + 2)..]).Select(step => step[..step.LastIndexOf(" (", StringComparison.Ordinal)]).Distinct()));
            verdicts.AddRange(result.NotPlayed.Select(n => $"not-played\t{card}\t{n.ReplaceLineEndings(" ")}"));
            if (result.Differences.Count + result.NotPlayed.Count == 0) verdicts.Add($"same\t{card}");
        }

        if (Environment.GetEnvironmentVariable("MAJIK_COMPARE_OUT") is { Length: > 0 } report)
        {
            File.WriteAllLines(report, verdicts);
            File.WriteAllText(report + ".details.txt", string.Join("\n\n", details) + "\n");
        }
        else verdicts.Should().OnlyContain(v => v.StartsWith("same\t"));
    }
}

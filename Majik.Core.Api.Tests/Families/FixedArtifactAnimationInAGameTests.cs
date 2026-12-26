using System.Text.RegularExpressions;
using FluentAssertions;
using Majik.Core.Api.Tests.Catalog;
using Majik.Core.Api.Tests.NodePilot;
using Majik.Core.CardText.Families;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.Zones;
using Majik.Core.Abilities;
using Majik.Core.CardData;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.CardText;
using Majik.Core.Definitions;
using Majik.Core.Effects;
using Majik.Core.ValueObjects;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

[Trait("Category", "DeckCardBehaviour")]
[Trait("Category", "Guard")]
[CatalogOwner(typeof(ArtifactAnimationFamily), "family:artifact-animation",
    "row:de27ff5a213d", "row:a7dee220f505", "row:bde934e9ea4e", "row:f3f1f8c1504a",
    "row:b60951c4d57a", "row:ace7f6ed1123", "row:9b3bbd2b284a", "row:fb795f52a134",
    "row:aa1e095e4434", "row:22e79263651e", "row:a2070f52b1cd", "row:0f5595066298",
    "row:5da5a0524df9", "row:df223e95e5b5", "row:4b1c26a8e7a5", "row:89349ca33244",
    "row:b779088dd670", "row:b0a54395b77e", "row:4d949c699907", "row:367f272dccfc",
    "row:90bb1fb517d7", "row:d34c61c3f486", "row:6825160ac8e8", "row:aebce00da42b",
    "row:de9b2da35288", "row:290af9cb68c3", "row:6e0621a501d1", "row:f589778a9a23")]
[CatalogOwner(6240, "row:69bd32626d17")]
[PlaysFamily(ArtifactAnimationFamily.FamilyName)]
public sealed partial class FixedArtifactAnimationInAGameTests
{
    public static readonly IReadOnlyDictionary<string, string> NotYet = new Dictionary<string, string>(StringComparer.Ordinal);

    private static readonly WholeLineFamily Plain = new ArtifactAnimationFamily();
    private static readonly WholeLineFamily Combat = new CombatRestrictionThisTurnFamily();

    // Expected results transcribed from the printed lines, independent of the reader and installed program.
    private static readonly Animation[] Animations =
    [
        new("Atarka Monument", "{4}{R}{G}", 4, 4, CardSubtype.Dragon, "RG", ["Flying"], "RG"),
        new("Azorius Keyrune", "{W}{U}", 2, 2, CardSubtype.Bird, "WU", ["Flying"], "WU"),
        new("Boros Keyrune", "{R}{W}", 1, 1, CardSubtype.Soldier, "RW", ["Double strike"], "RW"),
        new("Darksteel Brute", "{3}", 2, 2, CardSubtype.Beast, "", [], ""),
        new("Dimir Keyrune", "{U}{B}", 2, 2, CardSubtype.Horror, "UB", [], "UB"),
        new("Dromoka Monument", "{4}{G}{W}", 4, 4, CardSubtype.Dragon, "GW", ["Flying"], "GW"),
        new("Firdoch Core", "{4}", 4, 4, null, "", [], "WUBRG"),
        new("Fountain of Ichor", "{3}", 3, 3, CardSubtype.Dinosaur, "", [], "WUBRG"),
        new("Golgari Keyrune", "{B}{G}", 2, 2, CardSubtype.Insect, "BG", ["Deathtouch"], "BG"),
        new("Gruul Keyrune", "{R}{G}", 3, 2, CardSubtype.Beast, "RG", ["Trample"], "RG"),
        new("Guardian Idol", "{2}", 2, 2, CardSubtype.Golem, "", [], "C"),
        new("Kolaghan Monument", "{4}{B}{R}", 4, 4, CardSubtype.Dragon, "BR", ["Flying"], "BR"),
        new("Ojutai Monument", "{4}{W}{U}", 4, 4, CardSubtype.Dragon, "WU", ["Flying"], "WU"),
        new("Orzhov Keyrune", "{W}{B}", 1, 4, CardSubtype.Thrull, "WB", ["Lifelink"], "WB"),
        new("Rakdos Keyrune", "{B}{R}", 3, 1, CardSubtype.Devil, "BR", ["First strike"], "BR"),
        new("Selesnya Keyrune", "{G}{W}", 3, 3, CardSubtype.Wolf, "GW", [], "GW"),
        new("Silumgar Monument", "{4}{U}{B}", 4, 4, CardSubtype.Dragon, "UB", ["Flying"], "UB"),
        new("Simic Keyrune", "{G}{U}", 2, 3, CardSubtype.Crab, "GU", ["Hexproof"], "GU"),
        new("Stuffed Bear", "{2}", 4, 4, CardSubtype.Bear, "G", [], ""),
        new("Thunder Totem", "{1}{W}{W}", 2, 2, CardSubtype.Spirit, "W", ["Flying", "First strike"], "W"),
    ];

    private sealed record Animation(string Name, string Cost, int Power, int Toughness, CardSubtype? Subtype,
        string Colors, string[] Keywords, string Mana);

    private static bool Selects(CardEntity card) => card.Name == "Foriysian Totem" || Animations.Any(a => a.Name == card.Name);

    public static TheoryData<string> Candidates => new(Animations.Select(animation => animation.Name));

    [Theory]
    [MemberData(nameof(Candidates))]
    public async Task EveryCandidateCastsAndRunsItsPrintedLines(string name)
    {
        var expected = Animations.Single(a => a.Name == name);
        using var game = new TestGame(alice: new(Deck: ScenarioKit.Library), carol: new());
        var you = game.Alice;
        var row = EmbeddedCardRepository.Shared.GetByName(name)!;
        var source = (Permanent)game.Place(you, name, ZoneType.Hand);
        game.AddMana(you, row.ManaCost!);
        (await game.CastAsync(you, source)).Should().BeTrue();
        await game.ResolveAsync();
        source.Zone.Should().Be(ZoneType.Battlefield);
        you.ManaPool.Total.Should().Be(0);
        source.IsTapped.Should().Be(name == "Guardian Idol");
        if (source.IsTapped) source.Untap();

        var mana = source.Abilities.OfType<ManaAbility>().ToArray();
        mana.Select(m => m.ManaGenerated).Should().BeEquivalentTo(expected.Mana.Select(c => ManaCost.Parse(c.ToString())));
        foreach (var option in mana)
        {
            (await game.ActAsync(you, new PriorityAction.ActivateManaAbility(source, option))).Should().BeTrue();
            source.IsTapped.Should().BeTrue();
            you.ManaPool.Counts.Should().Be(ManaCounts.Of(option.ManaGenerated));
            game.Services.Stack.Count.Should().Be(0);
            you.EmptyManaPool();
            source.Untap();
        }

        var ability = AnimationOf(source);
        var frame = Assert.IsType<ActivatedAbilityDef>(ability.Definition);
        frame.Costs.Should().Equal(new CostDef.Mana(expected.Cost));
        ability.Label.Should().StartWith(expected.Cost + ": ");
        ability.TargetRequests.Should().BeEmpty();
        ability.IsSorcerySpeed.Should().BeFalse();
        ability.ActivatedFrom.Should().BeNull();
        game.AddMana(you, expected.Cost);
        (await game.ActivateAsync(you, ability)).Should().BeTrue();
        you.ManaPool.Total.Should().Be(0);
        CurrentCharacteristics.HasType(source, CardType.Creature).Should().BeFalse();
        game.Services.Stack.Count.Should().Be(1);
        await game.ResolveAsync();

        AssertAnimated(game, source, expected);
        source.Abilities.OfType<ManaAbility>().Should().BeEquivalentTo(mana);
        if (mana.FirstOrDefault() is { } first)
        {
            await game.ActAsync(you, new PriorityAction.ActivateManaAbility(source, first));
            you.ManaPool.Total.Should().Be(0, "the newly cast artifact is now a creature (CR 302.6)");
            source.IsTapped.Should().BeFalse();
        }
        await game.RunTurnAsync(you);
        AssertReverted(game, source, expected.Keywords);
        game.Services.Effects.Register(TypeEffects.Animation(source, []));
        (source.GetEffectivePower(), source.GetEffectiveToughness()).Should().Be((0, 0), "the base power and toughness ended too");
    }

    internal static ActivatedAbility AnimationOf(Permanent card) =>
        card.Abilities.OfType<ActivatedAbility>().Should().ContainSingle().Which;

    private static void AssertAnimated(TestGame game, Permanent source, Animation expected)
    {
        CurrentCharacteristics.HasType(source, CardType.Artifact).Should().BeTrue();
        CurrentCharacteristics.HasType(source, CardType.Creature).Should().BeTrue();
        (source.GetEffectivePower(), source.GetEffectiveToughness()).Should().Be((expected.Power, expected.Toughness));
        game.Services.Effects.EffectiveColors(source).Should().BeEquivalentTo(expected.Colors.Select(ColorOf));
        if (expected.Subtype is { } subtype)
            CurrentCharacteristics.HasSubtype(source, subtype).Should().BeTrue();
        if (expected.Name == "Firdoch Core")
            CreatureTypes.AllSubtypes.Should().OnlyContain(type => CurrentCharacteristics.HasSubtype(source, type));
        source.HasEffectiveKeyword("Shroud").Should().BeFalse();
        foreach (var keyword in expected.Keywords) source.HasEffectiveKeyword(keyword).Should().BeTrue(expected.Name);
        foreach (var kind in Enum.GetValues<CombatRestriction>())
            game.Services.Effects.HasRestriction(source, kind).Should().Be(expected.Name == "Dimir Keyrune"
                && kind == CombatRestriction.CannotBeBlocked);
        if (expected.Name == "Darksteel Brute") source.HasEffectiveKeyword("Indestructible").Should().BeTrue();
    }

    private static void AssertReverted(TestGame game, Permanent source, string[] keywords)
    {
        CurrentCharacteristics.HasType(source, CardType.Artifact).Should().BeTrue();
        CurrentCharacteristics.HasType(source, CardType.Creature).Should().BeFalse();
        game.Services.Effects.EffectiveColors(source).Should().BeEmpty();
        foreach (var keyword in keywords) source.HasEffectiveKeyword(keyword).Should().BeFalse();
        game.Services.Effects.HasRestriction(source, CombatRestriction.CannotBeBlocked).Should().BeFalse();
    }

    private static Animation Expected(string name) => Animations.Single(a => a.Name == name);

    private static ManaColor ColorOf(char symbol) => symbol switch
    {
        'W' => ManaColor.White,
        'U' => ManaColor.Blue,
        'B' => ManaColor.Black,
        'R' => ManaColor.Red,
        'G' => ManaColor.Green,
        _ => throw new ArgumentOutOfRangeException(nameof(symbol)),
    };

    [Theory]
    [InlineData(2)]
    [InlineData(3)]
    public void TheTwentyFinishedCardsArePlayable(int seats)
    {
        var refused = CardPlayability.RefusedIn(Animations.Select(a => a.Name).Append("Iron Suitcase"),
            EmbeddedCardRepository.Shared, seats);
        refused.Should().ContainSingle().Which.Should().Match<CardPlayability.Refused>(entry =>
            entry.Name == "Iron Suitcase" && entry.Reason.Contains("no card definition", StringComparison.Ordinal));
    }

    [Fact]
    [ProvesFamily("line.combat-restriction-this-turn", Scenario.Baseline, Partition = CombatRestrictionThisTurnFamily.AnimationPartition)]
    public async Task DimirKeyruneAnimatesAndEvadesUntilCleanup()
    {
        using var game = new TestGame(alice: new(Deck: ["Island"]), carol: new());
        var keyrune = (Permanent)game.Place(game.Alice, "Dimir Keyrune");
        var blocker = (Permanent)game.Place(game.Bob, "Grizzly Bears");

        game.AddMana(game.Alice, "{U}{B}");
        var ability = keyrune.Abilities.OfType<ActivatedAbility>().Should().ContainSingle().Which;
        ability.Definition.Should().BeOfType<ActivatedAbilityDef>();
        (await game.ActivateAsync(game.Alice, ability)).Should().BeTrue();
        game.Services.Stack.Count.Should().Be(1);
        CurrentCharacteristics.HasType(keyrune, CardType.Creature).Should().BeFalse();
        await game.ResolveAsync();

        CurrentCharacteristics.HasType(keyrune, CardType.Artifact).Should().BeTrue();
        CurrentCharacteristics.HasType(keyrune, CardType.Creature).Should().BeTrue();
        CurrentCharacteristics.HasSubtype(keyrune, CardSubtype.Horror).Should().BeTrue();
        AssertAnimated(game, keyrune, Expected(keyrune.Name));
        game.Services.Effects.HasRestriction(keyrune, CombatRestriction.CannotBeBlocked).Should().BeTrue();
        CombatRestrictionGames.Offered(game, blocker, keyrune).Should().BeFalse();
        keyrune.Abilities.OfType<IManaAbility>().Should().HaveCount(2);

        await game.RunTurnAsync(game.Alice);
        CurrentCharacteristics.HasType(keyrune, CardType.Creature).Should().BeFalse();
        game.Services.Effects.HasRestriction(keyrune, CombatRestriction.CannotBeBlocked).Should().BeFalse();
    }

    [Fact]
    public async Task ForiysianTotemKeepsItsGiantDefinition()
    {
        using var game = new TestGame();
        var totem = (Permanent)game.Place(game.Alice, "Foriysian Totem");
        var ability = totem.Abilities.OfType<ActivatedAbility>().Should().ContainSingle().Which;
        ability.Definition.Should().BeOfType<ActivatedAbilityDef>().Which.Effect.Should().BeOfType<EffectDef.AnimateSelf>();
        game.AddMana(game.Alice, "{4}{R}");
        (await game.ActivateAsync(game.Alice, ability)).Should().BeTrue();
        await game.ResolveAsync();
        CurrentCharacteristics.HasSubtype(totem, CardSubtype.Giant).Should().BeTrue();
    }

    [Fact]
    public void TheFixedArtifactParagraphsRoundTrip()
    {
        var hits = FamilyCards.PoolLines().SelectMany(row => row.Lines
            .Where(line => FixedArtifactParagraph().IsMatch(line.Text))
            .Select(line => (row.Card, Line: line.RecordText))).ToArray();
        hits.Select(hit => hit.Card.Name).Should().HaveCount(29);
        foreach (var (card, line) in hits)
        {
            var reader = line.EndsWith("can't be blocked this turn.", StringComparison.Ordinal) ? Combat : Plain;
            var other = ReferenceEquals(reader, Plain) ? Combat : Plain;
            var reading = Assert.IsType<LineReading>(reader.Read(card, line));
            other.Read(card, line).Should().BeNull(card.Name);
            reader.TryRender(reading).Should().Be(line);
            reader.Uncite(reader.Cite(reading), card).Should().Be(reading);
            var frame = reader.Define(reading)!.Value.Should().ContainSingle().Which.Should().BeOfType<ActivatedAbilityDef>().Subject;
            AbilitySource.PrintedLine(frame, out _).Should().Be(line);
            AbilitySource.Write(card.Name, 0, frame, AbilitySource.Writers).Call.Should().StartWith("Activated(");
        }
    }

    [GeneratedRegex(@"\A(?:\{[0-9WUBRGC]+\})+: This artifact becomes a [0-9]+/[0-9]+ (?:[^.]+ )?artifact creature"
        + @"(?: with [^.]+)? until end of turn(?: and can't be blocked this turn)?\.\z", RegexOptions.CultureInvariant)]
    private static partial Regex FixedArtifactParagraph();
}

using FluentAssertions;
using Majik.Core.Api.Tests.NodePilot;
using Majik.Core.Api.Tests.WholeCards;
using Majik.Core.CardData;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.CardText;
using Majik.Core.CardText.Families;
using Majik.Core.Definitions;
using Majik.Core.Effects;
using Majik.Core.Layers;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

/// <summary>Only generated abilities installed on the card are claimed. Every other reading is
/// played on a fixture until the other lines of its card have definitions too.</summary>
[Trait("Category", "Guard")]
[Trait("Category", "DeckCardBehaviour")]
[PlaysFamily(StaticBaseAndTypeFamily.FamilyName)]
public sealed partial class StaticBaseAndTypeLinesInAGameTests
{
    public static readonly IReadOnlyDictionary<string, string> NotYet = new Dictionary<string, string>();
    private static readonly StaticBaseAndTypeFamily Family = new();

    public static bool Plays(CardEntity card, PrintedLine line) =>
        NamedCardFactory.DefinitionOf(card.Name)?.Faces is [var face]
        && Family.Read(card, line) is { } reading && Family.Define(reading) is { Count: 1 } defined
        && face.Abilities.Contains(defined[0]);

    public static IPlaysLine LineGame => new CardLineGame(PlayLines);

    public static TheoryData<string> Cards() => Family.Cards();

    [ReleaseCardTheory]
    [Trait("ReleaseCohortFiltered", "check")]
    [MemberData(nameof(Cards))]
    public async Task TheGroupChangesOnlyWhileTheSourceIsPresent(string name)
    {
        var lines = Family.LinesOf(name);
        await PlayLines(name, lines);
        if (lines.Any(IsLinked))
            using (Table.SeatAtLeast(4)) await PlayLines(name, lines);
    }

    private static bool IsLinked(FoundLine line) => line.Reading.Parameters.StartsWith("linked ", StringComparison.Ordinal);

    private static async Task PlayLines(string name, IReadOnlyList<FoundLine> lines)
    {
        foreach (var line in lines) await Play(name, line);
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task EachRemainingPrintedReadingWorksOnItsOwn(int seats)
    {
        using var floor = Table.SeatAtLeast(seats);
        foreach (var (card, lines) in FamilyCards.PoolLines())
        foreach (var line in lines)
            if (Family.Read(card, line) is { } reading && !Plays(card, line))
                await Play(null, new FoundLine(card.Name, line.Number, line.RecordText, reading));
    }

    private static async Task Play(string? name, FoundLine line)
    {
        if (IsLinked(line))
        {
            await PlayLinked(name, line);
            return;
        }
        if (line.Text == StaticBaseAndTypeFamily.AllColorsText)
        {
            await PlayAllColors(name, line);
            return;
        }
        if (line.Reading.Parameters.StartsWith("land ", StringComparison.Ordinal))
        {
            await PlayLandChange(name, line);
            return;
        }

        string[] commanderNames = ["Ghalta, Primal Hunger"];
        using var game = Table.New(deck: ScenarioKit.Library,
            commanders: [commanderNames, ["Isamaru, Hound of Konda"], commanderNames, commanderNames]);
        game.SetTurn(game.Alice);
        var own = (Permanent)game.Place(game.Alice, "Llanowar Elves");
        var theirs = (Permanent)game.Place(game.Bob, "Llanowar Elves");
        var borrowed = ScenarioKit.Steal(game, game.Bob, game.Alice, "Llanowar Elves");
        var commander = (Permanent)game.CommandersOf(game.Alice).Single();
        game.MoveOntoBattlefield(game.Alice, commander);
        commander.ChangeController(game.Bob);
        var otherCommander = (Permanent)game.CommandersOf(game.Bob).Single();
        game.MoveOntoBattlefield(game.Bob, otherCommander);
        otherCommander.ChangeController(game.Alice);
        var archon = Vanilla(CardSubtype.Archon);
        var villain = Vanilla(CardSubtype.Villain);
        var land = (Permanent)game.Place(game.Alice, "Forest");

        var ability = (AbilityDef.Static)Family.Define(line.Reading)!.Value.Single();
        Permanent source;
        if (name is null)
        {
            var fixture = CardDefinition.Creature("Fixture source", "{2}", 4, 7).WithAbility(ability);
            source = (Permanent)game.Place(game.Alice, DefinitionBuild.Build(fixture, game.Alice));
        }
        else
        {
            var row = EmbeddedCardRepository.Shared.GetByName(name)!;
            var mana = SpellLines.Mana(row.ManaCost!.Replace("{W/U}", "{W}", StringComparison.Ordinal));
            source = (Permanent)await ScenarioKit.Cast(game, game.Alice, name, mana);
            await game.ResolveAsync();
            source.Zone.Should().Be(ZoneType.Battlefield);
            if (row.OracleText!.StartsWith("Flying", StringComparison.Ordinal))
                source.HasEffectiveKeyword("Flying").Should().BeTrue();
            if (row.OracleText.Contains("create two", StringComparison.Ordinal))
            {
                var tokens = game.Alice.Zones.Battlefield.CardsView.OfType<Permanent>().Where(p => p.IsToken).ToList();
                tokens.Should().HaveCount(2);
                foreach (var token in tokens)
                {
                    CurrentCharacteristics.HasSubtype(token, CardSubtype.Human).Should().BeTrue();
                    Size(token).Should().Be((3, 3));
                }
            }
        }

        var text = line.Text;
        var changes = ability.Effect.Parts.OfType<LayerPart.PtSet>().SingleOrDefault();
        var added = ability.Effect.Parts.OfType<LayerPart.Type>().SingleOrDefault()?.Change as TypeChange.AddTypes;
        var type = added?.Subtypes.Single();
        (changes is not null).Should().Be(text.Contains("have base power and toughness", StringComparison.Ordinal));
        if (changes is not null)
            text.Should().Contain($"have base power and toughness {changes.Formula.Power!.Fixed}/{changes.Formula.Toughness!.Fixed}");
        type.HasValue.Should().Be(text.Contains(" in addition to ", StringComparison.Ordinal));
        if (type is { } given) text.Should().Contain($"are {StaticBaseAndTypeFamily.AddedTypePlural(given)} in addition to ");
        var restricted = text.Contains("you control", StringComparison.Ordinal);
        var stolen = text.Contains("don't own", StringComparison.Ordinal);
        var leaders = text.StartsWith("Commander", StringComparison.Ordinal);
        var tribal = text.StartsWith("Other Villains", StringComparison.Ordinal);
        var ordinary = !leaders && !stolen && !tribal;
        Check(own, ordinary);
        Check(theirs, ordinary && !restricted);
        Check(borrowed, ordinary || stolen);
        Check(commander, leaders || ordinary && !restricted, 12, 12);
        Check(otherCommander, ordinary || stolen, 2, 2);
        Check(villain, ordinary || tribal);
        Check(archon, ordinary && !text.StartsWith("Non-Archon", StringComparison.Ordinal));
        if (type is { } subtype) CurrentCharacteristics.HasSubtype(land, subtype).Should().BeFalse();
        if (text.StartsWith("Other ", StringComparison.Ordinal) && name is null) Check(source, false, 4, 7);

        game.Leave(source, ZoneType.Exile);
        foreach (var p in new[] { own, theirs, borrowed, villain, archon }) Check(p, false);
        Check(commander, false, 12, 12);
        Check(otherCommander, false, 2, 2);

        Permanent Vanilla(CardSubtype kind)
        {
            var creature = CardDefinition.Creature("Sample " + kind, "{1}", 1, 1).WithSubtype(kind);
            return (Permanent)game.Place(game.Alice, DefinitionBuild.Build(creature, game.Alice));
        }

        void Check(Permanent p, bool included, int power = 1, int toughness = 1)
        {
            var expected = included && changes is not null
                ? (changes.Formula.Power!.Fixed!.Value, changes.Formula.Toughness!.Fixed!.Value) : (power, toughness);
            Size(p).Should().Be(expected, $"{line.Card} on {p.Name}");
            if (type is { } kind) CurrentCharacteristics.HasSubtype(p, kind).Should().Be(included, $"{line.Card} on {p.Name}");
        }

        static (int, int) Size(Permanent p) => (p.GetEffectivePower(), p.GetEffectiveToughness());
    }
}

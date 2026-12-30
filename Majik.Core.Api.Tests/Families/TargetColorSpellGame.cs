using System.Text.RegularExpressions;
using FluentAssertions;
using Majik.Core.CardData;
using Majik.Core.CardText;
using Majik.Core.CardText.Families;
using Majik.Core.CardText.Families.SpellInstructionRows;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Definitions;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Effects;
using Majik.Core.Layers;
using Majik.Core.Players;
using Majik.Core.Targeting;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;
using Spell = Majik.Core.Spells.Spell;

namespace Majik.Core.Api.Tests.Families;

/// <summary>The games of the "if it's [color]" row: a target of the color and one of another are both legal, and the one of
/// the color is acted on (CR 115.1, 608.2c).</summary>
internal sealed partial class TargetColorSpellGame : BoardSpellGame
{
    internal override string Row => TargetColorConditionSpellRow.Partition;
    internal override string Words => "counter target spell if it's blue";

    internal override IEnumerable<string> OtherWords =>
    [
        "counter target spell if it's red",
        "counter target spell if it's green",
    ];

    internal override bool SharesItsBoardWithMutants => true;

    private protected override Board Arrange(TestGame game, IReadOnlyList<Player> casters, Player foe, string words)
    {
        var match = Printed().Match(words);
        match.Success.Should().BeTrue($"the games read \"{words}\"");
        var (verb, color) = (match.Groups["verb"].Value, match.Groups["color"].Value);
        if (verb == "counter")
        {
            var blue = Cast(game, foe, "Aetherize", "3U");
            var red = Cast(game, foe, "Shock", "R", casters[0]);
            var chosen = color switch
            {
                "blue" => blue,
                "red" => red,
                _ => throw new InvalidOperationException($"No sample spell is {color}."),
            };
            var countered = game.Record<SpellCounteredEvent>();
            return new(() => string.Join(", ", countered.Where(e => e.Reason != SpellCounterReason.AllTargetsIllegal)
                .Select(e => ((Spell)e.CounteredSpell).Card.Name)), chosen.Card.Name) { Chosen = [chosen], Named = [blue, red] };
        }

        var sample = color switch
        {
            "blue" => "Storm Crow",
            "red" => "Raging Goblin",
            _ => throw new InvalidOperationException($"No sample permanent is {color}."),
        };
        var picked = Put(game, foe, sample);
        var other = Put(game, foe, "Grizzly Bears");
        var gone = verb == "destroy" ? ZoneType.Graveyard : ZoneType.Exile;
        return new(() => $"{picked.Zone}, {other.Zone}", $"{gone}, {ZoneType.Battlefield}")
        {
            Chosen = [picked], Named = [picked, other],
        };
    }

    private static Spell Cast(TestGame game, Player player, string name, string mana, params object[] targets) =>
        CannotBeCounteredGames.Cast(game, player, game.Place(player, name, ZoneType.Hand), mana, targets)
            .GetAwaiter().GetResult();

    [GeneratedRegex(@"^(?<verb>counter|destroy|exile) target .+ if it's (?<color>[a-z]+)$")]
    private static partial Regex Printed();
}

public sealed class TargetColorRowProofTests
{
    private const string Family = "line." + InstructionSpellFamily.FamilyName;
    private const string Partition = TargetColorConditionSpellRow.Partition;

    [Fact, ProvesFamily(Family, Scenario.Baseline, Partition = Partition)]
    public Task Baseline() => ProofRunner.For(new InstructionSpellProof()).Baseline(
        new LineReading(InstructionSpellFamily.FamilyName, $"{Partition};{new TargetColorSpellGame().Words}"));

    [Theory]
    [InlineData(Scenario.ControlChange)]
    [InlineData(Scenario.LastKnownInformation)]
    [InlineData(Scenario.ThreeSeats)]
    [InlineData(Scenario.Replacement)]
    [InlineData(Scenario.Copy)]
    [ProvesFamily(Family, Scenario.ControlChange, Partition = Partition)]
    [ProvesFamily(Family, Scenario.LastKnownInformation, Partition = Partition)]
    [ProvesFamily(Family, Scenario.ThreeSeats, Partition = Partition)]
    [ProvesFamily(Family, Scenario.Replacement, Partition = Partition)]
    [ProvesFamily(Family, Scenario.Copy, Partition = Partition)]
    public async Task ThePrintedInstructionAsksForTheColorAsItResolves(Scenario scenario)
    {
        using var game = new TestGame(carol: scenario == Scenario.ThreeSeats ? new() : null);
        game.SetTurn(game.Alice);
        var foe = scenario == Scenario.ThreeSeats ? game.Carol : game.Bob;
        var crow = (Permanent)game.Place(foe, "Storm Crow");
        var bears = (Permanent)game.Place(game.Bob, "Grizzly Bears");
        // CR 608.2c: the color of the target when the spell resolves, so the green creature that turns blue is destroyed.
        var target = scenario == Scenario.LastKnownInformation ? bears : crow;
        if (scenario == Scenario.ControlChange)
            using (game.Game.EnterScope()) crow.ChangeController(game.Alice);
        if (scenario == Scenario.Replacement) crow.AddRegenerationShield();
        await Cast(game, target);

        if (scenario == Scenario.LastKnownInformation)
            game.Services.Effects.Register(new DefinedStaticEffect(ContinuousEffectDef.Of(Selector.Source,
                new LayerPart.Color(ColorChange.Set(Majik.Core.ValueObjects.ManaColor.Blue))), Layer.Color, bears));
        if (scenario == Scenario.Copy)
        {
            var second = (Permanent)game.Place(game.Bob, "Storm Crow");
            var original = game.Services.Stack.Top!;
            var copier = game.Place(game.Alice, ScenarioKit.SpellCopier, ZoneType.Hand);
            game.AddMana(game.Alice, "RR");
            game.Script(game.Alice).QueueTargets([original]);
            game.Script(game.Alice).QueueTargets([second]);
            (await game.CastAsync(game.Alice, copier)).Should().BeTrue();
            await game.ResolveAsync();
            second.Zone.Should().Be(ZoneType.Graveyard, "the copy has its own target");
        }

        if (scenario != Scenario.Copy) await game.ResolveAsync();

        target.Zone.Should().Be(scenario == Scenario.Replacement ? ZoneType.Battlefield : ZoneType.Graveyard);
        if (scenario == Scenario.Replacement) target.IsTapped.Should().BeTrue("it regenerated (CR 701.19a)");
        (target == crow ? bears : crow).Zone.Should().Be(ZoneType.Battlefield);
    }

    private static async Task Cast(TestGame game, Permanent target)
    {
        var family = new InstructionSpellFamily();
        var words = "Destroy target permanent if it's blue.";
        var host = new CardEntity { Name = "Blast fixture", TypeLine = "Instant", ManaCost = "{1}", OracleText = words };
        var spell = family.DefineSpell(family.Read(host, words)!)!;
        var definition = CardDefinition.Instant(host.Name, "{1}")
            .Spell(targets => { foreach (var wanted in spell.Targets) targets.Target(wanted); }, spell.Effect).Build();
        var card = game.Place(game.Alice, (Card)DefinitionBuild.Build(definition, game.Alice), ZoneType.Hand);
        game.AddMana(game.Alice, "C");
        (await game.CastAsync(game.Alice, card, target)).Should().BeTrue("a permanent of any color may be targeted (CR 115.1)");
    }
}

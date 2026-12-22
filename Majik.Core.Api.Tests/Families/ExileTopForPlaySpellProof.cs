using System.Globalization;
using FluentAssertions;
using Majik.Core.CardData;
using Majik.Core.CardText;
using Majik.Core.CardText.Families;
using Majik.Core.Cards;
using Majik.Core.Definitions;
using Majik.Core.StateMachine;
using Majik.Core.Zones;
using Majik.TestSupport;

namespace Majik.Core.Api.Tests.Families;

/// <summary>
/// The proof of <see cref="ExileTopForPlaySpellFamily"/> (line-shape proof design 4.5): an instant whose only instruction
/// is the reading is cast and resolved. Its controller exiles that many cards from the top of their library (the
/// announced X is <see cref="ExileTopForPlaySpellGame.X"/>), and who may play them is watched at this turn's end step and
/// cleanup, after an opponent's turn and at the end step and cleanup of the next turn (CR 513.1, 514.2).
/// </summary>
public sealed class ExileTopForPlaySpellProof : WholeLineProof<ExileTopForPlaySpellFamily>
{
    private const string Fixture = "Impulse Fixture";
    private const string Held = "held";

    public override string PartitionOf(LineReading node) => ExileTopForPlaySpellFamily.PartitionOf(node);

    private static bool AnnouncesX(LineReading node) => node.Parameters.StartsWith("X;", StringComparison.Ordinal);

    protected override CardEntity Host(LineReading node) => new()
    {
        Name = Fixture, TypeLine = "Instant", Layout = "normal", ManaCost = AnnouncesX(node) ? "{X}{R}" : "{0}",
        OracleText = Family.TryRender(node) ?? "",
    };

    public override void Arrange(LineReading node, Scene scene) { }

    private static int CountOf(LineReading node) => AnnouncesX(node)
        ? ExileTopForPlaySpellGame.X
        : int.Parse(node.Parameters.Split(';')[0], CultureInfo.InvariantCulture);

    protected override async Task PlayReading(LineReading node, Scene scene, bool omitLine)
    {
        var game = scene.Game;
        var you = scene.You;
        game.SetTurn(you);
        var announces = AnnouncesX(node);
        var definition = CardDefinition.Instant(Fixture, announces ? "{X}{R}" : "{0}");
        if (!omitLine) definition.Spell(_ => { }, Family.DefineSpell(node)!.Effect);
        var spell = game.Place(you, DefinitionBuild.Build(definition.Build(), you), ZoneType.Hand);
        var library = you.Zones.Library.GetCards().OfType<Card>().ToList();
        if (announces)
        {
            game.AddMana(you, $"{ExileTopForPlaySpellGame.X}R");
            game.Script(you).QueueX(ExileTopForPlaySpellGame.X);
        }
        (await game.CastAsync(you, spell)).Should().BeTrue("the fixture instant is cast");
        await game.ResolveAsync();

        var first = library[0];
        var held = new List<bool>();
        void Look() => held.Add(ReferenceEquals(first.RuntimeExileCastAllowedCaster, you));
        Look();
        await game.BeginStepAsync(StepStateType.End);
        Look();
        await game.BeginStepAsync(StepStateType.Cleanup);
        Look();
        await game.RunTurnAsync(game.Bob, turn: 2);
        Look();
        game.SetTurn(you, turn: 3);
        await game.BeginStepAsync(StepStateType.End);
        Look();
        await game.BeginStepAsync(StepStateType.Cleanup);
        Look();
        scene.Facts[Held] = string.Join(' ', held.Select(h => h ? 'y' : 'n'));
    }

    public override void Check(LineReading node, Scene scene, Snapshot before, Snapshot after)
    {
        var cards = CountOf(node);
        after[0].Exile.Should().Be(cards);
        after[0].Library.Should().Be(before[0].Library - cards);
        after[0].Graveyard.Should().Contain(Fixture, "the spell is put into its owner's graveyard as it finishes (CR 608.2n)");
        scene.Facts[Held].Should().Be(node.Parameters.Split(';')[1] switch
        {
            "this-turn" => "y y n n n n",
            "next-turn" => "y y y y y n",
            _ => "y n n n n n",
        });
    }

    /// <summary>Another count and another duration, and the spellings the family does not write. The pronoun and the place
    /// of the duration are not mutated: they change the words and nothing that happens.</summary>
    protected override IEnumerable<LineReading> ParameterMutations(LineReading node)
    {
        var parts = node.Parameters.Split(';');
        LineReading With(int index, string value)
        {
            var changed = (string[])parts.Clone();
            changed[index] = value;
            return node with { Parameters = string.Join(';', changed) };
        }

        var count = CountOf(node);
        yield return With(0, (count + 1).ToString(CultureInfo.InvariantCulture));
        yield return With(0, count == 1 ? "2" : (count - 1).ToString(CultureInfo.InvariantCulture));
        foreach (var duration in new[] { "this-turn", "next-turn", "next-end-step" }.Where(d => d != parts[1]))
            yield return With(1, duration);
        yield return With(0, "0");
        yield return With(0, "11");
        yield return With(0, "0" + parts[0]);
        yield return With(0, "one");
    }
}

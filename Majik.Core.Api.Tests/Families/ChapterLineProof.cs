using System.Globalization;
using FluentAssertions;
using Majik.Core.CardData;
using Majik.Core.CardText;
using Majik.Core.CardText.Families;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Definitions;
using Majik.Core.Zones;
using Majik.TestSupport;

namespace Majik.Core.Api.Tests.Families;

/// <summary>
/// The proof of <see cref="ChapterLineFamily"/> (line-shape proof design 4.5): a Saga whose only line is the reading is
/// cast and then has its turns. Each chapter the line names triggers at its own lore count and does its effect
/// (<see cref="ChapterEffectProof"/>), no other count does anything, and the Saga is sacrificed after the last one has left
/// the stack.
/// </summary>
public sealed class ChapterLineProof : WholeLineProof<ChapterLineFamily>
{
    private const string Fixture = "Saga Fixture";

    protected override CardEntity Host(LineReading node) => new()
    {
        Name = Fixture, TypeLine = "Enchantment — Saga", Layout = "saga", ManaCost = "{1}{W}",
        OracleText = Family.TryRender(node) ?? "",
    };

    public override void Arrange(LineReading node, Scene scene) { }

    private ChapterDef Define(LineReading node) => (ChapterDef)Family.Define(node)!.Value.Single();

    protected override async Task PlayReading(LineReading node, Scene scene, bool omitLine)
    {
        var game = scene.Game;
        var you = scene.You;
        var frame = Define(node);
        var effect = ChapterEffectProof.For(frame, scene);
        var definition = CardDefinition.Enchantment(Fixture, "{1}{W}").WithSubtypes(CardSubtype.Saga);
        if (!omitLine) definition.WithAbility(frame);
        var saga = (Permanent)DefinitionBuild.Build(definition.Build(), you);
        game.Place(you, saga, ZoneType.Hand);
        game.SetTurn(you);
        game.AddMana(you, "1W");
        if (frame.Chapters.Contains(1)) effect.BeforeChapter();
        (await game.CastAsync(you, saga)).Should().BeTrue("the fixture Saga is cast");
        await game.ResolveAsync();
        // One entry per lore count: what the chapter of that count did.
        var made = new List<int> { effect.Done() };
        await effect.FinishChapter();
        var final = omitLine ? 1 : frame.Chapters.Max();
        for (var lore = 2; lore <= final && saga.Zone == ZoneType.Battlefield; lore++)
        {
            if (frame.Chapters.Contains(lore)) effect.BeforeChapter();
            await game.RunTurnAsync(you, turn: lore);
            made.Add(effect.Done() - made.Sum());
        }
        scene.Facts["made"] = made;
        scene.Facts["saga"] = saga;
        scene.Facts["effect"] = effect;
    }

    public override void Check(LineReading node, Scene scene, Snapshot before, Snapshot after)
    {
        var frame = Define(node);
        var effect = (ChapterEffectProof)scene.Facts["effect"]!;
        var made = (List<int>)scene.Facts["made"]!;
        made.Should().Equal(Enumerable.Range(1, frame.Chapters.Max())
            .Select(n => frame.Chapters.Contains(n) ? effect.EachTime(frame.Effect!) : 0));
        effect.Check(frame.Effect!, made.Count - 1);
        ((Permanent)scene.Facts["saga"]!).Zone.Should().Be(ZoneType.Graveyard, "its last chapter has left the stack");
    }

    /// <summary>Other chapter numbers, another effect, and the spellings the family does not write.</summary>
    protected override IEnumerable<LineReading> ParameterMutations(LineReading node)
    {
        var parts = node.Parameters.Split(';', 2);
        LineReading With(string numbers, string words) => node with { Parameters = $"{numbers};{words}" };
        var chapters = Define(node).Chapters.ToList();
        string Numbers(IEnumerable<int> list) =>
            ChapterDef.LabelOf(new Seq<int>(list.ToArray())).Replace(", ", "+", StringComparison.Ordinal);

        yield return With(Numbers([.. chapters.Select(n => n + 1)]), parts[1]);
        yield return With(Numbers([.. chapters, chapters.Max() + 1]), parts[1]);
        yield return With(parts[0].Replace("+", ", ", StringComparison.Ordinal) + ",", parts[1]);
        foreach (var words in ChapterEffectProof.Mutations(Define(node).Effect!, parts[1]))
            yield return With(parts[0], words);
    }
}

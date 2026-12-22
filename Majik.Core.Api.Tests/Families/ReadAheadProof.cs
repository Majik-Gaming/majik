using FluentAssertions;
using Majik.Core.CardData;
using Majik.Core.CardText;
using Majik.Core.CardText.Families;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Definitions;
using Majik.Core.Zones;

namespace Majik.Core.Api.Tests.Families;

/// <summary>The proof of <see cref="ReadAheadFamily"/>: a Saga with the line is cast and starts at the chapter its
/// controller chooses, the earlier ones skipped (CR 702.155).</summary>
public sealed class ReadAheadProof : WholeLineProof<ReadAheadFamily>
{
    private const string Fixture = "Read Ahead Fixture";

    protected override CardEntity Host(LineReading node) => new()
    {
        Name = Fixture, TypeLine = "Enchantment — Saga", Layout = "saga", ManaCost = "{1}{W}",
        OracleText = Family.TryRender(node) ?? "",
    };

    public override void Arrange(LineReading node, Scene scene) { }

    protected override async Task PlayReading(LineReading node, Scene scene, bool omitLine)
    {
        var game = scene.Game;
        var you = scene.You;
        var chapters = (ChapterDef[])
        [
            Chapter(1, 1), Chapter(2, 2), Chapter(3, 3),
        ];
        var definition = CardDefinition.Enchantment(Fixture, "{1}{W}").WithSubtypes(CardSubtype.Saga);
        if (!omitLine) definition.WithAbility(Family.Define(node)!.Value.Single());
        foreach (var chapter in chapters) definition.WithAbility(chapter);
        var saga = (Permanent)DefinitionBuild.Build(definition.Build(), you);
        game.Place(you, saga, ZoneType.Hand);
        game.SetTurn(you);
        game.AddMana(you, "1W");
        game.Script(you).QueueMode(1);
        (await game.CastAsync(you, saga)).Should().BeTrue();
        await game.ResolveAsync();
        scene.Facts["saga"] = saga;
    }

    private static ChapterDef Chapter(int number, int power)
    {
        var effect = new EffectDef.CreateCreatureTokens(new QuantityDef.Fixed(1), power, power,
            Majik.Core.ValueObjects.ManaColor.White, Seq.Of(CardSubtype.Soldier), Seq<string>.Empty);
        return new ChapterDef(Seq.Of(number), ChapterDef.LabelOf(Seq.Of(number)), effect);
    }

    public override void Check(LineReading node, Scene scene, Snapshot before, Snapshot after)
    {
        var saga = (Permanent)scene.Facts["saga"]!;
        ChapterSagaGame.Lore(saga).Should().Be(2, "chapter II was chosen");
        ChapterSagaGame.Tokens(scene.You, "Soldier").Should().ContainSingle()
            .Which.GetEffectivePower().Should().Be(2, "chapter II triggered and chapter I did not");
    }

    protected override IEnumerable<LineReading> ParameterMutations(LineReading node)
    {
        yield return node with { Parameters = "1" };
        yield return node with { Parameters = " " };
    }
}

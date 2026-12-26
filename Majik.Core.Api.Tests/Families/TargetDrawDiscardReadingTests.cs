using FluentAssertions;
using Majik.Core.CardData;
using Majik.Core.CardText;
using Majik.Core.CardText.Families;
using Majik.Core.CardText.Families.SpellInstructionRows;
using Majik.Core.Definitions;
using Majik.Core.Events;
using Majik.Core.Targeting;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

public sealed class TargetDrawDiscardReadingTests
{
    private const string PrismariCommand = "Prismari Command";
    private static CardEntity Prismari => EmbeddedCardRepository.Shared.GetByName(PrismariCommand)!;
    private static string Mode(int index) => Prismari.OracleText!.Split('\n').Where(line => line.StartsWith('•'))
        .ElementAt(index)[2..];

    [Fact]
    public void PrismariCommand_ModeTwoRoundTripsWithOneSharedTarget()
    {
        var printed = Mode(1);
        var read = OneLineSpell.Read(printed.TrimEnd('.'), Prismari);
        Assert.NotNull(read);
        var (reading, spell) = read.Value;
        var family = new InstructionSpellFamily();

        family.Cite(reading).Should().StartWith("family:spell-instruction(draw-discard;");
        family.TryRender(reading).Should().Be(printed);
        spell.Targets.Should().Equal(TargetSpec.Player());
        var who = new Drawers.Target(0);
        spell.Effect.Should().Be(new EffectDef.Sequence(Seq.Of<EffectDef>(
            new EffectDef.PlayersDraw(who, QuantityDef.Of(2)), new EffectDef.PlayersDiscard(who, 2))));

        var writer = (IAbilitySourceWriter)family;
        writer.TryWriteSpell(spell, PrismariCommand).Should().NotBeNull();
        var mismatched = new SpellDef(spell.Targets, new EffectDef.Sequence(Seq.Of<EffectDef>(
            new EffectDef.PlayersDraw(who, QuantityDef.Of(2)), new EffectDef.PlayersDiscard(new Drawers.Target(1), 2))));
        writer.TryWriteSpell(mismatched, PrismariCommand).Should().BeNull();
    }

    [Theory]
    [InlineData("target player draws a cards, then discards two cards")]
    [InlineData("target player draws eight cards, then discards two cards")]
    [InlineData("target player draws two cards, then discard two cards")]
    [InlineData("target player draws two cards, then discards two cards at random")]
    [InlineData("target player draws two cards, then discards two cards if able")]
    [InlineData("target player draws X cards, then discards a card")]
    [InlineData("each player draws two cards, then discards three cards, then loses 4 life")]
    public void DrawDiscardRowRefusesOtherShapes(string text) =>
        new DrawDiscardSpellRow().Read(new Phrase(text), Grammar.Engine.Start()).Should().BeNull();

    [Theory]
    [InlineData("Draw X cards, then discard a card", "spell-instruction", "draw-discard")]
    [InlineData("Target player draws three cards. Then that player discards two cards unless they discard a land card",
        "spell-instruction", "draw-discard-unless")]
    public void OtherDrawDiscardRowsStillRead(string text, string family, string row)
    {
        var host = text.StartsWith("Draw X ", StringComparison.Ordinal)
            ? EmbeddedCardRepository.Shared.GetByName("Pull from Tomorrow")! : Prismari;
        var reading = OneLineSpell.Read(text, host)?.Reading;
        reading.Should().NotBeNull();
        reading!.Family.Should().Be(family);
        InstructionSpellFamily.PartitionOf(reading).Should().Be(row);
    }

    // CR 608.2b, 700.2d: the modes share resolution and only the one with an illegal target loses its instructions.
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task PrismariCommand_TheLootModeResolvesOnlyForALegalTarget(bool hexproof)
    {
        var modes = new[] { Mode(0), Mode(1) }.Select(words =>
        {
            var definition = OneLineSpell.Read(words.TrimEnd('.'), Prismari)!.Value.Spell;
            return new ModeDef(words, definition.Targets, definition.Effect);
        });
        var fixture = CardDefinition.Instant("Prismari modes fixture", "{1}{U}{R}")
            .WithSpell(new SpellDef(default, new EffectDef.Modal(2, 2, new Seq<ModeDef>(modes))))
            .Build();
        using var game = new TestGame(bob: new(Deck: ["Mountain", "Island", "Forest"]));
        var spell = game.Place(game.Alice, DefinitionBuild.Build(fixture, game.Alice), ZoneType.Hand);
        var creature = game.Place(game.Bob, "Grizzly Bears");
        game.AddMana(game.Alice, "1UR");
        game.Script(game.Alice).QueueModes(0, 1);
        game.Script(game.Alice).QueueTargets([creature]);
        game.Script(game.Alice).QueueTargets([game.Bob]);
        var drawn = game.Record<CardDrawnEvent>();
        var discarded = game.Record<DiscardedEvent>();

        (await game.CastAsync(game.Alice, spell)).Should().BeTrue();
        if (hexproof) game.Place(game.Bob, "Leyline of Sanctity");
        await game.ResolveAsync();

        creature.Zone.Should().Be(ZoneType.Graveyard);
        drawn.Should().HaveCount(hexproof ? 0 : 2).And.OnlyContain(e => e.Player == game.Bob);
        discarded.Should().HaveCount(hexproof ? 0 : 2).And.OnlyContain(e => e.Player == game.Bob);
    }
}

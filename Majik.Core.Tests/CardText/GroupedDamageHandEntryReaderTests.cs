using Majik.Core.Abilities;
using Majik.Core.CardData;
using Majik.Core.CardText;
using Majik.Core.CardText.Families;
using Majik.Core.Cards.Types;
using Majik.Core.Definitions;
using Majik.Core.Targeting;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Tests.CardText;

public sealed class GroupedDamageHandEntryReaderTests
{
    private const string Trigger = "Whenever one or more Dragons you control deal combat damage to a player";
    private const string Effect = "you may put a permanent card with mana value less than or equal to that damage from your hand onto the battlefield";
    private const string Line = Trigger + ", " + Effect + ".";

    [Theory]
    [InlineData("a player", TriggerPlayer.APlayer, "CardSubtype.Dragon")]
    [InlineData("an opponent", TriggerPlayer.AnOpponent, "CardSubtype.Dragon, TriggerPlayer.AnOpponent")]
    public void TheGroupedHeaderRoundTrips(string recipient, TriggerPlayer to, string arguments)
    {
        var header = "Whenever one or more Dragons you control deal combat damage to " + recipient;
        var session = Grammar.Engine.Start();
        var node = Assert.IsType<TriggerDef.YourCreatureSubtypeGroupHitsAPlayer>(
            session.Read<TriggerDef>(NodeKind.Trigger, new Phrase(header)));
        Assert.Equal(new TriggerDef.YourCreatureSubtypeGroupHitsAPlayer(CardSubtype.Dragon, to), node);
        Assert.Equal(header, session.Render(NodeKind.Trigger, node));

        var frame = new TriggeredAbilityDef(node, new EffectDef.GainLife(QuantityDef.Of(1)));
        var source = TriggeredLineFamily.SourceOf(frame, new DefinitionSourceWriter("Fixture Dragon"));
        Assert.Contains($"new TriggerDef.YourCreatureSubtypeGroupHitsAPlayer({arguments})", source);
    }

    [Theory]
    [InlineData(TriggerPlayer.You)]
    [InlineData((TriggerPlayer)int.MaxValue)]
    public void UnsupportedRecipientsCannotBeConstructed(TriggerPlayer to) =>
        Assert.Throws<ArgumentOutOfRangeException>("To",
            () => new TriggerDef.YourCreatureSubtypeGroupHitsAPlayer(CardSubtype.Dragon, to));

    [Fact]
    public void TheHandEntryPartitionRejectsAnOpponentFrame()
    {
        var frame = new TriggeredAbilityDef(new TriggerDef.YourCreatureSubtypeGroupHitsAPlayer(CardSubtype.Dragon, TriggerPlayer.AnOpponent),
            new EffectDef.MayPutFromHand(new CostSpellFilter.PermanentCard(), new QuantityDef.TriggeringCombatDamage()));
        Assert.False(new GroupedDamageHandEntryPartition().Accepts(frame));
        Assert.Null(((IAbilitySourceWriter)new TriggeredLineFamily()).TryWriteAbility(frame, "Fixture Dragon"));
    }

    // A hand entry with another bound, or none, has no game of its own yet: no broader partition may prove it.
    [Fact]
    public void AHandEntryNoPartitionOwnsIsNotProved()
    {
        TriggerDef[] triggers =
        [
            new TriggerDef.EntersSelf(), new TriggerDef.AttacksSelf(),
            new TriggerDef.ObjectEnters(TriggerPlayer.You, ObjectFilter.Is(CardType.Creature), Another: true),
        ];
        foreach (var trigger in triggers)
        foreach (var bound in new[] { null, QuantityDef.Of(3) })
        {
            var frame = new TriggeredAbilityDef(trigger, new EffectDef.MayPutFromHand(new CostSpellFilter.PermanentCard(), bound));
            Assert.Null(TriggeredLinePartition.OwnerOf(frame));
            Assert.Null(TriggeredLineFamily.ProofOf(frame));
        }
    }

    [Fact]
    public void ThePrintedFrameReadsRendersWritesAndInstalls()
    {
        var row = Row(Line);
        var family = new TriggeredLineFamily();
        var reading = Assert.IsType<LineReading>(family.Read(row, Line));
        Assert.Equal(Line, family.TryRender(reading));
        var frame = Assert.Single(family.Define(reading)!.Value);
        Assert.NotNull(((IAbilitySourceWriter)family).TryWriteAbility(frame, row.Name));
        Assert.True(OracleTriggeredAbilityBinder.InstallsFrame(row, Line));
    }

    [Fact]
    public void LegacyBindingKeepsThePrivateHandChoiceAsTheOnlyOffer()
    {
        using var game = new TestGame();
        var row = Row(Line);
        var generated = DefinitionGenerator.Generate(row);
        Assert.Empty(generated.Refusals);
        var definition = Assert.IsType<GeneratedCard>(generated.Card).Definition;
        var card = DefinitionBuild.Build(definition, game.Alice);
        var trigger = Assert.Single(card.Abilities.OfType<TriggeredAbility>());
        Assert.True(OptionalTriggerBinder.Covers(row.Name, row.OracleText));
        Assert.Equal(0, OptionalTriggerBinder.Bind(card, row.OracleText));
        Assert.Null(trigger.OptionalPrompt);
    }

    [Theory]
    [InlineData("one or more Dragons", "a Dragon")]
    [InlineData("to a player", "to an opponent")]
    [InlineData("combat damage", "damage")]
    [InlineData("you may put", "put")]
    [InlineData("permanent card", "creature card")]
    [InlineData("less than or equal to", "less than")]
    [InlineData("your hand", "your graveyard")]
    [InlineData("that damage", "its power")]
    [InlineData(Effect, "you may draw a card")]
    public void UnsupportedVariantsStayUnread(string words, string replacement)
    {
        var line = Line.Replace(words, replacement, StringComparison.Ordinal);
        var row = Row(line);
        Assert.Null(Grammar.Engine.Start(row).Read<TriggeredAbilityDef>(NodeKind.Ability, new Phrase(line, row)));
        Assert.Null(new TriggeredLineFamily().Read(row, line));
        Assert.False(OracleTriggeredAbilityBinder.InstallsFrame(row, line));
        var generated = DefinitionGenerator.Generate(row);
        Assert.Null(generated.Card);
        Assert.Contains(generated.Refusals, refusal => refusal.StartsWith("line 1 ", StringComparison.Ordinal));
    }

    private static CardEntity Row(string line) => new()
    {
        Name = "Fixture Dragon", TypeLine = "Creature — Dragon", Layout = "normal",
        ManaCost = "{5}{G}{G}", Power = "5", Toughness = "7", OracleText = line,
    };
}

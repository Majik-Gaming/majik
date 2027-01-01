using Majik.Core.CardData;
using Majik.Core.CardText;
using Majik.Core.CardText.Families;
using Majik.Core.Cards.Types;
using Majik.Core.Targeting;
using Majik.Core.Definitions;
using Majik.Core.Tokens;
using Xunit;

namespace Majik.Core.Tests.CardText.Families;

[Trait("NotAGuard", "reader and writer of a combat-hit token trigger")]
public sealed class CombatDamageTokensReaderTests
{
    private const string Line = "Whenever this creature deals combat damage to a player, create that many tapped Treasure tokens.";
    private static readonly TriggeredLineFamily Family = new();

    [Theory]
    [InlineData("Prosperous Bandit", "this creature", true)]
    [InlineData("Ant-Man, Elusive Avenger", "Ant-Man", false)]
    public void PrintedLineBuildsTheExactFrame(string name, string self, bool tapped)
    {
        var card = EmbeddedCardRepository.Shared.GetByName(name)!;
        var line = $"Whenever {self} deals combat damage to a player, create that many {(tapped ? "tapped " : "")}Treasure tokens.";
        var printed = Assert.Single(PrintedLines.Of(card), printed => printed.RecordText == line);
        var frame = Assert.IsType<TriggeredAbilityDef>(Grammar.Engine.ReadLine<TriggeredAbilityDef>(line, card, out var session));
        Assert.Equal(line, session.Render(NodeKind.Ability, frame));
        Assert.Equal(new TriggerDef.CombatDamageSelf(TriggerPlayer.APlayer, self), frame.When);
        Assert.Equal(new EffectDef.CreatePredefinedTokens(new QuantityDef.TriggeringCombatDamage(),
            PredefinedToken.Treasure, Tapped: tapped), frame.Effect);

        var reading = Assert.IsType<LineReading>(Family.Read(card, printed));
        Assert.Equal(line, Family.TryRender(reading));
        Assert.Equal(reading, Family.Uncite(Family.Cite(reading), card));
        Assert.Equal(frame, Assert.Single(Family.Define(reading)!.Value));
        var generated = ((IAbilitySourceWriter)Family).TryWriteAbility(frame, name);
        Assert.Contains("new QuantityDef.TriggeringCombatDamage()", generated!.Value.Call);
    }

    [Fact]
    public void AWatchedCreatureUsesTheSameDamageCount()
    {
        var text = Line.Replace("this creature", "a creature you control", StringComparison.Ordinal);
        var card = new CardEntity { Name = "Source", TypeLine = "Creature", OracleText = text };
        var frame = Assert.IsType<TriggeredAbilityDef>(Grammar.Engine.ReadLine<TriggeredAbilityDef>(text, card, out var session));
        Assert.Equal(text, session.Render(NodeKind.Ability, frame));
        Assert.Equal(new TriggerDef.ObjectHitsAPlayer(new ObjectFilter.HasCardType(CardType.Creature)), frame.When);
        Assert.Equal(new EffectDef.CreatePredefinedTokens(new QuantityDef.TriggeringCombatDamage(),
            PredefinedToken.Treasure, Tapped: true), frame.Effect);
        var reading = Assert.IsType<LineReading>(Family.Read(card, text));
        Assert.Equal(frame, Assert.Single(Family.Define(reading)!.Value));
    }

    [Theory]
    [InlineData("this creature", "Another Name")]
    [InlineData("combat damage to a player", "damage to a creature")]
    [InlineData("combat damage to a player", "combat damage to a player or planeswalker")]
    [InlineData("Whenever", "When")]
    [InlineData("create that many", "you may create that many")]
    [InlineData("create that many", "if you control a Forest, create that many")]
    [InlineData("that many", "X")]
    [InlineData("tapped Treasure", "tapped Clue")]
    public void OtherFramesDoNotReadTheDamageCount(string from, string to)
    {
        var text = Line.Replace(from, to, StringComparison.Ordinal);
        var card = new CardEntity { Name = "Source", TypeLine = "Creature", OracleText = text };
        Assert.Null(Grammar.Engine.ReadLine<TriggeredAbilityDef>(text, card, out _));
        Assert.Null(Family.Read(card, text));
    }

    [Fact]
    public void FixedCountKeepsItsOwnEffectReader()
    {
        var session = Grammar.Engine.Start();
        Assert.Null(session.Read<EffectDef>(NodeKind.Effect, new Phrase("create that many tapped Treasure tokens")));
        Assert.Equal(new EffectDef.CreatePredefinedTokens(QuantityDef.Of(2), PredefinedToken.Treasure, Tapped: true),
            session.Read<EffectDef>(NodeKind.Effect, new Phrase("create two tapped Treasure tokens")));
    }
}

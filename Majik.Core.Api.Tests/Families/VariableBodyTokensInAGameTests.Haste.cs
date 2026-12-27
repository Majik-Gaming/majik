using Majik.Core.CardData;
using Majik.Core.CardText;
using Majik.Core.CardText.Families;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Definitions;
using Majik.Core.Events;
using Majik.Core.StateMachine;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

/// <summary>One creation whose body comes from a quantity, followed by a temporary haste and a delayed exile of the same
/// entrants, unnamed and as a named legend (CR 111.3, 603.7c, 608.2c, 611.2c, 614.16, 704.5j).</summary>
public sealed partial class VariableBodyTokensInAGameTests
{
    private const string Paid = ", where X is the amount of mana spent to cast that spell";

    [Theory]
    [InlineData("an X/X red Dragon Illusion creature token with flying" + Paid
        + ". It gains haste until end of turn. Exile it at the beginning of the next end step", null)]
    [InlineData("Ember Echo, a legendary X/X red Dragon Illusion creature token with flying" + Paid
        + ". That token gains haste until end of turn. Exile that token at the beginning of the next end step", "Ember Echo")]
    public async Task ADoubledPaidBodyGainsHasteAndIsExiled(string token, string? name)
    {
        var words = $"Whenever you cast a noncreature spell, create {token}.";
        var frame = Assert.IsType<TriggeredAbilityDef>(Grammar.Engine.ReadAbilitySyntax<TriggeredAbilityDef>(words, null, out _));
        var made = Assert.IsType<EffectDef.CreateCreatureTokens>(frame.Effect);
        Assert.IsType<QuantityDef.TriggeringCastManaSpent>(made.BodySize);
        Assert.Equal((name, name is not null), (made.Named, made.Legendary));
        Assert.NotNull(made.HasteUntilEndOfTurn);
        Assert.NotNull(made.ExileAtNextEndStep);
        Assert.DoesNotContain("Haste", made.Keywords);
        Assert.Equal($"create {token}", Grammar.Engine.Start().Render(NodeKind.Effect, made));
        var source = Assert.IsType<string>(made.SourceIn(new DefinitionSourceWriter("Token Witness")));
        foreach (var property in new[] { "BodySize = ", "HasteUntilEndOfTurn = ", "ExileAtNextEndStep = " }) Assert.Contains(property, source);
        Assert.Equal(name is not null, source.Contains("Legendary = true", StringComparison.Ordinal));

        using var game = CastWithTargetsInAGameTests.Table(4);
        game.SetTurn(game.Alice);
        AdditionalTriggerFiringsInAGameTests.Synthetic(game, game.Alice, frame);
        await ScenarioKit.PutReplacement(game, game.Alice, "Doubling Season");
        if (name is not null) game.Script(game.Alice).QueueChoice(options => [options[0]]);
        var moves = game.Record<CardMovedEvent>();
        await ScenarioKit.Cast(game, game.Alice, "Divination", "2U");
        await game.ResolveAsync();

        var entered = moves.Where(move => move.ToZone == ZoneType.Battlefield && move.Card is Permanent { IsToken: true })
            .Select(move => (Permanent)move.Card).ToArray();
        Assert.Equal(2, entered.Length);
        var delayed = Assert.Single(Delayed(game));
        Assert.Equal(2, delayed.About.Named.Count());
        var left = Tokens(game.Alice);
        Assert.Equal(name is null ? 2 : 1, left.Length);
        Assert.All(left, entrant =>
        {
            Assert.Contains(entrant, entered);
            Assert.Equal(name ?? "Dragon Illusion Token", entrant.Name);
            Assert.Equal(name is not null, entrant.GetEffectiveSupertypes().Contains(CardSupertype.Legendary));
            Assert.Equal((3, 3), entrant.PrintedPowerToughness);
            Assert.True(entrant.HasEffectiveKeyword("Haste"));
            Assert.DoesNotContain("Haste", entrant.TokenDefinition?.Keywords ?? []);
        });

        await game.BeginStepAsync(StepStateType.End);
        Assert.Empty(Tokens(game.Alice));
        Assert.Equal(left.Length, moves.Count(move => move.ToZone == ZoneType.Exile && left.Contains(move.Card)));
    }

    // The kicked-entry record has no field for a later instruction, so it never drops one.
    [Theory]
    [InlineData("", true)]
    [InlineData(" Exile it at the beginning of the next end step.", false)]
    public void AKickedNamedTokenNeverLosesItsExile(string later, bool read)
    {
        var line = "When Kicked Witness enters, if it was kicked, create Ember Echo, a legendary 4/4 red Dragon creature token with flying." + later;
        var row = new CardEntity
        {
            Name = "Kicked Witness", TypeLine = "Creature — Dragon", Layout = "normal", ManaCost = "{R}", Power = "1", Toughness = "1",
            OracleText = "Kicker {3}\n" + line,
        };
        Assert.Equal(read, new KickedEntryTokenFamily().Read(row, line) is not null);
    }
}

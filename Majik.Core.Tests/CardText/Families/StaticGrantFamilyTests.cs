using FluentAssertions;
using Majik.Core.CardData;
using Majik.Core.CardText;
using Majik.Core.CardText.Families;
using Majik.Core.Counters;
using Majik.Core.Effects;
using Majik.Core.Layers;
using Majik.Core.Definitions;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Tests.CardText.Families;

/// <summary>What <see cref="StaticGrantFamily"/> reads, and the near misses it leaves unread rather than read in part.</summary>
public sealed class StaticGrantFamilyTests
{
    private const string Draws = "\"Whenever this creature deals combat damage to a player, draw a card.\"";

    private static (CardEntity Host, string? Parameters) Read(string line)
    {
        var host = new CardEntity { Name = "Fixture Overseer", TypeLine = "Creature — Bird", OracleText = line };
        return (host, new StaticGrantFamily().ParametersOf(host, line));
    }

    [Theory]
    [InlineData("Creatures you control have " + Draws)]
    [InlineData("Other creatures have " + Draws)]
    [InlineData("Creatures you control get +1/+1 and have " + Draws)]
    [InlineData("Creatures you control get +1/+1 and have flying, trample, and " + Draws)]
    [InlineData("Creatures you control have haste and " + Draws)]
    [InlineData("Elves you control have " + Draws)] // A creature type alone names creatures (CR 205.3m).
    [InlineData("Lands you control have \"When this land enters, draw a card.\"")]
    public void ALineItReadsBuildsACard(string line)
    {
        var (host, parameters) = Read(line);
        parameters.Should().NotBeNull();
        var family = new StaticGrantFamily();
        using var game = new TestGame();
        var definition = CardDefinition.Creature(host.Name, "{4}", 3, 5);
        foreach (var ability in family.DefineOn(host, family.Read(host, line)!)!) definition.WithAbility(ability);

        var build = () => DefinitionBuild.Build(definition.Build(), game.Alice);

        build.Should().NotThrow();
    }

    [Theory]
    [InlineData("All creatures have " + Draws)]
    [InlineData("Each creature you control has " + Draws)]
    [InlineData("Commander creatures you own have " + Draws)]
    [InlineData("During your turn, creatures you control have " + Draws)]
    [InlineData("As long as you have no cards in hand, creatures you control have " + Draws)]
    [InlineData("Creatures you control have " + Draws + " until end of turn.")]
    [InlineData("Creatures you control have " + Draws + " and " + Draws)]
    [InlineData("Creatures you control have ward {1} and " + Draws)]
    [InlineData("Creatures you control get +X/+X and have " + Draws)]
    [InlineData("Creatures you control have \"{T}: Draw a card.\"")]
    [InlineData("Artifacts you control have " + Draws)] // The bearer is not "this creature" (CR 201.5).
    [InlineData("Creatures you control have \"Whenever Fixture Overseer deals combat damage to a player, draw a card.\"")]
    // No frame applies an ability change to a group its own abilities, power or toughness choose (CR 613.8).
    [InlineData("Creatures you control with flying have " + Draws)]
    [InlineData("Creatures you control with power 4 or greater have " + Draws)]
    public void ANearMissIsUnread(string line) => Read(line).Parameters.Should().BeNull();

    // CR 201.5a: in a quote the card's name is the granter and "this creature" the bearer.
    [Theory]
    [InlineData("Fixture Overseer", "this creature deals damage to Fixture Overseer", "this creature deals damage to #")]
    [InlineData("Fixture Overseer, the Tall", "this creature fights Fixture Overseer.", "this creature fights #.")]
    [InlineData("Spare Dagger", "Whenever this creature attacks, you may sacrifice Spare Dagger.",
        "Whenever this creature attacks, you may sacrifice #.")]
    [InlineData("Dragon", "Creatures you control are Dragon creatures.", "Creatures you control are Dragon creatures.")]
    public void OnlyTheNameIsMarked(string name, string quote, string marked)
    {
        var card = new CardEntity { Name = name, TypeLine = "Legendary Creature — Bird" };

        SelfReference.MarkNames(quote, card, "#").Should().Be(marked);
    }

    // Fail closed: the mark and the reference go together or the quote is unread.
    [Fact]
    public void AQuoteThatNamesItsGranterIsReadOnlyByAFrameThatUsesIt()
    {
        var uses = new TriggeredAbilityDef(new TriggerDef.AttacksSelf(),
            new EffectDef.PutCounters(new Affected.Granter(), CounterType.PlusOnePlusOne, 1));
        var ignores = new TriggeredAbilityDef(new TriggerDef.AttacksSelf(), new EffectDef.Draw(new QuantityDef.Fixed(1)));
        var named = "fights " + QuotedAbility.GranterMark;

        QuotedAbility.UsesGranterAsPrinted(named, uses).Should().BeTrue();
        QuotedAbility.UsesGranterAsPrinted(named, ignores).Should().BeFalse();
        QuotedAbility.UsesGranterAsPrinted("fights it", uses).Should().BeFalse();
        QuotedAbility.UsesGranterAsPrinted("fights it", ignores).Should().BeTrue();
    }

    // Over the whole pool: no text holds the mark, and every reading marks a name exactly when its frame uses the granter.
    [Fact]
    [Trait("Category", "Guard")]
    public void ThePoolHoldsNoGranterMarkAndEveryReadingMatchesIt()
    {
        var family = new StaticGrantFamily();
        var pool = EmbeddedCardRepository.Shared.Search(null, implementedOnly: false, limit: int.MaxValue);
        var read = 0;
        foreach (var card in pool)
        {
            var text = card.OracleText ?? "";
            text.Should().NotContain(QuotedAbility.GranterMark, card.Name);
            if (!text.Contains('"')) continue;
            foreach (var line in text.Split('\n'))
            {
                if (family.Read(card, line) is not { } reading) continue;
                read++;
                var frame = family.DefineOn(card, reading)?.OfType<AbilityDef.Static>().Single().Effect.Parts
                    .OfType<LayerPart.Abilities>().Select(p => p.Change).OfType<AbilityChange.AddAbilities>()
                    .SelectMany(a => a.Added).OfType<TriggeredAbilityDef>().Single();
                frame.Should().NotBeNull(card.Name);
                SelfReference.MarkNames(line, card, QuotedAbility.GranterMark)[line.IndexOf('"')..]
                    .Contains(QuotedAbility.GranterMark, StringComparison.Ordinal).Should().Be(frame!.NamesGranter, card.Name);
            }
        }
        read.Should().BeGreaterThan(0);
    }

    // CR 201.5a: no phrase reads the granter yet, so a quote that names it stays unread. The attached lines have no family.
    [Theory]
    [InlineData("Spare Dagger")]
    [InlineData("Animal Friend")]
    [InlineData("Nettlevine Blight")]
    [InlineData("Shifting Shadow")]
    [InlineData("Sunfire Torch")]
    [InlineData("Trickster's Talisman")]
    [InlineData("Grothama, All-Devouring")]
    public void APoolQuoteThatNamesItsGranterIsUnread(string name)
    {
        var card = EmbeddedCardRepository.Shared.GetByName(name)!;
        var family = new StaticGrantFamily();

        card.OracleText.Should().Contain("\"");
        card.OracleText!.Split('\n').Select(line => family.Read(card, line)).Should().OnlyContain(r => r == null);
    }
}

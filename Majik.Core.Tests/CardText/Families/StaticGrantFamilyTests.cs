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
    [InlineData("Creatures you control have \"{T}: Draw a card.\"")]
    [InlineData("All Slivers have \"{2}, Sacrifice this permanent: You gain 3 life.\"")]
    [InlineData("All creatures have \"At the beginning of your upkeep, sacrifice this creature unless you pay {1}.\"")]
    [InlineData("Commander creatures you own have \"Whenever this creature attacks, it gains double strike until end of turn.\"")]
    [InlineData("Artifact creatures you control have \"Whenever this creature deals combat damage to a player, create a 1/1 colorless Borg artifact creature token.\"")]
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
    [InlineData("All Slivers have \"{T}: Add {C}.\"")]
    [InlineData("All Slivers have \"Sacrifice this permanent: Add {B}.\"")]
    [InlineData("Creatures you control have \"{T}, Sacrifice Fixture Overseer: Draw a card.\"")]
    [InlineData("Creatures you control with vigilance have \"{T}: Draw a card.\"")]
    [InlineData("Each creature you control has " + Draws)]
    [InlineData("Commander creatures you own have " + Draws)]
    [InlineData("During your turn, creatures you control have " + Draws)]
    [InlineData("As long as you have no cards in hand, creatures you control have " + Draws)]
    [InlineData("Creatures you control have " + Draws + " until end of turn.")]
    [InlineData("Creatures you control have " + Draws + " and " + Draws)]
    [InlineData("Creatures you control have ward {1} and " + Draws)]
    [InlineData("Creatures you control get +X/+X and have " + Draws)]
    [InlineData("Creatures you control have \"{T}: Draw a card. Activate when you feel lucky.\"")]
    [InlineData("Artifacts you control have " + Draws)] // The bearer is not "this creature" (CR 201.5).
    [InlineData("Creatures you control have \"Whenever Fixture Overseer deals combat damage to a player, draw a card.\"")]
    // No frame applies an ability change to a group its own abilities, power or toughness choose (CR 613.8).
    [InlineData("Creatures you control with flying have " + Draws)]
    [InlineData("Creatures you control with power 4 or greater have " + Draws)]
    // The grant's games do not check these token shapes.
    [InlineData("Creatures you control have \"Whenever this creature deals combat damage to a player, create a 1/1 colorless Borg artifact creature token.\"")]
    [InlineData("Creatures you control have \"When this creature dies, create three 1/1 white Spirit creature tokens with flying.\"")]
    public void ANearMissIsUnread(string line) => Read(line).Parameters.Should().BeNull();

    private const string Aura = "Enchantment — Aura";
    private const string Equipment = "Artifact — Equipment";

    private static (CardEntity Host, string? Parameters) Attached(string typeLine, string line)
    {
        var host = new CardEntity { Name = "Fixture Charm", TypeLine = typeLine, OracleText = line };
        return (host, new StaticGrantFamily().ParametersOf(host, line));
    }

    [Theory]
    [InlineData(Aura, "Enchanted creature has " + Draws)]
    [InlineData(Aura, "Enchanted creature has flying and " + Draws)]
    [InlineData(Aura, "Enchanted creature gets +1/+1 and has " + Draws)]
    [InlineData(Aura, "Enchanted creature gets +1/+1 and has lifelink, trample, and " + Draws)]
    [InlineData(Equipment, "Equipped creature has " + Draws)]
    [InlineData(Equipment, "Equipped creature gets -1/-0 and has " + Draws)]
    public void AnAttachedLineItReadsBuildsACard(string typeLine, string line)
    {
        var (host, parameters) = Attached(typeLine, line);
        parameters.Should().NotBeNull();
        var family = new StaticGrantFamily();
        var reading = family.Read(host, line)!;
        family.TryRender(reading).Should().Be(line);
        StaticGrantFamily.PartitionOf(reading).Should().Be(StaticGrantFamily.AttachedTrigger);
        using var game = new TestGame();
        var definition = CardDefinition.Artifact(host.Name, "{4}");
        foreach (var ability in family.DefineOn(host, reading)!) definition.WithAbility(ability);

        var build = () => DefinitionBuild.Build(definition.Build(), game.Alice);

        build.Should().NotThrow();
    }

    [Theory]
    // CR 303.4, 301.5: the subject must be what the card can be attached as.
    [InlineData(Equipment, "Enchanted creature has " + Draws)]
    [InlineData(Aura, "Equipped creature has " + Draws)]
    [InlineData("Enchantment Creature — Nautilus Aura", "Enchanted creature has " + Draws)]
    [InlineData("Artifact Creature — Equipment Golem", "Equipped creature has " + Draws)]
    [InlineData(Aura, "Enchanted permanent has " + Draws)]
    [InlineData(Aura, "Enchanted artifact has " + Draws)]
    [InlineData(Aura, "Enchanted creature you control has " + Draws)]
    [InlineData(Aura, "Enchanted creature have " + Draws)]
    [InlineData(Aura, "Enchanted creature get +1/+1 and have " + Draws)]
    [InlineData(Aura, "Enchanted creature has " + Draws + " until end of turn.")]
    [InlineData(Aura, "Enchanted creature has " + Draws + " and " + Draws)]
    [InlineData(Aura, "Enchanted creature has ward {1} and " + Draws)]
    [InlineData(Aura, "Enchanted creature gets +X/+X and has " + Draws)]
    [InlineData(Aura, "Enchanted creature gets +1/+1, has " + Draws + ", and is a Wizard in addition to its other types.")]
    [InlineData(Aura, "Enchanted creature has \"{T}: Draw a card. Activate when you feel lucky.\"")]
    public void AnAttachedNearMissIsUnread(string typeLine, string line) => Attached(typeLine, line).Parameters.Should().BeNull();

    // CR 201.5: "this creature" in the quote is the creature that has the ability, never the Aura.
    [Fact]
    public void ThisCreatureInAnAttachedQuoteIsTheBearer()
    {
        var (host, _) = Attached(Aura, "Enchanted creature has " + Draws);
        var family = new StaticGrantFamily();
        var frame = family.DefineOn(host, family.Read(host, host.OracleText!)!)!.OfType<AbilityDef.Static>().Single();

        var trigger = frame.Effect.Parts.OfType<LayerPart.Abilities>().Select(part => part.Change)
            .OfType<AbilityChange.AddAbilities>().SelectMany(change => change.Added).OfType<TriggeredAbilityDef>().Single();
        trigger.NamesGranter.Should().BeFalse();
    }

    // CR 201.5a: in a quote the card's name is the granter and "this creature" the bearer.
    [Theory]
    [InlineData("Fixture Overseer", "this creature deals damage to Fixture Overseer", "this creature deals damage to #")]
    [InlineData("Fixture Overseer, the Tall", "this creature fights Fixture Overseer.", "this creature fights #.")]
    [InlineData("Spare Dagger", "Whenever this creature attacks, you may sacrifice Spare Dagger.",
        "Whenever this creature attacks, you may sacrifice #.")]
    [InlineData("Fixture Overseer, the Tall", "it fights Fixture Overseer, the Tall.", "it fights #.")]
    [InlineData("Ann, the Tall", "it fights Annex and Joann, then Ann.", "it fights Annex and Joann, then #.")]
    [InlineData("Spare Dagger", "search for a card named Spare Dagger.", "search for a card named Spare Dagger.")]
    [InlineData("Dragon", "Creatures you control are Dragon creatures.", "Creatures you control are Dragon creatures.")]
    [InlineData("Regenerate", "Regenerate target creature.", "Regenerate target creature.")]
    [InlineData("Exile", "Exile target creature.\nExile deals 1 damage to you.", "Exile target creature.\n# deals 1 damage to you.")]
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

    // The reader refuses the same way. No phrase today reads a marked quote and drops the mark, so the refusal is asked
    // of the step the reading goes through, with a frame made by hand.
    [Fact]
    public void TheReaderGivesNoAbilityThatLosesOrInventsItsGranter()
    {
        var uses = new TriggeredAbilityDef(new TriggerDef.AttacksSelf(), new EffectDef.FightGranter()) { Optional = true };
        var ignores = new TriggeredAbilityDef(new TriggerDef.AttacksSelf(), new EffectDef.Draw(new QuantityDef.Fixed(1)));
        var named = "fight " + QuotedAbility.GranterMark;

        StaticGrantFamily.Granted(named, uses).Should().BeSameAs(uses);
        StaticGrantFamily.Granted(named, ignores).Should().BeNull();
        StaticGrantFamily.Granted("fight it", uses).Should().BeNull();
        StaticGrantFamily.Granted("fight it", ignores).Should().BeSameAs(ignores);
        StaticGrantFamily.Granted("fight it", null).Should().BeNull();
    }

    private const string Warden = "Fixture Warden, the Hungry";

    private static LineReading? ReadGranter(string quote)
    {
        var line = $"Other creatures have \"{quote}\"";
        var card = new CardEntity { Name = Warden, TypeLine = "Legendary Creature — Wurm", OracleText = line };
        return new StaticGrantFamily().Read(card, line);
    }

    // CR 201.5a, 603.5. "You may have it fight [granter]" on an attack.
    [Fact]
    public void AnOptionalFightWithTheGranterIsRead()
    {
        var card = EmbeddedCardRepository.Shared.GetByName("Grothama, All-Devouring")!;
        var family = new StaticGrantFamily();

        var reading = family.Read(card, card.OracleText!.Split('\n')[0]);

        reading.Should().NotBeNull();
        var trigger = family.DefineOn(card, reading!)!.OfType<AbilityDef.Static>().Single().Effect.Parts
            .OfType<LayerPart.Abilities>().Select(part => part.Change).OfType<AbilityChange.AddAbilities>()
            .SelectMany(change => change.Added).OfType<TriggeredAbilityDef>().Single();
        trigger.Optional.Should().BeTrue();
        trigger.NamesGranter.Should().BeTrue();
        trigger.Effect.Should().BeOfType<EffectDef.FightGranter>();
        ReadGranter($"Whenever this creature attacks, you may have it fight {Warden}.").Should().NotBeNull();
    }

    [Theory]
    [InlineData("Whenever this creature attacks, have it fight Fixture Warden, the Hungry.")]
    [InlineData("Whenever this creature attacks, it fights Fixture Warden, the Hungry.")]
    [InlineData("Whenever this creature attacks, you may have it fight another creature.")]
    [InlineData("Whenever this creature attacks, you may have it fight Fixture Sentry.")]
    [InlineData("Whenever this creature attacks, you may have Fixture Warden, the Hungry fight it.")]
    [InlineData("Whenever this creature blocks, you may have it fight Fixture Warden, the Hungry.")]
    [InlineData("Whenever this creature dies, you may have it fight Fixture Warden, the Hungry.")]
    [InlineData("Whenever this creature attacks, you may have it fight Fixture Warden, the Hungry and draw a card.")]
    [InlineData("Whenever another creature attacks, you may have it fight Fixture Warden, the Hungry.")]
    [InlineData("Whenever a creature you control enters, you may have it fight Fixture Warden, the Hungry.")]
    [InlineData("Whenever this creature deals combat damage to a player, you may have it fight Fixture Warden, the Hungry.")]
    [InlineData("Whenever this creature becomes blocked, you may have it fight Fixture Warden, the Hungry.")]
    [InlineData("Whenever this creature attacks and isn't blocked, you may have it fight Fixture Warden, the Hungry.")]
    [InlineData("At the beginning of your upkeep, you may have it fight Fixture Warden, the Hungry.")]
    public void ANearMissOfTheGranterFightIsUnread(string quote) => ReadGranter(quote).Should().BeNull();

    // CR 201.5a: these quotes name their granter in a way no phrase reads.
    [Theory]
    [InlineData("Spare Dagger")]
    [InlineData("Animal Friend")]
    [InlineData("Nettlevine Blight")]
    [InlineData("Shifting Shadow")]
    [InlineData("Sunfire Torch")]
    [InlineData("Trickster's Talisman")]
    public void APoolQuoteThatNamesItsGranterIsUnread(string name)
    {
        var card = EmbeddedCardRepository.Shared.GetByName(name)!;
        var family = new StaticGrantFamily();

        card.OracleText.Should().Contain("\"");
        card.OracleText!.Split('\n').Select(line => family.Read(card, line)).Should().OnlyContain(r => r == null);
    }
}

using FluentAssertions;
using FluentAssertions.Execution;
using Majik.Core.CardText;
using Majik.Core.CardText.Families;
using Majik.Core.Cards.Types;
using Majik.Core.Definitions;
using Majik.Core.Targeting;
using Majik.Core.Zones;
using Xunit;
using static Majik.Core.Tests.CardText.WriterTestKit;

namespace Majik.Core.Tests.CardText.Families;

[Trait("NotAGuard", "unit tests of one family's writer")]
public sealed class TriggeredLineEntryPowerWriterTests
{
    private const string Head = "Whenever a creature you control enters";
    private const string Body = "it deals damage equal to its power to any target.";
    private const string Line = Head + ", " + Body;
    private static readonly TriggeredLineFamily Family = new();

    [Fact]
    public void ThePrintedCardWritesItsExactFrame()
    {
        var row = Pool("Warstorm Surge");
        var card = Written(row);
        var expected = new TriggeredAbilityDef(
            new TriggerDef.ObjectEnters(TriggerPlayer.You, ObjectFilter.Is(CardType.Creature)),
            new EffectDef.DealDamage(new Affected.Target(0), new QuantityDef.TriggeringCreaturePower(),
                new Affected.TriggeringPermanent()),
            Seq.Of(TargetSpec.AnyTarget()));
        card.Definition.Faces[0].Abilities.Should().ContainSingle().Which.Should().Be(expected);
        var reading = card.Lines.Should().ContainSingle().Which.Reading;
        Family.TryRender(reading).Should().Be(Line);
        Family.Uncite(Family.Cite(reading), row).Should().Be(reading);
        DefinitionSource.Write(card).Should().Contain("new QuantityDef.TriggeringCreaturePower()")
            .And.Contain("new Affected.TriggeringPermanent()").And.Contain("Seq.Of(TargetSpec.AnyTarget())");
    }

    [Theory]
    [InlineData("Whenever another creature you control enters, " + Body)]
    [InlineData("Whenever a creature an opponent controls enters, " + Body)]
    [InlineData("Whenever a Dragon you control enters, " + Body)]
    [InlineData(Head + ", it deals damage equal to its power to target creature.")]
    public void QualifiedEntrantDamageWritesAndReadsThroughTheWatchedEvent(string line)
    {
        var row = Row("Fixture", "Enchantment", line);
        var reading = Assert.IsType<LineReading>(Family.Read(row, line));
        var frame = Assert.IsType<TriggeredAbilityDef>(Assert.Single(Family.Define(reading)!.Value));
        var damage = Assert.IsType<EffectDef.DealDamage>(frame.Effect);
        Assert.IsType<WatchedEventPartition>(TriggeredLinePartition.OwnerOf(frame));
        Assert.IsType<Affected.TriggeringPermanent>(damage.Dealer);
        Assert.IsType<QuantityDef.TriggeringCreaturePower>(damage.Amount);
        Family.TryRender(reading).Should().Be(line);
        Family.Uncite(Family.Cite(reading), row).Should().Be(reading);
        ((IAbilitySourceWriter)Family).TryWriteAbility(frame, row.Name).Should().NotBeNull();
    }

    [Theory]
    [InlineData("Whenever one or more creatures you control enter, " + Body)]
    [InlineData("When this creature enters, " + Body)]
    [InlineData(Head + ", it deals damage equal to its toughness to any target.")]
    [InlineData(Head + ", this enchantment deals damage equal to its power to any target.")]
    [InlineData(Head + ", it deals damage equal to its power to any target. Draw a card.")]
    public void DifferentAntecedentsOrInstructionsHaveNoWholeLineClaim(string line) =>
        Family.Read(Row("Fixture", "Enchantment", line), line).Should().BeNull();

    [Theory]
    [InlineData("“", "”", 0)]
    [InlineData("\"", "\"", -1)]
    [InlineData("“", "”", 1)]
    public void OnlyAnExactOwnedOccurrenceCanBeReadBesideAQuotedCopy(string open, string close, int position)
    {
        var quote = $"Equipped creature has {open}Flying\n{Line}\nVigilance.{close}";
        var oracle = position switch
        {
            -1 => $"{Line}\n{quote}",
            1 => $"{quote}\n{Line}",
            _ => quote,
        };
        var row = Row("Fixture Equipment", "Artifact — Equipment", oracle);
        Family.Read(row, Line).Should().BeNull();
        var occurrences = PrintedLines.Of(row).Where(line => line.Text == Line).ToArray();
        occurrences.Select(line => Family.Read(row, line)).OfType<LineReading>()
            .Should().HaveCount(position == 0 ? 0 : 1);
    }

    [Fact]
    public void ChangedFramesKeepTheirExpectedProofAndWriter()
    {
        var row = Pool("Warstorm Surge");
        var printed = PrintedLines.Of(row).Single(line => line.RecordText == Line);
        var frame = Assert.IsType<TriggeredAbilityDef>(Assert.Single(Family.Define(Family.Read(row, printed)!)!.Value));
        var damage = Assert.IsType<EffectDef.DealDamage>(frame.Effect);
        var entry = Assert.IsType<TriggerDef.ObjectEnters>(frame.When);
        var writer = (IAbilitySourceWriter)Family;
        Assert.IsType<EntryPowerDamagePartition>(TriggeredLinePartition.OwnerOf(frame));
        Assert.True(EntryPowerDamagePartition.Matches(frame));
        Assert.NotNull(writer.TryWriteAbility(frame, row.Name));

        TriggeredAbilityDef Made(TriggerDef? when = null, EffectDef? effect = null) =>
            new(when ?? frame.When, effect ?? frame.Effect, frame.Targets);

        var grouped = Made(when: new TriggerDef.YourCreatureSubtypeGroupHitsAPlayer(CardSubtype.Dragon));
        Assert.Null(TriggerProduct.OwnEventRowOf(grouped));
        Assert.Null(writer.TryWriteAbility(grouped, row.Name));

        var changed = new Dictionary<string, TriggeredAbilityDef>
        {
            ["Dragons"] = frame with { RequiredAnchor = EntryAnchor.Dragons },
            ["Khans"] = frame with { RequiredAnchor = EntryAnchor.Khans },
            ["when"] = Made(when: entry with { SaysWhen = true }),
            ["another"] = Made(when: entry with { Another = true }),
            ["or self"] = Made(when: entry with { OrSelf = true }),
            ["opponent"] = Made(when: entry with { Whose = TriggerPlayer.AnOpponent }),
            ["any player"] = Made(when: entry with { Whose = TriggerPlayer.APlayer }),
            ["batch"] = Made(when: entry with { OneOrMore = true }),
            ["subtype"] = Made(when: entry with { What = ObjectFilter.Is(CardSubtype.Dragon) }),
            ["land"] = Made(when: entry with { What = ObjectFilter.Is(CardType.Land) }),
            ["self entry"] = Made(when: new TriggerDef.EntersSelf()),
            ["dies"] = Made(when: new TriggerDef.DiesSelf()),
            ["graveyard"] = frame with { FunctionsIn = ZoneType.Graveyard },
            ["exile"] = frame with { FunctionsIn = ZoneType.Exile },
            ["optional"] = frame with { Optional = true },
            ["word"] = frame with { Word = "Landfall" },
            ["no targets"] = new TriggeredAbilityDef(frame.When, frame.Effect, Seq.Of<TargetSpec>()),
            ["description-only creature target"] = new TriggeredAbilityDef(frame.When, frame.Effect, Seq.Of(TargetSpec.Creature())),
            ["targeted dealer"] = Made(effect: new EffectDef.DealDamage(damage.Recipient!, damage.Amount, new Affected.Target(0))),
            ["no dealer"] = Made(effect: new EffectDef.DealDamage(damage.Recipient!, damage.Amount)),
            ["other recipient"] = Made(effect: new EffectDef.DealDamage(new Affected.TriggeringPlayer(), damage.Amount, damage.Dealer)),
            ["printed source"] = Made(effect: damage with { PrintedSource = "it" }),
            ["trample excess"] = Made(effect: damage with { TrampleExcessToController = true }),
            ["fixed amount"] = Made(effect: new EffectDef.DealDamage(damage.Recipient!, QuantityDef.Of(2), damage.Dealer)),
        };
        using var checks = new AssertionScope();
        foreach (var (name, variant) in changed)
        {
            new EntryPowerDamagePartition().Accepts(variant).Should().BeFalse(name);
            var owner = TriggeredLinePartition.OwnerOf(variant);
            var written = writer.TryWriteAbility(variant, row.Name);
            if (name is "when" or "another" or "opponent" or "any player" or "subtype" or "word")
            {
                owner.Should().BeOfType<WatchedEventPartition>(name);
                written.Should().NotBeNull(name);
                if (name == "when")
                {
                    TriggeredLineFamily.ProofOf(variant).Should().NotBeNull(name);
                    Grammar.Engine.Start(row).Render(NodeKind.Ability, variant).Should().Be("When a creature you control enters, " + Body);
                }
            }
            else
            {
                if (variant.Effect is EffectDef.DealDamage { Amount: QuantityDef.TriggeringCreaturePower })
                    owner.Should().BeOfType<EntryPowerDamagePartition>(name);
                TriggeredLineFamily.ProofOf(variant).Should().BeNull(name);
                written.Should().BeNull(name);
            }
        }
    }
}

using FluentAssertions;
using Majik.Core.CardText;
using Majik.Core.CardText.Families;
using Majik.Core.Definitions;
using Majik.Core.Layers;
using Majik.Core.Targeting;
using Majik.TestSupport;
using Xunit;
using static Majik.Core.Tests.CardText.WriterTestKit;

namespace Majik.Core.Tests.CardText.Families;

[Trait("NotAGuard", "unit tests of one family's writer")]
public sealed class SelfKeywordGrantWriterTests
{
    private readonly IAbilitySourceWriter _writer = new SelfKeywordGrantFamily();

    [Theory]
    [InlineData("This creature", "Affected.ThisObject.ThisCreature")]
    [InlineData("Fixture, the Guardian", "new Affected.ThisObject(CardName)")]
    [InlineData("Fixture", "new Affected.ThisObject(CardName[..7])")]
    [InlineData("This permanent", "new Affected.ThisObject(\"This permanent\")")]
    public void WritesTheReferenceExactlyAndNeedsNoImports(string self, string source)
    {
        const string name = "Fixture, the Guardian";
        var card = Row(name, "Legendary Creature — Bird", text: $"{{B}}: {self} gains deathtouch until end of turn.");
        var call = $"Activated(static c => c.Mana(\"{{B}}\"), static t => {{ }}, EffectDef.Grant({source}, \"Deathtouch\"))";
        _writer.TryWriteAbility(Frame(new Affected.ThisObject(self)), name)!.Value.Call.Should().Be(call);
        FileOf(card).Should().Contain("." + call).And.NotContain("using Majik.Core.Layers;").And.NotContain("using Majik.Core.Targeting;");
    }

    [Theory]
    [InlineData("Deathtouch")]
    [InlineData("Flying")]
    [InlineData("First strike")]
    [InlineData("Double strike")]
    [InlineData("Reach")]
    [InlineData("Menace")]
    [InlineData("Vigilance")]
    [InlineData("Haste")]
    [InlineData("Trample")]
    [InlineData("Lifelink")]
    [InlineData("Shroud")]
    [InlineData("Hexproof")]
    [InlineData("Indestructible")]
    [InlineData("Shadow")]
    [InlineData("Fear")]
    [InlineData("Islandwalk")]
    [InlineData("Mountainwalk")]
    [InlineData("Infect")]
    [InlineData("Protection from red")]
    public void WritesAndPrintsEachKeywordTheFamilyOwns(string keyword)
    {
        var frame = new ActivatedAbilityDef(Seq.Of<CostDef>(new CostDef.Mana("{1}{R/W}")), default,
            EffectDef.Grant(Affected.ThisObject.ThisCreature, keyword), TimingDef.AnyTime);
        _writer.TryWriteAbility(frame, "Fixture")!.Value.Call.Should().Be(
            $"Activated(static c => c.Mana(\"{{1}}{{R/W}}\"), static t => {{ }}, EffectDef.Grant(Affected.ThisObject.ThisCreature, \"{keyword}\"))");
        _writer.TryPrintAbility(frame).Should().Be($"{{1}}{{R/W}}: This creature gains {keyword.ToLowerInvariant()} until end of turn.");
    }

    [Theory]
    [InlineData("Battlefly Swarm")]
    [InlineData("Mantis Engine")]
    [InlineData("Insatiable Souleater")]
    [InlineData("Death-Hood Cobra")]
    [InlineData("Frost Raptor")]
    [InlineData("Pestilent Souleater")]
    public void TheGeneratedDefinitionHasNoDrift(string name)
    {
        using var folder = new GeneratedFolder();
        var run = folder.Run("--card", name);
        run.Exit.Should().Be(0, run.Output);
        run.Output.Should().Contain("1 written");
        var file = Directory.GetFiles(folder.Path).Select(Path.GetFileName).Single()!;
        var generated = folder.Read(file);
        var committed = Path.Combine(Ratchet.RepoRoot(), "Majik.Core", "CardData", "Defined", "Generated", file);
        generated.Should().Be(File.ReadAllText(committed).ReplaceLineEndings("\n"));
    }

    [Fact]
    public void TheWriterAndLabelPrinterRequireTheCompleteFrame()
    {
        var self = Affected.ThisObject.ThisCreature;
        var frame = Frame(self);
        AbilityDef[] misses =
        [
            new AbilityDef.Keyword("Deathtouch"),
            Frame(new Affected.ThisObject()),
            Frame(new Affected.ThisObject("~")),
            new ActivatedAbilityDef(frame.Costs, frame.Targets, frame.Effect, TimingDef.OncePerTurn),
            new ActivatedAbilityDef(frame.Costs, frame.Targets, frame.Effect, frame.Timing, "Watch"),
            frame with { Boast = true },
            frame with { MaxSpeed = true },
            frame with { ActivatedFrom = Majik.Core.Zones.ZoneType.Graveyard },
            new ActivatedAbilityDef(frame.Costs, Seq.Of(TargetSpec.Creature()), frame.Effect, frame.Timing),
            new ActivatedAbilityDef(Seq.Of<CostDef>(new CostDef.Mana("{X}")), default, frame.Effect, frame.Timing),
            new ActivatedAbilityDef(Seq.Of<CostDef>(new CostDef.Mana("{B}"), new CostDef.Mana("{1}")),
                default, frame.Effect, frame.Timing),
            new ActivatedAbilityDef(frame.Costs, default, EffectDef.Grant(self, "Deathtouch", "Reach"), frame.Timing),
            new ActivatedAbilityDef(frame.Costs, default, EffectDef.Grant(self, "deathtouch"), frame.Timing),
            new ActivatedAbilityDef(frame.Costs, default, EffectDef.Grant(self, "Protection from white"), frame.Timing),
            new ActivatedAbilityDef(frame.Costs, default, EffectDef.Grant(self, "First strike", "Double strike"), frame.Timing),
            new ActivatedAbilityDef(frame.Costs, default, EffectDef.Grant(self, "first strike"), frame.Timing),
            new ActivatedAbilityDef(frame.Costs, default, EffectDef.Grant(self, "Bushido"), frame.Timing),
            Frame(new Affected.Target(0)),
            new ActivatedAbilityDef(frame.Costs, default,
                new EffectDef.GrantKeywords(self, Seq.Of(new AbilityDef.Keyword("Deathtouch")),
                    new DurationDef.Conditional([new DurationCondition(DurationObject.Source, DurationState.OnBattlefield)])), frame.Timing),
            new ActivatedAbilityDef(frame.Costs, default,
                new EffectDef.Sequence(Seq.Of(EffectDef.Pump(self, new QuantityDef.Fixed(1), new QuantityDef.Fixed(1)),
                    frame.Effect)), frame.Timing),
        ];
        foreach (var miss in misses)
        {
            _writer.TryWriteAbility(miss, "Fixture").Should().BeNull();
            _writer.TryPrintAbility(miss).Should().BeNull();
        }
    }

    private static ActivatedAbilityDef Frame(Affected self) => new(Seq.Of<CostDef>(new CostDef.Mana("{B}")),
        default, EffectDef.Grant(self, "Deathtouch"), TimingDef.AnyTime);
}

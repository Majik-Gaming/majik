using FluentAssertions;
using Majik.Core.Abilities;
using Majik.Core.Api.Tests.DeckValidation;
using Majik.Core.CardData;
using Majik.Core.CardText;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Combat;
using Majik.Core.Counters;
using Majik.Core.Definitions;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Effects;
using Majik.Core.Events;
using Majik.Core.Keywords;
using Majik.Core.Players;
using Majik.Core.Primitives;
using Majik.Core.Simulation;
using Majik.Core.StateMachine;
using Majik.Core.Targeting;
using Majik.Core.ValueObjects;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.DoneRecords;

/// <summary>#6318 — the deliberate failures of <see cref="ConstructedTriggers"/>: a real deck-built card, with one
/// installation removed, doubled or changed, against its own record.</summary>
[Trait("Category", "Guard")]
public sealed class ConstructedTriggerTests
{
    private const string Thor = "Thor Odinson";
    private const string Sword = "Bonesplitter";
    private const string Familiar = "Filigree Familiar";
    private const string Nagao = "Nagao, Bound by Honor";
    private const string Fang = "Fang of the Pack";
    private const string Freeze = "Brain Freeze";
    private const string Beanstalk = "Up the Beanstalk";
    private const string Plating = "Cranial Plating";
    private const string Merchant = "Reputable Merchant";
    private const string Lunar = "Lunar Convocation";

    [Fact]
    public void EachLevelBandNeedsItsOwnKeywordMarker() => Visit("Knight of Cliffhaven", (row, card, record) =>
    {
        Check(row, card, record).Problems.Should().BeEmpty();
        var gate = ObjectFilter.SourceHasCounters(CounterType.Level, 4);
        var upperFlying = Assert.Single(card.AbilitiesOfEveryFace.OfType<ConditionalSelfGrant>(),
            grant => grant.ConditionFilter == gate && grant.Ability is KeywordAbility { Keyword: "Flying" });
        var withoutUpperFlying = card.AbilitiesOfEveryFace.Where(ability => ability != upperFlying).ToArray();
        Check(row, card, record, abilities: withoutUpperFlying).Problems.Should().ContainSingle()
            .Which.Should().Contain("LevelBand 4+").And.Contain("no installed Flying occurrence");
    });

    [Fact]
    public void KickerRequiresItsOwnMarkerAndTheActualPrintedCastCost() => Visit("Verix Bladewing", (row, card, record) =>
    {
        var installed = Check(row, card, record);
        installed.Problems.Should().BeEmpty();
        installed.Compared.Should().ContainKey("kicker prices");

        var withoutKicker = card.AbilitiesOfEveryFace.Where(a => a is not KeywordAbility { Keyword: "Kicker" }).ToArray();
        Check(row, card, record, abilities: withoutKicker).Problems
            .Should().ContainSingle().Which.Should().Contain("no installed Kicker occurrence");

        var wrongMarker = new KeywordAbility("Kicker", card, card.Owner) { Parameter = "{4}" };
        Check(row, card, record, abilities: [.. withoutKicker, wrongMarker]).Problems
            .Should().ContainSingle().Which.Should().Contain("expected Kicker marker cost {3}");

        card.SetPrintedKickerCost(ManaCost.Parse("{2}"));
        Check(row, card, record).Problems
            .Should().ContainSingle().Which.Should().Contain("The installed kicker prices differ from the definition");
    });

    [Fact]
    public void WardRequiresItsOwnMarkerAndTheTriggerWithThePrintedCost() => Visit("Hulking Raptor", (row, card, record) =>
    {
        var triggers = ConstructedTriggers.Own(card).ToArray();
        var ward = triggers.Single(t => t.Program is TriggerProgram.WardProgram);
        var withoutWard = triggers.Where(t => t != ward);
        var bearer = (Permanent)card;
        var colorless = WardTriggerWiring.Build(new WardEffect(bearer, ManaCost.Parse("{C}{C}")), card.Owner!);
        var spellsOnly = WardTriggerWiring.Build(new WardEffect(bearer, ManaCost.Parse("{2}")), card.Owner!,
            WardTriggerWiring.WardTriggerKind.SpellOnly);

        var installed = Check(row, card, record);
        installed.Problems.Should().BeEmpty();
        installed.Compared.Should().ContainKey("ward trigger");
        foreach (var installation in new[] { withoutWard, withoutWard.Append(colorless), withoutWard.Append(spellsOnly) })
            Check(row, card, record, triggers: installation.ToArray()).Problems
                .Should().ContainSingle().Which.Should().Contain("no installed Ward trigger for {2}");

        var withoutMarker = card.AbilitiesOfEveryFace.Where(a => a is not KeywordAbility { Keyword: "Ward" });
        Check(row, card, record, abilities: withoutMarker.ToArray()).Problems
            .Should().ContainSingle().Which.Should().Contain("no installed Ward occurrence");

        var contradictory = new KeywordAbility("Ward", card, card.Owner, 2) { Parameter = "{C}{C}" };
        Check(row, card, record, abilities: withoutMarker.Append(contradictory).ToArray()).Problems
            .Should().ContainSingle().Which.Should().Contain("expected Ward marker cost {2}");
    });

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void EveryWardMarkerNeedsItsOwnPrintedOccurrence(bool matchingFirst) =>
        Visit("Hulking Raptor", (row, card, record) =>
        {
            var matching = card.AbilitiesOfEveryFace.OfType<KeywordAbility>().Single(k => k.Keyword == "Ward");
            var conflicting = new KeywordAbility("Ward", card, card.Owner, 2) { Parameter = "{C}{C}" };
            card.RemoveAbility(matching);
            card.AddAbility(matchingFirst ? matching : conflicting);
            card.AddAbility(matchingFirst ? conflicting : matching);

            var (build, report) = CompareInstalledLines(row, card, record);
            build.Consumed.Should().Contain(matching).And.NotContain(conflicting);
            report.Problems.Should().ContainSingle().Which.Should().Contain("unmatched Ward marker").And.Contain("{C}{C}");
        });

    [Theory]
    [InlineData("{1}", false)]
    [InlineData("{C}{C}", false)]
    [InlineData("{2}", false)]
    [InlineData("{1}", true)]
    public void ASecondWardTriggerNeedsItsOwnPrintedOccurrence(string extraCost, bool legacyStack) =>
        Visit("Hulking Raptor", (row, card, record) =>
        {
            var services = card.Owner!.Game!.Services;
            var extra = WardTriggerWiring.Attach(new WardEffect((Permanent)card, ManaCost.Parse(extraCost)), card.Owner!,
                stackFallback: legacyStack ? services.Stack : null, triggers: services.Triggers);
            if (legacyStack) extra.Program.Should().BeNull();
            var (build, report) = CompareInstalledLines(row, card, record);

            build.IsClaimed(1).Should().BeTrue();
            build.Consumed.Should().NotContain(extra);
            report.Compared["ward trigger"].Should().Be(1);
            report.Problems.Should().ContainSingle().Which.Should().Contain("unmatched Ward installation");
        });

    [Theory]
    [InlineData("Ward {W/U}\nWard {U/B}", "{W/U}", "{U/B}", null)]
    [InlineData("Ward {W/U}, ward {U/B}", "{W/U}", "{U/B}", null)]
    [InlineData("Ward {W/U}, ward {W/U}", "{W/U}", "{W/U}", null)]
    [InlineData("Ward {0}, ward {0}", "{0}", "{0}", 0)]
    public void EachPrintedWardUsesOneMatchingMarkerAndTrigger(string text, string firstCost, string secondCost, int? arg) =>
        Visit("Hulking Raptor", (row, card, record) =>
        {
            var (printed, claim) = ClaimKeywordLine(row, record, text);
            var owner = card.Owner!;
            var first = new KeywordAbility("Ward", card, owner, arg) { Parameter = firstCost };
            var second = new KeywordAbility("Ward", card, owner, arg) { Parameter = secondCost };
            var firstTrigger = WardTriggerWiring.Build(new WardEffect((Permanent)card, ManaCost.Parse(firstCost)), owner);
            var secondTrigger = WardTriggerWiring.Build(new WardEffect((Permanent)card, ManaCost.Parse(secondCost)), owner);

            var result = Check(printed, card, claim, abilities: [second, first], triggers: [secondTrigger, firstTrigger]);
            result.Problems.Should().BeEmpty();
            result.Compared["keyword marker"].Should().Be(2);
            result.Compared["ward trigger"].Should().Be(2);
        });

    [Fact]
    public void WardMultiplicityIsComparedWithinThePrintedFaceAndGate() => Visit("Hulking Raptor", (row, card, record) =>
    {
        var owner = card.Owner!;
        var other = owner.Game!.Players[1];
        var back = WardTriggerWiring.Build(new WardEffect((Permanent)card, ManaCost.Parse("{2}")), owner);
        var gated = WardTriggerWiring.Build(new WardEffect((Permanent)card, ManaCost.Parse("{2}")), owner,
            stackFallback: owner.Game.Services.Stack);
        var backMarker = new KeywordAbility("Ward", card, owner, 2);
        var gatedMarker = new KeywordAbility("Ward", card, owner, 2);
        card.AddBackFaceAbility(back);
        card.AddBackFaceAbility(backMarker);
        card.AddAbility(gated);
        card.AddAbility(gatedMarker);
        card.GateAbility(gated, SectionGate.AtLevel(2));
        card.GateAbility(gatedMarker, SectionGate.AtLevel(2));

        var unrelated = new TriggeredAbility(card, owner, back.Condition,
            effects: [new Effect("An unrelated effect when a target is chosen", () => { })], activeZones: [ZoneType.Battlefield]);
        var anotherSource = new Creature("Another", "{1}", 1, 1);
        var foreign = WardTriggerWiring.Build(new WardEffect(anotherSource, ManaCost.Parse("{2}")), owner);
        var otherController = WardTriggerWiring.Build(new WardEffect((Permanent)card, ManaCost.Parse("{2}")), other);
        card.AddAbility(unrelated);
        var abilities = card.AbilitiesOfEveryFace.Concat([
            new KeywordAbility("Ward", anotherSource, owner, 2), new KeywordAbility("Ward", card, other, 2),
        ]).ToArray();
        var triggers = ConstructedTriggers.Own(card).Concat([foreign, otherController]).ToArray();
        var result = Check(row, card, record, triggers, abilities);
        result.Problems.Should().BeEmpty();
        result.Compared["keyword marker"].Should().Be(1);
        result.Compared["ward trigger"].Should().Be(1);
    });

    [Theory]
    [InlineData("{2}{G/U}")]
    [InlineData("{2}{G/P}")]
    public void WardChecksEveryPaymentSymbolEvenWhenItHasTheRightProgram(string wrongCost) =>
        Visit("Hulking Raptor", (row, card, record) =>
        {
            var triggers = ConstructedTriggers.Own(card).ToArray();
            var ward = triggers.Single(t => t.Program is TriggerProgram.WardProgram);
            var wrong = WardTriggerWiring.Build(new WardEffect((Permanent)card, ManaCost.Parse(wrongCost)), card.Owner!);
            var replacement = triggers.Select(t => t == ward ? wrong : t).ToArray();
            Check(row, card, record, triggers: replacement).Problems.Should().ContainSingle().Which
                .Should().Contain("no installed Ward trigger for {2}");

            wrong.Program = ward.Program;
            Check(row, card, record, triggers: replacement).Problems.Should().ContainSingle().Which
                .Should().Contain("no installed Ward trigger for {2}");
        });

    [Theory]
    [InlineData("Ward {Q}", "supported fixed mana cost", "{0}")]
    [InlineData("Ward {3/W}", "supported fixed mana cost", "{3/W}")]
    [InlineData("Ward {G/G}", "supported fixed mana cost", "{G/G}")]
    [InlineData("Ward {C/P}", "supported fixed mana cost", "{C/P}")]
    [InlineData("Ward {G/}", "supported fixed mana cost", "{0}")]
    [InlineData("Ward {/P}", "supported fixed mana cost", "{0}")]
    [InlineData("Ward {2147483648}", "supported fixed mana cost", "{0}")]
    [InlineData("Ward {2147483647}{W}", "supported fixed mana cost", "{0}")]
    [InlineData("Ward {2147483646}{2/W}", "supported fixed mana cost", "{0}")]
    [InlineData("Ward 2147483648", "supported fixed mana cost", "{2}")]
    [InlineData("Ward {2} 2147483648", "supported fixed mana cost", "{2}")]
    [InlineData("Ward {2}, from red", "only partially read", "{2}")]
    [InlineData("Ward {2}, from red, ward {3}", "only partially read", "{2}")]
    [InlineData("LEVEL 2-3\nWard {2}", "conditional Ward", "{2}")]
    [InlineData("STATION 5+\nWard {2}", "conditional Ward", "{2}")]
    [InlineData("5+ |\nWard {2}", "conditional Ward", "{2}")]
    public void AnUnsupportedPrintedWardDoesNotUseAnUnconditionalTrigger(string text, string problem, string installed) =>
        Visit("Hulking Raptor", (row, card, record) =>
        {
            var printed = new CardEntity
            {
                Name = row.Name, ManaCost = row.ManaCost, TypeLine = row.TypeLine, OracleText = text,
            };
            var oldLine = record.Lines[1];
            var claim = record with
            {
                Lines = PrintedLines.Of(printed).Select(line => oldLine with { Line = line.Number, Text = line.RecordText }).ToArray(),
            };
            var marker = new KeywordAbility("Ward", card, card.Owner, installed == "{2}" ? 2 : null)
            {
                Parameter = text[(text.IndexOf("Ward ", StringComparison.Ordinal) + "Ward ".Length)..],
            };
            var ward = WardTriggerWiring.Build(new WardEffect((Permanent)card, ManaCost.Parse(installed)), card.Owner!);

            var found = Check(printed, card, claim, abilities: [marker], triggers: [ward]);
            found.Problems.Should().Contain(message => message.Contains(problem, StringComparison.Ordinal));
            found.Compared.Should().NotContainKey("ward trigger");
        });

    [Theory]
    [InlineData("Colossal Skyturtle", "Flying {Q}, ward {2}")]
    [InlineData("Colossal Skyturtle", "Ward {2}, flying {Q}")]
    [InlineData("Raffine, Scheming Seer", "Flying from red, ward {1}")]
    [InlineData("Raffine, Scheming Seer", "Ward {1}, flying from red")]
    [InlineData("Hulking Raptor", "Ward {2}, ward {Q}")]
    [InlineData("Hulking Raptor", "Ward {Q}, ward {2}")]
    [InlineData("Hulking Raptor", "Morph {2}, ward {2147483648}")]
    [InlineData("Hulking Raptor", "Ward {2147483648}, morph {2}")]
    [InlineData("Hulking Raptor", "Escalate {2}, ward {2147483648}")]
    [InlineData("Hulking Raptor", "Ward {2147483648}, escalate {2}")]
    [InlineData("Hulking Raptor", "Ward {2}, lead the way")]
    [InlineData("Colossal Skyturtle", "Flying, ward {2}, lead the way")]
    [InlineData("Colossal Skyturtle", "Flying, lead the way, ward {2}")]
    [InlineData("Colossal Skyturtle", "Flying, ward {Q}, lead the way")]
    [InlineData("Colossal Skyturtle", "Flying, from red,  ward {Q}")]
    [InlineData("Colossal Skyturtle", "Flying, from red, ward.")]
    [InlineData("Colossal Skyturtle", "Flying,  ward {Q}")]
    [InlineData("Colossal Skyturtle", "Flying,ward {Q}")]
    [InlineData("Colossal Skyturtle", "Unleash, ward {Q}")]
    [InlineData("Colossal Skyturtle", "Unleash, ward {2}, lead the way")]
    [InlineData("Colossal Skyturtle", "Shadow, ward {Q}")]
    [InlineData("Colossal Skyturtle", "Ward {2}, unleash")]
    [InlineData("Colossal Skyturtle", "Partner with Rory Williams, ward {Q}, lead the way")]
    [InlineData("Colossal Skyturtle", "Flying from red, ward {Q}, lead the way")]
    [InlineData("Colossal Skyturtle", "Flying, from red, ward-Discard a card.")]
    [InlineData("Colossal Skyturtle", "Flying, from red, ward–Pay 3 life.")]
    public void ARejectedWardListClaimsNothing(string name, string text) => Visit(name, (row, card, record) =>
    {
        var (printed, claim) = ClaimKeywordLine(row, record, text);
        var installed = new List<IAbility>();
        var claimed = new List<int>();
        var found = ConstructedTriggers.Check(printed, card, claim, installed, claimLine: claimed.Add);

        found.Problems.Should().NotBeEmpty();
        found.Compared.Should().BeEmpty();
        claimed.Should().BeEmpty();
        installed.Should().BeEmpty();
    });

    [Fact]
    public void AGrantedWardIsNotItsSourcesOwnKeywordList() => Visit("Hulking Raptor", (row, card, record) =>
    {
        var (printed, claim) = ClaimKeywordLine(row, record, "Creatures you control have flying, ward {2}, and haste.");
        var found = Check(printed, card, claim);
        found.Problems.Should().BeEmpty();
        found.Compared.Should().NotContainKey("ward trigger");
    });

    [Theory]
    [InlineData("\"", "\"", false, "Flying\n")]
    [InlineData("\"", "\"", true, "Flying\n")]
    [InlineData("“", "”", false, "Flying\n")]
    [InlineData("“", "”", true, "Flying\n")]
    [InlineData("\"", "\"", false, "Station\n5+ | Flying\n")]
    [InlineData("\"", "\"", true, "Station\n5+ | Flying\n")]
    [InlineData("“", "”", false, "Station\n5+ | Flying\n")]
    [InlineData("“", "”", true, "Station\n5+ | Flying\n")]
    [InlineData("“", "”", true, "15+ | Draw a card.\n")]
    [InlineData("\"", "\"", true, "Level up {1}\nLEVEL 2-3\n")]
    [InlineData("\"", "\"", true, "Level up {1}\nLEVEL 2+\n")]
    [InlineData("“", "”", true, "Level up {1}\nLEVEL 2-3\n")]
    [InlineData("“", "”", true, "Level up {1}\nLEVEL 2+\n")]
    public void AQuotedWardDoesNotUseTheSourcesOwnInstallation(string open, string close, bool hasOwnWard, string prefix) =>
        Visit("Hulking Raptor", (row, card, record) =>
        {
            var text = $"Other creatures you control have {open}{prefix}Ward {{2}}\nHaste{close}.";
            if (hasOwnWard) text += "\nWard {2}";
            var (printed, claim) = ClaimKeywordLine(row, record, text);
            var lines = PrintedLines.Of(printed);
            var quotedWard = lines[hasOwnWard ? lines.Count - 3 : lines.Count - 2];
            quotedWard.Text.Should().Be("Ward {2}");
            quotedWard.Context.Should().HaveFlag(PrintedParagraphContext.Quotation);
            var consumed = new List<IAbility>();
            var claimed = new List<int>();
            var found = ConstructedTriggers.Check(printed, card, claim, consumed, claimLine: claimed.Add);

            found.Problems.Should().BeEmpty();
            claimed.Should().NotContain(quotedWard.Number);
            if (hasOwnWard)
            {
                claimed.Should().Contain(lines[^1].Number);
                found.Compared["ward trigger"].Should().Be(1);
                consumed.OfType<TriggeredAbility>().Select(ability => ability.Program)
                    .OfType<TriggerProgram.WardProgram>().Should().ContainSingle();
            }
            else
            {
                found.Compared.Should().NotContainKey("ward trigger");
                consumed.OfType<TriggeredAbility>().Select(ability => ability.Program)
                    .OfType<TriggerProgram.WardProgram>().Should().BeEmpty();
            }
        });

    [Theory]
    [InlineData("\"", "\"", "Flying")]
    [InlineData("“", "”", "Flying")]
    [InlineData("\"", "\"", "Station")]
    [InlineData("“", "”", "Station")]
    public void AQuotedKeywordDoesNotCompeteWithAnOwnedWardList(string open, string close, string keyword) =>
        Visit("Colossal Skyturtle", (row, card, record) =>
        {
            var (printed, claim) = ClaimKeywordLine(row, record,
                $"Other creatures you control have {open}Haste\n{keyword}\nTrample{close}.\nFlying, ward {{2}}");
            var consumed = new List<IAbility>();
            var claimed = new List<int>();
            var found = ConstructedTriggers.Check(printed, card, claim, consumed, claimLine: claimed.Add);

            found.Problems.Should().BeEmpty();
            found.UncheckedFaces.Should().BeEmpty();
            claimed.Distinct().Should().Equal(4);
            found.Compared["keyword marker"].Should().Be(2);
            found.Compared["ward trigger"].Should().Be(1);
        });

    [Theory]
    [InlineData("\"", "\"", "LEVEL 2-3")]
    [InlineData("\"", "\"", "LEVEL 2+")]
    [InlineData("“", "”", "LEVEL 2-3")]
    [InlineData("“", "”", "LEVEL 2+")]
    public void AQuotedLevelAndFlyingLeaveTheDeckBuiltWardIntact(string open, string close, string band)
    {
        var row = new CardEntity
        {
            Name = "Hulking Raptor", ManaCost = "{2}{G}{G}", TypeLine = "Creature — Dinosaur", Power = "5", Toughness = "3",
            OracleText = $"Other creatures you control have {open}Level up {{1}}\nFlying\n{band}\nWard {{2}}\nHaste{close}.\nWard {{2}}",
        };
        var lines = PrintedLines.Of(row);
        var wardLine = lines[^1];
        wardLine.Section.Should().Be(LineSection.None);
        wardLine.Context.Should().Be(PrintedParagraphContext.None);
        var record = new CardRecord(row.Name, CardRecords.TextHash(row), lines.Select(line => new CardRecordLine(
            line.Number, ["test fixture"], line.RecordText)).ToArray());

        var repo = new EmbeddedCardRepository(() => [row]);
        NamedDeckBuild.Visit([row], (_, canonical, built, _) =>
        {
            CardRecords.TextHash(canonical).Should().Be(record.TextHash);
            var raptor = Assert.IsType<Creature>(built);
            CombatAbilities.HasFlying(raptor).Should().BeFalse();
            var marker = raptor.AbilitiesOfEveryFace.OfType<KeywordAbility>().Should().ContainSingle(k => k.Keyword == "Ward").Subject;
            marker.Arg.Should().Be(2);
            marker.Parameter.Should().Be("{2}");

            var (build, report) = CompareInstalledLines(canonical, raptor, record);
            report.Problems.Should().BeEmpty();
            report.Compared["keyword marker"].Should().Be(1);
            report.Compared["ward trigger"].Should().Be(1);
            build.IsClaimed(lines[^3].Number).Should().BeFalse();
            build.IsClaimed(wardLine.Number).Should().BeTrue();
        }, repository: repo);
    }

    [Theory]
    [InlineData("convoke")]
    [InlineData("delve")]
    [InlineData("improvise")]
    [InlineData("fuse")]
    [InlineData("changeling")]
    public void ADeferredCompanionCannotReceiveAWardClaim(string companion) => Visit("Hulking Raptor", (row, card, record) =>
    {
        foreach (var text in new[] { $"Ward {{2}}, {companion}", $"{companion}, Ward {{2}}" })
        {
            var (printed, claim) = ClaimKeywordLine(row, record, text);
            var report = new ConstructedLineReport();
            var build = new ConstructedLineBuild(printed, printed, card, card.Owner!, "named game",
                claim with { TextHash = CardRecords.TextHash(printed) }, null, report.Problems);
            foreach (var comparison in ConstructedLineComparison.Discover()) build.Run(comparison, report);
            build.Flush(report);

            report.Problems.Should().Contain(message => message.Contains("unsupported keyword in a Ward list", StringComparison.Ordinal));
            build.IsClaimed(1).Should().BeFalse();
            build.Consumed.OfType<KeywordAbility>().Should().NotContain(ability => ability.Keyword == "Ward");
            build.Consumed.OfType<TriggeredAbility>().Select(ability => ability.Program)
                .OfType<TriggerProgram.WardProgram>().Should().BeEmpty();
        }
    });

    [Theory]
    [InlineData("Colossal Skyturtle", "Flying, ward {2}")]
    [InlineData("Raffine, Scheming Seer", "Flying, ward {1}")]
    public void PrintedLowercaseWardAndItsCompanionAreCompared(string name, string text) => Visit(name, (row, card, record) =>
    {
        var (printed, claim) = ClaimKeywordLine(row, record, text);
        var found = Check(printed, card, claim);
        found.Problems.Should().BeEmpty();
        found.Compared["keyword marker"].Should().Be(2);
        found.Compared["ward trigger"].Should().Be(1);
    });

    [Theory]
    [InlineData("{0}", "{0}", 0)]
    [InlineData("{2}", "{2}", 2)]
    [InlineData("{2}{G}{U}", "{2}{U}{G}", null)]
    [InlineData("{G}{W}", "{G}{W}", null)]
    [InlineData("{W/U}", "{W/U}", null)]
    [InlineData("{G/U}", "{G/U}", null)]
    [InlineData("{2/W}", "{2/W}", null)]
    [InlineData("{C/G}", "{C/G}", null)]
    [InlineData("{U/P}", "{U/P}", null)]
    [InlineData("{G/U/P}", "{G/U/P}", null)]
    public void ACompoundWardLineUsesThePrintedPayment(string printedCost, string liveCost, int? arg) =>
        Visit("Hulking Raptor", (row, card, record) =>
        {
            var (printed, claim) = ClaimKeywordLine(row, record, $"Flying, ward {printedCost}");
            var flying = new KeywordAbility("Flying", card, card.Owner);
            var marker = new KeywordAbility("Ward", card, card.Owner, arg) { Parameter = printedCost };
            var ward = WardTriggerWiring.Build(new WardEffect((Permanent)card, ManaCost.Parse(liveCost)), card.Owner!);

            var found = Check(printed, card, claim, abilities: [flying, marker], triggers: [ward]);
            found.Problems.Should().BeEmpty();
            found.Compared["keyword marker"].Should().Be(2);
            found.Compared["ward trigger"].Should().Be(1);
        });

    public static TheoryData<string, string, int> HybridAndPhyrexianWardPrices()
    {
        var prices = new TheoryData<string, string, int>();
        foreach (var pair in new[] { "W/U", "W/B", "U/B", "U/R", "B/R", "B/G", "R/G", "R/W", "G/W", "G/U" })
        {
            prices.Add($"{{{pair}}}", "{0}", 0);
            prices.Add($"{{{pair}/P}}", "{0}", 0);
        }
        foreach (var color in "WUBRG")
        {
            prices.Add($"{{2/{color}}}", "{0}", 0);
            prices.Add($"{{C/{color}}}", "{0}", 0);
            prices.Add($"{{{color}/P}}", "{0}", 0);
        }
        return prices;
    }

    [Theory]
    [MemberData(nameof(HybridAndPhyrexianWardPrices))]
    [InlineData("{W/U}", "{U/B}", 0)]
    [InlineData("{G/U/P}", "{G/P}", 0)]
    [InlineData("{G/P}", "{G/P}", 3)]
    public void APrintedHybridOrPhyrexianWardNeedsBothItsProgramAndItsPayment(
        string printedCost, string wrongCost, int minimum) => Visit("Hulking Raptor", (row, card, record) =>
    {
        var (printed, claim) = ClaimKeywordLine(row, record, $"Ward {printedCost}");
        var marker = new KeywordAbility("Ward", card, card.Owner) { Parameter = printedCost };
        var ward = WardTriggerWiring.Build(new WardEffect((Permanent)card, ManaCost.Parse(printedCost)), card.Owner!);
        var wrong = WardTriggerWiring.Build(
            new WardEffect((Permanent)card, ManaCost.Parse(wrongCost).WithMinimumTotal(minimum)), card.Owner!);

        Check(printed, card, claim, abilities: [marker], triggers: [ward]).Problems.Should().BeEmpty();

        var correctProgram = ward.Program;
        ward.Program = wrong.Program;
        Check(printed, card, claim, abilities: [marker], triggers: [ward]).Problems
            .Should().ContainSingle().Which.Should().Contain("no installed Ward trigger");

        wrong.Program = correctProgram;
        Check(printed, card, claim, abilities: [marker], triggers: [wrong]).Problems
            .Should().ContainSingle().Which.Should().Contain("no installed Ward trigger");

        ward.Program = correctProgram;
        var missingParameter = new KeywordAbility("Ward", card, card.Owner);
        Check(printed, card, claim, abilities: [missingParameter], triggers: [ward]).Problems
            .Should().ContainSingle().Which.Should().Contain("no printed parameter");
    });

    [Fact]
    public void NeitherTheWardProgramNorItsCapturedPaymentMayUsePayerSpecificColors() => Visit("Hulking Raptor", (row, card, record) =>
    {
        var (printed, claim) = ClaimKeywordLine(row, record, "Ward {G/U}");
        var owner = card.Owner!;
        owner.Game!.Services.Replacements.Register(new ReplaceColoredMana(owner, ManaColor.White));
        var marker = new KeywordAbility("Ward", card, owner) { Parameter = "{G/U}" };
        var cost = ManaCost.Parse("{G/U}");
        var adjustedCost = cost.ForPaymentBy(owner);
        adjustedCost.HasSpendColors.Should().BeTrue();
        var printedWard = WardTriggerWiring.Build(new WardEffect((Permanent)card, cost), owner);
        var adjustedWard = WardTriggerWiring.Build(new WardEffect((Permanent)card, adjustedCost), owner);

        Check(printed, card, claim, abilities: [marker], triggers: [printedWard]).Problems.Should().BeEmpty();
        var printedProgram = printedWard.Program;
        printedWard.Program = adjustedWard.Program;
        Check(printed, card, claim, abilities: [marker], triggers: [printedWard]).Problems
            .Should().ContainSingle().Which.Should().Contain("no installed Ward trigger");
        adjustedWard.Program = printedProgram;
        Check(printed, card, claim, abilities: [marker], triggers: [adjustedWard]).Problems
            .Should().ContainSingle().Which.Should().Contain("no installed Ward trigger");
    });

    [Fact]
    public void AGapInAKeywordListDoesNotHideAPrintedToxicValue() => Visit("Hulking Raptor", (row, card, record) =>
    {
        var (printed, claim) = ClaimKeywordLine(row, record, "Flying, , toxic 1");
        var flying = new KeywordAbility("Flying", card, card.Owner);
        var toxicWithoutValue = new KeywordAbility("Toxic", card, card.Owner);
        Check(printed, card, claim, abilities: [flying, toxicWithoutValue]).Problems
            .Should().ContainSingle().Which.Should().Contain("Toxic");
    });

    [Theory]
    [InlineData(Thor)]
    [InlineData(Sword)]
    [InlineData("Mistform Ultimus")]
    [InlineData(Nagao)]
    [InlineData(Fang)]
    [InlineData(Freeze)]
    public void TheBuiltCardHasEveryPrintedOccurrence(string name) =>
        Visit(name, (row, card, record) => Check(row, card, record).Problems.Should().BeEmpty());

    [Fact]
    public void TheEscalateCheckRequiresThePrintedMana() => Visit("Collective Resistance", (row, card, record) =>
    {
        Check(row, card, record).Problems.Should().BeEmpty();

        var different = new CardEntity
        {
            Name = row.Name,
            ManaCost = row.ManaCost,
            TypeLine = row.TypeLine,
            OracleText = row.OracleText!.Replace("Escalate {G}", "Escalate {R}", StringComparison.Ordinal),
        };
        var differentLine = record.Lines[1] with { Text = PrintedLines.Of(different)[1].RecordText };
        var differentRecord = record with { Lines = [record.Lines[0], differentLine, .. record.Lines.Skip(2)] };

        Check(different, card, differentRecord).Problems.Should().ContainSingle().Which
            .Should().Contain("expected Escalate {R}, found Escalate {G}");
    });

    [Theory]
    [InlineData("Sickle Ripper")]
    [InlineData("Boggart Ram-Gang")]
    public void WitherNeedsItsOwnMarkerEvenWhenAnotherKeywordRemains(string name) => Visit(name, (row, card, record) =>
    {
        Check(row, card, record).Problems.Should().BeEmpty();
        var abilities = card.AbilitiesOfEveryFace.ToList();
        var wither = abilities.OfType<KeywordAbility>().Single(k => k.Keyword == "Wither");
        abilities.Remove(wither);
        Check(row, card, record, abilities: abilities).Problems
            .Should().ContainSingle().Which.Should().Contain("no installed Wither occurrence");

        // Both deal damage to creatures as -1/-1 counters, but infect changes player damage too (CR 120.3).
        abilities.Add(new KeywordAbility("Infect", card, card.Owner));
        Check(row, card, record, abilities: abilities).Problems
            .Should().ContainSingle().Which.Should().Contain("no installed Wither occurrence");
    });

    [Fact]
    public void AscendNeedsItsOwnAuthoredMarker() => Visit("Tendershoot Dryad", (row, card, record) =>
    {
        Check(row, card, record).Problems.Should().BeEmpty();

        var abilities = card.AbilitiesOfEveryFace.ToList();
        var own = abilities.OfType<KeywordAbility>().Single(k => k.Keyword == "Ascend");
        abilities.Remove(own);
        Check(row, card, record, abilities: abilities).Problems
            .Should().ContainSingle().Which.Should().Contain("no installed Ascend occurrence");

        var descriptive = new KeywordAbility("Ascend", card, card.Owner) { FromCardData = true };
        card.MarkAbilityFace(0, descriptive);
        abilities.Add(descriptive);
        Check(row, card, record, abilities: abilities).Problems
            .Should().ContainSingle().Which.Should().Contain("no installed Ascend occurrence");
    });

    [Fact]
    public void LosingOneOfTwoProwessTriggersOrMarkersFails() => Visit(Thor, (row, card, record) =>
    {
        var triggers = ConstructedTriggers.Own(card).ToList();
        Check(row, card, record, triggers: triggers.Skip(1).ToList())
            .Problems.Should().ContainSingle().Which.Should().Contain("no installed Prowess trigger");

        var abilities = card.AbilitiesOfEveryFace.ToList();
        abilities.Remove(abilities.OfType<KeywordAbility>().Last(k => k.Keyword == "Prowess"));
        Check(row, card, record, abilities: abilities)
            .Problems.Should().ContainSingle().Which.Should().Contain("no installed Prowess occurrence");
    });

    [Fact]
    public void AnEquipAtAnotherCostOrWithARestrictionOrMissingFails() => Visit(Sword, (row, card, record) =>
    {
        var equip = card.AbilitiesOfEveryFace.OfType<EquipActivatedAbility>().Single();
        void Fails(IAbility? instead, string why) => Check(row, card, record,
                abilities: card.AbilitiesOfEveryFace.Where(a => a != equip).Concat(instead is null ? [] : [instead]).ToList())
            .Problems.Should().ContainSingle().Which.Should().Contain(why);

        Fails(null, "no installed equip ability");
        Fails(new EquipActivatedAbility((Permanent)card, "{9}"), "the cost differs");
        Fails(new EquipActivatedAbility((Permanent)card, equip.EquipCost, attachRestriction: _ => false),
            "the attachment target or the cost's provider differs");
    });

    [Theory]
    [InlineData(Sword)]
    [InlineData(Plating)]
    [InlineData("Darksteel Axe")]
    public void ASecondIdenticalEquipForOneLineFails(string name) => Visit(name, (row, card, record) =>
    {
        var abilities = card.AbilitiesOfEveryFace.ToList();
        var equip = abilities.OfType<EquipActivatedAbility>().Single();
        abilities.Add(new EquipActivatedAbility((Permanent)card, equip.EquipCost));
        Check(row, card, record, abilities: abilities).Problems
            .Should().ContainSingle().Which.Should().Contain("installed twice: equip");
    });

    [Theory]
    [InlineData(null)]
    [InlineData("Ward")]
    public void AFrameTriggerMissingDoubledOrOnAnotherEventFails(string? keywordName) => Visit(Familiar, (row, built, record) =>
    {
        var (card, entry, dies) = FamiliarOfAFactory(built.Owner!);
        var frame = ((TriggerProgram.FrameProgram)dies.Program!).Frame;

        // The death trigger alone is gone: the entry trigger may not stand for it.
        var without = Check(row, card, record, triggers: [entry]);
        without.Replay.Should().Contain(line => line.Number == 2 && line.UntypedOnly);
        var another = new TriggeredAbilityDef(new TriggerDef.EntersSelf(), frame.Effect, frame.Targets)
            .Build(card, card.Owner!);
        Check(row, card, record, triggers: [entry, another]).Replay.Should().Contain(line => line.Number == 2);
        Check(row, card, record, triggers: [another]).Problems
            .Should().Contain(problem => problem.Contains("line 2") && problem.Contains("no installed trigger is this one"));

        var doubled = frame.Build(card, card.Owner!);
        doubled.KeywordName = keywordName;
        Check(row, card, record, triggers: [entry, dies, doubled]).Problems
            .Should().ContainSingle().Which.Should().StartWith($"{Familiar}: installed twice");
    });

    [Fact]
    public void AClosureThatIsNotThereLeavesTheLineWithoutAGame() => Visit(Familiar, (row, built, record) =>
    {
        // Line 1 is a factory's closure. Without it only the typed death trigger is left, which it may not borrow.
        var (card, _, dies) = FamiliarOfAFactory(built.Owner!);
        var findings = Check(row, card, record, triggers: [dies]);

        findings.Problems.Concat(Unmatched(findings.Replay, card, dies))
            .Should().ContainSingle(problem => problem.Contains("line 1"));
    });

    // The card as a hand-written factory builds one: line 1 a closure, line 2 a frame. No card of the pool is needed for
    // it, so replacing factories can't take this example away.
    private static (Card Card, TriggeredAbility Entry, TriggeredAbility Dies) FamiliarOfAFactory(Player owner)
    {
        var card = new Creature(Familiar, "{3}", 2, 2);
        card.SetOwner(owner);
        card.SetController(owner);
        var entry = new TriggeredAbility(card, owner, Triggers.OnEnterBattlefieldSelf(card),
            effects: [Effect.WithContext("gain 2 life", context => Fx.GainLife(context.You(card), 2))], activeZones: [ZoneType.Battlefield]);
        var dies = new TriggeredAbilityDef(new TriggerDef.DiesSelf(), new EffectDef.Draw(new QuantityDef.Fixed(1))).Build(card, owner);
        card.AddAbility(entry);
        card.AddAbility(dies);
        return (card, entry, dies);
    }

    [Fact]
    public void AProwessTriggerThatWorksOnlyInTheHandFails() => Visit(Thor, (row, card, record) =>
    {
        var triggers = ConstructedTriggers.Own(card).ToList();
        var live = triggers[0];
        triggers[0] = Rebound(card, live, live.Condition, live.Effects, ZoneType.Hand);

        Check(row, card, record, triggers: triggers).Problems
            .Should().Contain(problem => problem.Contains("no installed Prowess trigger: the active zone differs"));
    });

    [Fact]
    public void AStormTriggerThatDoesNotFunctionOnTheStackFails() => Visit(Freeze, (row, card, record) =>
    {
        var live = ConstructedTriggers.Own(card).Single(t => t.Program is TriggerProgram.KeywordProgram);

        Check(row, card, record, triggers: [Rebound(card, live, live.Condition, live.Effects, ZoneType.Battlefield)])
            .Problems.Should().Contain(problem => problem.Contains("the active zone differs"));
    });

    [Fact]
    public void EachPrintedCascadeRequiresItsOwnInstalledTrigger() => Visit("Apex Devastator", (row, card, record) =>
    {
        var triggers = ConstructedTriggers.Own(card).ToList();
        triggers.Should().HaveCount(4);
        Check(row, card, record, triggers: triggers).Problems.Should().BeEmpty();

        triggers.RemoveAt(0);
        Check(row, card, record, triggers: triggers).Problems
            .Should().ContainSingle().Which.Should().Contain("no installed Cascade trigger");

        triggers.Add(CascadeHelper.Build(card, card.Owner!));
        triggers.Add(CascadeHelper.Build(card, card.Owner!));
        Check(row, card, record, triggers: triggers).Problems
            .Should().ContainSingle().Which.Should().Contain("installed twice");
    });

    [Theory]
    [InlineData("value")]
    [InlineData("source")]
    [InlineData("controller")]
    public void AMarkerWithAnotherOperandSourceOrControllerFails(string what) => Visit(Nagao, (row, card, record) =>
    {
        var abilities = card.AbilitiesOfEveryFace.ToList();
        var marker = abilities.OfType<KeywordAbility>().Single(k => k.Keyword == "Bushido");
        using var game = new TestGame();
        var other = game.Bob;
        abilities[abilities.IndexOf(marker)] = new KeywordAbility("Bushido",
            what == "source" ? new Creature("Another", "{1}", 1, 1) : card,
            what == "controller" ? other : card.Owner, what == "value" ? 9 : 1);

        Check(row, card, record, abilities: abilities).Problems
            .Should().ContainSingle().Which.Should().Contain("no installed Bushido occurrence for value 1");
    });

    [Fact]
    public void AKeywordTriggerWithAnotherOperandFails() => Visit(Nagao, (row, card, record) =>
    {
        var triggers = ConstructedTriggers.Own(card).ToList();
        var at = triggers.FindIndex(t => t.Program is TriggerProgram.KeywordProgram);
        var nine = TriggerProgram.OfKeyword("Bushido", 9).Build(card, card.Owner!, new TriggerIdentity(Guid.NewGuid(), default, null));
        nine.Program = triggers[at].Program;
        triggers[at] = nine;

        Check(row, card, record, triggers: triggers).Problems
            .Should().ContainSingle().Which.Should().Contain("no installed Bushido trigger for value 1: the effect differs");
    });

    [Theory]
    [InlineData("Butcher Ghoul")]
    [InlineData("Howlgeist")]
    [InlineData("Strangleroot Geist")]
    public void UndyingNeedsItsMarkerAndItsPlusCounterDeathTrigger(string name) => Visit(name, (row, card, record) =>
    {
        Check(row, card, record).Problems.Should().BeEmpty();

        var triggers = ConstructedTriggers.Own(card).ToList();
        var undying = triggers.Single(trigger => trigger.KeywordName == "Undying");
        triggers.Remove(undying);
        Check(row, card, record, triggers: triggers).Problems
            .Should().ContainSingle().Which.Should().Contain("no installed Undying trigger");

        var wrongCounter = Majik.Core.Keywords.ReturnOnDeath.Build(Assert.IsAssignableFrom<Permanent>(card), card.Owner!, "Undying",
            Majik.Core.Counters.CounterType.MinusOneMinusOne, replacements: null);
        triggers.Add(wrongCounter);
        Check(row, card, record, triggers: triggers).Problems
            .Should().ContainSingle().Which.Should().Contain("no installed Undying trigger");

        var abilities = card.AbilitiesOfEveryFace.ToList();
        abilities.Remove(abilities.OfType<KeywordAbility>().Single(keyword => keyword.Keyword == "Undying"));
        Check(row, card, record, abilities: abilities).Problems
            .Should().ContainSingle().Which.Should().Contain("no installed Undying occurrence");
    });

    /// <summary>CR 702.123a: the marker alone makes nothing, on a generated definition and on a text build.</summary>
    [Theory]
    [InlineData("Visionary Augmenter")]
    [InlineData("Elegant Edgecrafters")]
    public void FabricateNeedsItsMarkerAndATriggerForItsOwnNumber(string name) => Visit(name, (row, card, record) =>
    {
        Check(row, card, record).Problems.Should().BeEmpty();

        var triggers = ConstructedTriggers.Own(card).ToList();
        var at = triggers.FindIndex(t => t.KeywordName == "Fabricate");
        var fabricate = triggers[at];
        triggers.RemoveAt(at);
        Check(row, card, record, triggers: triggers).Problems
            .Should().ContainSingle().Which.Should().Contain("no installed Fabricate trigger for value 2");

        var one = TriggerProgram.OfKeyword("Fabricate", 1).Build(card, card.Owner!, new TriggerIdentity(Guid.NewGuid(), default, null));
        one.Program = fabricate.Program;
        triggers.Insert(at, one);
        Check(row, card, record, triggers: triggers).Problems
            .Should().ContainSingle().Which.Should().Contain("no installed Fabricate trigger for value 2");

        var abilities = card.AbilitiesOfEveryFace.ToList();
        abilities.Remove(abilities.OfType<KeywordAbility>().Single(k => k.Keyword == "Fabricate"));
        Check(row, card, record, abilities: abilities).Problems
            .Should().ContainSingle().Which.Should().Contain("no installed Fabricate occurrence for value 2");
    });

    /// <summary>CR 702.165a: a generated definition and a text build each need the backup trigger of their number.</summary>
    [Theory]
    [InlineData("Sigiled Sentinel", 1)]
    [InlineData("Cragsmasher Yeti", 2)]
    public void BackupNeedsItsOwnTrigger(string name, int number) => Visit(name, (row, card, record) =>
    {
        Check(row, card, record).Problems.Should().BeEmpty();

        var triggers = ConstructedTriggers.Own(card).ToList();
        var backup = triggers.Single();
        Check(row, card, record, triggers: []).Problems
            .Should().ContainSingle().Which.Should().Contain("no installed trigger is this one");

        var frame = (TriggeredAbilityDef)((TriggerProgram.FrameProgram)backup.Program!).Frame;
        var effect = (EffectDef.Backup)frame.Effect;
        var other = new TriggeredAbilityDef(frame.When,
            new EffectDef.Backup(number + 1, effect.Abilities), frame.Targets)
            .Build(card, card.Owner!);
        Check(row, card, record, triggers: [other]).Problems
            .Should().ContainSingle().Which.Should().Contain("expected");
        var wrongGrant = new TriggeredAbilityDef(frame.When,
            new EffectDef.Backup(number, Seq.Of<Layers.AbilityDef>(new Layers.AbilityDef.Keyword("Flying"))), frame.Targets)
            .Build(card, card.Owner!);
        Check(row, card, record, triggers: [wrongGrant]).Problems
            .Should().ContainSingle().Which.Should().Contain("no installed trigger is this one");
    });

    [Fact]
    public void EachIdenticalBackupOnOneLineConsumesOneInstallation()
    {
        using var game = new TestGame();
        const string line = "Backup 1, backup 1, backup 1";
        var row = new CardEntity
        {
            Name = "Triple Backup Fixture", TypeLine = "Creature — Elemental", ManaCost = "{3}",
            Power = "2", Toughness = "2", OracleText = line + "\nTrample",
        };
        var record = new CardRecord(row.Name, "", [
            new(0, [], ""), new(1, ["family:backup(1;1;1)"], line), new(2, ["family:combat-keyword(trample)"], "Trample")]);
        var factory = new ScryfallCardFactory(new EmbeddedCardRepository(() => [row]), game.Services.Replacements,
            game.Services.Effects, game.Services.Triggers, game.Services.EventBus, game.Services.Zones);
        var card = (Card)factory.Create(row.Name, game.Alice);
        var triggers = ConstructedTriggers.Own(card).ToList();
        triggers.Should().HaveCount(3);
        Check(row, card, record).Problems.Should().BeEmpty();
        Check(row, card, record, triggers: triggers.Take(2).ToList()).Problems
            .Should().ContainSingle().Which.Should().Contain("no installed trigger");
        var frame = (TriggeredAbilityDef)((TriggerProgram.FrameProgram)triggers[0].Program!).Frame;
        triggers.Add(frame.Build(card, game.Alice));
        Check(row, card, record, triggers: triggers).Problems.Should().ContainSingle().Which.Should().Contain("installed twice");
    }

    [Fact]
    public void AFrameTriggerBoundToAnotherStepFails() => Visit(Fang, (row, card, record) =>
    {
        var combat = ConstructedTriggers.Own(card).Single(t => t.Program is TriggerProgram.FrameProgram);
        var frame = ((TriggerProgram.FrameProgram)combat.Program!).Frame;
        var upkeep = new TriggeredAbilityDef(new TriggerDef.YourStep(StepStateType.Upkeep), frame.Effect, frame.Targets)
            .Build(card, card.Owner!);
        upkeep.Program = combat.Program;
        var triggers = ConstructedTriggers.Own(card).Select(t => t == combat ? upkeep : t).ToList();

        Check(row, card, record, triggers: triggers).Problems
            .Should().ContainSingle().Which.Should().Contain("the event condition differs");

        // The frame's class and program, built for another player, or granting another keyword.
        using var game = new TestGame();
        void Fails(TriggeredAbility instead, string why)
        {
            instead.Program = combat.Program;
            Check(row, card, record, triggers: ConstructedTriggers.Own(card).Select(t => t == combat ? instead : t).ToList())
                .Problems.Should().ContainSingle().Which.Should().Contain(why);
        }

        Fails(frame.Build(card, game.Bob), "the controller differs");
        Fails(new TriggeredAbilityDef(frame.When, EffectDef.Grant(new Affected.Target(0), "Exalted"), frame.Targets)
            .Build(card, card.Owner!), "the effect differs");
    });

    // CR 603.2: "enters and whenever you cast" is one ability with two events, and the line is unproved without it.
    [Fact]
    public void TheOneRegistrationOfATwoEventLineGoneLeavesItUnproved() => Visit(Beanstalk, (row, card, record) =>
    {
        ConstructedTriggers.Own(card).Should().ContainSingle();
        Check(row, card, record).Problems.Should().BeEmpty();
        Check(row, card, record, triggers: []).Problems.Should().NotBeEmpty();
    });

    // CR 603.2. No pool card still installs one registration per event. Split the line only in this
    // fixture so replay must still find a game that depends on each half independently.
    private static IDisposable SplitEntryAndCast() => DefinitionBuild.Altering(definition =>
        {
            if (definition.Name != Beanstalk) return definition;
            var face = definition.Faces.Single();
            var ability = Assert.IsType<TriggeredAbilityDef>(face.Abilities.Single());
            var joined = Assert.IsType<TriggerDef.EntersOrWatched>(ability.When);
            var parts = Seq.Of<Layers.AbilityDef>(new TriggeredAbilityDef(new TriggerDef.EntersSelf(), ability.Effect),
                new TriggeredAbilityDef(joined.Watched, ability.Effect));
            return new CardDefinition(definition.Name, definition.Layout, Seq.Of(new FaceDef(face.Printed, parts)));
        });

    [Fact]
    public async Task NeedsBothEntryAndCastRegistrations()
    {
        // ProofCases runs each replay on a fresh flow, so the fixture belongs inside the game too.
        using var split = SplitEntryAndCast();
        await new Families.SpellCastValueTriggersInAGameTests().Beanstalk_DrawsAsItEntersAndForEachBigSpellOfItsController();
    }

    [Theory]
    [InlineData(typeof(CardMovedEvent), "Enters")]
    [InlineData(typeof(SpellCastEvent), "Casts")]
    public void EitherRegistrationOfATwoEventLineGoneLeavesItUnproved(Type gone, string verb)
    {
        using var split = SplitEntryAndCast();
        using var game = new TestGame();
        var row = EmbeddedCardRepository.Shared.GetByName(Beanstalk)!;
        var card = (Card)game.Place(game.Alice, Beanstalk);
        var sites = ActivationReplay.Sites(card).ToArray();
        sites.Should().HaveCount(2);
        var method = typeof(ConstructedTriggerTests).GetMethod(nameof(NeedsBothEntryAndCastRegistrations))!;
        var claim = new LineProofClaim($"{method.DeclaringType!.Name}.{method.Name}", [], Method: method);
        var text = PrintedLines.Of(row).Single(line => line.Number == 1).Text;
        var line = new ReplayLine(1, text, 0, new FaceParagraph(1, text), [claim.Test], Triggered: true,
            Events: Assert.IsType<LineEvents>(LineEvents.Of(SelfReference.Normalise(text, row))));
        var replay = new ActivationReplay(claims: new[] { claim }.ToLookup(_ => (Beanstalk, 1)));
        replay.Match(Beanstalk, [line], sites.ToDictionary(s => s.Site, s => s.Paragraph), new HashSet<ActivationSite>())
            .Problems.Should().BeEmpty();
        var (matched, problems) = replay.Match(Beanstalk, [line],
            sites.Where(s => ((TriggeredAbility)s.Ability).Condition.EventType != gone).ToDictionary(s => s.Site, s => s.Paragraph),
            new HashSet<ActivationSite>());

        matched.Should().BeEmpty();
        problems.Should().ContainSingle().Which.Should().Contain("no game depends on an installed ability for").And.Contain(verb);
    }

    [Theory]
    [InlineData("When ~ enters or dies, put a +1/+1 counter on target creature you control.")]
    [InlineData("When ~ enters, put a +1/+1 counter on target creature you control. When ~ dies, do the same.")]
    public void OneRegistrationForBothEventsIsProvedOnlyByGamesThatNeedEach(string printed) => Visit(Merchant, (row, card, record) =>
    {
        var sites = ActivationReplay.Sites(card).ToDictionary(s => s.Site, s => s.Paragraph);
        sites.Should().ContainSingle();
        var text = printed.Replace("~", "this creature", StringComparison.Ordinal);
        var events = Assert.IsType<LineEvents>(LineEvents.Of(printed));

        (IReadOnlyDictionary<int, ActivationSite> Matched, IReadOnlyList<string> Problems) With(string game)
        {
            var method = typeof(ActivationReplayGames).GetMethod(game)!;
            var claim = new LineProofClaim($"{nameof(ActivationReplayGames)}.{game}", [], Method: method);
            var line = new ReplayLine(1, text, 0, new FaceParagraph(1, text), [claim.Test], Triggered: true, Events: events);
            return new ActivationReplay(claims: new[] { claim }.ToLookup(_ => (Merchant, 1)))
                .Match(Merchant, [line], sites, new HashSet<ActivationSite>());
        }

        With(nameof(ActivationReplayGames.NeedsTheCounterAsItEntersAndAsItDies)).Matched.Should().ContainKey(1);
        With(nameof(ActivationReplayGames.NeedsTheCounterOnlyAsItEnters)).Problems
            .Should().ContainSingle().Which.Should().Contain("no game depends on an installed ability for its own Dies");
    });

    [Fact]
    public void ADelayedSacrificeAndATokensOwnTriggerAreNotIndependentRegistrations()
    {
        var aura = EmbeddedCardRepository.Shared.GetByName("Animate Dead")!;
        var events = Assert.IsType<LineEvents>(LineEvents.Of(SelfReference.Normalise(PrintedLines.Of(aura)[2].Text, aura)));
        events.Alternatives.Should().ContainSingle().Which.Should().Be(new LineEvent(TriggerVerb.Enters, true));
        events.Later.Should().ContainSingle().Which.Should().Be(new LineEvent(TriggerVerb.Leaves, true));

        var token = LineEvents.Of("When ~ enters, create a token with \"Landfall — Whenever a land you control enters, draw a card.\"");
        Assert.IsType<LineEvents>(token).NamesSeveral.Should().BeFalse();
    }

    [Theory]
    [InlineData("When ~ enters, draw a card. Whenever ~ enters, gain 1 life.")]
    [InlineData("When ~ enters, draw a card. When you gain life, draw a card.")]
    public void SeparateTriggersThatReplayCannotDistinguishAreRefused(string text)
    {
        LineEvents.Of(text).Should().BeNull();
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void TheBatGameFailsWhenItsConditionForgetsEitherTerm(bool forgetGain)
    {
        var claim = DeckValidation.DeckValidation.Attributed().Single(c => c.Item1.Card == Lunar && c.Claim.Test
            .EndsWith(".LunarConvocation_MakesAFlyingBat_WhenYouGainedAndLostLife", StringComparison.Ordinal)).Claim;
        var weakened = 0;

        var failure = ProofCases.Run(claim.Method!, ProofCases.Of(claim.Method!, claim.Case, claim.Test)[0], watch: null,
            claim.Test, built =>
            {
                if (built is not Card card || card.Name != Lunar) return;
                var bat = card.AbilitiesOfEveryFace.OfType<TriggeredAbility>()
                    .Single(t => t.DefinedEffect is EffectDef.CreateCreatureTokens tokens
                        && tokens.Subtypes.Contains(CardSubtype.Bat));
                card.RemoveAbility(bat);
                card.AddAbility(new TriggeredAbility(card, card.Owner!, bat.Condition, effects: bat.Effects,
                    activeZones: [ZoneType.Battlefield],
                    interveningIfFor: firing => forgetGain
                        ? (firing.SourceController() ?? card.Owner!).LifeLostThisTurn > 0
                        : (firing.SourceController() ?? card.Owner!).LifeGainedThisTurn > 0));
                weakened++;
            });

        weakened.Should().BePositive();
        failure.Should().BeAssignableTo<Xunit.Sdk.XunitException>();
    }

    [Fact]
    public void AKeywordActivationIsNotLentToANamedLine() => Visit(Plating, (row, card, record) =>
    {
        var consumed = new HashSet<IAbility>(ReferenceEqualityComparer.Instance);
        ConstructedTriggers.Check(row, card, record, consumed);
        var equip = card.AbilitiesOfEveryFace.OfType<EquipActivatedAbility>().Single();
        consumed.Should().Contain(equip);

        var sites = ActivationReplay.Sites(card).ToArray();
        var taken = sites.Where(s => consumed.Contains(s.Ability)).Select(s => s.Site).ToHashSet();
        var printed = PrintedLines.Of(row)[2];

        (IReadOnlyDictionary<int, ActivationSite> Matched, IReadOnlyList<string> Problems) With(string game,
            bool keywordOnly = false)
        {
            var method = typeof(ActivationReplayGames).GetMethod(game)!;
            var claim = new LineProofClaim($"{nameof(ActivationReplayGames)}.{game}", [], Method: method);
            var line = new ReplayLine(2, printed.RecordText, 0, new FaceParagraph(2, printed.Text), [claim.Test]);
            return new ActivationReplay(claims: new[] { claim }.ToLookup(_ => (Plating, 2))).Match(Plating, [line],
                sites.Where(s => !keywordOnly || s.Ability == equip).ToDictionary(s => s.Site, s => s.Paragraph), taken);
        }

        // The card with the keyword alone: the named line has no ability, and may not take the equip.
        With(nameof(ActivationReplayGames.EquipsCranialPlating), keywordOnly: true)
            .Problems.Should().ContainSingle().Which.Should().Contain("line 2");
        // Both installed: the named line takes its own, once, and the equip stays the keyword's.
        var (matched, problems) = With(nameof(ActivationReplayGames.AttachesCranialPlating));
        problems.Should().BeEmpty();
        matched.Should().ContainSingle().Which.Value.Should().NotBe(sites.Single(s => s.Ability == equip).Site);
        With(nameof(ActivationReplayGames.EquipsCranialPlating)).Matched.Should().BeEmpty();
    });

    private static TriggeredAbility Rebound(Card card, TriggeredAbility live, ITriggerCondition condition,
        IReadOnlyList<IEffect> effects, ZoneType zone) =>
        new(card, card.Owner!, condition, effects: effects, activeZones: [zone])
        {
            KeywordName = live.KeywordName,
            Program = live.Program,
        };

    private static IEnumerable<string> Unmatched(IReadOnlyList<ReplayLine> lines, Card card, TriggeredAbility only)
    {
        var sites = ActivationReplay.Sites(card).ToArray();
        return new ActivationReplay().Match(Familiar, lines, sites.ToDictionary(s => s.Site, s => s.Paragraph),
            sites.Where(s => s.Ability != only).Select(s => s.Site).ToHashSet()).Problems;
    }

    private static (CardEntity Printed, CardRecord Claim) ClaimKeywordLine(CardEntity row, CardRecord record, string text)
    {
        var printed = new CardEntity
        {
            Name = row.Name, ManaCost = row.ManaCost, TypeLine = row.TypeLine, OracleText = text,
        };
        var claim = record with
        {
            Lines = PrintedLines.Of(printed)
                .Select(line => new CardRecordLine(line.Number, ["test fixture"], line.RecordText)).ToArray(),
        };
        return (printed, claim);
    }

    private static TriggerFindings Check(CardEntity row, Card card, CardRecord record,
        IReadOnlyList<TriggeredAbility>? triggers = null, IReadOnlyList<IAbility>? abilities = null) =>
        ConstructedTriggers.Check(row, card, record, new HashSet<IAbility>(ReferenceEqualityComparer.Instance),
            triggers, abilities);

    private static (ConstructedLineBuild Build, ConstructedLineReport Report) CompareInstalledLines(
        CardEntity row, Card card, CardRecord record)
    {
        var report = new ConstructedLineReport();
        var build = new ConstructedLineBuild(row, row, card, card.Owner!, "named game", record, null, report.Problems);
        foreach (var comparison in ConstructedLineComparison.Discover()) build.Run(comparison, report);
        build.Flush(report);
        return (build, report);
    }

    private static void Visit(string name, Action<CardEntity, Card, CardRecord> visit)
    {
        var row = EmbeddedCardRepository.Shared.GetByName(name)!;
        NamedDeckBuild.Visit([row], (_, _, built, _) => visit(row, Assert.IsAssignableFrom<Card>(built), CardRecords.All[name]));
    }
}

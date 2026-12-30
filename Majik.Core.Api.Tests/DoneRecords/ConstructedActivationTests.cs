using Majik.Core.Abilities;
using Majik.Core.Api.Tests.DeckValidation;
using Majik.Core.CardData;
using Majik.Core.CardText;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Costs;
using Majik.Core.Definitions;
using Majik.Core.Game;
using Majik.Core.Keywords;
using Majik.Core.Players.Agents;
using Majik.Core.Targeting;
using Majik.Core.Zones;
using Moq;
using Xunit;

namespace Majik.Core.Api.Tests.DoneRecords;

[Trait("Category", "Guard")]
public sealed class ConstructedActivationTests
{
    [Theory]
    [InlineData("Water Servant", 2)]
    [InlineData("Death-Hood Cobra", 2)]
    [InlineData("Skithiryx, the Blight Dragon", 4)]
    public void AWorkingFirstActivationDoesNotProveTheSecond(string name, int number)
    {
        Visit(name, (row, card, record) =>
        {
            var installed = card.AbilitiesOfEveryFace.OfType<ActivatedAbility>().ToArray();
            Assert.Equal(2, installed.Length);
            Assert.Empty(ConstructedLines.Check(row, card, record));
            var line = record.Lines.Single(l => l.Line == number);
            AssertFailure(row, card, record, line, [installed[0]]);
            AssertFailure(row, card, record, line, [installed[0], Copy(card, installed[0], label: installed[1].Label)]);
        });
    }

    [Theory]
    [InlineData("Bonded Fetch", 2)]
    [InlineData("Furtive Analyst", 2)]
    [InlineData("Grixis Battlemage", 1)]
    [InlineData("Skithiryx, the Blight Dragon", 3)]
    [InlineData("Darklit Gargoyle", 2)]
    [InlineData("Water Servant", 1)]
    public void RemovingTheProviderDoesNotRemoveItsObligation(string name, int number)
    {
        Visit(name, (row, card, record) =>
        {
            Assert.Empty(ConstructedLines.Check(row, card, record));
            AssertFailure(row, card, record, record.Lines.Single(l => l.Line == number), []);
        });
    }

    [Theory]
    [InlineData("Water Servant", 1)]
    [InlineData("Water Servant", 2)]
    [InlineData("Water Servant", 8)]
    [InlineData("Water Servant", 64)]
    [InlineData("Death-Hood Cobra", 2)]
    [InlineData("Skithiryx, the Blight Dragon", 2)]
    public void IdenticalLinesConsumeSeparateInstallations(string name, int copies)
    {
        Visit(name, (row, card, record) =>
        {
            var installed = card.AbilitiesOfEveryFace.OfType<ActivatedAbility>().First();
            var printed = PrintedLines.Of(row).First(line => line.Number > 0 && line.Text.Contains(':'));
            var first = record.Lines.Single(l => l.Line == printed.Number);
            var repeated = new CardEntity
            {
                Name = row.Name, TypeLine = row.TypeLine, ManaCost = row.ManaCost,
                Power = row.Power, Toughness = row.Toughness,
                OracleText = string.Join('\n', Enumerable.Repeat(printed.Text, copies)),
            };
            var claims = new CardRecord(row.Name, CardRecords.TextHash(repeated),
                [record.Lines[0], .. Enumerable.Range(1, copies).Select(number => first with { Line = number })]);
            var activations = new[] { installed }.Concat(Enumerable.Range(1, copies - 1).Select(_ => Copy(card, installed))).ToArray();
            Assert.Empty(ConstructedLines.Check(repeated, card, claims, activations));
            AssertFailure(repeated, card, claims, claims.Lines[^1], activations[..^1]);
        });
    }

    [Theory]
    [InlineData("Dreamstone Hedron", 2)]
    [InlineData("Goldmeadow Harrier", 1)]
    [InlineData("Master Decoy", 1)]
    [InlineData("Spinning Wheel", 2)]
    public void JsonInputsProveOnlyTheEffectTheyMaterialized(string name, int number)
    {
        Visit(name, (row, card, record) =>
        {
            var installed = Assert.Single(card.AbilitiesOfEveryFace.OfType<ActivatedAbility>());
            Assert.Empty(ConstructedLines.Check(row, card, record));
            AssertFailure(row, card, record, record.Lines.Single(l => l.Line == number), [Copy(card, installed, effects: [])]);
        });
    }

    [Theory]
    [InlineData("cost")]
    [InlineData("cost kind")]
    [InlineData("cost order")]
    [InlineData("bearer")]
    [InlineData("speed")]
    [InlineData("limit")]
    [InlineData("gate")]
    [InlineData("zone")]
    [InlineData("target")]
    [InlineData("target count")]
    [InlineData("target link")]
    [InlineData("target pool")]
    [InlineData("keyword")]
    [InlineData("quantity")]
    [InlineData("order")]
    public void StaleDefinitionAndLabelCannotProveChangedLiveFields(string field)
    {
        var name = field switch
        {
            "target" or "target count" or "target link" or "target pool" => "Grixis Battlemage",
            "quantity" or "order" or "bearer" or "cost kind" or "cost order" => "Grixis Battlemage",
            _ => "Death-Hood Cobra",
        };
        Visit(name, (row, card, record) =>
        {
            Assert.Empty(ConstructedLines.Check(row, card, record));
            var installed = card.AbilitiesOfEveryFace.OfType<ActivatedAbility>().ToArray();
            var index = name == "Death-Hood Cobra" || field.StartsWith("target", StringComparison.Ordinal) ? 1 : 0;
            var original = installed[index];
            var definition = Assert.IsType<ActivatedAbilityDef>(original.Definition);
            var requests = original.TargetRequests;
            EffectDef[]? steps = field is "order" or "quantity"
                ? Assert.IsType<EffectDef.Sequence>(definition.Effect).Steps.ToArray() : null;
            if (field == "order") Array.Reverse(steps!);
            if (field == "quantity") steps![0] = new EffectDef.Draw(new QuantityDef.Fixed(2));
            installed[index] = Copy(card, original,
                costs: field switch
                {
                    "cost" => [new ManaCostCost("{1}{W}")],
                    "cost kind" => [original.Costs[0], AdditionalCost.Sacrifice((Permanent)card)],
                    "cost order" => [.. original.Costs.Reverse()],
                    "bearer" => [original.Costs[0], AdditionalCost.Tap(new Artifact("another permanent", "{0}"))],
                    _ => null,
                },
                requests: field switch
                {
                    "target" => [TargetRequest.For(TargetSpec.AnyTarget())],
                    "target count" => [requests[0] with { MaxTargets = 2 }],
                    "target link" => [requests[0] with { DistinctFromRequest = 0 }],
                    "target pool" => [requests[0] with { LegalCandidates = [card], BringsItsPool = true }],
                    _ => null,
                },
                effects: steps is null ? null : [new ActivatedAbilityDef.BoundEffect(new EffectDef.Sequence(new Seq<EffectDef>(steps)), card, "same label")],
                sorcery: field == "speed" ? !original.IsSorcerySpeed : null,
                gate: field == "gate",
                limit: field == "limit" ? !original.OnceEachTurn : null,
                zone: field == "zone" ? ZoneType.Hand : null,
                keyword: field == "keyword" ? "Equip" : null);
            AssertFailure(row, card, record, record.Lines[index + 1], installed);
        });
    }

    [Theory]
    [InlineData("deleted")]
    [InlineData("duplicate")]
    [InlineData("stale")]
    [InlineData("text")]
    public void TheRecordMustAccountForEveryPrintedOccurrence(string change)
    {
        Visit("Death-Hood Cobra", (row, card, record) =>
        {
            var line = record.Lines[2];
            var edited = change switch
            {
                "deleted" => record with { Lines = record.Lines.Take(2).ToArray() },
                "duplicate" => record with { Lines = [.. record.Lines, line] },
                "stale" => record with { TextHash = "0000000000000000" },
                _ => record with { Lines = [.. record.Lines.Take(2), line with { Text = "Reach" }] },
            };
            Assert.Contains(ConstructedLines.Check(row, card, edited), p => p.Contains(row.Name, StringComparison.Ordinal));
        });
    }

    [Fact]
    public void LosingTheMixedFactoryExercisesTheRealBinderFallback()
    {
        var example = EmbeddedCardRepository.Shared.GetByName("Skithiryx, the Blight Dragon")!;
        var fullText = string.Join('\n', PrintedLines.Of(example).Skip(1).Select(line => line.Text))
            .Replace("Skithiryx gains", "This creature gains", StringComparison.Ordinal)
            .Replace("Regenerate Skithiryx", "Regenerate this creature", StringComparison.Ordinal);
        CardEntity Fixture(string text) => new()
        {
            Name = "Mixed activation fixture", TypeLine = example.TypeLine, ManaCost = example.ManaCost, Power = example.Power,
            Toughness = example.Toughness, OracleText = text, Keywords = example.Keywords,
        };
        var printed = Fixture(fullText);
        var incomplete = Fixture(fullText[..fullText.LastIndexOf('\n')]);
        var lines = PrintedLines.Of(printed);
        var record = new CardRecord(printed.Name, CardRecords.TextHash(printed),
            [.. CardRecords.All[example.Name].Lines.Select(line => line with { Text = lines[line.Line].RecordText })]);
        var fallback = new GameOptions { RouteThroughNamedFactories = false };
        var completeRepo = Mock.Of<ICardRepository>(cards => cards.GetByName(printed.Name) == printed);
        NamedDeckBuild.Visit([printed], (row, _, built, _) =>
        {
            Assert.Equal("text binder", ConstructedLines.Route(built, row));
            Assert.Empty(ConstructedLines.Check(row, Assert.IsAssignableFrom<Card>(built), record));
        }, repository: completeRepo, options: fallback);

        var repo = Mock.Of<ICardRepository>(cards => cards.GetByName(printed.Name) == incomplete);
        NamedDeckBuild.Visit([incomplete], (_, _, built, _) =>
        {
            var card = Assert.IsAssignableFrom<Card>(built);
            Assert.Equal("text binder", ConstructedLines.Route(card, printed));
            Assert.Single(card.Abilities.OfType<ActivatedAbility>());
            Assert.Contains(ConstructedLines.Check(printed, card, record),
                problem => problem.Contains("line 4 [{B}{B}: Regenerate", StringComparison.Ordinal));
        }, repository: repo, options: fallback);
    }

    [Fact]
    public void HandAuthoredTypedOperationsAlsoConsumeByOccurrence()
    {
        var repo = EmbeddedCardRepository.Shared;
        var bearer = repo.GetByName("Char-Rumbler")!;
        var donor = repo.GetByName("Dross Hopper")!;
        NamedDeckBuild.Visit([bearer, donor], (row, _, built, owner) =>
        {
            if (row != bearer) return;
            var card = Assert.IsAssignableFrom<Card>(built);
            // Its current record cites independent games. Exercise the shared
            // matcher with an obligation written from the fixture's printed line.
            Assert.Equal("hand-authored definition", ConstructedLines.Route(card, row));
            Assert.Empty(ConstructedLines.Check(row, card, CardRecords.All[row.Name]));
            Assert.Contains(card.Abilities, ability => ability is KeywordAbility { Keyword: "Double strike" });
            var line = PrintedLines.Of(row)[2];
            Assert.Equal("{R}: This creature gets +1/+0 until end of turn.", line.Text);
            var expected = new ActivatedAbilityDef(Seq.Of<CostDef>(new CostDef.Mana("{R}")), default,
                EffectDef.Pump(new Affected.ThisObject(), QuantityDef.Of(1), QuantityDef.Of(0)), TimingDef.AnyTime);
            var live = Assert.Single(card.Abilities.OfType<ActivatedAbility>());
            var first = new FaceParagraph(2, line.Text);
            var second = first with { Number = 3 };
            var one = ConstructedLines.Index(card, [live]);
            Assert.Null(ConstructedLines.Match(one, 0, first, line.Section, expected));
            Assert.NotNull(ConstructedLines.Match(one, 0, second, line.Section, expected));
            var two = ConstructedLines.Index(card, [live, Copy(card, live)]);
            Assert.Null(ConstructedLines.Match(two, 0, first, line.Section, expected));
            Assert.Null(ConstructedLines.Match(two, 0, second, line.Section, expected));

            var other = owner.Zones.GetZone(ZoneType.Library).GetCards().Single(c => c.Name == donor.Name);
            var donorFrame = Assert.IsType<ActivatedAbilityDef>(Assert.Single(other.Abilities.OfType<ActivatedAbility>()).Definition);
            var otherLine = PrintedLines.Of(donor)[1];
            Assert.Equal("Sacrifice a creature: This creature gains flying until end of turn.", otherLine.Text);
            var sacrifice = new CostDef.Sacrifice(ObjectFilter.Is(CardType.Creature), 1, "a creature");
            var gain = new ActivatedAbilityDef(Seq.Of<CostDef>(sacrifice), default,
                EffectDef.Grant(new Affected.ThisObject(), "Flying"), TimingDef.AnyTime);
            var otherParagraph = new FaceParagraph(3, otherLine.Text);
            var siblings = ConstructedLines.Index(card, [live, donorFrame.Bind(card, owner)]);
            Assert.Null(ConstructedLines.Match(siblings, 0, first, line.Section, expected));
            Assert.Null(ConstructedLines.Match(siblings, 0, otherParagraph, otherLine.Section, gain));
            Assert.NotNull(ConstructedLines.Match(ConstructedLines.Index(card, [live]), 0, otherParagraph, otherLine.Section, gain));
        });
    }

    [Theory]
    [InlineData("Befuddle", "text binder")]
    [InlineData("Bathe in Dragonfire", "generated definition")]
    [InlineData("Mana Vapors", "hand-authored definition")]
    public void AnIndependentNonAbilityProofNeedsNoLibraryAbility(string name, string route)
    {
        Visit(name, (row, card, record) =>
        {
            Assert.Equal(route, ConstructedLines.Route(card, row));
            Assert.Empty(card.AbilitiesOfEveryFace);
            Assert.Empty(ConstructedLines.Check(row, card, record));
        });
    }

    [Fact]
    public void ANamedActivationRestrictionBuildsAStaticMarkerAndItsEntryReplacement()
    {
        Visit("Pithing Needle", (row, card, record) =>
        {
            Assert.Equal("generated definition", ConstructedLines.Route(card, row));
            Assert.IsType<FrameBuildContext.StaticAbility>(Assert.Single(card.AbilitiesOfEveryFace));
            Assert.Empty(ConstructedLines.Check(row, card, record));
        });
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void AnActivationOnAnotherFaceOrUnderAnotherGateDoesNotCount(bool wrongFace)
    {
        Visit("Bonded Fetch", (row, card, record) =>
        {
            var ability = Assert.Single(card.Abilities.OfType<ActivatedAbility>());
            if (wrongFace) card.MarkAbilityFace(1, ability);
            else card.GateAbility(ability, SectionGate.AtLevel(2));
            Assert.Contains(ConstructedLines.Check(row, card, record),
                problem => problem.Contains("line 2 [{T}: Draw", StringComparison.Ordinal));
        });
    }

    [Fact]
    public void AHandDiscardLineRequiresItsOwnCardAndHandZone()
    {
        Visit("Elemental Masterpiece", (row, card, record) =>
        {
            Assert.Empty(ConstructedLines.Check(row, card, record));
            var live = Assert.Single(card.Abilities.OfType<ActivatedAbility>());
            var line = record.Lines.Single(l => l.Line == 2);
            var owner = card.Owner!;
            var other = owner.Game!.CreateCard(owner, card.Name);
            AssertFailure(row, card, record, line, [Copy(card, live, costs: [live.Costs[0], new DiscardSelfCost(other)])]);
            AssertFailure(row, card, record, line, [Copy(card, live, costs: [live.Costs[0], new DiscardSelfCost(card, cycling: true)])]);
            AssertFailure(row, card, record, line, [Copy(card, live, zone: ZoneType.Graveyard)]);
        });
    }

    [Theory]
    [InlineData("Sleek Schooner", 1, 1)]
    [InlineData("Cultivator's Caravan", 2, 3)]
    [InlineData("Apocalypse Runner", 2, 3)]
    public void ACrewLineIsProvedOnlyByItsOwnNumberAndCost(string name, int number, int power)
    {
        Visit(name, (row, card, record) =>
        {
            Assert.Empty(ConstructedLines.Check(row, card, record));
            var vehicle = Assert.IsAssignableFrom<Permanent>(card);
            var installed = card.AbilitiesOfEveryFace.OfType<ActivatedAbility>().ToArray();
            var index = Array.FindIndex(installed, a => a.Costs is [TapCreaturesWithTotalPowerCost]);
            var crew = installed[index];
            var line = record.Lines.Single(l => l.Line == number);
            ActivatedAbility[] substitutes =
            [
                Copy(card, crew, costs: [new TapCreaturesWithTotalPowerCost(vehicle, power + 1, crews: true)]),
                Copy(card, crew, costs: [new TapCreaturesWithTotalPowerCost(vehicle, power)]),
                Copy(card, crew, costs: []),
                CrewAndSaddle.Saddle(vehicle, crew.Controller, power),
            ];
            foreach (var substitute in substitutes)
            {
                installed[index] = substitute;
                AssertFailure(row, card, record, line, installed);
            }
        });
    }

    [Fact]
    public void ARepeatedCrewLineNeedsASecondInstallation()
    {
        Visit("Sleek Schooner", (row, card, record) =>
        {
            var installed = Assert.Single(card.Abilities.OfType<ActivatedAbility>());
            var repeated = new CardEntity
            {
                Name = row.Name, TypeLine = row.TypeLine, ManaCost = row.ManaCost,
                Power = row.Power, Toughness = row.Toughness, OracleText = "Crew 1\nCrew 1",
            };
            var first = record.Lines.Single(l => l.Line == 1);
            var claims = new CardRecord(row.Name, CardRecords.TextHash(repeated),
                [record.Lines[0], first, first with { Line = 2 }]);
            Assert.Empty(ConstructedLines.Check(repeated, card, claims, [installed, Copy(card, installed)]));
            AssertFailure(repeated, card, claims, claims.Lines[^1], [installed]);
        });
    }

    private static ActivatedAbility Copy(Card card, ActivatedAbility original,
        string? label = null, IReadOnlyList<ICost>? costs = null, IReadOnlyList<IEffect>? effects = null,
        IReadOnlyList<TargetRequest>? requests = null, bool? sorcery = null, bool gate = false,
        bool? limit = null, ZoneType? zone = null, string? keyword = null) =>
        new(card, original.Controller, costs: costs ?? original.Costs, effects: effects ?? original.Effects,
            targetRequests: requests ?? original.TargetRequests,
            canActivateCheckCtx: gate ? static _ => true : original.CanActivateCheckCtx,
            sorcerySpeed: sorcery ?? original.IsSorcerySpeed)
        {
            Definition = original.Definition,
            Label = label ?? original.Label,
            OnceEachTurn = limit ?? original.OnceEachTurn,
            ActivatedFrom = zone ?? original.ActivatedFrom,
            KeywordName = keyword ?? original.KeywordName,
        };

    private static void AssertFailure(CardEntity row, Card card, CardRecord record, CardRecordLine line,
        IReadOnlyList<ActivatedAbility> activations) =>
        Assert.Contains(ConstructedLines.Check(row, card, record, activations), p =>
            p.Contains(row.Name, StringComparison.Ordinal) && p.Contains($"line {line.Line} ", StringComparison.Ordinal)
            && p.Contains(line.Text, StringComparison.Ordinal));

    private static void Visit(string name, Action<CardEntity, Card, CardRecord> visit)
    {
        var row = EmbeddedCardRepository.Shared.GetByName(name)!;
        NamedDeckBuild.Visit([row], (_, _, built, _) => visit(row, Assert.IsAssignableFrom<Card>(built), CardRecords.All[name]));
    }
}

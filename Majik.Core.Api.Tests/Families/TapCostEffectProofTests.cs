using FluentAssertions;
using Majik.Core.Abilities;
using Majik.Core.Api.Tests.Catalog;
using Majik.Core.Api.Tests.NodePilot;
using Majik.Core.CardData;
using Majik.Core.CardText;
using Majik.Core.CardText.Families;
using Majik.Core.Cards;
using Majik.Core.Combat;
using Majik.Core.Costs;
using Majik.Core.Definitions;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Effects;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;
using Xunit.Abstractions;

namespace Majik.Core.Api.Tests.Families;

[Trait("Category", "Guard")]
[CatalogOwner(typeof(TapCostEffectFamily))]
[PlaysFamily(TapCostEffectFamily.FamilyName)]
public sealed class TapCostEffectProofTests(ITestOutputHelper output)
{
    private const string FamilyId = "line." + TapCostEffectFamily.FamilyName;
    private const string Pump = TapCostEffectFamily.Pump;
    private const string Grant = TapCostEffectFamily.Grant;
    private static readonly TapCostEffectFamily Family = new();
    private static readonly TapCostEffectProof Proof = new();

    public static readonly IReadOnlyDictionary<string, string> NotYet = new Dictionary<string, string>();

    private static readonly string[] Playable =
    [
        "Black Oak of Odunos", "Bramblesnap", "Crookclaw Elder", "Dwarven Bloodboiler", "Gateway Shade", "Goldfury Strider", "Karplusan Giant",
        "Llanowar Behemoth", "Lodestone Myr", "Mothdust Changeling", "Revelsong Horn", "Root-Kin Ally",
        "Shadow Stinger", "Spurred Wolverine", "Telethopter", "Topan Ascetic",
    ];

    [Fact]
    public void ReadsThePoolsLines_AndPlaysExactlyTheCardsItFinishes()
    {
        var hits = FamilyCards.PoolLines()
            .SelectMany(pair => pair.Lines.Select(line => (pair.Card, Line: line, Reading: Family.Read(pair.Card, line.RecordText))))
            .Where(hit => hit.Reading is not null).ToArray();
        foreach (var (card, line, reading) in hits)
        {
            output.WriteLine($"{card.Name}: {reading!.Parameters}");
            Family.TryRender(reading).Should().Be(line.RecordText);
            Family.Uncite(Family.Cite(reading), card).Should().Be(reading);
        }

        Family.PlayedCards().Should().BeEquivalentTo(Playable);
        CardPlayability.RefusedIn(Playable, EmbeddedCardRepository.Shared, 2).Should().BeEmpty();
        CardPlayability.RefusedIn(Playable, EmbeddedCardRepository.Shared, 3).Should().BeEmpty();
    }

    [Theory]
    [InlineData("Tap an untapped creature you control: This creature gets +1/+1 until end of turn")]
    [InlineData("Tap an untapped creature you control: This creature gets +1/+1 until end of turn. Draw a card.")]
    [InlineData("Tap an untapped creature an opponent controls: This creature gets +1/+1 until end of turn.")]
    [InlineData("Tap a untapped creature you control: This creature gets +1/+1 until end of turn.")]
    [InlineData("Tap an untapped creatures you control: This creature gets +1/+1 until end of turn.")]
    [InlineData("Tap two untapped creature you control: This creature gets +1/+1 until end of turn.")]
    [InlineData("Tap X untapped creatures you control: This creature gets +X/+X until end of turn.")]
    [InlineData("Tap an untapped creature you control: This creature gets +1/+1.")]
    [InlineData("Tap an untapped creature you control: This creature gains landwalk until end of turn.")]
    [InlineData("Tap an untapped creature you control, Discard a card: This creature gets +1/+1 until end of turn.")]
    [InlineData("Tap an untapped creature you control, Tap an untapped artifact you control: This creature gets +1/+1 until end of turn.")]
    [InlineData("Tap an untapped creature you control: Creatures you control get +1/+1 until end of turn.")]
    [InlineData("Tap an untapped creature you control: This creature gets +1/+1 and gains flying until end of turn.")]
    [InlineData("Metalcraft — Tap an untapped creature you control: This creature gets +1/+1 until end of turn.")]
    public void NeighboringLinesAreNotRead(string text) =>
        Family.Read(new CardEntity { Name = "Fixture", TypeLine = "Creature", OracleText = text }, text).Should().BeNull();

    [Fact]
    [ProvesFamily(FamilyId, Scenario.Baseline, Partition = Pump)]
    [ProvesFamily(FamilyId, Scenario.Baseline, Partition = Grant)]
    public async Task EveryDistinctReadingTapsWhatItPrintsAndChangesOneObject()
    {
        var proof = ProofRunner.For(Proof);
        var cases = proof.Cases.Cast<LineReading>().ToArray();
        cases.Should().NotBeEmpty();
        foreach (var reading in cases)
        {
            output.WriteLine(reading.Parameters);
            await proof.Baseline(reading);
        }
    }

    public static TheoryData<string> Cards => Family.Cards();

    public static WholeCards.IPlaysLine LineGame =>
        WholeCards.CardLineGame.OfCard(name => PlayCard(name, Variant.Plain));

    [ReleaseCardTheory]
    [Trait("ReleaseCohortFiltered", "check")]
    [MemberData(nameof(Cards))]
    public Task NamedCard(string card) => PlayCard(card, Variant.Plain);

    [Trait("ReleaseCohortFiltered", "check")]
    [Fact]
    [ProvesFamily(FamilyId, Scenario.ControlChange, Partition = Pump)]
    public Task EveryPumpCardUnderAnotherControllersControl() => Proof.Sweep(Pump, Variant.ControlChange, PlayCard, output);

    [Trait("ReleaseCohortFiltered", "check")]
    [Fact]
    [ProvesFamily(FamilyId, Scenario.ControlChange, Partition = Grant)]
    public Task EveryGrantCardUnderAnotherControllersControl() => Proof.Sweep(Grant, Variant.ControlChange, PlayCard, output);

    [Trait("ReleaseCohortFiltered", "check")]
    [Fact]
    [ProvesFamily(FamilyId, Scenario.ThreeSeats, Partition = Pump)]
    public Task EveryPumpCardAtThreeSeats() => Proof.Sweep(Pump, Variant.ThreeSeats, PlayCard, output);

    [Trait("ReleaseCohortFiltered", "check")]
    [Fact]
    [ProvesFamily(FamilyId, Scenario.ThreeSeats, Partition = Grant)]
    public Task EveryGrantCardAtThreeSeats() => Proof.Sweep(Grant, Variant.ThreeSeats, PlayCard, output);

    [Trait("ReleaseCohortFiltered", "check")]
    [Fact]
    [ProvesFamily(FamilyId, Scenario.Copy, Partition = Pump)]
    public Task EveryPumpCardAsATokenCopy() => Proof.Sweep(Pump, Variant.Copy, PlayCard, output);

    [Trait("ReleaseCohortFiltered", "check")]
    [Fact]
    [ProvesFamily(FamilyId, Scenario.Copy, Partition = Grant)]
    public Task EveryGrantCardAsATokenCopy() => Proof.Sweep(Grant, Variant.Copy, PlayCard, output);

    /// <summary>CR 113.7a, 113.8 — the source changes controller, leaves or is blinked with the activation on the stack:
    /// what was tapped stays tapped and nothing more is paid. A card that is a new object gets no change (CR 400.7).</summary>
    [Theory]
    [InlineData("Bramblesnap", "control")]
    [InlineData("Bramblesnap", "leave")]
    [InlineData("Bramblesnap", "blink")]
    [InlineData("Telethopter", "control")]
    [InlineData("Telethopter", "blink")]
    [ProvesFamily(FamilyId, Scenario.LastKnownInformation, Partition = Pump)]
    [ProvesFamily(FamilyId, Scenario.LastKnownInformation, Partition = Grant)]
    public async Task TheSourceChangesWhileTheActivationIsOnTheStack(string name, string change)
    {
        using var game = new TestGame();
        var source = (Permanent)game.Place(game.Alice, name);
        var paid = TapNouns.Fodder(game, game.Alice, "creature", 0);
        var spare = TapNouns.Fodder(game, game.Alice, "creature", 1);
        var taps = game.Record<PermanentTappedEvent>();
        game.Script(game.Alice).QueueChoice(_ => [paid]);
        (await game.ActivateAsync(game.Alice, source.Abilities.OfType<ActivatedAbility>().Single())).Should().BeTrue();
        if (change == "control") game.Services.Effects.Register(ControlEffects.Gain(source, game.Bob));
        else if (change == "leave") game.Leave(source, ZoneType.Graveyard);
        else
        {
            // Ephemerate's two targets: none for the activation, one for the spell.
            await ScenarioKit.Cast(game, game.Alice, "Ephemerate", "W", source);
        }

        await game.ResolveAsync();
        taps.Select(tap => tap.Permanent).Should().Equal(paid);
        spare.IsTapped.Should().BeFalse();
        paid.IsTapped.Should().BeTrue();
        // The card is read again after it moved or changed controller: a card that came back is a new object (CR 400.7).
        if (change == "control")
        {
            source.Controller.Should().BeSameAs(game.Bob);
            Changed(name, source).Should().BeTrue("the ability names the object, wherever its control went (CR 113.7a)");
        }
        else
        {
            Changed(name, source).Should().BeFalse("what the ability named is gone (CR 400.7, 608.2b)");
        }
    }

    private static bool Changed(string name, Permanent permanent) => name == "Telethopter"
        ? CombatAbilities.HasKeyword(permanent, "Flying")
        : permanent.GetEffectivePower() == 2;

    private static async Task PlayCard(string name, Variant variant)
    {
        using var game = Table.New(variant);
        var table = Table.Of(game);
        var line = Family.LinesOf(name).Single();
        var reading = line.Reading;
        var parts = reading.Parameters.Split(';');
        var ask = TapCostEffectProof.Ask.Of(parts[1]);
        var source = table.Put(name);
        var fodder = Enumerable.Range(0, ask.Count + 1)
            .Select(i => TapNouns.Fodder(game, table.You, ask.Noun, i)).ToArray();
        var target = (Permanent)game.Place(table.Foe, "Hill Giant");
        var bystander = (Permanent)game.Place(table.Foe, "Grizzly Bears");
        var self = parts[2] == "this";
        var subject = self ? source : target;
        var (power, toughness) = (subject.GetEffectivePower(), subject.GetEffectiveToughness());
        if (ask.Mana.Length > 0) ManaPayment.Add(game, table.You, ManaPayment.Pay(ask.Mana, 0, 0).Units);
        var offered = Array.Empty<Permanent>();
        game.Script(table.You).QueueChoice(candidates =>
        {
            offered = candidates.Cast<Permanent>().ToArray();
            return [.. offered.OrderBy(c => ReferenceEquals(c, source) ? 1 : 0).Take(ask.Count)];
        });
        var taps = game.Record<PermanentTappedEvent>();
        var ability = source.Abilities.OfType<ActivatedAbility>()
            // A card may have a second tap ability, of another family and another noun.
            .Single(candidate => candidate.Costs.OfType<ITapChoiceCost>().Any(cost =>
                candidate.Costs.OfType<Majik.Core.Costs.TapUntappedPermanentsCost>().Any(tap => tap.Description.Contains(ask.Noun, StringComparison.Ordinal))));
        // A sorcery-speed activation is made on your own turn (CR 307.5).
        if (ability.IsSorcerySpeed) game.SetTurn(table.You);
        ability.IsSorcerySpeed.Should().Be(parts.Length == 5 && parts[4] == "Activate only as a sorcery.");

        (await game.ActivateAsync(table.You, ability, self ? [] : [target])).Should().BeTrue();
        fodder.Count(f => f.IsTapped).Should().Be(ask.Count, "the cost is paid before anyone has priority (CR 601.2h)");
        (subject.GetEffectivePower(), subject.GetEffectiveToughness()).Should().Be((power, toughness), "nothing has resolved");
        await game.ResolveAsync();

        var sourceMayPay = !ask.Another && !ask.TapsSource && TapNouns.Names(ask.Noun, source);
        offered.Should().BeEquivalentTo(sourceMayPay ? [.. fodder, source] : fodder);
        source.IsTapped.Should().Be(ask.TapsSource);
        taps.Should().HaveCount(ask.Count + (ask.TapsSource ? 1 : 0));
        table.You.ManaPool.Total.Should().Be(0);
        if (parts[0] == Pump)
        {
            var change = parts[3].Split('/').Select(n => int.Parse(n, System.Globalization.CultureInfo.InvariantCulture)).ToArray();
            (subject.GetEffectivePower(), subject.GetEffectiveToughness()).Should().Be((power + change[0], toughness + change[1]));
        }
        else
        {
            var keyword = char.ToUpperInvariant(parts[3][0]) + parts[3][1..];
            CombatAbilities.HasKeyword(subject, keyword).Should().BeTrue();
            CombatAbilities.HasKeyword(bystander, keyword).Should().BeFalse();
        }

        (bystander.GetEffectivePower(), bystander.GetEffectiveToughness()).Should().Be((2, 2));
    }
}

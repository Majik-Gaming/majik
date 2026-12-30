using Majik.Core.Api.Tests.WholeCards;
using FluentAssertions;
using Majik.Core.Abilities;
using Majik.Core.Api.Commands;
using Majik.Core.Api.Dtos;
using Majik.Core.Api.Tests.Catalog;
using Majik.Core.Api.Tests.DeckCardBehaviour;
using Majik.Core.Api.Tests.LayerMatrix;
using Majik.Core.CardData;
using Majik.Core.CardText;
using Majik.Core.Cards;
using Majik.Core.Definitions;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

/// <summary>
/// #6450 — the family of the printed line that is wholly "Crew [N]" on a
/// Vehicle (CR 702.122a: "Tap any number of other untapped creatures you
/// control with total power N or greater: This permanent becomes an artifact
/// creature until end of turn."). Every card the family plays is crewed at a
/// priority prompt in a real game by its own installed crew activation: it is
/// refused with one power too few and offered with exactly N; the creatures
/// chosen are tapped as the cost, before the ability resolves, and the Vehicle
/// is not yet a creature then; it resolves into an artifact creature that keeps
/// its types and has its printed power and toughness (CR 301.7a), and it is no
/// longer a creature on the next turn (CR 514.2). The crewmates are vanilla
/// 1/1 creatures, so the total power is the number of creatures tapped. The choice
/// of crew, the refusals of an illegal choice and the other rules of the cost
/// are <see cref="CrewAdversarialInAGameTests"/>; a creature that just arrived
/// and a tapped creature are <c>CrewInAGameTests</c>.
/// <para>A Vehicle with a "*" power or toughness and no ability that defines it
/// gets no crew ability (#4558); it is not claimed.</para>
/// </summary>
[Trait("Category", "DeckCardBehaviour")]
[Trait("Category", "Guard")]
[PlaysFamily("crew")]
[CatalogOwner(typeof(CrewFamily))]
public sealed class CrewLinesInAGameTests
{
    public static IPlaysLine LineGame => CardLineGame.OfCard(name =>
        new CrewLinesInAGameTests().EveryCrewLine_IsPaidByExactlyItsPower_AndAnimatesUntilEndOfTurn(name));

    /// <summary>Cards whose line does not hold yet in these games, sorted by
    /// name, each value starting with its open item. They are not claimed.</summary>
    public static readonly IReadOnlyDictionary<string, string> NotYet = new Dictionary<string, string>(StringComparer.Ordinal)
    {
    };

    public static readonly WholeLineFamily Family = FamilyRegistry.LineFamily("crew");

    public static TheoryData<string> Cards() => Family.Cards();

    // No artifact: a Vehicle that raises "other artifact creatures you control" (Salvation Engine) would raise its crew.
    private const string Crewmate = "Eager Cadet";

    [ReleaseCardTheory]
    [Trait("ReleaseCohortFiltered", "check")]
    [MemberData(nameof(Cards))]
    public async Task EveryCrewLine_IsPaidByExactlyItsPower_AndAnimatesUntilEndOfTurn(string name)
    {
        var line = Family.LinesOf(name).Should().ContainSingle($"{name} prints the line once").Subject;
        var power = int.Parse(line.Parameters);
        var frame = Family.Define(line.Reading)!.Value.Should().ContainSingle().Subject;

        // One power short: the game does not offer it.
        {
            var table = LiveTable.Create(new Seat(Battlefield: [name, .. Look.Of(Crewmate, power - 1)]), new Seat());
            var vehicle = (Permanent)table.In(table.Alice, ZoneType.Battlefield, name);
            var crew = Crew(vehicle, frame);
            PromptDto? seen = null;

            await table.RunAsync(Look.InMain(table, () => { seen = table.Prompts.Last(); return null; }));

            table.Problems.Should().BeEmpty();
            seen!.LegalActions!.ActivatableAbilities.Should().NotContain(a => a.AbilityId == crew.Id,
                $"{name} needs total power {power} (CR 702.122a)");
            seen.LegalActions.UnavailableAbilities.Should().Contain(a => a.AbilityId == crew.Id);
        }

        // Exactly N: the creatures are tapped as the cost, then it resolves.
        var t = LiveTable.Create(new Seat(Battlefield: [name, .. Look.Of(Crewmate, power)]), new Seat());
        var card = (Permanent)t.In(t.Alice, ZoneType.Battlefield, name);
        var row = EmbeddedCardRepository.Shared.GetByName(name)!;
        var lifePenalty = PrintedLines.Of(row).Any(line =>
            line.Text.EndsWith("gets -X/-X, where X is your life total.", StringComparison.Ordinal));
        if (lifePenalty) t.Alice.SetLifeTotal(9);
        var mates = t.Alice.Zones.Battlefield.GetCards().Where(c => c.Name == Crewmate).Cast<Permanent>().ToList();
        var activation = Crew(card, frame);
        t.ChoiceAnswer = p => p.Candidates is { } offered && offered.All(c => mates.Any(m => m.InstanceId == c.InstanceId))
            ? new ChoiceCommand(p.ChoiceView!.Kind, mates.Select(m => m.InstanceId).ToList())
            : null;
        CardSnapshotDto? before = null, waiting = null, after = null;
        var tappedWhileWaiting = 0;
        var offeredNow = false;
        bool? creatureNextTurn = null;
        var sent = false;

        await t.RunAsync(p =>
        {
            if (!Look.Ready(t, p)) return null;
            if (!t.AliceTurn)
            {
                creatureNextTurn ??= card.IsEffectivelyCreature();
                return null;
            }
            if (!t.IsMain) return null;
            if (!sent)
            {
                sent = true;
                before = Look.At(t, card);
                offeredNow = p.LegalActions!.ActivatableAbilities.Any(a => a.AbilityId == activation.Id);
                return new ActivateAbilityCommand(card.InstanceId, activation.Id);
            }
            if (t.StackCount > 0)
            {
                waiting ??= Look.At(t, card);
                tappedWhileWaiting = mates.Count(m => m.IsTapped);
                return null;
            }
            after ??= Look.At(t, card);
            return null;
        }, maxTurns: 2);

        t.Problems.Should().BeEmpty();
        offeredNow.Should().BeTrue($"{name} is crewed with {power} untapped power");
        before!.Types.Should().NotContain("Creature", $"{name} is not a creature until it is crewed (CR 301.7)");
        waiting.Should().NotBeNull("the ability uses the stack (CR 602.2a)");
        waiting!.Types.Should().BeEquivalentTo(before.Types, "it does nothing until it resolves");
        tappedWhileWaiting.Should().Be(power, "tapping the crew is the cost, paid before the ability resolves (CR 602.2b)");
        after!.Types.Should().Contain(before.Types).And.Contain("Creature").And.Contain("Artifact");
        after.Subtypes.Should().Contain("Vehicle");
        if (int.TryParse(row.Power, out var printedPower) && int.TryParse(row.Toughness, out var printedToughness))
        {
            var penalty = lifePenalty ? 9 : 0;
            (after.Power, after.Toughness).Should().Be((printedPower - penalty, printedToughness - penalty),
                $"{name} has its power and toughness after the static effects (CR 301.7a, 613.4c)");
        }
        else
            after.Power.Should().NotBeNull();
        creatureNextTurn.Should().BeFalse($"{name} is a creature only until end of turn (CR 514.2)");
    }

    /// <summary>A card with a second activation: the crew one is picked by its own id, and the other stays beside it.</summary>
    [Fact]
    public async Task ApocalypseRunner_CrewsByItsCrewActivation_AndKeepsItsOtherActivation()
    {
        var t = LiveTable.Create(new Seat(Battlefield: ["Apocalypse Runner", .. Look.Of(Crewmate, 3)]), new Seat());
        var runner = (Permanent)t.In(t.Alice, ZoneType.Battlefield, "Apocalypse Runner");
        var mates = t.Alice.Zones.Battlefield.GetCards().Where(c => c.Name == Crewmate).Cast<Permanent>().ToList();
        var crew = Crew(runner, Family.Define(Family.LinesOf("Apocalypse Runner").Single().Reading)!.Value[0]);
        var other = runner.Abilities.OfType<ActivatedAbility>().Single(a => !ReferenceEquals(a, crew));
        t.ChoiceAnswer = p => new ChoiceCommand(p.ChoiceView!.Kind, mates.Select(m => m.InstanceId).ToList());
        var both = false;
        bool? crewed = null;

        await t.RunAsync(Look.InMain(t,
            () =>
            {
                var offered = t.Prompts.Last().LegalActions!.ActivatableAbilities.Where(a => a.PermanentInstanceId == runner.InstanceId);
                both = offered.Select(a => a.AbilityId).Contains(crew.Id) && offered.Select(a => a.AbilityId).Contains(other.Id);
                return new ActivateAbilityCommand(runner.InstanceId, crew.Id);
            },
            () => { crewed = runner.IsEffectivelyCreature(); return null; }));

        t.Problems.Should().BeEmpty();
        both.Should().BeTrue("each printed activation is offered on its own");
        crewed.Should().BeTrue();
        runner.IsTapped.Should().BeFalse("its {T} ability was not used");
        mates.Should().OnlyContain(m => m.IsTapped);
    }

    private static ActivatedAbility Crew(Permanent card, Layers.AbilityDef frame) =>
        card.Abilities.OfType<ActivatedAbility>().Where(a => a.Definition == frame).Should()
            .ContainSingle($"{card.Name} has one crew activation built from the frame").Subject;
}

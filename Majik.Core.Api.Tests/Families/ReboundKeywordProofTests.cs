using Majik.Core.Abilities;
using Majik.Core.Api.Tests.NodePilot;
using Majik.Core.Api.Tests.WholeCards;
using Majik.Core.CardData;
using Majik.Core.CardText;
using Majik.Core.CardText.Families;
using Majik.Core.Cards;
using Majik.Core.Costs;
using Majik.Core.Definitions;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Keywords;
using Majik.Core.Simulation;
using Majik.Core.StateMachine;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;
using Spell = Majik.Core.Spells.Spell;

namespace Majik.Core.Api.Tests.Families;

[Trait("Category", "Guard")]
[PlaysFamily(ReboundKeywordFamily.FamilyName)]
public sealed class ReboundKeywordProofTests
{
    private static readonly ReboundKeywordFamily Family = new();
    public static readonly IReadOnlyDictionary<string, string> NotYet = new Dictionary<string, string>();

    public static bool Selects(CardEntity card) => NamedCardFactory.DeclaredDefinitionOf(card.Name) is not null;

    internal static bool ReadsRebound(CardEntity card, PrintedLine line) => Family.Read(card, line) is not null;

    internal static bool HasPrintedRebound(CardEntity card) =>
        PrintedLines.Of(card).Any(line => ReadsRebound(card, line));

    internal static ZoneType HandCastDestination(CardEntity card) =>
        HasPrintedRebound(card) ? ZoneType.Exile : ZoneType.Graveyard;

    public static TheoryData<string> Cards() => Family.Cards();
    public static IPlaysLine LineGame => CardLineGame.OfCard(name => Play(name, Outcome.Accept));

    public enum Outcome { Accept, Decline, Counter, LoseTargets, Copy, CastFromExile }

    public static TheoryData<string, Outcome> Rulings()
    {
        var rows = new TheoryData<string, Outcome>();
        foreach (var name in Cards())
        {
            var spell = NamedCardFactory.DeclaredDefinitionOf(name)!.Faces[0].Spell!;
            rows.Add(name, Outcome.Decline);
            rows.Add(name, Outcome.Counter);
            rows.Add(name, Outcome.Copy);
            rows.Add(name, Outcome.CastFromExile);
            if (spell.Targets.Count > 0 || spell.Effect is EffectDef.Modal)
                rows.Add(name, Outcome.LoseTargets);
        }
        return rows;
    }

    [ReleaseCardTheory]
    [Trait("ReleaseCohortFiltered", "check")]
    [MemberData(nameof(Cards))]
    public Task RecastsWithFreshChoicesAtTwoAndFourSeats(string name) => PlayAtBothSizes(name, Outcome.Accept);

    [ReleaseCardTheory]
    [Trait("ReleaseCohortFiltered", "check")]
    [MemberData(nameof(Rulings))]
    public Task OnlyTheResolvingHandCastRegistersAnOffer(string name, Outcome outcome) => PlayAtBothSizes(name, outcome);

    private static async Task PlayAtBothSizes(string name, Outcome outcome)
    {
        foreach (var seats in new[] { 2, 4 })
            await PlayAtSeats(name, seats, outcome);
    }

    internal static async Task PlayAtSeats(string name, int seats, Outcome outcome = Outcome.Accept)
    {
        using var table = TestGame.AtLeastSeats(seats);
        await Play(name, outcome);
    }

    // CR 702.88, 601.2b-c, 603.7, 608.2b, 707.10. The card's other lines supply the spell and
    // its targets. Each rebound choice uses a fresh set of candidates and mode selection.
    private static async Task Play(string name, Outcome outcome)
    {
        using var game = new TestGame(alice: new TestSeat(Deck: ScenarioKit.Library), playersGame: true);
        Table.Count();
        var alice = game.Alice;
        var bob = game.Bob;
        var startingZone = outcome == Outcome.CastFromExile ? ZoneType.Exile : ZoneType.Hand;
        var card = game.Place(alice, name, startingZone);
        var first = game.Place(alice, "Hill Giant");
        var second = game.Place(alice, "Grizzly Bears");
        var firstGrave = game.Place(alice, "Forest", ZoneType.Graveyard);
        var secondGrave = game.Place(alice, "Shock", ZoneType.Graveyard);
        game.Place(alice, "Plains", ZoneType.Graveyard);
        game.Place(alice, "Hill Giant", ZoneType.Graveyard);
        game.Place(alice, "Lightning Bolt", ZoneType.Graveyard);
        game.Place(bob, "Hill Giant");
        Permanent? taxLand = null;
        if (outcome == Outcome.Accept)
        {
            game.Place(bob, "Sphere of Resistance");
            taxLand = Assert.IsAssignableFrom<Permanent>(game.Place(alice, "Plains"));
            game.AddMana(alice, "1");
        }
        var script = game.Script(alice);
        var modal = NamedCardFactory.DeclaredDefinitionOf(name)!.Faces[0].Spell!.Effect is EffectDef.Modal;
        Select(first, firstGrave, 0);

        if (startingZone == ZoneType.Exile) ExilePlayPermission.Grant(card, alice, PermittedCastPrice.ItsManaCost);
        var casts = game.Record<SpellCastEvent>();
        var copies = game.Record<SpellCopiedEvent>();
        game.AddMana(alice, SpellLines.Mana(card.ManaCost));
        Assert.True(await game.CastAsync(alice, card));
        Assert.True(alice.ManaPool.IsEmpty);
        var original = Assert.IsType<Spell>(game.Services.Stack.Top);
        switch (outcome)
        {
            case Outcome.Counter:
                await ScenarioKit.Cast(game, bob, "Counterspell", "UU", original);
                break;
            case Outcome.LoseTargets:
                var targets = (original.AnnouncedTargets?.SelectMany(slot => slot) ?? original.ChosenTargets).ToArray();
                Assert.NotEmpty(targets);
                foreach (var target in targets)
                {
                    var permanent = Assert.IsAssignableFrom<Card>(target);
                    game.Services.Zones.MoveCard(permanent, permanent.Zone, ZoneType.Exile);
                }
                break;
            case Outcome.Copy:
                Select(second, secondGrave, mode: null, avoid: original.ChosenTargets);
                // The later upkeep is reached without a cleanup step, so protection from the card's own color would
                // still be on both creatures (CR 702.16b): the copy and its original pick red.
                if (EmbeddedCardRepository.Shared.GetByName(name)!.OracleText!.Contains(" gains protection from ", StringComparison.Ordinal))
                    for (var resolution = 0; resolution < 2; resolution++) InstructionGame.QueueColor(game, alice);
                await ScenarioKit.CopyAndResolve(game, alice, []);
                Assert.Single(copies, e => e.Spell.Card.Name == name);
                break;
        }
        await game.ResolveAsync();

        var registers = outcome is Outcome.Accept or Outcome.Decline or Outcome.Copy;
        Assert.Equal(registers ? ZoneType.Exile : ZoneType.Graveyard, card.Zone);
        Assert.Equal(registers ? 1 : 0, game.Services.Triggers.WaitingOrDelayed
            .OfType<DelayedTriggeredAbility>().Count(ability => ability.Program is TriggerProgram.ReboundProgram));

        game.SetTurn(alice, turn: game.Players.Count + 1);
        script.QueueYesNo(outcome == Outcome.Accept);
        if (outcome == Outcome.Accept) Select(second, secondGrave, 1);
        await game.BeginStepAsync(StepStateType.Upkeep);

        Assert.Equal(registers ? 1 : 0, script.YesNoAsked.Count(q => q == $"Cast {name} without paying its mana cost?"));
        Assert.Equal(registers && outcome != Outcome.Accept ? ZoneType.Exile : ZoneType.Graveyard, card.Zone);
        var ours = casts.Select(e => e.Spell).OfType<Spell>().Where(cast => cast.Card == card).ToArray();
        Assert.Equal(outcome == Outcome.Accept ? 2 : 1, ours.Length);
        Assert.Equal(startingZone == ZoneType.Hand, ours[0].WasCastFromHand);
        if (outcome == Outcome.Accept)
        {
            Assert.True(taxLand!.IsTapped);
            Assert.False(ours[1].WasCastFromHand);
            Assert.Empty(ours[0].ChosenTargets.Intersect(ours[1].ChosenTargets));
        }
        Assert.DoesNotContain(game.Services.Triggers.WaitingOrDelayed,
            ability => ability is DelayedTriggeredAbility { Program: TriggerProgram.ReboundProgram });

        void Select(Card preferred, Card inGraveyard, int? mode, IList<object>? avoid = null)
        {
            if (modal && mode is { } index) script.QueueMode(index);
            script.OtherTargets = request => request.LegalCandidates
                .OrderBy(target => avoid?.Contains(target) == true)
                .ThenByDescending(target => ReferenceEquals(target, preferred) || ReferenceEquals(target, inGraveyard))
                .Take(Math.Max(1, request.MinTargets)).ToArray();
        }
    }
}

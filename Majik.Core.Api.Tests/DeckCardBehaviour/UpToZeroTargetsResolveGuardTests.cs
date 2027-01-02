using Majik.TestSupport;
using System.Text.Json;
using System.Text.RegularExpressions;
using FluentAssertions;
using Majik.Core.Abilities;
using Majik.Core.Api.Dtos;
using Majik.Core.CardData;
using Majik.Core.CardData.Factories;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Definitions;
using Majik.Core.Game;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.Targeting;
using Majik.Core.Zones;
using Xunit;
using Xunit.Abstractions;
using Majik.Core.Payments;

namespace Majik.Core.Api.Tests.DeckCardBehaviour;

/// <summary>
/// #4921 — the class guard for what "up to N target" does when no target is
/// chosen (CR 115.1b, 601.2c, 608.2b): the part of the effect that acts on the
/// target does nothing. <see cref="UpToTargetsGuardTests"/> proves the prompt
/// takes zero targets; this proves the resolution.
/// <para>Over every implemented card, built through the deck path and put in a
/// game with creatures (one tapped), lands, an artifact, an enchantment, a
/// planeswalker and cards in every graveyard and hand on both sides, and a
/// spell and an ability on the stack: each spell, activated, loyalty and
/// triggered ability with a target requirement that takes zero targets ("up
/// to …", "any number of …", or a "you may … target" offered that way)
/// resolves with that requirement answered with no target (a required one
/// beside it gets a legal target). Nothing that was a legal candidate of the
/// declined requirement may change: zone, controller, counters, tapped,
/// damage, power and toughness, keywords, life, hand. Every such requirement
/// is judged: one with no candidate, or that throws, fails the test.</para>
/// <para>Not seen here: abilities not on the built card (granted, delayed,
/// another face) and prompts raised inside an effect body.</para>
/// <para>A change that the card's other text makes is listed in
/// <see cref="ChangedByOtherText"/> with the printed words that make it.</para>
/// </summary>
[Trait("Category", "DeckCardBehaviour")]
[Trait("Category", "Guard")]
public sealed class UpToZeroTargetsResolveGuardTests(ITestOutputHelper output)
{
    private static readonly EmbeddedCardRepository Repo = new();

    private static readonly Regex UpToWording = new(@"\b(?:up\s+to|any\s+number\s+of)\b", RegexOptions.IgnoreCase);

    /// <summary>Cases whose candidates change with no target chosen because of
    /// text that does not use the target ("card | ability"), with that text.
    /// An entry that no longer changes anything must leave.</summary>
    private static readonly Dictionary<string, string> ChangedByOtherText = new(StringComparer.Ordinal)
    {
        ["Abstergo Entertainment | Activated 6: up to one target historic card from your graveyard"] =
            "\"then exile all graveyards\" moves every card of the graveyard, chosen or not",
        ["Horses of the Bruinen | Spell 0: up to two target creatures"] =
            "\"The Ring tempts you\": the Ring-bearer you choose is legendary (CR 701.54c)",
        ["Magma Opus | Spell 0: any target"] = "\"Tap two target permanents\" and \"draw two cards\"",
        ["Priest of Forgotten Gods | Activated 0: any number of target players"] = "\"You add {B}{B} and draw a card\"",
        ["Shatter the Oath | Spell 0: up to one target creature you control"] = "Destroy target creature or enchantment",
        ["Stonespeaker Crystal | Activated 1: any number of target players"] =
            "\"Draw a card\" changes the controller's hand independently of the targets",
        ["Twisted Fealty | Spell 0: up to one target creature"] = "Gain control, untap and grant haste to the first target",
    };

    private static readonly string[] BoardPermanents =
        ["Grizzly Bears", "Centaur Courser", "Ornithopter", "Forest", "Swamp", "Snow-Covered Forest",
            "Pithing Needle", "Oblivion Ring", "Jace Beleren", "Walking Corpse"];
    private static readonly string[] BoardGraveyard =
        ["Grizzly Bears", "Lightning Bolt", "Forest", "Pithing Needle", "Oblivion Ring", "Divination", "Ant-Man, Scott Lang", "Watchwolf"];
    private static readonly string[] BoardHand = ["Lightning Bolt", "Grizzly Bears", "Memnite"];

    private enum Kind { Spell, Activated, Loyalty, Triggered }

    /// <summary>One "up to" requirement: the card, where it sits, and which request.</summary>
    private sealed record Case(string Card, Kind Kind, int Ability, int Request, string Description)
    {
        public string Key => $"{Card} | {Kind} {Ability}: {Description}";
    }

    private const string NoCandidate = "no candidate on this board";

    private sealed record Outcome(Case Case, string? NotJudged, IReadOnlyList<string> Changes);

    private static LiveTable TableWith(string card, out ICard built, bool turnUnderWay = false)
    {
        var shell = DeckCardShellBuilder.Build(Repo.GetByName(card)!);
        var spell = shell.HasType(CardType.Instant) || shell.HasType(CardType.Sorcery);
        // The card rides in the library and is found there as the one card
        // that is not a Wastes: a built card may not carry the name asked for
        // (a split or double-faced card).
        var t = LiveTable.Create(
            new Seat(Hand: BoardHand, Battlefield: BoardPermanents, Graveyard: BoardGraveyard, Library: [card], Wastes: 10),
            new Seat(Hand: BoardHand, Battlefield: BoardPermanents, Graveyard: BoardGraveyard, Wastes: 10));
        var library = t.Alice.Zones.Library.GetCards().ToList();
        built = library.FirstOrDefault(c => c.Name != "Wastes") ?? library[0];
        t.Alice.Zones.Library.RemoveCard(built);
        StartingPosition.Put(t.Facade, t.Alice, built, spell ? ZoneType.Hand : ZoneType.Battlefield);
        // Candidates for "target tapped creature", "target spell" (here with a
        // single target) and "target activated or triggered ability".
        var bears = t.In(t.Bob, ZoneType.Battlefield, "Grizzly Bears");
        ((Permanent)bears).Tap();
        if (turnUnderWay)
        {
            LiveAttack.Declare(t.Bob, t.Alice, (Permanent)bears);
            using (t.Facade.Game.EnterScope())
                t.Facade.Game.Services.Zones.MoveCard(t.In(t.Bob, ZoneType.Hand, "Grizzly Bears"), ZoneType.Hand, ZoneType.Battlefield);
        }
        var bolt = new Majik.Core.Spells.Spell(t.In(t.Bob, ZoneType.Hand, "Lightning Bolt"), t.Bob);
        bolt.ChosenTargets.Add(t.Alice);
        var stack = t.Alice.Game!.Services.Stack;
        stack.Push(bolt);
        stack.Push(new Majik.Core.Spells.Spell(t.In(t.Bob, ZoneType.Hand, "Memnite"), t.Bob));
        stack.Push(new TriggeredAbility(bears, t.Bob, Triggers.OnEnterBattlefieldSelf((Permanent)bears)));
        return t;
    }

    private static GameContext ContextOf(LiveTable t) =>
        new(t.Alice, new[] { t.Alice, t.Bob }, t.Alice, 1,
            Majik.Core.StateMachine.StepStateType.PreCombatMain, t.Alice.Game!.Services.Stack);

    /// <summary>The requirement takes no target when it is asked. Judged by its
    /// count, not its label: a card printing "up to one target" may label the
    /// requirement without those words. A modal mode's request carries 0 until
    /// the mode is chosen (<see cref="TargetRequest.AsChosenMode"/>).</summary>
    private static bool IsUpTo(TargetRequest r, bool modal = false) =>
        (modal || r.ModeIndex is not null ? r.AsChosenMode() : r).MinTargets == 0 && r.MaxTargets > 0;

    private static IReadOnlyList<TargetRequest> RequestsOf(IAbility a) => a switch
    {
        ActivatedAbility x => x.TargetRequests,
        LoyaltyAbility l => l.TargetRequests,
        TriggeredAbility tr => tr.TargetRequests,
        _ => Array.Empty<TargetRequest>(),
    };

    private static Kind KindOf(IAbility a) => a switch
    {
        ActivatedAbility => Kind.Activated,
        LoyaltyAbility => Kind.Loyalty,
        _ => Kind.Triggered,
    };

    private static SpellDefinition? DefinitionOf(ICard card, Player caster)
    {
        if (!card.HasType(CardType.Instant) && !card.HasType(CardType.Sorcery)) return null;
        try { return SpellDefinitionResolverFactory.Create(Repo)?.Invoke(card, caster, null); }
        catch { return null; }
    }

    private static List<Case> CasesOf(string name)
    {
        var t = TableWith(name, out var card);
        var found = new List<Case>();
        for (var i = 0; i < card.Abilities.Count; i++)
        {
            var reqs = RequestsOf(card.Abilities[i]);
            for (var j = 0; j < reqs.Count; j++)
                if (IsUpTo(reqs[j])) found.Add(new Case(name, KindOf(card.Abilities[i]), i, j, reqs[j].Description));
        }
        if (DefinitionOf(card, t.Alice) is { } def)
            for (var j = 0; j < def.TargetRequests.Count; j++)
                if (IsUpTo(def.TargetRequests[j], def.Modes.Count > 0)) found.Add(new Case(name, Kind.Spell, 0, j, def.TargetRequests[j].Description));
        return found;
    }

    private static Guid? IdOf(object o) => o switch
    {
        ICard c => c.InstanceId,
        Player p => p.Id,
        Majik.Core.Stack.IStackObject s => s.Id,
        _ => null,
    };

    /// <summary>Everything a client is told about each card and player, by id.</summary>
    private static Dictionary<Guid, string> Seen(LiveTable t)
    {
        var seen = new Dictionary<Guid, string>();
        var state = t.Facade.GetState();
        foreach (var o in state.Stack) seen[o.Id] = $"on the stack: {JsonSerializer.Serialize(o)}";
        foreach (var p in state.Players)
        {
            seen[p.Id] = $"{p.Name}: life {p.Life}, hand {p.Hand.Cards.Count}, library {p.Library.Cards.Count}, lost {p.HasLost}";
            foreach (var (zone, cards) in new[]
                     {
                         ("hand", p.Hand), ("battlefield", p.Battlefield), ("graveyard", p.Graveyard),
                         ("library", p.Library), ("exile", p.Exile),
                     })
                foreach (var c in cards.Cards)
                    seen[c.InstanceId] = $"{c.Name} in {p.Name}'s {zone}: {JsonSerializer.Serialize(c)}";
        }
        return seen;
    }

    /// <summary>A requirement with nothing to choose on the still board is judged with a creature attacking ("target
    /// attacking creature", CR 508.1k) and another that entered this turn.</summary>
    private static async Task<Outcome> RunAsync(Case c)
    {
        var outcome = await RunAsync(c, turnUnderWay: false);
        return outcome.NotJudged == NoCandidate ? await RunAsync(c, turnUnderWay: true) : outcome;
    }

    private static async Task<Outcome> RunAsync(Case c, bool turnUnderWay)
    {
        var t = TableWith(c.Card, out var card, turnUnderWay);
        // An independent venture can proceed without asking what to do to any declined target.
        t.Alice.Venture.SetOutsideTheGame([Families.DungeonGameBoard.Halls(false), Families.DungeonGameBoard.Halls(true)]);
        var ctx = ContextOf(t);
        var agent = new DeterministicBotAgent();
        // The fixture resolves effects directly, so an opponent's payment prompt needs an in-process answer.
        t.Facade.ReplaceBobAgent(agent);
        var def = c.Kind == Kind.Spell ? DefinitionOf(card, t.Alice) : null;
        var ability = c.Kind == Kind.Spell ? null : card.Abilities[c.Ability];
        var requests = def?.TargetRequests ?? RequestsOf(ability!);
        // CR 119.3, 601.2c: put a creature within a bound read from the life gained this turn.
        if (requests.Any(r => r.Spec.Filter is GraveyardManaValueSelector { Maximum: QuantityDef.LifeGainedThisTurn }))
            using (t.Facade.Game.EnterScope()) t.Alice.GainLife(3);
        var modal = def is { Modes.Count: > 0 };
        var mode = modal ? requests[c.Request].ModeIndex ?? c.Request : (int?)null;
        var defending = turnUnderWay && card is Permanent attacker
            && requests.Any(request => request.Spec.Filter is DefendingPlayerPermanentSelector)
            ? LiveAttack.Declare(t.Alice, t.Bob, attacker).DefendingPlayerOf(attacker) : null;
        // A cap read from the spell that fired the ability (CR 202.3) has no spell here: give it one that covers the board.
        var chooser = new TargetChooser(t.Alice, card, SourceIsSpell: c.Kind == Kind.Spell)
        {
            TriggeringSpellManaValue = 10,
            DefendingPlayer = defending,
        };

        // The declined requirement gets no target; so does every other "up to"
        // one. A required one beside it gets its first legal candidates.
        var chosen = new List<IReadOnlyList<object>>();
        var declined = new HashSet<Guid>();
        for (var j = 0; j < requests.Count; j++)
        {
            var r = requests[j];
            var pool = TargetEvaluator.Candidates(r.Spec, ctx, chooser);
            if (IsUpTo(r, modal) || (modal && j != c.Request))
            {
                chosen.Add(Array.Empty<object>());
                if (IsUpTo(r, modal))
                    foreach (var candidate in pool)
                        if ((r.DistinctFromRequest is not int prior || prior >= j || !chosen[prior].Contains(candidate))
                            && IdOf(candidate) is { } id) declined.Add(id);
                continue;
            }
            if (pool.Count < r.MinTargets) return new Outcome(c, $"no legal target on this board for required '{r.Description}'", []);
            chosen.Add(pool.Take(r.MinTargets).ToList());
        }
        if (declined.Count == 0) return new Outcome(c, NoCandidate, []);

        var before = Seen(t);
        if (declined.Except(before.Keys).Any()) return new Outcome(c, "a candidate this test cannot watch", []);
        try
        {
            switch (ability)
            {
                case ActivatedAbility aa:
                    aa.SetChosenTargets(chosen);
                    await aa.ResolveAsync(agent, ctx);
                    break;
                case TriggeredAbility ta:
                    ta.SetChosenTargets(chosen);
                    await ta.ResolveAsync(agent, ctx);
                    break;
                case LoyaltyAbility la:
                    foreach (var e in la.Effects)
                        await e.ExecuteAsync(ResolutionContext.For(t.Alice, agent, ctx, chosen, source: card as Permanent));
                    break;
                default:
                    var effects = def!.EffectFactory(new ChosenSpellParams(
                        mode, def.HasVariableX ? 1 : null, chosen, PaymentPlan.Empty,
                        AllPlayers: new[] { t.Alice, t.Bob },
                        ModeIndexes: mode is { } m ? new[] { m } : null,
                        Caster: t.Alice));
                    foreach (var e in effects)
                        await e.ExecuteAsync(ResolutionContext.For(t.Alice, agent, ctx, chosen, chosenX: def.HasVariableX ? 1 : null, sourceCard: card));
                    break;
            }
        }
        catch (Exception ex)
        {
            return new Outcome(c, $"threw {ex.GetType().Name}: {ex.Message.Split('\n')[0]}", []);
        }
        var after = Seen(t);

        var changes = declined
            .Where(id => before.GetValueOrDefault(id) != after.GetValueOrDefault(id))
            .Select(id => $"{before.GetValueOrDefault(id) ?? "(not seen)"}  ==>  {after.GetValueOrDefault(id) ?? "(gone)"}")
            .Order(StringComparer.Ordinal).ToList();
        return new Outcome(c, null, changes);
    }

    [Fact]
    public async Task EveryUpToRequirement_ResolvedWithNoTarget_ChangesNoneOfItsCandidates()
    {
        var cases = ImplementedCardNames.All.Order(StringComparer.Ordinal)
            .Where(n => Repo.GetByName(n) != null)
            .SelectMany(CasesOf).ToList();
        var outcomes = await GuardSweep.SelectAsync(cases, RunAsync);

        var judged = outcomes.Where(o => o.NotJudged is null).ToList();
        output.WriteLine($"CLASS up-to requirements {cases.Count} on {cases.Select(c => c.Card).Distinct().Count()} cards; " +
            $"resolved with no target {judged.Count}; not judged {outcomes.Count - judged.Count}");
        foreach (var o in outcomes.Where(o => o.NotJudged is not null))
            output.WriteLine($"NOT JUDGED {o.Case.Key}: {o.NotJudged}");
        foreach (var o in judged.Where(o => o.Changes.Count > 0))
        {
            output.WriteLine($"CHANGED {o.Case.Key}");
            foreach (var line in o.Changes) output.WriteLine($"    {line}");
        }

        cases.Count.Should().BeGreaterThan(60, "the scan must reach the class");
        outcomes.Where(o => o.NotJudged is not null).Select(o => $"{o.Case.Key}: {o.NotJudged}").Should().BeEmpty(
            "every requirement of the class is judged: give the board the candidate it needs");

        var changed = judged.Where(o => o.Changes.Count > 0).Select(o => o.Case.Key).ToList();
        changed.Except(ChangedByOtherText.Keys).Should().BeEmpty(
            "CR 115.1b, 608.2b — with no target chosen, nothing is done to anything the requirement could have targeted");
        ChangedByOtherText.Keys.Except(changed).Should().BeEmpty("an entry that no longer changes anything leaves the list");
    }
}

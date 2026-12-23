using System.Text;
using FluentAssertions;
using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Counters;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.StateMachine;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;
using Xunit.Abstractions;

namespace Majik.Core.Api.Tests.DeckCardBehaviour;

/// <summary>
/// CR 109.5, 113.7a, 113.8 - the class behind #6956, one game per card whose factory read "you" from the
/// source. Bob controls the permanent, and it has left (or Alice has taken it) before the ability resolves. The game is
/// played twice, once with Bob owning the card and once with Alice owning it: what the ability does is the same, whoever
/// owns the source. <c>MAJIK_STOLEN_SOURCES</c> names a file of other cards, one a line, to play instead of these.
/// </summary>
public sealed class AbilityOfAStolenPermanentTableTests(ITestOutputHelper output)
{
    private static readonly string[] Deck =
    [
        "Forest", "Island", "Mountain", "Plains", "Swamp", "Memnite", "Ornithopter", "Llanowar Elves", "Goblin Guide",
        "Lightning Bolt", "Cranial Plating", "Glorious Anthem", "Wastes", "Raging Goblin",
    ];

    private static readonly string[] Cards = File.ReadAllLines(Path.Combine(AppContext.BaseDirectory, "stolen-source-cards.txt"));

    internal sealed record Way(string Name, Func<TestGame, Card, Task<bool>> Run, bool Turn = false);

    [Fact]
    public async Task WhatTheAbilityDoes_DoesNotDependOnWhoOwnsItsSource()
    {
        var covered = new SortedSet<string>(StringComparer.Ordinal);
        var uncovered = new SortedDictionary<string, string>(StringComparer.Ordinal);
        var differ = new List<string>();
        var everyTurn = Environment.GetEnvironmentVariable("MAJIK_STOLEN_SOURCES") is not null;
        foreach (var name in Environment.GetEnvironmentVariable("MAJIK_STOLEN_SOURCES") is { } file ? File.ReadAllLines(file) : Cards)
        {
            var why = "no activated, loyalty, enters or leaves ability acted in the kit";
            foreach (var way in WaysOf(name))
            {
                if (way.Turn && covered.Contains(name)) continue; // a whole turn is slow
                var mine = await Play(name, way, alicesCard: false);
                var stolen = await Play(name, way, alicesCard: true);
                if (mine.Acted is null) { why = mine.Failure ?? why; continue; }
                if (!mine.Acted.Value) continue;
                covered.Add(name);
                if (everyTurn) output.WriteLine($"acted: {name} [{way.Name}]");
                if (stolen.Result != mine.Result)
                    differ.Add($"{name} [{way.Name}]\n  own:    {Changed(mine.Result, stolen.Result)}\n  stolen: {Changed(stolen.Result, mine.Result)}");
            }
            if (!covered.Contains(name)) uncovered[name] = why;
        }

        output.WriteLine($"covered {covered.Count} of {Cards.Length}");
        foreach (var (name, why) in uncovered) output.WriteLine($"not covered: {name} - {why}");
        foreach (var d in differ) output.WriteLine(d);
        differ.Should().BeEmpty("\"you\" is the ability's controller, not the owner of its source");
        if (everyTurn) return;
        covered.Count.Should().BeGreaterThanOrEqualTo(Covered, "the kit reaches these cards");
    }

    /// <summary>How many of the cards the kit drives.</summary>
    private const int Covered = 135;

    private static string Changed(string of, string against) =>
        string.Join(" | ", of.Split('\n').Except(against.Split('\n')));

    /// <summary>What becomes of the source while its ability waits: it leaves, or Alice has it (back).</summary>
    private static readonly (string Name, Action<TestGame, Card> Do)[] Fates =
    [
        ("leaves", (t, card) => { if (card.Zone == ZoneType.Battlefield) t.Leave(card, ZoneType.Exile); }),
        ("taken", (t, card) => { if (card.Zone == ZoneType.Battlefield) card.ChangeController(t.Alice); }),
    ];

    internal static IEnumerable<Way> WaysOf(string name)
    {
        var count = Abilities(name);
        foreach (var (fate, happens) in Fates)
        {
            for (var i = 0; i < count; i++)
            {
                var at = i;
                yield return new Way($"ability {at}, {fate}", async (t, card) =>
                {
                    var ability = Usable(card)[at];
                    var acted = ability is LoyaltyAbility loyalty
                        ? await t.ActAsync(t.Bob, new PriorityAction.ActivateLoyaltyAbility(loyalty, []))
                        : await t.ActivateAsync(t.Bob, (IActivatedAbility)ability);
                    if (!acted) return false;
                    happens(t, card);
                    await t.ResolveAsync();
                    return true;
                });
            }

            // Enters, then gone or taken before anything it triggered resolves.
            yield return new Way($"enters, {fate}", async (t, card) =>
            {
                t.MoveOntoBattlefield(t.Bob, card);
                if (card.Zone != ZoneType.Battlefield) return false;
                happens(t, card);
                await t.ResolveAsync();
                return true;
            });
            foreach (var other in new[] { "Llanowar Elves", "Forest", "Ornithopter" })
                yield return new Way($"{other} enters, {fate}", async (t, card) =>
                {
                    var triggered = t.Record<TriggeredAbilityTriggeredEvent>();
                    t.Enter(t.Bob, other);
                    happens(t, card);
                    await t.ResolveAsync();
                    return Of(triggered, card);
                });
            foreach (var spell in new[] { "Lightning Bolt", "Darksteel Colossus" })
                yield return new Way($"{spell} cast, {fate}", async (t, card) =>
                {
                    var triggered = t.Record<TriggeredAbilityTriggeredEvent>();
                    if (!await t.CastAsync(t.Bob, t.Place(t.Bob, spell, ZoneType.Hand))) return false;
                    happens(t, card);
                    await t.ResolveAsync();
                    return Of(triggered, card);
                });
            // Bob's turn, his creatures attacking Carol; what he has on the stack in that step is waiting.
            foreach (var step in new[]
                     {
                         StepStateType.Upkeep, StepStateType.BeginningOfCombat, StepStateType.DeclareAttackers,
                         StepStateType.CombatDamage, StepStateType.End,
                     })
                yield return new Way($"{step}, {fate}", async (t, card) =>
                {
                    t.Script(t.Bob).QueueAttackers(able => new CombatPlan([.. able.Select(a => new AttackerDeclaration(a, t.Carol))]));
                    string? waiting = null, resolved = null;
                    t.Script(t.Bob).QueuePriorityAt(step, _ =>
                    {
                        var one = t.Services.Stack.Top is not null;
                        happens(t, card);
                        if (one) waiting = State(t, card);
                        return PriorityAction.Pass;
                    });
                    t.Script(t.Bob).QueuePriorityAt(step, _ => { resolved = State(t, card); return PriorityAction.Pass; });
                    await t.RunTurnAsync(t.Bob);
                    return waiting is not null && resolved is not null && waiting != resolved;
                }, Turn: true);
        }

        yield return new Way("dies", async (t, card) =>
        {
            t.Leave(card, ZoneType.Graveyard);
            await t.ResolveAsync();
            return true;
        });
    }

    private static bool Of(List<TriggeredAbilityTriggeredEvent> triggered, Card card) =>
        triggered.Any(e => ReferenceEquals(e.Ability.Source, card));

    private static List<object> Usable(Card card) =>
        card.Abilities.Where(a => a is LoyaltyAbility || a is IActivatedAbility and not IManaAbility).Cast<object>().ToList();

    private static int Abilities(string name)
    {
        using var t = Table();
        return Usable(t.Place(t.Bob, name)).Count;
    }

    private static TestGame Table() => new(new(Deck: Deck), new(Deck: Deck), new(Deck: Deck));

    private static async Task<(bool? Acted, string Result, string? Failure)> Play(string name, Way way, bool alicesCard)
    {
        try
        {
            using var t = Table();
            foreach (var player in t.Players)
            {
                var script = t.Script(player);
                script.OtherTargets = aim => aim.LegalCandidates.Take(Math.Max(1, aim.MinTargets)).ToArray();
                for (var i = 0; i < 3; i++) { script.QueueYesNo(true); script.QueueMode(0); script.QueueX(1); }
                foreach (var other in new[] { "Memnite", "Raging Goblin", "Cranial Plating", "Forest", "Mountain", "Llanowar Elves", "Vampire of the Dire Moon", "Mountain", "Mutavault" })
                    ((Permanent)t.Place(player, other)).ClearSummoningSickness();
                foreach (var other in new[] { "Memnite", "Cranial Plating", "Lightning Bolt", "Forest", "Glorious Anthem", "Snow-Covered Forest" })
                    t.Place(player, other, ZoneType.Graveyard);
                foreach (var other in new[] { "Memnite", "Mountain", "Lightning Bolt" })
                    t.Place(player, other, ZoneType.Hand);
            }

            var entering = way.Name == "enters";
            var owner = alicesCard ? t.Alice : t.Bob;
            var card = t.Place(owner, name, entering ? ZoneType.Graveyard : ZoneType.Battlefield);
            if (!entering)
            {
                card.ChangeController(t.Bob);
                if (card is Permanent permanent)
                {
                    permanent.ClearSummoningSickness();
                    if (permanent.HasSubtype(CardSubtype.Aura) || permanent.HasSubtype(CardSubtype.Equipment))
                        permanent.AttachTo((Permanent)t.Bob.Zones.Battlefield.GetCards().First(c => c.Name == "Memnite"));
                    permanent.Counters.Add(CounterType.Charge, 3);
                    if (permanent is Planeswalker) permanent.Counters.Add(CounterType.Loyalty, 20);
                }
            }
            foreach (var food in new[] { t.Bob, t.Carol, t.Alice })
                for (var i = 0; i < 3; i++) Majik.Core.Tokens.TokenFactory.CreateFood(food, t.Services.Zones);
            t.Bob.GainEnergy(6);
            t.SetTurn(t.Bob);
            t.AddMana(t.Bob, "WWWWWWUUUUUUBBBBBBRRRRRRGGGGGGCCCCCCCCCC");

            var before = State(t, card);
            var acted = await way.Run(t, card);
            var after = State(t, card);
            return (acted && before != after, after, null);
        }
        catch (Exception e)
        {
            return (null, "", $"{way.Name}: {e.GetType().Name}: {e.Message.Split('\n')[0]}");
        }
    }

    /// <summary>Everything but where the source itself is.</summary>
    private static string State(TestGame t, Card source)
    {
        var text = new StringBuilder();
        foreach (var player in t.Players)
        {
            text.Append($"{player.Name} life {player.LifeTotal} energy {player.EnergyCounters} emblems {player.Emblems.Count}\n");
            Zone("hand", player.Zones.Hand.GetCards());
            Zone("library", player.Zones.Library.GetCards());
            Zone("graveyard", player.Zones.Graveyard.GetCards());
            Zone("exile", player.Zones.Exile.GetCards());
            Zone("battlefield", player.Zones.Battlefield.GetCards());

            void Zone(string zone, IEnumerable<ICard> cards)
            {
                var names = cards.Where(c => !ReferenceEquals(c, source)).Select(Show);
                if (zone != "library") names = names.Order(StringComparer.Ordinal);
                text.Append($"{player.Name} {zone}: {string.Join(", ", names)}\n");
            }
        }
        return text.ToString();

        static string Show(ICard card) => card is Permanent { Zone: ZoneType.Battlefield } p
            ? $"{p.Name}{(p.IsTapped ? " tapped" : "")}{(p is Creature c ? $" {c.Power}/{c.Toughness}" : "")}{Has(p)}{string.Concat(p.Counters.All.Where(k => k.Value > 0).Select(k => $" {k.Key}={k.Value}"))} by {p.Controller?.Name}"
            : card.Name;

        static string Has(Permanent p) => string.Concat((p.ActiveEffects?.EffectiveKeywords(p) ?? new HashSet<string>()).Order(StringComparer.Ordinal).Select(k => $" {k}"));
    }
}

using System.Text;
using System.Text.RegularExpressions;
using Majik.Core.Abilities;
using Majik.Core.CardData;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Definitions;
using Majik.Core.Game;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.StateMachine;
using Majik.Core.ValueObjects;
using Majik.Core.Zones;
using Majik.TestSupport;

namespace Majik.Core.Api.Tests.GeneratedDefinitions;

/// <summary>
/// The same scripted games played twice, the card built once as the pool builds it and once from another definition
/// (<c>replace-factories</c>: the two routes, before the factory goes). After every step it keeps life, mana, every
/// zone, what each permanent carries, power, toughness, types and keywords, the targets offered, what may be
/// activated, and the events by kind. Object ids and the order of abilities are left out.
/// </summary>
internal static partial class RouteComparison
{
    /// <summary>One step of one game.</summary>
    internal sealed record Step(string Name, string State);

    private static readonly string[] Board =
        ["Grizzly Bears", "Ornithopter", "Plains", "Island", "Swamp", "Mountain", "Forest"];

    private static readonly string[] Library =
        ["Plains", "Island", "Swamp", "Mountain", "Forest", "Grizzly Bears", "Ornithopter", "Lightning Bolt", "Forest", "Plains"];

    [GeneratedRegex("#[0-9a-f]{6}")]
    private static partial Regex Id();

    [GeneratedRegex(@"ManaUnit \{[^}]*\{[^}]*\}[^}]*Color = (?<color>\w+)[^}]*\}")]
    private static partial Regex Unit();

    /// <summary>The steps whose state differs, with both states; empty when the two builds play alike.
    /// <paramref name="played"/> takes one line saying how each step of the two games ended.</summary>
    public static async Task<IReadOnlyList<string>> CompareAsync(
        string card, CardDefinition? before, CardDefinition after, ICollection<string>? played = null)
    {
        var first = await PlayAsync(card, before);
        var second = await PlayAsync(card, after);
        played?.Add($"{card}: " + string.Join(", ", second.Select(s => $"{s.Name} {s.State[..s.State.IndexOf('\n')]}")));
        var differences = new List<string>();
        foreach (var name in first.Select(s => s.Name).Union(second.Select(s => s.Name)))
        {
            // The order of a card's abilities is not compared: the steps of one kind are matched by their state.
            var one = first.Where(s => s.Name == name).Select(s => s.State).Order(StringComparer.Ordinal).ToList();
            var two = second.Where(s => s.Name == name).Select(s => s.State).Order(StringComparer.Ordinal).ToList();
            if (!one.SequenceEqual(two))
                differences.Add($"{card}: {name}\n{Lines(one.Except(two), two.Except(one), "as built")}\n{Lines(two.Except(one), one.Except(two), "definition")}");
        }
        return differences;
    }

    // The lines of these states that the other side's states do not have.
    private static string Lines(IEnumerable<string> states, IEnumerable<string> others, string side)
    {
        var there = others.SelectMany(s => s.Split('\n')).ToHashSet(StringComparer.Ordinal);
        return string.Join('\n', states.SelectMany(s => s.Split('\n')).Where(l => !there.Contains(l)).Distinct()
            .Select(l => $"  {side}: {l}"));
    }

    internal static async Task<IReadOnlyList<Step>> PlayAsync(string card, CardDefinition? definition)
    {
        var steps = new List<Step>();
        var definitions = definition is null ? null : new Dictionary<string, CardDefinition> { [card] = definition };
        var row = EmbeddedCardRepository.Shared.GetByName(card)!;
        var spell = row.TypeLine.Contains("Instant", StringComparison.Ordinal) || row.TypeLine.Contains("Sorcery", StringComparison.Ordinal);

        if (spell)
        {
            await Game("cast", async (table, subject) => await table.Game.CastAsync(table.Game.Alice, subject), ZoneType.Hand);
            return steps;
        }

        await Game("enters", async (table, subject) =>
        {
            table.Game.Leave(subject, ZoneType.Hand);
            table.Game.MoveOntoBattlefield(table.Game.Alice, subject);
            return true;
        });
        await Game("dies", async (table, subject) =>
        {
            table.Game.Leave(subject, ZoneType.Graveyard);
            return true;
        });
        await Game("upkeep and end step", async (table, _) =>
        {
            await table.Game.BeginStepAsync(StepStateType.Upkeep);
            await table.Game.BeginStepAsync(StepStateType.End);
            return true;
        });

        // One game for each thing that may be activated: a cost may remove the card.
        var count = 0;
        using (var probe = Table.Set(card, definitions, ZoneType.Battlefield))
            count = Activatable(probe.Subject).Count;
        for (var i = 0; i < count; i++)
        {
            var index = i;
            await Game("activate", async (table, subject) => await Activate(table.Game, table.Game.Alice, subject, index));
            // CR 109.5, 602.2 — "you" is the player who controls the ability, whoever owns the card.
            await Game("activate after a change of control", async (table, subject) =>
            {
                if (subject is not Permanent permanent) return false;
                permanent.ChangeController(table.Game.Bob);
                table.Game.SetTurn(table.Game.Bob);
                return await Activate(table.Game, table.Game.Bob, subject, index);
            });
        }
        return steps;

        async Task Game(string name, Func<Table, Card, Task<bool>> act, ZoneType zone = ZoneType.Battlefield)
        {
            using var table = Table.Set(card, definitions, zone);
            string outcome;
            try
            {
                var done = await act(table, table.Subject);
                await table.Game.ResolveAsync();
                outcome = done ? "done" : "refused";
            }
            catch (Exception e) when (e is InvalidOperationException or NotSupportedException or ArgumentException)
            {
                outcome = $"threw {e.GetType().Name}";
            }
            steps.Add(new(name, $"{outcome}\n{table.Snapshot()}"));
        }
    }

    private static List<IAbility> Activatable(Card card) =>
        [.. card.Abilities.Where(a => a is IActivatedAbility or IManaAbility)];

    private static async Task<bool> Activate(TestGame game, Player player, Card card, int index) =>
        Activatable(card)[index] switch
        {
            IManaAbility mana => await game.ActAsync(player, new PriorityAction.ActivateManaAbility(card, mana)),
            IActivatedAbility ability => await game.ActivateAsync(player, ability),
            _ => false,
        };

    private sealed class Table : IDisposable
    {
        private readonly List<string> _offered = [];
        private readonly Dictionary<string, int> _events = new(StringComparer.Ordinal);

        private Table(TestGame game, Card subject) => (Game, Subject) = (game, subject);

        public TestGame Game { get; }
        public Card Subject { get; }

        public static Table Set(string card, IReadOnlyDictionary<string, CardDefinition>? definitions, ZoneType zone)
        {
            var game = new TestGame(alice: new(Deck: Library), bob: new(Deck: Library), definitions: definitions);
            foreach (var player in game.Players)
            {
                foreach (var other in Board) game.Place(player, other);
                game.AddMana(player, "{W}{W}{W}{U}{U}{U}{B}{B}{B}{R}{R}{R}{G}{G}{G}{C}{C}{C}");
            }
            game.SetTurn(game.Alice);
            var subject = game.Place(game.Alice, card, zone);
            var table = new Table(game, subject);
            foreach (var player in game.Players)
            {
                var script = game.Script(player);
                script.OtherTargets = request =>
                {
                    table._offered.Add($"{request.MinTargets}..{request.MaxTargets} of " +
                        string.Join(",", request.CandidatesIn(table.Game.Context()).Select(Name).Order(StringComparer.Ordinal)));
                    return [.. request.CandidatesIn(table.Game.Context()).OrderBy(Name, StringComparer.Ordinal).Take(Math.Max(request.MinTargets, 1))];
                };
            }
            game.Services.EventBus.SubscribeAll(e =>
                table._events[e.GetType().Name] = table._events.GetValueOrDefault(e.GetType().Name) + 1);
            return table;
        }

        private static string Name(object target) => target switch
        {
            Player player => player.Name,
            Permanent permanent => $"{permanent.Name}({permanent.Controller?.Name})",
            ICard card => card.Name,
            _ => target.GetType().Name,
        };

        public string Snapshot()
        {
            var text = new StringBuilder(Unit().Replace(Id().Replace(
                StateFingerprint.Of(Game.Players, Game.Services.Stack, Game.Services.Triggers.PendingCount), ""), "${color}"));
            foreach (var player in Game.Players)
                foreach (var line in player.Zones.Battlefield.GetCards().OfType<Permanent>().Select(Characteristics).Order(StringComparer.Ordinal))
                    text.Append('\n').Append(line);
            text.Append("\noffered: ").AppendJoin("; ", _offered);
            text.Append("\nevents: ").AppendJoin(", ", _events.OrderBy(e => e.Key, StringComparer.Ordinal).Select(e => $"{e.Key} {e.Value}"));
            if (Subject.Zone == ZoneType.Battlefield && Subject.Controller is { } controller)
                text.Append("\nmay activate: ").AppendJoin(", ", Activatable(Subject).Select(a => a switch
                {
                    IManaAbility mana => $"mana {mana.ManaGenerated} {mana.CanActivate()}",
                    IActivatedAbility activated => $"ability {activated.IsSorcerySpeed} {activated.CanActivateNow()}",
                    _ => "",
                }).Order(StringComparer.Ordinal));
            text.Append("\ncard: ").Append(Subject.Name).Append(' ').Append(Subject.ManaCost).Append(' ')
                .AppendJoin(' ', CurrentTypes.Types(Subject).Order()).Append(' ').AppendJoin(' ', CardColors.GetColors(Subject).Order());
            return text.ToString();
        }

        private string Characteristics(Permanent permanent)
        {
            var now = Game.Services.Effects.Compute(permanent);
            var numbers = permanent is Creature creature ? $" {creature.Power}/{creature.Toughness}" : "";
            return $"{permanent.Name} ({permanent.Controller?.Name}){numbers} [{string.Join(",", now.Types.Order())}] " +
                $"[{string.Join(",", now.Subtypes.Select(t => t.ToString()).Order(StringComparer.Ordinal))}] " +
                $"{{{string.Join(",", now.Keywords.Order(StringComparer.Ordinal))}}}";
        }

        public void Dispose() => Game.Dispose();
    }
}

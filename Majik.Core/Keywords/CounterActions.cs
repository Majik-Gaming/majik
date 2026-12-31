using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Counters;
using Majik.Core.Decisions;
using Majik.Core.Effects;
using Majik.Core.Events;
using Majik.Core.Players;
using Majik.Core.Players.Agents.BotPolicies;
using Majik.Core.Primitives;
using Majik.Core.Services;
using Majik.Core.Tokens;
using Majik.Core.ValueObjects;

namespace Majik.Core.Keywords;

internal static class CounterActions
{
    internal static List<Permanent> BolsterCandidates(Player player, Func<Permanent, bool>? givesUp = null)
    {
        var tied = new List<Permanent>();
        var minimum = int.MaxValue;
        foreach (var creature in SacrificeChoice.Controlled(player).Creatures())
        {
            if (givesUp?.Invoke(creature) == true) continue;
            var toughness = creature.GetEffectiveToughness();
            if (toughness > minimum) continue;
            if (toughness < minimum) tied.Clear();
            minimum = toughness;
            tied.Add(creature);
        }
        return tied;
    }

    internal static async ValueTask BolsterAsync(Player player, int count, ResolutionContext resolution)
    {
        if (count <= 0 || !player.IsInGame) return;
        var candidates = BolsterCandidates(player);
        var pick = await ChooseAsync(player, candidates, count, blight: false, resolution).ConfigureAwait(false);
        var subject = pick?.Ref;
        if (pick is not null)
            await CountersService.AddAsync(new(pick, CounterType.PlusOnePlusOne, count) { PutBy = player }, resolution)
                .ConfigureAwait(false);
        Report("bolster", player, count, pick, subject);
    }

    internal static async ValueTask EndureAsync(Permanent card, ObjectRef subject, int count, ResolutionContext resolution)
    {
        if (count <= 0 || ObjectViews.BattlefieldController(card, subject) is not { IsInGame: true } player) return;
        if (TrackedObject.OnBattlefield(card, subject) is { } permanent)
        {
            var placement = new CounterAddIntent(permanent, CounterType.PlusOnePlusOne, count) { PutBy = player };
            if (CountersService.CanPut(placement) && resolution.DecisionsOf(player) is { } decisions)
            {
                var question = $"Put {count} +1/+1 {(count == 1 ? "counter" : "counters")} on {card.Name}? "
                    + $"Choose No to create a {count}/{count} white Spirit.";
                YesNo MakeQuestion() => new(player, resolution.ForObject(new CounterActionPolicy.EndureChoice(permanent, count, question)
                {
                    View = resolution.Game?.AsSeenBy(player),
                    Source = card,
                    Intent = BotIntent.Buff,
                }))
                {
                    RebuildAfterDeparture = _ => TrackedObject.OnBattlefield(card, subject) is not null
                        && player.IsInGame && CountersService.CanPut(placement) ? MakeQuestion() : null,
                };
                if (await decisions.Ask(MakeQuestion(), resolution.Ct).ConfigureAwait(false)
                    && TrackedObject.OnBattlefield(card, subject) is not null && player.IsInGame
                    && CountersService.CanPut(placement))
                {
                    await CountersService.AddAsync(placement, resolution).ConfigureAwait(false);
                    Report("endure", player, count, permanent, subject);
                    return;
                }
            }
        }
        if (!player.IsInGame) return;
        var spirit = new TokenFactory.TokenSpec(count, count, Subtypes: [CardSubtype.Spirit], Colors: [ManaColor.White]);
        await TokenFactory.CreateOnBattlefieldAsync(spirit, player, resolution).ConfigureAwait(false);
        Report("endure", player, count, null, null);
    }

    /// <summary>What "blight N" does, for a player who is asked about it (CR 701.68a).</summary>
    internal static string BlightWords(int count) =>
        $"put {(count == 1 ? "a -1/-1 counter" : $"{CardText.DefinitionLiterals.Number(count)} -1/-1 counters")} on a creature you control";

    internal static CounterAddIntent BlightPlacement(Permanent creature, Player player, int count, bool cost) =>
        new(creature, CounterType.MinusOneMinusOne, count) { ByEffect = !cost, IsCost = cost, PutBy = player };

    internal static IEnumerable<Permanent> BlightCandidates(Player player, int count, bool cost) =>
        SacrificeChoice.Controlled(player).Creatures()
            .Where(creature => CountersService.CanPut(BlightPlacement(creature, player, count, cost)));

    internal static void Blighted(Player player, int count, Permanent? creature, ObjectRef? subject) =>
        Report("blight", player, count, creature, subject);

    private static void Report(string action, Player player, int count, Permanent? permanent, ObjectRef? subject) =>
        player.Bus?.Publish(permanent is not null && subject is { } reference
            ? new KeywordActionEvent(action, player, count, permanent, reference)
            : new KeywordActionEvent(action, player, count, []));

    internal static async ValueTask BlightAsync(Player player, bool eachOpponent, int count, ResolutionContext resolution)
    {
        if (count <= 0 || !player.IsInGame) return;
        if (!eachOpponent)
        {
            var pick = await ChooseAsync(player, BlightCandidates(player, count, cost: false).ToList(),
                count, blight: true, resolution).ConfigureAwait(false);
            var subject = pick?.Ref;
            if (pick is not null)
                await CountersService.AddAsync(BlightPlacement(pick, player, count, cost: false), resolution).ConfigureAwait(false);
            if (player.IsInGame) Blighted(player, count, pick, subject);
            return;
        }

        // CR 101.4. Every opponent chooses before any of the counters are placed. The only creature needs no question.
        var opponents = EachPlayer.OpponentsOf(resolution, player);
        Permanent? Picked(Player opponent, IEnumerable<Answered<ICard?>> answers) =>
            answers.FirstOrDefault(answer => answer.Player == opponent).Answer as Permanent
                ?? (BlightCandidates(opponent, count, cost: false).Take(2).ToArray() is [var only] ? only : null);
        var heldChoices = new Dictionary<Player, HeldChoiceCards>();
        var choices = await EachPlayer.ChooseAsync<ICard?>(resolution, opponents, (opponent, earlier) =>
        {
            var options = BlightCandidates(opponent, count, cost: false).ToList();
            if (options.Count < 2) return null;
            heldChoices[opponent] = HeldChoiceCards.Capture(options);
            var question = $"Choose a creature you control to receive {count} -1/-1 {(count == 1 ? "counter" : "counters")}.";
            var chosen = opponents.TakeWhile(other => other != opponent && other.IsInGame)
                .Select(other => (Player: other, Creature: Picked(other, earlier))).Where(pick => pick.Creature is not null).ToArray();
            if (chosen.Length > 0)
                question += " Chosen: " + string.Join(", ", chosen.Select(pick => pick.Player.Name + " — " + pick.Creature!.Name)) + ".";
            return Question(opponent, options, count, blight: true, question, resolution);
        }).ConfigureAwait(false);
        var placements = opponents.Where(opponent => opponent.IsInGame)
            .Select(opponent => (Player: opponent, Creature: Picked(opponent, choices)))
            .Where(pick => pick.Creature is { IsPresentOnBattlefield: true } creature
                && creature.Controller == pick.Player && creature.IsEffectivelyCreature()
                && (!heldChoices.TryGetValue(pick.Player, out var held) || held.StillHere().Contains(creature)))
            .Select(pick => BlightPlacement(pick.Creature!, pick.Player, count, cost: false)).ToArray();
        var subjects = placements.ToDictionary(placement => placement.PutBy!,
            placement => (placement.Target, placement.Target.Ref));
        await CountersService.AddTogetherAsync(placements, resolution).ConfigureAwait(false);
        foreach (var opponent in opponents)
            if (opponent.IsInGame)
            {
                var (creature, subject) = subjects.GetValueOrDefault(opponent);
                Blighted(opponent, count, creature, subject);
            }
    }

    private static async ValueTask<Permanent?> ChooseAsync(Player player, List<Permanent> candidates, int count, bool blight,
        ResolutionContext resolution)
    {
        if (candidates.Count == 0) return null;
        if (candidates.Count == 1) return candidates[0];
        if (resolution.DecisionsOf(player) is not { } decisions) return null;
        var pool = HeldChoiceCards.Capture(candidates);
        var kind = blight ? "-1/-1" : "+1/+1";
        var group = blight ? "a creature you control" : "one of your creatures tied for least toughness";
        var prompt = $"Choose {group} to receive {count} {kind} {(count == 1 ? "counter" : "counters")}.";
        var chosen = await decisions.Ask(Question(player, candidates, count, blight, prompt, resolution) with
        {
            RebuildAfterDeparture = _ =>
            {
                var live = blight ? BlightCandidates(player, count, cost: false).ToList() : BolsterCandidates(player);
                var stillHere = pool.StillHere();
                live.RemoveAll(permanent => !stillHere.Contains(permanent));
                return live.Count == 0 ? null : Question(player, live, count, blight, prompt, resolution);
            },
        }, resolution.Ct).ConfigureAwait(false);
        return chosen is Permanent { IsPresentOnBattlefield: true } pick && player.IsInGame
            && pick.Controller == player && pick.IsEffectivelyCreature() && pool.StillHere().Contains(pick) ? pick : null;
    }

    private static ChooseOne<ICard> Question(Player player, IReadOnlyList<Permanent> options, int count, bool blight,
        string prompt, ResolutionContext resolution) => new(player,
        resolution.ForObject(new DecisionContext(DecisionReason.FromBattlefield, prompt)
        {
            View = resolution.Game?.AsSeenBy(player),
            Intent = blight ? BotIntent.None : BotIntent.Buff,
        }), new CounterActionPolicy.Choices(options, count, blight));
}

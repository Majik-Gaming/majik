using Majik.Bot.Heuristic;
using Majik.Core.Costs;
using Majik.Core.Abilities;
using Majik.Core.CardData;
using Majik.Core.Cards;
using Majik.Core.Combat;
using Majik.Core.Definitions;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Players.Agents;
using Majik.Core.Game;
using Majik.Core.Players;
using Majik.Core.Rules;
using Majik.Core.Services;
using Majik.Core.StateMachine;
using Majik.Core.Zones;

namespace Majik.Bot.Search;

internal static partial class DrawRule
{
    // Upkeep forecasting is for short libraries. Healthy libraries avoid the battlefield walk entirely.
    private const int UpkeepForecastLimit = 20;

    // So many own turns are enough to win before an untap mill of its own empties the library.
    private const int UntapMillHorizon = 5;

    private readonly record struct UpkeepDraw(LibraryTakeProbe Probe, TriggeredAbility Trigger, EffectDef Effect, bool EachUpkeep)
    {
        public int Draws(Player player) => Effect.CardsTakenFromLibrary(Probe, player);
    }

    // "Whenever a player draws a card, that player loses 1 life" (CR 121.2, 603.2): once for each card drawn.
    private readonly record struct DrawWatch(LibraryTakeProbe Probe, TriggerPlayer Who, EffectDef Effect)
    {
        public int LifeChange(Player drawer, Player player)
        {
            var own = ReferenceEquals(drawer, Probe.Controller);
            return Who switch
            {
                TriggerPlayer.You => own,
                TriggerPlayer.AnOpponent => !own,
                _ => true,
            } ? Effect.LifeChange(Probe with { TriggeringPlayer = drawer }, player) : 0;
        }
    }

    // Whether taking these cards and adding these upkeep draws is what loses the game by the next draw step. A bot that is
    // lost there anyway goes on looking for a way out, as long as it does not draw from an empty library now.
    private static bool CostsTheNextDraw(GameContext ctx, Player self, ICard source, IReadOnlyList<UpkeepDraw> added,
        int cards, int taken) =>
        !ReachesNextDraw(ctx, self, source, added, cards - taken)
        && ((taken > 0 && taken > cards - NextDrawStep) || ReachesNextDraw(ctx, self, source, [], cards));

    // "Whenever a permanent becomes untapped, that permanent's controller mills a card" (CR 502.3, 701.17a): the bot's own
    // permanents untap each of its turns, once for each such ability on the table. It holds the card when the next untap
    // step and draw can end its game, or when its library would be the first at the table to run out within a few turns.
    private static bool MillsItsOwnBoard(GameContext ctx, Player self, ICard card)
    {
        if (!MillsOnUntap(card)) return false;
        var watchers = 1 + ctx.AllPlayers.Sum(player => player.Zones.Battlefield.CardsView.Count(MillsOnUntap));
        var own = Turns(self);
        return Library(self) <= Each(self) || own < UntapMillHorizon
            && ContextOpponents.Of(ctx.AllPlayers, self).All(opponent => opponent.HasLost || Turns(opponent) > own);

        int Each(Player player) => player.Zones.Battlefield.CardsView.Count * watchers + NextDrawStep;
        int Turns(Player player) => Library(player) / Each(player);
    }

    private static bool MillsOnUntap(ICard card)
    {
        foreach (var ability in card.Abilities)
            if (ability is TriggeredAbility
                {
                    Definition:
                    {
                        When: TriggerDef.BecomesTapped { Untapped: true, Attached: null, PrintedReference: null },
                        Effect: EffectDef.Mill { Who: Drawers.ObjectController },
                    },
                })
                return true;
        return false;
    }

    private static UpkeepDraw[] NewUpkeepDraws(GameContext ctx, Player self, ICard card) =>
        [.. UpkeepOf(ctx, self, card, entering: true).Where(draw => draw.Draws(self) > 0)];

    private static IEnumerable<DrawWatch> WatchesOf(GameContext ctx, Player controller, ICard source, bool entering)
    {
        foreach (var ability in source.Abilities)
            if (ability is TriggeredAbility { Definition: { Optional: false, Targets.Count: 0, FunctionsIn: ZoneType.Battlefield,
                    When: TriggerDef.PlayerDraws { Nth: null } when } frame, OptionalPrompt: null } trigger
                && trigger.IsActiveFace() && trigger.CanBePutOnStack())
                yield return new DrawWatch(new LibraryTakeProbe(controller, source, 0, ctx, []) { Entering = entering },
                    when.Who, frame.Effect);
    }

    private static IEnumerable<UpkeepDraw> UpkeepOf(GameContext ctx, Player controller, ICard source, bool entering)
    {
        foreach (var ability in source.Abilities)
            if (ability is TriggeredAbility { Definition: { Optional: false, Targets.Count: 0,
                    FunctionsIn: ZoneType.Battlefield } frame, OptionalPrompt: null } trigger
                && frame.When is TriggerDef.YourStep { Step: StepStateType.Upkeep } or TriggerDef.EachUpkeep
                && trigger.IsActiveFace() && trigger.CanBePutOnStack())
                yield return new UpkeepDraw(new LibraryTakeProbe(controller, source, 0, ctx, [], DrawsOnly: true)
                {
                    Entering = entering,
                }, trigger, frame.Effect, frame.When is TriggerDef.EachUpkeep);
    }

    // An accepted instruction, or the combat damage that precedes its waiting triggers.
    private readonly record struct ForecastDraw(LibraryTakeProbe Probe, EffectDef Effect);
    private readonly record struct ForecastStep(ForecastDraw? Draw = null, IReadOnlyList<CombatDamageDealtEvent>? Hits = null);
    private enum DrawOutcome { Survives, Wins, NextDrawLoss, ImmediateLoss }

    public static bool? AnswerDrawPayment(GameContext? context, PaymentOffer offer)
    {
        if (offer.ConditionalEffect is not { } paid || (context ?? paid.Probe.Game) is not { } ctx) return null;
        var self = offer.Payer;
        if (Library(self) >= UpkeepForecastLimit || Saved(self)
            || paid.Effect.CardsTakenFromLibrary(paid.Probe, self) == 0) return null;
        // CR 704.5a: a price that takes the last life loses before the drawn card can matter.
        if (LifePayment.IsLethal(self, offer.OtherCosts.OfType<PayLifeCost>().Sum(cost => cost.Amount))) return false;

        var cards = Library(self) - Pending(ctx, self, null);
        var after = Forecast(ctx, self, null, [], cards, [new ForecastStep(new(paid.Probe, paid.Effect))]);
        if (after == DrawOutcome.Wins) return true;
        bool? alreadyLoses = null;
        return RisksLoss(ctx, self, cards, after, ref alreadyLoses) ? false : null;
    }

    // The bot can keep looking for an answer when declining already loses by its next draw.
    private static bool RisksLoss(GameContext ctx, Player self, int remaining, DrawOutcome after, ref bool? alreadyLoses) =>
        after == DrawOutcome.ImmediateLoss || (after == DrawOutcome.NextDrawLoss
            && !(alreadyLoses ??= Forecast(ctx, self, null, [], remaining, []) == DrawOutcome.NextDrawLoss));

    // CR 503.1, 504.1, 603.3b, 704.5b. Follow the visible commitments through our next draw step. Each upkeep
    // trigger resolves separately, so it can win before the next trigger or normal draw has a chance to deck us.
    private static bool ReachesNextDraw(GameContext ctx, Player self, ICard? casting, IReadOnlyList<UpkeepDraw> added,
        int remaining) => Forecast(ctx, self, casting, added, remaining) is DrawOutcome.Survives or DrawOutcome.Wins;

    private static DrawOutcome Forecast(GameContext ctx, Player self, ICard? casting, IReadOnlyList<UpkeepDraw> added,
        int remaining, IReadOnlyList<ForecastStep>? opening = null)
    {
        if (remaining < 0) return DrawOutcome.ImmediateLoss;
        // In our upkeep its triggers have already fired. Pending has accounted for those still on the stack.
        var ownUpkeep = ReferenceEquals(ctx.ActivePlayer, self) && ctx.CurrentPhase is StepStateType.Upkeep;
        if (ownUpkeep && opening is null)
            return remaining >= NormalDraw(self, ctx.TurnNumber == 1) ? DrawOutcome.Survives : DrawOutcome.NextDrawLoss;

        var cards = ctx.AllPlayers.ToDictionary(p => p, p => p.HasLost ? -1 : Library(p));
        cards[self] = remaining;
        var opponents = ContextOpponents.Of(ctx.AllPlayers, self).ToArray();
        bool Won() => opponents.Length > 0 && opponents.All(p => cards[p] < 0);

        var standing = ctx.AllPlayers.Where(p => !p.HasLost).SelectMany(p =>
            p.Zones.Battlefield.CardsView.Select(source => (Controller: source.Controller ?? p, Source: source))).ToArray();
        var draws = ownUpkeep ? [] :
            added.Concat(standing.SelectMany(s => UpkeepOf(ctx, s.Controller, s.Source, entering: false))).ToArray();
        if (draws.Length == 0 && opening is null)
            return remaining >= NormalDraw(self) ? DrawOutcome.Survives : DrawOutcome.NextDrawLoss;
        var watches = (added.Count == 0 || casting is null ? [] : WatchesOf(ctx, self, casting, entering: true))
            .Concat(standing.SelectMany(s => WatchesOf(ctx, s.Controller, s.Source, entering: false))).ToArray();
        var lives = ctx.AllPlayers.ToDictionary(p => p, p => p.LifeTotal);
        var poison = ctx.AllPlayers.ToDictionary(p => p, p => p.PoisonCounters);

        void CheckLives()
        {
            foreach (var player in ctx.AllPlayers)
                if (lives[player] <= 0 || poison[player] >= 10) cards[player] = -1;
        }

        // An empty library loses at once (CR 704.5b). What watches the draws resolves after that and before the next upkeep
        // trigger (CR 117.5, 603.3), and its last life lost loses too (CR 704.5a).
        void Draw(IEnumerable<(Player Drawer, int Cards)> drawn)
        {
            var made = drawn.Where(d => d.Cards > 0 && cards[d.Drawer] >= 0).ToArray();
            foreach (var (drawer, count) in made)
                if (!Saved(drawer)) cards[drawer] -= count;
            CheckLives();
            if (cards[self] < 0 || watches.Length == 0 || Won()) return;
            foreach (var (drawer, count) in made)
                foreach (var watch in watches)
                {
                    if (cards[watch.Probe.Controller] < 0) continue;
                    foreach (var player in ctx.AllPlayers) lives[player] += count * watch.LifeChange(drawer, player);
                }
            CheckLives();
        }

        if (opening is not null)
            foreach (var step in opening)
            {
                if (step.Hits is { } hits)
                {
                    foreach (var hit in hits)
                    {
                        var defender = hit.TargetPlayer!;
                        if (cards[defender] < 0) continue;
                        var harm = HarmOfHit(hit);
                        lives[defender] -= harm.Life;
                        poison[defender] += harm.Poison;
                    }
                    CheckLives();
                }
                if (step.Draw is { } draw && cards[draw.Probe.Controller] >= 0)
                {
                    foreach (var player in ctx.AllPlayers)
                        lives[player] += draw.Effect.LifeChange(draw.Probe, player);
                    Draw(ctx.AllPlayers.Select(player => (player, draw.Effect.CardsTakenFromLibrary(draw.Probe, player))));
                }
                if (cards[self] < 0) return DrawOutcome.ImmediateLoss;
                if (Won()) return DrawOutcome.Wins;
            }

        if (ctx.CurrentPhase is StepStateType.Upkeep)
        {
            Draw([(ctx.ActivePlayer, NormalDraw(ctx.ActivePlayer, ctx.TurnNumber == 1))]);
            if (ownUpkeep && cards[self] >= 0 && !Won()) return DrawOutcome.Survives;
        }
        if (cards[self] < 0) return DrawOutcome.NextDrawLoss;
        if (Won()) return DrawOutcome.Wins;

        var turns = ApnapOrdering.Players(ctx.AllPlayers, ctx.ActivePlayer);
        foreach (var active in turns.Where(p => !ReferenceEquals(p, ctx.ActivePlayer)).Append(ctx.ActivePlayer))
        {
            if (cards[active] < 0) continue;
            // Use the bot's trigger priorities within each seat and reverse APNAP for resolution.
            var firing = draws.Where(draw => draw.EachUpkeep || ReferenceEquals(draw.Probe.Controller, active))
                .OrderBy(d => TriggerOrderPolicy.ScoreTrigger(d.Trigger))
                .ThenBy(d => d.Probe.Entering)
                .ThenBy(d => d.Trigger.Timestamp);
            foreach (var draw in ApnapOrdering.By(firing, d => d.Probe.Controller, turns, active).Reverse())
            {
                if (cards[draw.Probe.Controller] < 0) continue;
                Draw(turns.Select(player => (player, draw.Draws(player))));
                if (cards[self] < 0) return DrawOutcome.NextDrawLoss;
                if (Won()) return DrawOutcome.Wins;
            }

            Draw([(active, NormalDraw(active))]);
            if (cards[self] < 0) return DrawOutcome.NextDrawLoss;
            if (Won()) return DrawOutcome.Wins;
            if (ReferenceEquals(active, self)) return DrawOutcome.Survives;
        }
        return DrawOutcome.Survives;
    }

    // Each event is one strike, even when damage was doubled (CR 702.4, 702.164).
    private static OpponentThreat.Harm HarmOfHit(CombatDamageDealtEvent hit)
    {
        var toxic = CombatAbilities.GetToxic(hit.Source);
        return CombatAbilities.DealsPlayerDamageAsPoison(hit.Source) ? new(0, hit.Amount + toxic) : new(hit.Amount, toxic);
    }

    // CR 103.8a, 614.10a. The same standing skips the turn driver reads before it starts a draw step.
    private static int NormalDraw(Player player, bool firstTurn = false) =>
        (firstTurn && player.Game?.Start.StartingPlayerSkipsFirstDraw == true) || SkipDrawRegistry.ShouldSkipDraw(player)
            ? 0 : NextDrawStep;
}

using Majik.Bot.Heuristic;
using Majik.Core.Abilities;
using Majik.Core.CardData;
using Majik.Core.Cards;
using Majik.Core.Definitions;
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

    // CR 503.1, 504.1, 603.3b, 704.5b. Follow the visible commitments through our next draw step. Each upkeep
    // trigger resolves separately, so it can win before the next trigger or normal draw has a chance to deck us.
    private static bool ReachesNextDraw(GameContext ctx, Player self, ICard casting, IReadOnlyList<UpkeepDraw> added,
        int remaining)
    {
        if (remaining < 0) return false;
        // At priority in our upkeep, the step has already started. Pending has accounted for its triggers.
        if (ReferenceEquals(ctx.ActivePlayer, self) && ctx.CurrentPhase is StepStateType.Upkeep)
            return remaining >= NormalDraw(self, ctx.TurnNumber == 1);

        var cards = ctx.AllPlayers.ToDictionary(p => p, p => p.HasLost ? -1 : Library(p));
        cards[self] = remaining;
        var opponents = ContextOpponents.Of(ctx.AllPlayers, self).ToArray();
        bool Won() => opponents.Length > 0 && opponents.All(p => cards[p] < 0);

        var standing = ctx.AllPlayers.Where(p => !p.HasLost).SelectMany(p =>
            p.Zones.Battlefield.CardsView.Select(source => (Controller: source.Controller ?? p, Source: source))).ToArray();
        var draws = added.Concat(standing.SelectMany(s => UpkeepOf(ctx, s.Controller, s.Source, entering: false))).ToArray();
        if (draws.Length == 0) return remaining >= NormalDraw(self);
        var watches = (added.Count == 0 ? [] : WatchesOf(ctx, self, casting, entering: true))
            .Concat(standing.SelectMany(s => WatchesOf(ctx, s.Controller, s.Source, entering: false))).ToArray();
        var lives = ctx.AllPlayers.ToDictionary(p => p, p => p.LifeTotal);

        // An empty library loses at once (CR 704.5b). What watches the draws resolves after that and before the next upkeep
        // trigger (CR 117.5, 603.3), and its last life lost loses too (CR 704.5a).
        void Draw(IEnumerable<(Player Drawer, int Cards)> drawn)
        {
            var made = drawn.Where(d => d.Cards > 0 && cards[d.Drawer] >= 0).ToArray();
            foreach (var (drawer, count) in made)
                if (!Saved(drawer)) cards[drawer] -= count;
            if (watches.Length == 0 || Won()) return;
            foreach (var (drawer, count) in made)
                foreach (var watch in watches)
                {
                    if (cards[watch.Probe.Controller] < 0) continue;
                    foreach (var player in ctx.AllPlayers) lives[player] += count * watch.LifeChange(drawer, player);
                }
            foreach (var player in ctx.AllPlayers)
                if (lives[player] <= 0) cards[player] = -1;
        }

        if (ctx.CurrentPhase is StepStateType.Upkeep)
            Draw([(ctx.ActivePlayer, NormalDraw(ctx.ActivePlayer, ctx.TurnNumber == 1))]);
        if (cards[self] < 0) return false;
        if (Won()) return true;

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
                if (cards[self] < 0) return false;
                if (Won()) return true;
            }

            Draw([(active, NormalDraw(active))]);
            if (cards[self] < 0) return false;
            if (ReferenceEquals(active, self) || Won()) return true;
        }
        return true;
    }

    // CR 103.8a, 614.10a. The same standing skips the turn driver reads before it starts a draw step.
    private static int NormalDraw(Player player, bool firstTurn = false) =>
        (firstTurn && player.Game?.Start.StartingPlayerSkipsFirstDraw == true) || SkipDrawRegistry.ShouldSkipDraw(player)
            ? 0 : NextDrawStep;
}

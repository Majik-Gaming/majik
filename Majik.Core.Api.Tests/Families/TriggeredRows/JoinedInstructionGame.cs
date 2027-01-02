using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Counters;
using Majik.Core.Events;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.StateMachine;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

/// <summary>Two instructions of one sentence or two, done in printed order (CR 608.2c): draws, life gained and lost, and one
/// step with a target before or after them.
/// The numbers are written out beside each wording and read by nothing of the engine.</summary>
internal sealed class JoinedInstructionGame : TriggerInstructionGame
{
    private static readonly Dictionary<string, (int Draws, int Yours, int Theirs)> Wordings = new(StringComparer.Ordinal)
    {
        ["you draw a card and you lose 1 life"] = (1, -1, 0),
        ["you draw a card and lose 1 life"] = (1, -1, 0),
        ["draw two cards, then you lose 2 life"] = (2, -2, 0),
        ["you lose 1 life and draw a card"] = (1, -1, 0),
        ["you gain 1 life and draw a card"] = (1, 1, 0),
        ["each opponent loses 1 life and you draw a card"] = (1, 0, -1),
        ["draw a card. You gain 2 life"] = (1, 2, 0),
        ["you gain 2 life, and each opponent loses 2 life"] = (0, 2, -2),
        ["each opponent loses 1 life and you gain 1 life"] = (0, 1, -1),
        ["destroy target artifact and you gain 2 life"] = (0, 2, 0),
        ["destroy up to one target creature. You gain 1 life"] = (0, 1, 0),
        ["draw a card, then destroy another target artifact"] = (1, 0, 0),
        ["create a 1/1 red Elemental creature token and you gain 1 life"] = (0, 1, 0),
    };

    // Steps that change more than a hand and a life total: the cards drawn, discarded, milled and surveilled into the
    // graveyard, the life gained, the tokens made and the looks at the top of the library.
    private sealed record Change(int Draws = 0, int Discards = 0, int Mills = 0, int Gains = 0, int Surveils = 0,
        string? Token = null, int Tokens = 0, string Looks = "", int Lands = 0);

    private const string DrawHitThenDiscard = "draw that many cards, then discard a card";

    private const string GroupPump = "Klingons and Warriors you control get +2/+2 until end of turn";
    private const string DrawThenPump = "draw a card, then " + GroupPump;
    internal static bool OnlyController(string words) => words is
        "you draw a card and you lose 1 life" or "you draw a card and lose 1 life"
        or "draw two cards, then you lose 2 life" or "you lose 1 life and draw a card"
        or "scry 2, then draw a card" or "draw a card, then discard a card"
        or "draw two cards, then discard three cards" or "discard a card, then draw two cards";
    private static readonly string[] SeatChanges =
        ["target player loses 1 life and you gain 1 life", "target opponent loses 2 life and you gain 2 life",
            "~ deals 1 damage to you and you draw a card", "~ deals 1 damage to each opponent and you gain 1 life",
            "target opponent draws a card and you draw three cards"];

    private static readonly Dictionary<string, Change> Steps = new(StringComparer.Ordinal)
    {
        ["draw a card, then discard a card"] = new(Draws: 1, Discards: 1),
        [DrawThenPump] = new(Draws: 1),
        ["draw two cards, then discard three cards"] = new(Draws: 2, Discards: 3),
        ["discard a card, then draw two cards"] = new(Draws: 2, Discards: 1),
        ["you gain 2 life and mill two cards"] = new(Gains: 2, Mills: 2),
        ["mill two cards, then draw a card"] = new(Draws: 1, Mills: 2),
        ["scry 2, then draw a card"] = new(Draws: 1, Looks: "scry 2"),
        ["you gain 1 life and surveil 1"] = new(Gains: 1, Surveils: 1, Looks: "surveil 1"),
        ["scry 1 and create a Treasure token"] = new(Token: "Treasure", Tokens: 1, Looks: "scry 1"),
        ["create two Treasure tokens. Draw a card"] = new(Draws: 1, Token: "Treasure", Tokens: 2),
        ["draw a card, then you may put a land card from your hand onto the battlefield tapped"] = new(Draws: 1, Lands: 1),
    };

    private readonly PerGame<Permanent[]> _victims = new();
    private readonly PerGame<ICard> _graveyardTargets = new();
    private readonly PerGame<Permanent> _stunTargets = new();
    private const string SuspectAndToken = "suspect it. Create a 2/2 white and blue Detective creature token";
    private const string LifeAndSuspect = "you gain 3 life and suspect up to one target creature an opponent controls";
    private const string TapAndGoad = "tap target creature an opponent controls. Goad it";
    private const string TapAndGoadOptional = "tap up to one target creature and goad it";
    private readonly PerGame<Permanent> _designated = new();
    private const string UntapThenSize = "untap another target creature you control. Until end of turn, that creature has base power and toughness ";
    private const string CounterAndGoad = "put a +1/+1 counter on target creature and goad it";

    internal static bool Designation(string words) => words is SuspectAndToken or LifeAndSuspect or TapAndGoad or TapAndGoadOptional or CounterAndGoad;
    private const string TapAndStun = "tap up to one target artifact or creature. Put a stun counter on it";
    private readonly GainControlInstructionGame _control = new();
    private readonly TurnChangeGroupInstructionGame _group = new();
    private readonly PhaseOutInstructionGame _phasing = new();
    private readonly UpToGoadInstructionGame _goading = new();

    internal override string Id => "joined";

    internal bool UsesOnlyController(string words) => JoinedInstructionObservation.Read(words) is { ControllerOnly: true };

    internal override string? Excludes(TriggerEventGame at, string head, string words)
    {
        if (words is DrawThenPhase && at is PlayerDrawsEventGame && PlayerDrawsEventGame.DrawAgain(head) is { } again) return again;
        if (words is Unblockable or LifeGain or SourcePowerDamage or DrawThenPhase or GoadThenPhase) return at.CannotChangeSource;
        if (words == LifeThenReturn && head != AttachedCombatDamageEventGame.Equipped)
            return "CR 301.5f, 608.2b–d: this joined choice is proved for an equipped creature's hit.";
        if (words == ThatPlayerAndYou) return at.NoNamedPlayer(head);
        if (at is PlayerDrawsEventGame
            && (Wordings.TryGetValue(words, out var change) && change.Draws > 0
                || Steps.TryGetValue(words, out var step) && step.Draws > 0
                || SeatChanges.Contains(words) && words.Contains(" draw", StringComparison.Ordinal)))
            return PlayerDrawsEventGame.DrawAgain(head, drawsForOtherPlayers: SeatChanges.Contains(words)
                && JoinedInstructionObservation.Read(words) is { DrawsForOtherPlayers: true });
        return at is WatchedEntryEventGame && words.Contains(" creature token", StringComparison.Ordinal)
            ? WatchedEntryEventGame.TokenEntersAgain(head) : null;
    }

    private const string Counter = "put a +1/+1 counter on this creature";
    private const string Unblockable = Counter + ". It can't be blocked this turn";
    private const string LifeGain = Counter + " and you gain 1 life";
    private const string CounterThenLife = Counter + " and you gain ";
    private const string HitCounter = "put a +1/+1 counter on that creature";
    private const string Blood = "create a Blood token";
    internal const string CounterThenDraw = Counter + " and draw a card";
    private const string SourcePowerDamage = Counter + ", then it deals damage equal to its power to target opponent";

    internal const string LifeThenReturn = "you gain 3 life " + AttachedHitLifeReturnEffectGame.Return;

    private const string ThatPlayerAndYou = "that player loses 1 life and you gain 2 life";
    private const string TapAndCrown = "tap enchanted creature and you become the monarch";
    internal const string InitiativeAndTreasure = "you take the initiative and create a Treasure token";

    // CR 608.2c, 702.26b: the source is there for every step before it phases out, and for none after.
    private const string DrawThenPhase = "draw a card. This creature phases out";
    private const string LifeAndPhase = "you gain 1 life and " + PhaseOutInstructionGame.Optional;
    private const string GoadOne = "goad up to one target creature you don't control";
    private const string GoadThenPhase = GoadOne + " and " + Counter + ". This creature phases out";

    internal override IReadOnlyList<string> Words => [DrawThenPhase, LifeAndPhase, GoadThenPhase, .. Wordings.Keys, .. Steps.Keys,
        .. SeatChanges, Unblockable, LifeGain, LifeThenReturn, TapAndCrown, ThatPlayerAndYou, SourcePowerDamage,
        GainControlInstructionGame.BorrowAndReady];

    internal override IEnumerable<string> HeadsFor(TriggerEventGame at, string words) =>
        words == GainControlInstructionGame.BorrowAndReady
            ? at is SelfEntryEventGame ? ["When this creature enters"] : []
            : base.HeadsFor(at, words);

    internal override bool Hosted(string words) => words == TapAndCrown;

    private static JoinedInstructionObservation? SeatChange(string words) =>
        JoinedInstructionObservation.Read(words) is { SeatChangesOnly: true } printed
        && (SeatChanges.Contains(words) || printed.TargetsPlayer) ? printed : null;

    internal override void Arrange(TestGame game, Player you, Permanent source, string head, string words)
    {
        if (InstructionLifeResultGame.Reads(words))
        {
            InstructionLifeResultGame.Arrange(game, you, words);
            return;
        }
        if (words.StartsWith(UntapThenSize, StringComparison.Ordinal))
        {
            var target = _designated[game] = (Permanent)game.Place(you, "Grizzly Bears");
            var theirs = game.Place(Opponents(game, you)[^1], "Grizzly Bears");
            game.Script(you).QueuePriorityAt(StepStateType.BeginningOfCombat, _ =>
            {
                target.Tap();
                return PriorityAction.Pass;
            });
            game.Script(you).OtherTargets = request =>
            {
                Assert.Equal((1, 1), (request.MinTargets, request.MaxTargets));
                Assert.Contains(target, request.LegalCandidates);
                Assert.DoesNotContain(source, request.LegalCandidates);
                Assert.DoesNotContain(theirs, request.LegalCandidates);
                return [target];
            };
            return;
        }
        if (GainControlInstructionGame.Reads(words))
        {
            _control.Arrange(game, you, source, head, words);
            return;
        }
        if (JoinedInstructionObservation.Read(words) is { Discards: true } discard)
        {
            DiscardInstructionGame.FillHands(game);
            foreach (var player in game.Players)
                for (var i = 0; i < 14; i++) game.Place(player, "Island", ZoneType.Library);
            if (discard.TargetsPlayer)
                for (var i = 0; i < 8; i++) game.Script(you).QueueTargets([InstructionGame.Opponent(game, you)]);
            return;
        }
        if (JoinedInstructionObservation.Read(words) is { ChecksCounterThreshold: true })
        {
            using var scope = game.Game.EnterScope();
            source.Counters.Add(CounterType.Quest, 2);
        }
        if (words is LifeAndSuspect or TapAndGoad or TapAndGoadOptional or CounterAndGoad)
        {
            var foe = Opponents(game, you)[^1];
            var target = TriggerEventGame.Creature(game, foe);
            var yours = TriggerEventGame.Creature(game, you);
            _designated[game] = target;
            game.Script(you).OtherTargets = request =>
            {
                Assert.Equal((words is LifeAndSuspect or TapAndGoadOptional ? 0 : 1, 1), (request.MinTargets, request.MaxTargets));
                Assert.Contains(target, request.LegalCandidates);
                Assert.Equal(words is TapAndGoadOptional or CounterAndGoad, request.LegalCandidates.Contains(yours));
                return [target];
            };
            return;
        }
        if (words == TapAndStun)
        {
            var foe = Opponents(game, you)[0];
            var tapped = (Permanent)game.Place(foe, "Mind Stone");
            tapped.Tap();
            var creature = TriggerEventGame.Creature(game, foe);
            var land = game.Place(foe, "Forest");
            _stunTargets[game] = tapped;
            game.Script(you).OtherTargets = request =>
            {
                Assert.Equal((0, 1), (request.MinTargets, request.MaxTargets));
                Assert.Contains(tapped, request.LegalCandidates);
                Assert.Contains(creature, request.LegalCandidates);
                Assert.DoesNotContain(land, request.LegalCandidates);
                return [tapped];
            };
            return;
        }
        if (JoinedInstructionObservation.Read(words) is { GraveyardTarget: "card" or "artifact" } graveyard)
        {
            var target = game.Place(Opponents(game, you)[0], graveyard.GraveyardTarget == "artifact" ? "Mind Stone" : "Grizzly Bears",
                ZoneType.Graveyard);
            _graveyardTargets[game] = target;
            game.Script(you).QueueTargets([target]);
        }
        if (words == InitiativeAndTreasure)
        {
            DungeonGameBoard.Arrange(game);
            return;
        }
        if (SeatChange(words) is { } seatChanges)
        {
            if (seatChanges.TargetsPlayer)
                for (var i = 0; i < 8; i++) game.Script(you).QueueTargets([InstructionGame.Opponent(game, you)]);
            return;
        }
        if (words is DrawThenPhase or LifeAndPhase or GoadThenPhase)
        {
            _phasing.Arrange(game, you, source, head, words == LifeAndPhase ? PhaseOutInstructionGame.Optional : PhaseOutInstructionGame.Self);
            if (words == GoadThenPhase) _goading.Arrange(game, you, source, head, GoadOne);
            return;
        }
        if (words == SourcePowerDamage)
        {
            var foe = game.Players.Last(seat => seat != you);
            for (var i = 0; i < 4; i++) game.Script(you).QueueTargets([foe]);
            return;
        }
        if (words == LifeThenReturn)
        {
            var creature = game.Place(you, "Grizzly Bears", ZoneType.Graveyard);
            game.Script(you).QueueTargets([creature]);
            game.Script(you).QueueYesNo(true);
            return;
        }
        if (JoinedInstructionObservation.Read(words) is { AddsTargetCreatureCountersThenCreatesTokens: true })
        {
            var target = (Permanent)game.Place(you, "Grizzly Bears");
            _victims[game] = [target];
            for (var i = 0; i < 8; i++) game.Script(you).QueueTargets([target]);
            return;
        }
        if (words == ThatPlayerAndYou) return;
        // A card to discard before anything is drawn.
        if (words.StartsWith("discard ", StringComparison.Ordinal)) game.Place(you, "Island", ZoneType.Hand);
        // A land for each trigger to put from the hand, and no more than the events make.
        if (words.Contains("put a land card", StringComparison.Ordinal))
            for (var i = 0; i < 3; i++) game.Place(you, "Forest", ZoneType.Hand);
        if (words == DrawThenPump)
            _group.Arrange(game, you, source, head, GroupPump);
        _victims[game] = words.Contains("destroy ", StringComparison.Ordinal)
            ? DestroyTargetInstructionGame.Victims(game, you, head, words) : [];
    }

    internal override Action<int> WatchFor(TriggerEventGame at, TestGame game, Player you, Permanent source,
        string head, string words)
    {
        if (JoinedInstructionObservation.Read(words) is { Discards: true } discard)
            return discard.WatchFirings(game, you, source, MillInstructionGame.EventRecipient(game, you, head));
        if (JoinedInstructionObservation.Read(words) is { WatchesOrderedHitSteps: true } joined
            && !Wordings.ContainsKey(words) && !Steps.ContainsKey(words) && words != CounterThenDraw)
            return ObserveJoined(game, you, source, joined);
        if (words != HitCounter + " and " + Blood) return Watch(game, you, source, words);
        var counter = new SourceCountersInstructionGame().WatchFor(at, game, you, source, head, HitCounter);
        var blood = new PredefinedTokensInstructionGame().Watch(game, you, source, Blood);
        return times =>
        {
            counter(times);
            blood(times);
        };
    }

    internal override Action<int> Watch(TestGame game, Player you, Permanent source, string words)
    {
        if (InstructionLifeResultGame.Reads(words)) return InstructionLifeResultGame.Watch(game, you, words);
        if (words.StartsWith(UntapThenSize, StringComparison.Ordinal))
        {
            var target = _designated[game];
            var size = InstructionGame.WatchBaseSize(target, words);
            return times =>
            {
                Assert.Equal(times == 0, target.IsTapped);
                size(times);
            };
        }
        if (GainControlInstructionGame.Reads(words)) return _control.Watch(game, you, source, words);
        if (words == SuspectAndToken)
        {
            var detective = TriggeredCreatureToken.Read("c" + words[(words.IndexOf(". ", StringComparison.Ordinal) + 3)..])!;
            var before = DeathTokenBatchEffectGame.Tokens(game).ToHashSet();
            var multiplier = TokenAndCounterMultiplier(you);
            return times =>
            {
                Assert.Equal(times > 0 && source.IsPresentOnBattlefield, source.IsSuspected);
                detective.Compare(you, DeathTokenBatchEffectGame.Tokens(game).Where(created => !before.Contains(created)),
                    times * multiplier);
            };
        }
        if (words is LifeAndSuspect or TapAndGoad or TapAndGoadOptional or CounterAndGoad)
        {
            var target = _designated[game];
            var life = you.LifeTotal;
            var initialCounters = target.Counters.Count(CounterType.PlusOnePlusOne);
            var priorChoices = game.Script(you).TargetRequestsSeen.Count;
            var multiplier = TokenAndCounterMultiplier(target.Controller!);
            return times =>
            {
                if (words == LifeAndSuspect)
                {
                    Assert.Equal(life + 3 * times, you.LifeTotal);
                    Assert.Equal(times > 0, target.IsSuspected);
                }
                else
                {
                    if (words is TapAndGoad or TapAndGoadOptional)
                    {
                        Assert.Equal(times, game.Script(you).TargetRequestsSeen.Count - priorChoices);
                        Assert.Equal(times > 0, target.IsTapped);
                    }
                    else Assert.Equal(initialCounters + times * multiplier, target.Counters.Count(CounterType.PlusOnePlusOne));
                    Assert.Equal(times > 0, game.Game.IsGoadedBy(you, target));
                }
            };
        }
        if (words == TapAndStun)
        {
            var target = _stunTargets[game];
            var before = target.Counters.Count(CounterType.Stun);
            return times =>
            {
                // CR 122.1d: an already tapped permanent can still receive a stun counter.
                Assert.True(target.IsTapped);
                Assert.Equal(before + times, target.Counters.Count(CounterType.Stun));
            };
        }
        if (words == InitiativeAndTreasure)
        {
            var takes = game.Record<InitiativeTakenEvent>();
            var treasure = WatchSteps(game, you, new(Token: "Treasure", Tokens: TokenAndCounterMultiplier(you)));
            return times =>
            {
                Assert.Equal(times, takes.Count(take => take.Taker == you));
                treasure(times);
            };
        }
        var creation = words.IndexOf(" and create ", StringComparison.Ordinal);
        if (creation >= 0 && words.StartsWith("you gain ", StringComparison.Ordinal)
            && TriggeredCreatureToken.Read(words[(creation + " and ".Length)..]) is { } token)
        {
            var life = new InstructionGame(words[..creation]).Watch(game, you, source, null);
            var before = DeathTokenBatchEffectGame.Tokens(game).ToHashSet();
            var multiplier = TokenAndCounterMultiplier(you);
            return times =>
            {
                life(times);
                token.Compare(you, DeathTokenBatchEffectGame.Tokens(game).Where(created => !before.Contains(created)),
                    times * token.Count * multiplier);
            };
        }
        if (SeatChange(words) is { } expected)
        {
            var foe = InstructionGame.Opponent(game, you);
            var seats = Snapshot.Of(game);
            return times =>
            {
                for (var seat = 0; seat < game.Players.Count; seat++)
                {
                    var player = game.Players[seat];
                    var delta = expected.SeatDelta(game, you, player, foe);
                    Assert.Equal(seats[seat].Life + times * delta.Life, player.LifeTotal);
                    Assert.Equal(seats[seat].Hand.Count + times * delta.Draws, player.Zones.Hand.Count);
                }
            };
        }
        if (JoinedInstructionObservation.Read(words) is { AddsTargetCreatureCountersThenCreatesTokens: true } counters)
        {
            var multiplier = TokenAndCounterMultiplier(you);
            return counters.WatchFirings(game, you, source, Assert.Single(_victims[game]), multiplier, multiplier);
        }
        if (JoinedInstructionObservation.Read(words) is { AddsSourceCountersThenDamagesOpponents: true } damage)
            return damage.WatchFirings(game, you, source, target: null, counterMultiplier: TokenAndCounterMultiplier(you));

        if (words is DrawThenPhase or LifeAndPhase or GoadThenPhase)
        {
            var phased = _phasing.Watch(game, you, source, words == LifeAndPhase ? PhaseOutInstructionGame.Optional : PhaseOutInstructionGame.Self);
            var first = words == DrawThenPhase ? WatchSteps(game, you, new(Draws: 1))
                : words == LifeAndPhase ? WatchSteps(game, you, new(Gains: 1)) : _goading.Watch(game, you, source, GoadOne);
            // CR 702.26b: a source that is away does not trigger again, so only what had triggered before it left resolves.
            var before = game.Services.Stack.GetAll().Concat(game.Services.Triggers.WaitingOrDelayed)
                .OfType<Abilities.TriggeredAbility>().Count(firing => firing.Source == source);
            return times =>
            {
                first(words == DrawThenPhase ? Math.Clamp(before, Math.Min(times, 1), times) : times);
                phased(times);
                if (words == GoadThenPhase)
                    Assert.Equal(Math.Min(times, 1), source.Counters.Count(Core.Counters.CounterType.PlusOnePlusOne));
            };
        }

        if (words == CounterThenDraw)
        {
            var before = source.Counters.Count(Core.Counters.CounterType.PlusOnePlusOne);
            var adds = source.IsPresentOnBattlefield ? TokenAndCounterMultiplier(you) : 0;
            var countersWhenDrawn = new List<int>();
            game.Services.EventBus.Subscribe<CardDrawnEvent>(draw =>
            {
                if (draw.Player == you) countersWhenDrawn.Add(source.Counters.Count(Core.Counters.CounterType.PlusOnePlusOne));
            });
            return times => Assert.Equal(Enumerable.Range(1, times).Select(firing => before + firing * adds),
                countersWhenDrawn);
        }

        if (words == TapAndCrown)
        {
            var tapped = TapHostInstructionGame.Tapped(game, source);
            Assert.Null(game.Game.Monarch);
            return times =>
            {
                tapped(times);
                Assert.Same(times > 0 ? you : null, game.Game.Monarch);
            };
        }

        if (words == ThatPlayerAndYou)
        {
            var named = game.Players.Last(seat => seat != you);
            return Life(game, seat => seat == you ? 2 : seat == named ? -1 : 0);
        }

        if (words == SourcePowerDamage)
        {
            var foe = game.Players.Last(seat => seat != you);
            var life = foe.LifeTotal;
            var body = source.IsEffectivelyCreature() ? source.GetEffectivePower() : (int?)null;
            return times =>
            {
                var damage = body is { } power ? Enumerable.Range(1, times).Sum(i => Math.Max(0, power + i)) : 0;
                Assert.Equal(life - damage, foe.LifeTotal);
                Assert.Equal(times, source.Counters.Count(Core.Counters.CounterType.PlusOnePlusOne));
            };
        }

        if (words == LifeThenReturn)
        {
            var life = Life(game, seat => seat == you ? 3 : 0);
            var creature = Assert.Single(you.Zones.Graveyard.GetCards());
            return times =>
            {
                life(times);
                Assert.Equal(1, times);
                Assert.Contains(creature, you.Zones.Hand.GetCards());
            };
        }

        var lifeAfterCounter = words.StartsWith(CounterThenLife, StringComparison.Ordinal)
            && words.EndsWith(" life", StringComparison.Ordinal)
            && words.Length > CounterThenLife.Length + " life".Length
            && int.TryParse(words.AsSpan(CounterThenLife.Length, words.Length - CounterThenLife.Length - " life".Length),
                System.Globalization.CultureInfo.InvariantCulture, out var gained) ? gained : 0;
        if (words == Unblockable || lifeAfterCounter > 0)
        {
            var gain = Life(game, seat => seat == you ? lifeAfterCounter : 0);
            var before = source.Counters.Count(Core.Counters.CounterType.PlusOnePlusOne);
            var adds = source.IsPresentOnBattlefield ? TokenAndCounterMultiplier(you) : 0;
            return times =>
            {
                gain(times);
                Assert.Equal(before + times * adds, source.Counters.Count(Core.Counters.CounterType.PlusOnePlusOne));
                Assert.Equal(words == Unblockable && adds > 0 && times > 0,
                    game.Services.Effects.HasRestriction(source, Core.Effects.CombatRestriction.CannotBeBlocked));
            };
        }
        if (words == DrawHitThenDiscard) return WatchSteps(game, you, new(Discards: 1), capturedDraws: HitDamage(game, source));
        if (Steps.TryGetValue(words, out var change))
        {
            var watch = WatchSteps(game, you, change);
            if (words != DrawThenPump) return watch;
            var pump = _group.Watch(game, you, source, GroupPump);
            return times =>
            {
                watch(times);
                pump(times);
            };
        }
        if (!Wordings.TryGetValue(words, out var changeBySeat))
        {
            var observed = JoinedInstructionObservation.Read(words)
                ?? throw new InvalidOperationException($"No joined instruction game for '{words}'.");
            if (observed.WatchesOrderedHitSteps) return ObserveJoined(game, you, source, observed);
            _graveyardTargets.Remove(game, out var target);
            return observed.WatchFirings(game, you, source, target, tokenMultiplier: TokenAndCounterMultiplier(you));
        }
        var (draws, yours, theirs) = changeBySeat;
        var hands = game.Players.Select(seat => (seat, seat.Zones.Hand.GetCards().Count())).ToArray();
        var lives = Life(game, seat => seat == you ? yours : theirs);
        return times =>
        {
            foreach (var (seat, hand) in hands) Assert.Equal(hand + (seat == you ? times * draws : 0), seat.Zones.Hand.GetCards().Count());
            lives(times);
            DestroyTargetInstructionGame.Destroyed(_victims[game], _victims[game].Length == 0 ? 0 : times);
        };
    }

    private static Action<int> ObserveJoined(TestGame game, Player you, Permanent source, JoinedInstructionObservation joined)
    {
        var dealers = joined.DestroysDealer
            ? game.Services.Stack.GetAll().OfType<TriggeredAbility>().Reverse()
                .Where(firing => firing.Source == source).Select(firing => firing.TriggeringObject?.Card)
                .OfType<Permanent>().ToArray()
            : null;
        var multiplier = TokenAndCounterMultiplier(you);
        return joined.WatchFirings(game, you, source, target: null, multiplier, multiplier, dealers);
    }

    private static Action<int> WatchSteps(TestGame game, Player you, Change change, int capturedDraws = 0)
    {
        var looks = new List<string>();
        game.Services.EventBus.Subscribe<KeywordActionEvent>(e => looks.Add($"{e.Action.ToLowerInvariant()} {e.Amount}"));
        var seats = game.Players.Select(seat => (seat, Hand: seat.Zones.Hand.GetCards().Count(),
            Library: seat.Zones.Library.GetCards().Count())).ToArray();
        var lives = Life(game, seat => seat == you ? change.Gains : 0);
        int Tokens() => you.Zones.Battlefield.GetCards().Count(card =>
            card is Permanent { IsToken: true } && change.Token is { } name && card.Name.StartsWith(name, StringComparison.Ordinal));
        var tokens = Tokens();
        int TappedLands() => you.Zones.Battlefield.GetCards().Count(card => card is Permanent { IsTapped: true, Name: "Forest" });
        var lands = TappedLands();
        return times =>
        {
            foreach (var (seat, hand, library) in seats)
            {
                var yours = seat == you;
                var held = hand;
                if (yours && times > 0) held += capturedDraws;
                for (var time = 0; yours && time < times; time++)
                    held = Math.Max(0, held + change.Draws - change.Discards - change.Lands);
                Assert.Equal(held, seat.Zones.Hand.GetCards().Count());
                Assert.Equal(library - (yours && times > 0 ? capturedDraws + times * (change.Draws + change.Mills + change.Surveils) : 0),
                    seat.Zones.Library.GetCards().Count());
            }

            lives(times);
            Assert.Equal(tokens + times * change.Tokens, Tokens());
            Assert.Equal(lands + times * change.Lands, TappedLands());
            Assert.Equal(Enumerable.Repeat(change.Looks, change.Looks.Length == 0 ? 0 : times),
                looks.Where(look => look.StartsWith("scry ", StringComparison.Ordinal)
                    || look.StartsWith("surveil ", StringComparison.Ordinal)));
        };
    }
}

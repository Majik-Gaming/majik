using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.CardText.Families;
using Majik.Core.Counters;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Players;
using Majik.Core.Services;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

/// <summary>CR 608.2b, 611.2a–b, 514.2. The named permanent changes hands for the printed duration.</summary>
internal sealed class GainControlInstructionGame : TriggerInstructionGame
{
    internal const string Borrow = "gain control of target creature until end of turn";
    internal const string BorrowAndReady = Borrow + ", untap that creature, and it gains haste until end of turn";
    private const string Keep = "gain control of target creature";
    private const string WhileControlled = Keep + " for as long as you control this creature";
    internal const string Named = "gain control of that creature for as long as you control this creature";
    private const string GiveSelf = "target opponent gains control of it";
    private const string CastRecipient = "that player gains control of this creature";
    private const string Transfer = " control of ";
    private readonly PerGame<Permanent> _targets = new();

    internal override string Id => "gain-control";
    internal override IReadOnlyList<string> Words => [Keep, Borrow, WhileControlled, Named, GiveSelf, CastRecipient];

    internal override IEnumerable<string> HeadsFor(TriggerEventGame at, string words) =>
        words == Named ? at is SelfBecomesTargetEventGame ? [SelfBecomesTargetEventGame.OpposingCreature] : []
        : words == CastRecipient ? at is YourCastEventGame ? [YourCastEventGame.PlayerCastsArtifact] : []
        : at is SelfEntryEventGame ? ["When this creature enters"] : [];

    internal static bool Reads(string words) => words.Contains(GainControlRow.Prefix, StringComparison.OrdinalIgnoreCase)
        || words.Contains("gains control of ", StringComparison.OrdinalIgnoreCase);

    internal static bool TargetsObject(string words)
    {
        var at = words.IndexOf(Transfer, StringComparison.OrdinalIgnoreCase);
        return words.AsSpan(at + Transfer.Length).StartsWith("target ", StringComparison.OrdinalIgnoreCase)
            || words.AsSpan(0, at).Contains("untap target ", StringComparison.OrdinalIgnoreCase);
    }

    internal static bool TargetsPlayer(string words) =>
        words.Contains("target opponent gains control of ", StringComparison.OrdinalIgnoreCase)
        || words.Contains("target player gains control of ", StringComparison.OrdinalIgnoreCase);

    private static bool NamesSource(string words) => words[(words.IndexOf(Transfer, StringComparison.OrdinalIgnoreCase)
        + Transfer.Length)..].Split('.', ',')[0] is "it" or "~" or "this creature" or "this artifact";

    internal static Player Recipient(TestGame game, Player you, string words) =>
        TargetsPlayer(words) || words.Contains(CastRecipient, StringComparison.OrdinalIgnoreCase)
            ? Opponents(game, you)[^1] : you;

    internal static void QueuePlayer(TestGame game, Player you, string words)
    {
        if (!TargetsPlayer(words)) return;
        game.Script(you).QueueTargetChoice(request =>
        {
            var seats = words.Contains("target opponent gains", StringComparison.OrdinalIgnoreCase)
                ? Opponents(game, you) : game.Players;
            Assert.Equal(seats.Select(seat => seat.Id).Order(),
                request.LegalCandidates.OfType<Player>().Select(seat => seat.Id).Order());
            return [Recipient(game, you, words)];
        });
    }

    internal static Permanent PutTarget(TestGame game, Player you, string words)
    {
        var foe = Opponents(game, you)[^1];
        var name = words.Contains("target artifact", StringComparison.Ordinal)
            || words.Contains("target permanent", StringComparison.Ordinal) ? "Mind Stone"
            : words.Contains("target legendary", StringComparison.Ordinal) ? "Isamaru, Hound of Konda"
            : words.Contains("target Goat", StringComparison.Ordinal) ? "Mountain Goat"
            : words.Contains("target Sliver", StringComparison.Ordinal) ? "Striking Sliver"
            : words.Contains("target Vampire", StringComparison.Ordinal) ? "Vampire Nighthawk"
            : words.Contains("target Dragon", StringComparison.Ordinal) ? "Dragon Whelp"
            : words.Contains("target Thrull", StringComparison.Ordinal) ? "Basal Thrull"
            : "Grizzly Bears";
        var target = (Permanent)game.Place(words.Contains("you control", StringComparison.Ordinal)
            && TargetsPlayer(words) ? you : foe, name);
        if (words.Contains(" with a +1/+1 counter on it", StringComparison.Ordinal))
            CountersService.Add(target, CounterType.PlusOnePlusOne);
        target.Tap();
        return target;
    }

    internal override void Arrange(TestGame game, Player you, Permanent source, string head, string words)
    {
        QueuePlayer(game, you, words);
        if (!TargetsObject(words)) return;
        var target = PutTarget(game, you, words);
        _targets[game] = target;
        // CR 115.1, 608.2b: distinguish the printed cap from both a stricter and a looser target restriction.
        var capsPower = words.Contains("with power 2 or less", StringComparison.Ordinal);
        var foe = Opponents(game, you)[^1];
        var below = capsPower ? game.Place(foe, "Llanowar Elves") : null;
        var above = capsPower ? game.Place(foe, "Hill Giant") : null;
        game.Script(you).OtherTargets = request =>
        {
            Assert.Contains(target, request.LegalCandidates);
            if (below is not null) Assert.Contains(below, request.LegalCandidates);
            if (above is not null) Assert.DoesNotContain(above, request.LegalCandidates);
            if (words.Contains("another target ", StringComparison.Ordinal))
                Assert.DoesNotContain(source, request.LegalCandidates);
            return [target];
        };
    }

    internal override Action<int> Watch(TestGame game, Player you, Permanent source, string words) =>
        Observe(game, you, source, words, TargetsObject(words) ? _targets[game]
            : NamesSource(words) ? source : SelfBecomesTargetEventGame.Named(game, source));

    internal static Action<int> Observe(TestGame game, Player you, Permanent source, string words, Permanent target,
        bool testSourceDuration = false)
    {
        var before = target.Controller;
        var tapped = target.IsTapped;
        var untaps = words.Contains("untap ", StringComparison.OrdinalIgnoreCase);
        var firstUntap = words.StartsWith("untap ", StringComparison.OrdinalIgnoreCase);
        var controllerAtUntap = new List<Player?>();
        if (untaps)
            game.Services.EventBus.Subscribe<PermanentUntappedEvent>(untap =>
            {
                if (untap.Permanent == target) controllerAtUntap.Add(target.Controller);
            });
        var grantsHaste = words.Contains(" gains haste ", StringComparison.Ordinal)
            || words.Contains(" and haste until end of turn", StringComparison.Ordinal);
        var grantsLifelink = words.Contains(" gains lifelink ", StringComparison.Ordinal);
        var alreadyHasHaste = target.HasEffectiveKeyword("Haste");
        var alreadyHasLifelink = target.HasEffectiveKeyword("Lifelink");
        var grant = words[words.IndexOf(Transfer, StringComparison.OrdinalIgnoreCase)..].Split('.', ',')[0];
        var recipient = Recipient(game, you, words);
        var present = target.IsPresentOnBattlefield;
        var untilCleanup = grant.EndsWith(" until end of turn", StringComparison.Ordinal);
        var conditional = grant.Contains("for as long as ", StringComparison.Ordinal);
        var requiresControl = grant.Contains("as you control ", StringComparison.Ordinal);
        var requiresTapped = grant.EndsWith("remains tapped", StringComparison.Ordinal);
        var drain = words.Contains("opponent loses 2 life", StringComparison.Ordinal);
        var lives = game.Players.Select(seat => (Seat: seat, Life: seat.LifeTotal)).ToArray();
        return times =>
        {
            var condition = !conditional || source.IsPresentOnBattlefield
                && (!requiresControl || source.Controller == you) && (!requiresTapped || source.IsTapped);
            Assert.Same(times > 0 && condition && present ? recipient : before, target.Controller);
            Assert.Equal(tapped && !(times > 0 && untaps), target.IsTapped);
            if (untaps && tapped && times > 0)
                Assert.Same(firstUntap || !condition ? before : recipient, Assert.Single(controllerAtUntap));
            Assert.Equal(alreadyHasHaste || times > 0 && grantsHaste, target.HasEffectiveKeyword("Haste"));
            Assert.Equal(alreadyHasLifelink || times > 0 && grantsLifelink, target.HasEffectiveKeyword("Lifelink"));
            if (drain)
                foreach (var (seat, life) in lives)
                    Assert.Equal(life - (seat == you ? 0 : 2 * times), seat.LifeTotal);
            if (times == 0 || !(untilCleanup || testSourceDuration)) return;
            game.Services.Effects.ExpireEndOfTurn();
            Assert.Same(untilCleanup || !condition || !present ? before : recipient, target.Controller);
            Assert.Equal(alreadyHasHaste, target.HasEffectiveKeyword("Haste"));
            Assert.Equal(alreadyHasLifelink, target.HasEffectiveKeyword("Lifelink"));
            Assert.Equal(tapped && !untaps, target.IsTapped);

            if (!testSourceDuration || untilCleanup || !source.IsPresentOnBattlefield) return;
            if (requiresTapped) source.Untap();
            else if (requiresControl) source.ChangeController(before!);
            else game.Leave(source, Majik.Core.Zones.ZoneType.Exile);
            Assert.Same(conditional || !present ? before : recipient, target.Controller);
        };
    }
}

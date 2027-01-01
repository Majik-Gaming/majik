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
    private readonly PerGame<Permanent> _targets = new();

    internal override string Id => "gain-control";
    internal override IReadOnlyList<string> Words => [Keep, Borrow, WhileControlled, Named];

    internal override IEnumerable<string> HeadsFor(TriggerEventGame at, string words) =>
        words == Named ? at is SelfBecomesTargetEventGame ? [SelfBecomesTargetEventGame.OpposingCreature] : []
        : at is SelfEntryEventGame ? ["When this creature enters"] : [];

    internal static bool Reads(string words) => words.Contains(GainControlRow.Prefix, StringComparison.OrdinalIgnoreCase);

    private static bool Targets(string words) => words.Contains("target ", StringComparison.Ordinal);

    internal static Permanent PutTarget(TestGame game, Player you, string words)
    {
        var foe = Opponents(game, you)[^1];
        var name = words.Contains("target artifact", StringComparison.Ordinal) ? "Mind Stone"
            : words.Contains("target legendary", StringComparison.Ordinal) ? "Isamaru, Hound of Konda"
            : words.Contains("target Goat", StringComparison.Ordinal) ? "Mountain Goat"
            : words.Contains("target Sliver", StringComparison.Ordinal) ? "Metallic Sliver"
            : words.Contains("target Vampire", StringComparison.Ordinal) ? "Vampire Nighthawk"
            : words.Contains("target Dragon", StringComparison.Ordinal) ? "Dragon Whelp"
            : words.Contains("target Thrull", StringComparison.Ordinal) ? "Basal Thrull"
            : "Grizzly Bears";
        var target = (Permanent)game.Place(foe, name);
        if (words.Contains(" with a +1/+1 counter on it", StringComparison.Ordinal))
            CountersService.Add(target, CounterType.PlusOnePlusOne);
        target.Tap();
        return target;
    }

    internal override void Arrange(TestGame game, Player you, Permanent source, string head, string words)
    {
        if (!Targets(words)) return;
        var target = PutTarget(game, you, words);
        _targets[game] = target;
        game.Script(you).OtherTargets = request =>
        {
            Assert.Contains(target, request.LegalCandidates);
            if (words.Contains("another target ", StringComparison.Ordinal))
                Assert.DoesNotContain(source, request.LegalCandidates);
            return [target];
        };
    }

    internal override Action<int> Watch(TestGame game, Player you, Permanent source, string words) =>
        Observe(game, you, source, words, Targets(words) ? _targets[game] : SelfBecomesTargetEventGame.Named(game, source));

    internal static Action<int> Observe(TestGame game, Player you, Permanent source, string words, Permanent target)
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
        var untilCleanup = words.Contains(" until end of turn", StringComparison.Ordinal);
        var conditional = words.Contains("for as long as ", StringComparison.Ordinal);
        var requiresControl = words.Contains("as you control ", StringComparison.Ordinal);
        var drain = words.Contains("opponent loses 2 life", StringComparison.Ordinal);
        var lives = game.Players.Select(seat => (Seat: seat, Life: seat.LifeTotal)).ToArray();
        return times =>
        {
            var condition = !conditional || source.IsPresentOnBattlefield && (!requiresControl || source.Controller == you);
            Assert.Same(times > 0 && condition ? you : before, target.Controller);
            Assert.Equal(tapped && !(times > 0 && untaps), target.IsTapped);
            if (untaps && tapped && times > 0)
                Assert.Same(firstUntap || !condition ? before : you, Assert.Single(controllerAtUntap));
            Assert.Equal(alreadyHasHaste || times > 0 && grantsHaste, target.HasEffectiveKeyword("Haste"));
            Assert.Equal(alreadyHasLifelink || times > 0 && grantsLifelink, target.HasEffectiveKeyword("Lifelink"));
            if (drain)
                foreach (var (seat, life) in lives)
                    Assert.Equal(life - (seat == you ? 0 : 2 * times), seat.LifeTotal);
            if (!untilCleanup || times == 0) return;
            game.Services.Effects.ExpireEndOfTurn();
            Assert.Same(before, target.Controller);
            Assert.Equal(alreadyHasHaste, target.HasEffectiveKeyword("Haste"));
            Assert.Equal(alreadyHasLifelink, target.HasEffectiveKeyword("Lifelink"));
            Assert.Equal(tapped && !untaps, target.IsTapped);
        };
    }
}

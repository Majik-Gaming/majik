using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.CardText.Families;
using Majik.Core.Counters;
using Majik.Core.Definitions;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Effects;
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
    private const string ReturnsCreatures = "each player gains control of all creatures they own";
    private const string ReturnsNontokens = "each player gains control of all nontoken permanents they own";
    private const string AllEnchantments = "you gain control of all enchantments";
    private const string AllSurvivors = "gain control of all Survivors";
    private const string AllOtherPermanents = "target opponent gains control of all other permanents you control";
    private const string EachOpponentsCreature = "for each opponent, gain control of up to one target creature that player controls ";
    private const string PutsShield = "put a shield counter on target noncommander creature you don't control.";
    internal const string ShieldAndKeep = PutsShield + " You gain control of that creature for as long as it has a shield counter on it";
    private const string WhileEnchanted = "for as long as that creature is enchanted";
    private const string Transfer = " control of ";
    private readonly PerGame<Permanent> _targets = new();
    private readonly PerGame<Action<int>> _groupChecks = new();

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
        var subject = words.AsSpan(at + Transfer.Length);
        return subject.StartsWith("target ", StringComparison.OrdinalIgnoreCase)
            || subject.StartsWith("another target ", StringComparison.OrdinalIgnoreCase)
            || words.AsSpan(0, at).Contains("untap target ", StringComparison.OrdinalIgnoreCase)
            || words.StartsWith(PutsShield, StringComparison.OrdinalIgnoreCase);
    }

    internal static bool TargetsPlayer(string words) =>
        words.Contains("target opponent gains control of ", StringComparison.OrdinalIgnoreCase)
        || words.Contains("target player gains control of ", StringComparison.OrdinalIgnoreCase);

    private static bool NamesSource(string words) => words[(words.IndexOf(Transfer, StringComparison.OrdinalIgnoreCase)
        + Transfer.Length)..].Split('.', ',')[0] is "it" or "~" or "this creature" or "this artifact" or "this enchantment"
            or "this equipment" or "this Equipment";

    internal static Player Recipient(TestGame game, Player you, string words) =>
        TargetsPlayer(words) || words.StartsWith("that player gains control of ", StringComparison.OrdinalIgnoreCase)
            ? Opponents(game, you)[^1] : you;

    internal static Action<int>? ArrangeOwnerReturn(TestGame game, string words)
    {
        var creatures = words.Equals(ReturnsCreatures, StringComparison.OrdinalIgnoreCase);
        if (!creatures && !words.Equals(ReturnsNontokens, StringComparison.OrdinalIgnoreCase)) return null;
        var swaps = new List<(Permanent Card, Player Owner, Player Borrower)>();
        var tokens = new List<(Permanent Card, Player Borrower)>();
        for (var i = 0; i < game.Players.Count; i++)
        {
            var owner = game.Players[i];
            var borrower = game.Players[(i + 1) % game.Players.Count];
            var card = (Permanent)game.Place(owner, creatures ? "Grizzly Bears" : "Mind Stone");
            game.Services.Effects.Register(ControlEffects.Gain(card, borrower));
            swaps.Add((card, owner, borrower));
            var token = (Permanent)game.Place(owner, "Grizzly Bears");
            token.MarkAsToken();
            game.Services.Effects.Register(ControlEffects.Gain(token, borrower));
            if (creatures) swaps.Add((token, owner, borrower));
            else tokens.Add((token, borrower));
        }
        return count =>
        {
            Assert.All(swaps, swap => Assert.Same(count > 0 ? swap.Owner : swap.Borrower, swap.Card.Controller));
            Assert.All(tokens, token => Assert.Same(token.Borrower, token.Card.Controller));
        };
    }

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
        if (words.Contains(WhileEnchanted, StringComparison.Ordinal))
            ((Permanent)game.Place(foe, "Pacifism")).AttachTo(target);
        target.Tap();
        return target;
    }

    internal override void Arrange(TestGame game, Player you, Permanent source, string head, string words)
    {
        if (ArrangeOwnerReturn(game, words) is { } owners)
        {
            _groupChecks[game] = owners;
            return;
        }
        QueuePlayer(game, you, words);
        if (words is AllEnchantments or AllSurvivors or AllOtherPermanents
            || words.StartsWith(EachOpponentsCreature, StringComparison.Ordinal))
        {
            ArrangeGroup(game, you, source, words);
            return;
        }
        if (!TargetsObject(words)) return;
        var target = PutTarget(game, you, words);
        _targets[game] = target;
        // CR 115.1, 608.2b: distinguish the printed cap from both a stricter and a looser target restriction.
        var capsPower = words.Contains("with power 2 or less", StringComparison.Ordinal);
        var foe = Opponents(game, you)[^1];
        var below = capsPower ? game.Place(foe, "Llanowar Elves") : null;
        var above = capsPower ? game.Place(foe, "Hill Giant") : null;
        var checksShield = words.StartsWith(PutsShield, StringComparison.OrdinalIgnoreCase);
        var commander = checksShield ? WitchsClinicInAGameTests.PutCommander(game, foe) : null;
        var yourCreature = checksShield ? game.Place(you, "Grizzly Bears") : null;
        game.Script(you).OtherTargets = request =>
        {
            Assert.Contains(target, request.LegalCandidates);
            if (below is not null) Assert.Contains(below, request.LegalCandidates);
            if (above is not null) Assert.DoesNotContain(above, request.LegalCandidates);
            if (commander is not null) Assert.DoesNotContain(commander, request.LegalCandidates);
            if (yourCreature is not null) Assert.DoesNotContain(yourCreature, request.LegalCandidates);
            if (words.Contains("another target ", StringComparison.Ordinal))
                Assert.DoesNotContain(source, request.LegalCandidates);
            return [target];
        };
    }

    private void ArrangeGroup(TestGame game, Player you, Permanent source, string words)
    {
        var seatTargets = words.StartsWith(EachOpponentsCreature, StringComparison.Ordinal);
        var cards = words switch
        {
            AllEnchantments => game.Players.Select(player => (Permanent)game.Place(player, "Glorious Anthem")).ToArray(),
            AllSurvivors => Opponents(game, you).Select(player => (Permanent)game.Place(player,
                DefinitionBuild.Build(CardDefinition.Creature("Fixture Survivor", "", 2, 2)
                    .WithSubtype(CardSubtype.Survivor).Build(), player))).ToArray(),
            AllOtherPermanents => new[] { (Permanent)game.Place(you, "Forest"), (Permanent)game.Place(you, "Mind Stone") },
            _ => Opponents(game, you).Select(player => (Permanent)game.Place(player, "Grizzly Bears")).ToArray(),
        };
        if (seatTargets)
        {
            foreach (var card in cards)
            {
                card.Tap();
                var seat = card.Controller;
                game.Script(you).QueueTargetChoice(request =>
                {
                    Assert.Equal(0, request.MinTargets);
                    Assert.Equal(1, request.MaxTargets);
                    Assert.Contains(card, request.LegalCandidates);
                    Assert.All(request.LegalCandidates, candidate =>
                        Assert.Same(seat, Assert.IsAssignableFrom<Permanent>(candidate).Controller));
                    return [card];
                });
            }
        }
        var recipient = Recipient(game, you, words);
        var sourceIsExcluded = words == AllOtherPermanents;
        var unaffected = (Permanent)game.Place(sourceIsExcluded ? recipient : you, seatTargets ? "Grizzly Bears" : "Forest");
        var owner = unaffected.Owner;
        _groupChecks[game] = count =>
        {
            Assert.All(cards, card => Assert.Same(count > 0 ? recipient : card.Owner, card.Controller));
            Assert.Same(owner, unaffected.Controller);
            if (sourceIsExcluded && source.IsPresentOnBattlefield) Assert.Same(you, source.Controller);
            if (!seatTargets) return;

            Assert.All(cards, card =>
            {
                Assert.Equal(count == 0, card.IsTapped);
                Assert.Equal(count > 0, card.HasEffectiveKeyword("Haste"));
            });
            game.Services.Effects.ExpireEndOfTurn();
            Assert.All(cards, card =>
            {
                Assert.Same(card.Owner, card.Controller);
                Assert.False(card.HasEffectiveKeyword("Haste"));
            });
        };
    }

    internal override Action<int> Watch(TestGame game, Player you, Permanent source, string words) =>
        _groupChecks.TryGetValue(game, out var group) ? group
            : Observe(game, you, source, words, TargetsObject(words) ? _targets[game]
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
        var untilCleanup = grant.EndsWith(" until end of turn", StringComparison.Ordinal);
        var conditional = grant.Contains("for as long as ", StringComparison.Ordinal);
        var requiresControl = grant.Contains("as you control ", StringComparison.Ordinal);
        var requiresTapped = grant.EndsWith("remains tapped", StringComparison.Ordinal);
        var attachedAura = words.Contains(WhileEnchanted, StringComparison.Ordinal) ? Assert.Single(target.Attachments) : null;
        var addsShield = words.StartsWith(PutsShield, StringComparison.OrdinalIgnoreCase);
        var drain = words.Contains("opponent loses 2 life", StringComparison.Ordinal);
        var lives = game.Players.Select(seat => (Seat: seat, Life: seat.LifeTotal)).ToArray();
        return times =>
        {
            var present = target.IsPresentOnBattlefield;
            var condition = !conditional || (addsShield ? times > 0
                : attachedAura is not null ? attachedAura.AttachedTo == target : source.IsPresentOnBattlefield
                && (!requiresControl || source.Controller == you) && (!requiresTapped || source.IsTapped));
            if (addsShield) Assert.Equal(times, target.Counters.Count(CounterType.Shield));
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

            if (!testSourceDuration || untilCleanup || !source.IsPresentOnBattlefield || source == target) return;
            if (!conditional)
            {
                // CR 611.2a: the indefinite grant survives a change of the ability source's controller.
                var sourceController = source.Controller!;
                source.ChangeController(Opponents(game, sourceController)[^1]);
                Assert.Same(present ? recipient : before, target.Controller);
                source.ChangeController(sourceController);
                return;
            }
            if (attachedAura is not null) attachedAura.Unattach();
            else if (requiresTapped) source.Untap();
            else if (requiresControl) source.ChangeController(before!);
            else game.Leave(source, Majik.Core.Zones.ZoneType.Exile);
            Assert.Same(before, target.Controller);
        };
    }
}

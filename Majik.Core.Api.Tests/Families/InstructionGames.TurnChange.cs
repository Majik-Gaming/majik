using Majik.Core.CardData;
using Majik.Core.CardText;
using Majik.Core.CardText.Families;
using Majik.Core.Cards;
using Majik.Core.Combat;
using Majik.Core.Definitions;
using Majik.Core.Effects;
using Majik.Core.Players;
using Majik.Core.Targeting;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

internal sealed partial record InstructionGame
{
    internal const string Unblockable = " can't be blocked this turn";
    private const string DurationFirst = "Until end of turn, ";
    private const string DurationLast = " until end of turn";

    internal bool ChangesThisTurn => ColorChangeWitness.Read(Words) is null && IsTurnChange(Words);

    internal static InstructionGame? ReadActivation(string words) => Read(words) ?? (SetsBaseSize(words) ? new InstructionGame(words) : null)
        ?? (IsSourceUntap(words) || IsBecomingEnchantment(words) || IsTurnChange(words) || AttachDestination(words) is not null
            || ReadsMillPick(words) || FixedGroupDamageWords.Read(words) is not null || DeclarationWitness.Reads(words)
            || ReadsSwitch(words)
            || MillInstructionGame.Read(words) is { Subject: "target player" or "target opponent" or "each opponent" }
            ? new InstructionGame(words) : null);

    private static bool IsTurnChange(string words) => ChosenProtectionWords().IsMatch(words) || SetsBaseSize(words) ? false
        : CountedBoostWords.Of(words) is not null || words.EndsWith(Unblockable, StringComparison.Ordinal)
        || (words.StartsWith(DurationFirst, StringComparison.Ordinal) || words.EndsWith(DurationLast, StringComparison.Ordinal))
            && (words.Contains(" get", StringComparison.Ordinal) || words.Contains(" gain", StringComparison.Ordinal));

    internal ActivationTurnChangeBoard TurnChangeBoard(TestGame game, Player you, Permanent source)
    {
        var counted = CountedBoostWords.Of(Words);
        var printed = counted?.FixedWords ?? Words;
        var words = printed.StartsWith(DurationFirst, StringComparison.Ordinal) ? printed[DurationFirst.Length..] + DurationLast : printed;
        var forbidBlocks = words.EndsWith(Unblockable, StringComparison.Ordinal);
        // What a quoted ability says is not the subject's.
        var outer = TurnChangeWords.Unquote(words);
        var split = outer.IndexOf(forbidBlocks ? Unblockable : outer.Contains(" get", StringComparison.Ordinal) ? " get" : " gain",
            StringComparison.Ordinal);
        var subject = outer[..split];
        return new ActivationTurnChangeBoard(game, you, source, subject, TurnChangeWords.Of(words), forbidBlocks, counted);
    }
}

/// <summary>Stock a board for the printed subject, then check every permanent before and after the change.</summary>
internal sealed class ActivationTurnChangeBoard
{
    private readonly TestGame _game;
    private readonly Player _you;
    private readonly Permanent _source;
    private readonly string _subject;
    private readonly TurnChangeWords _change;
    private readonly bool _forbidBlocks;
    private readonly CountedBoostWords? _counted;
    private readonly Affected? _subjectWithoutTargets;
    private readonly TargetSpec? _target;
    private readonly Permanent? _attachedHost;
    private readonly ObjectRef? _attachedHostRef;
    private readonly bool _sharesAttachedType;
    private readonly string? _namedSubject;
    private readonly ObjectRef _sourceRef;
    private readonly bool _countsSourcePower;
    private int? _sourcePowerBeforeDeparture;

    internal ActivationTurnChangeBoard(TestGame game, Player you, Permanent source, string subject,
        TurnChangeWords change, bool forbidBlocks, CountedBoostWords? counted)
    {
        (_game, _you, _source, _subject, _change, _forbidBlocks) = (game, you, source, subject, change, forbidBlocks);
        _counted = counted;
        counted?.Arrange(game);
        _countsSourcePower = counted is { IsObjectAmount: true, Noun: var noun } && noun.EndsWith("'s power", StringComparison.Ordinal)
            && noun is not ("that creature's power" or "the sacrificed creature's power");
        if (_countsSourcePower) ObjectAmountWitness.SeparateBody(game, source);
        _sourceRef = source.Ref;
        _attachedHost = source.AttachedTo;
        _attachedHostRef = _attachedHost?.Ref;
        _sharesAttachedType = subject.Equals("enchanted creature and other creatures that share a creature type with it",
            StringComparison.OrdinalIgnoreCase);
        var foe = InstructionGame.Opponent(game, you);
        // More than one correct choice is present, as are creatures whose subtype, controller or combat role differs.
        PumpBoard.Set(game, you, foe);
        if (NamedPermanentWitnesses.Name(subject) is { } exact)
        {
            NamedPermanentWitnesses.Put(game, you, exact);
            _namedSubject = char.ToLowerInvariant(subject[0]) + subject[1..];
        }
        var card = new CardEntity { Name = source.Name, TypeLine = "Artifact Enchantment Land Creature — Aura Vehicle" };
        var grammar = Grammar.Engine.Start(card);
        var word = subject.EndsWith(" each", StringComparison.Ordinal) ? subject[..^" each".Length] : subject;
        _target = grammar.Read<TargetSpec>(NodeKind.Filter, new Phrase(word, card));
        if (_target is null)
        {
            var phrase = new Phrase(subject, card);
            _subjectWithoutTargets = (Affected?)grammar.Read<Affected.Each>(NodeKind.Filter, phrase)
                ?? grammar.Read<Affected>(NodeKind.Filter, phrase);
        }
        if (subject.Contains("equipped creature", StringComparison.Ordinal))
        {
            var equipment = (Permanent)game.Place(you, "Bonesplitter");
            equipment.AttachTo(Battlefield().First(permanent => permanent.Controller == you && permanent.IsEffectivelyCreature()));
        }
        ArrangeCombat(you, foe, subject.ToLowerInvariant());
    }

    private IEnumerable<Permanent> Battlefield() => _game.Players.SelectMany(seat => seat.Zones.Battlefield.CardsView)
        .OfType<Permanent>().Where(card => card.IsPresentOnBattlefield);

    private void ArrangeCombat(Player you, Player foe, string subject)
    {
        var (attacking, defending) = subject.Contains("blocking", StringComparison.Ordinal)
            && subject.Contains("you control", StringComparison.Ordinal) ? (foe, you) : (you, foe);
        if (subject.Contains("blocking this creature", StringComparison.Ordinal))
        {
            var blockers = Battlefield().Where(p => p.Controller == foe && p.IsEffectivelyCreature()).Take(2).ToArray();
            var decoy = Battlefield().First(p => p != _source && p.Controller == you && p.IsEffectivelyCreature());
            LiveAttack.Declare(you, foe, _source, decoy);
            LiveAttack.Block(blockers[0], _source);
            LiveAttack.Block(blockers[1], decoy);
        }
        else if (subject.Contains("attacking", StringComparison.Ordinal) || subject.Contains("block", StringComparison.Ordinal))
        {
            var attackers = Battlefield().Where(p => p.Controller == attacking && p != _source && p.IsEffectivelyCreature())
                .OrderByDescending(p => (!subject.Contains("token", StringComparison.Ordinal) || p.IsToken)
                    && (!subject.Contains("with flying", StringComparison.Ordinal) || CombatAbilities.HasFlying(p)))
                .Take(subject.Contains("attacking alone", StringComparison.Ordinal) ? 1 : 6).ToArray();
            LiveAttack.Declare(attacking, defending, attackers);
            var blockers = Battlefield().Where(p => p.Controller == defending && p != _source && p.IsEffectivelyCreature()).Take(6);
            foreach (var (blocker, attacker) in blockers.Zip(attackers)) LiveAttack.Block(blocker, attacker);
        }
    }

    internal bool HasTargets => _target is not null;

    internal IReadOnlyList<object> Offered { get; private set; } = [];
    internal IReadOnlyList<object> Choices { get; private set; } = [];

    internal void Choose()
    {
        if (_target is null) return;
        Offered = TargetEvaluator.Candidates(_target, _game.Context(_you), new TargetChooser(_you, _source));
        var candidates = Offered.OfType<Permanent>().ToArray();
        Assert.True(candidates.Length >= _target.Min, _subject);
        Choices = [.. candidates.OrderByDescending(p => p.GetEffectiveToughness()).Take(_target.Max)];
        if (_counted?.Noun is "that creature's power" or "its power" or "its mana value")
            foreach (var creature in Choices.OfType<Permanent>())
                ObjectAmountWitness.SeparateBody(_game, creature);
    }

    internal void RememberSourceBeforeDeparture()
    {
        if (_countsSourcePower && _source.IsPresentOnBattlefield && _source.Ref == _sourceRef)
            _sourcePowerBeforeDeparture = Math.Max(0, _source.GetEffectivePower());
    }

    internal Action<int> Watch(int? sacrificedPower = null)
    {
        var scope = new LiveScope(_source, _you, _game.Services.Effects);
        var sourcePresent = _source.IsPresentOnBattlefield && _source.Ref == _sourceRef;
        var host = sourcePresent ? _source.AttachedTo
            : _attachedHost is { IsPresentOnBattlefield: true } && _attachedHost.Ref == _attachedHostRef ? _attachedHost : null;
        var legal = _target is null ? [] : TargetEvaluator.Candidates(_target, _game.Context(_you),
            new TargetChooser(_you, _source) { SourceObject = _sourceRef });
        bool Named(Permanent card) => _namedSubject is { } printed
            ? TriggeredLineGames.Picks(printed, card, _source, _you, [])
            : _subjectWithoutTargets switch
        {
            Affected.ThisObject => sourcePresent && card == _source,
            Affected.AttachedHost => card == host,
            Affected.Each when _sharesAttachedType => host is not null && (card == host
                || card.IsEffectivelyCreature() && CreatureTypes.Share(host, card)),
            Affected.Each group => LiveDefinition.Picks(group.Filter, scope, card),
            _ => Choices.Contains(card) && legal.Contains(card),
        };

        var change = _counted is { Noun: "the sacrificed creature's power" } && sacrificedPower is { } paid
            ? _counted.Change(paid)
            : !sourcePresent && _sourcePowerBeforeDeparture is { } lastPower
                ? _counted!.Change(lastPower)
                : _counted?.Change(_game, _you, _source, Choices.OfType<Permanent>().FirstOrDefault()) ?? _change;
        var board = Battlefield().Select(card => (Card: card, card.Ref, Named: Named(card), Toughness: card.GetEffectiveToughness(),
            Check: change.Watch(card), Unblockable: _game.Services.Effects.HasRestriction(card, CombatRestriction.CannotBeBlocked))).ToArray();
        if (sourcePresent && !HasTargets) Assert.True(board.Any(entry => entry.Named), _subject);
        return times =>
        {
            foreach (var entry in board)
            {
                var applications = entry.Named ? times : 0;
                var present = entry.Card.IsPresentOnBattlefield && entry.Card.Ref == entry.Ref;
                if (applications > 0 && entry.Toughness > 0 && entry.Toughness + applications * change.Toughness <= 0)
                    Assert.False(present);
                if (!present) continue;
                entry.Check(applications);
                if (_forbidBlocks)
                    Assert.Equal(entry.Unblockable || applications > 0,
                        _game.Services.Effects.HasRestriction(entry.Card, CombatRestriction.CannotBeBlocked));
            }
        };
    }
}

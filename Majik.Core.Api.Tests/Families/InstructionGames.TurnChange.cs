using Majik.Core.CardData;
using Majik.Core.CardText;
using Majik.Core.CardText.Families;
using Majik.Core.Cards;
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

    internal bool ChangesThisTurn => IsTurnChange(Words);

    private static bool IsTurnChange(string words) => words.EndsWith(Unblockable, StringComparison.Ordinal)
        || (words.StartsWith(DurationFirst, StringComparison.Ordinal) || words.EndsWith(DurationLast, StringComparison.Ordinal))
            && (words.Contains(" get", StringComparison.Ordinal) || words.Contains(" gain", StringComparison.Ordinal));

    internal ActivationTurnChangeBoard TurnChangeBoard(TestGame game, Player you, Permanent source)
    {
        var words = Words.StartsWith(DurationFirst, StringComparison.Ordinal) ? Words[DurationFirst.Length..] + DurationLast : Words;
        var forbidBlocks = words.EndsWith(Unblockable, StringComparison.Ordinal);
        var split = words.IndexOf(forbidBlocks ? Unblockable : words.Contains(" get", StringComparison.Ordinal) ? " get" : " gain",
            StringComparison.Ordinal);
        var subject = words[..split];
        return new ActivationTurnChangeBoard(game, you, source, subject, TurnChangeWords.Of(words), forbidBlocks);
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
    private readonly Affected? _subjectWithoutTargets;
    private readonly TargetSpec? _target;

    internal ActivationTurnChangeBoard(TestGame game, Player you, Permanent source, string subject,
        TurnChangeWords change, bool forbidBlocks)
    {
        (_game, _you, _source, _subject, _change, _forbidBlocks) = (game, you, source, subject, change, forbidBlocks);
        var foe = InstructionGame.Opponent(game, you);
        // More than one correct choice is present, as are creatures whose subtype, controller or combat role differs.
        PumpBoard.Set(game, you, foe);
        var card = new CardEntity { Name = source.Name, TypeLine = "Artifact Enchantment Land Creature — Aura Vehicle" };
        var grammar = Grammar.Engine.Start(card);
        var word = subject.EndsWith(" each", StringComparison.Ordinal) ? subject[..^" each".Length] : subject;
        _target = grammar.Read<TargetSpec>(NodeKind.Filter, new Phrase(word, card));
        _subjectWithoutTargets = _target is null ? grammar.Read<Affected>(NodeKind.Filter, new Phrase(subject, card)) : null;
        ArrangeCombat(you, foe, subject);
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
                .Take(subject.Contains("attacking alone", StringComparison.Ordinal) ? 1 : 6).ToArray();
            LiveAttack.Declare(attacking, defending, attackers);
            var blockers = Battlefield().Where(p => p.Controller == defending && p != _source && p.IsEffectivelyCreature()).Take(6);
            foreach (var (blocker, attacker) in blockers.Zip(attackers)) LiveAttack.Block(blocker, attacker);
        }
    }

    internal IReadOnlyList<object> Candidates =>
        _target is null ? [] : TargetEvaluator.Candidates(_target, _game.Context(_you), new TargetChooser(_you, _source));

    internal IReadOnlyList<object> Choices { get; private set; } = [];

    internal void Choose()
    {
        if (_target is null) return;
        var candidates = Candidates.OfType<Permanent>().ToArray();
        Assert.True(candidates.Length >= _target.Min, _subject);
        Choices = [.. candidates.OrderByDescending(p => p.GetEffectiveToughness()).Take(_target.Max)];
    }

    internal Action<int> Watch()
    {
        var scope = new LiveScope(_source, _you, _game.Services.Effects);
        bool Named(Permanent card) => _subjectWithoutTargets switch
        {
            Affected.ThisObject => card == _source,
            Affected.AttachedHost => card == _source.AttachedTo,
            Affected.Each group => LiveDefinition.Picks(group.Filter, scope, card),
            _ => Choices.Contains(card),
        };

        var board = Battlefield().Select(card => (Card: card, card.Ref, Named: Named(card),
            Check: _change.Watch(card), Unblockable: _game.Services.Effects.HasRestriction(card, CombatRestriction.CannotBeBlocked))).ToArray();
        Assert.True(board.Any(entry => entry.Named), _subject);
        return times =>
        {
            foreach (var entry in board.Where(entry => entry.Card.IsPresentOnBattlefield && entry.Card.Ref == entry.Ref))
            {
                entry.Check(entry.Named ? times : 0);
                if (_forbidBlocks)
                    Assert.Equal(entry.Unblockable || times > 0 && entry.Named,
                        _game.Services.Effects.HasRestriction(entry.Card, CombatRestriction.CannotBeBlocked));
            }
        };
    }
}

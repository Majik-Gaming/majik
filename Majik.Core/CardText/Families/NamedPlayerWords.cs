using System.Collections.Immutable;
using Majik.Core.Definitions;
using Majik.Core.Targeting;

namespace Majik.Core.CardText.Families;

/// <summary>The subject and verb of an instruction that names players. Reading a target leaves its
/// declaration to the caller, once the rest of the instruction has been read (CR 115.1, 603.3d).</summary>
internal sealed class NamedPlayerWords(string verb, string thirdPerson, bool eachOther = false)
{
    private const string Player = "target player ";
    private const string Opponent = "target opponent ";
    private const string EachPlayer = "each player ";
    private const string EachOtherPlayer = "each other player ";
    private const string EachOpponent = "each opponent ";
    private const string EventPlayer = "that player ";
    private const string EventOpponent = "that opponent ";
    internal const string DamageSourceController = "that source's controller";
    internal const string DamageSpellController = "that spell's controller";
    internal const string TargetingController = "that spell or ability's controller";
    internal const string Defender = "defending player ";
    internal const string ItsController = "its controller ";
    internal const string ThatCreaturesController = "that creature's controller ";
    private const string ThatPermanentsController = "that permanent's controller ";
    private const string Have = "have ";

    private readonly string _player = Player + thirdPerson + " ";
    private readonly string _opponent = Opponent + thirdPerson + " ";
    private readonly string _eachPlayer = EachPlayer + thirdPerson + " ";
    private readonly string _eachOtherPlayer = EachOtherPlayer + thirdPerson + " ";
    private readonly string _eachOpponent = EachOpponent + thirdPerson + " ";
    private readonly string _eventPlayer = EventPlayer + thirdPerson + " ";
    private readonly string _eventOpponent = EventOpponent + thirdPerson + " ";
    private readonly string _sourceController = DamageSourceController + " " + thirdPerson + " ";
    private readonly string _spellController = DamageSpellController + " " + thirdPerson + " ";
    private readonly string _targetingController = TargetingController + " " + thirdPerson + " ";
    private readonly string _itsController = ItsController + thirdPerson + " ";
    private readonly string _thatCreaturesController = ThatCreaturesController + thirdPerson + " ";
    private readonly string _thatPermanentsController = ThatPermanentsController + thirdPerson + " ";
    private readonly string _defender = Defender + thirdPerson + " ";
    private readonly string _optionalPlayer = Have + Player + verb + " ";
    private readonly string _optionalOpponent = Have + Opponent + verb + " ";
    private readonly string _optionalEventPlayer = Have + EventPlayer + verb + " ";
    private readonly string _optionalEventOpponent = Have + EventOpponent + verb + " ";
    private readonly string _self = verb + " ";
    private readonly string _infinitive = " " + verb + " ";
    private readonly string _conjugated = " " + thirdPerson + " ";
    private readonly bool _eachOther = eachOther;

    internal ImmutableArray<string> Prefixes =>
        [_player, _opponent, _eachPlayer, .. (_eachOther ? new[] { _eachOtherPlayer } : []), _eachOpponent,
            _eventPlayer, _eventOpponent, _defender, _itsController, _thatCreaturesController, _thatPermanentsController,
            _sourceController, _spellController, _targetingController, _self];

    internal (Drawers Who, TargetSpec? Target, int Offset)? Read(ReadOnlySpan<char> text, int targets)
    {
        if (text.StartsWith(_player, StringComparison.Ordinal)) return (new Drawers.Target(targets), TargetSpec.Player(), _player.Length);
        if (text.StartsWith(_opponent, StringComparison.Ordinal)) return (new Drawers.Target(targets), TargetSpec.Opponent(), _opponent.Length);
        if (text.StartsWith(_optionalPlayer, StringComparison.Ordinal))
            return (new Drawers.Target(targets), TargetSpec.Player(), _optionalPlayer.Length);
        if (text.StartsWith(_optionalOpponent, StringComparison.Ordinal))
            return (new Drawers.Target(targets), TargetSpec.Opponent(), _optionalOpponent.Length);
        if (text.StartsWith(_eachPlayer, StringComparison.Ordinal)) return (new Drawers.Each(DamagedPlayers.Each), null, _eachPlayer.Length);
        if (_eachOther && text.StartsWith(_eachOtherPlayer, StringComparison.Ordinal))
            return (new Drawers.EachOtherPlayer(), null, _eachOtherPlayer.Length);
        if (text.StartsWith(_eachOpponent, StringComparison.Ordinal))
            return (new Drawers.Each(DamagedPlayers.Opponents), null, _eachOpponent.Length);
        if (targets == 0 && text.StartsWith(_sourceController, StringComparison.Ordinal))
            return (new Drawers.TriggeringPlayer(EventPlayerWording.DamageSourceController), null, _sourceController.Length);
        if (targets == 0 && text.StartsWith(_spellController, StringComparison.Ordinal))
            return (new Drawers.TriggeringPlayer(EventPlayerWording.DamageSpellController), null, _spellController.Length);
        if (targets == 0 && text.StartsWith(_targetingController, StringComparison.Ordinal))
            return (new Drawers.TriggeringPlayer(EventPlayerWording.TargetingController), null, _targetingController.Length);
        if (targets == 0 && text.StartsWith(_eventPlayer, StringComparison.Ordinal))
            return (new Drawers.TriggeringPlayer(), null, _eventPlayer.Length);
        if (targets == 0 && text.StartsWith(_optionalEventPlayer, StringComparison.Ordinal))
            return (new Drawers.TriggeringPlayer(), null, _optionalEventPlayer.Length);
        if (targets == 0 && text.StartsWith(_eventOpponent, StringComparison.Ordinal))
            return (new Drawers.TriggeringPlayer(EventPlayerWording.ThatOpponent), null, _eventOpponent.Length);
        if (targets == 0 && text.StartsWith(_optionalEventOpponent, StringComparison.Ordinal))
            return (new Drawers.TriggeringPlayer(EventPlayerWording.ThatOpponent), null, _optionalEventOpponent.Length);
        if (targets == 0 && text.StartsWith(_itsController, StringComparison.Ordinal))
            return (new Drawers.ObjectController(), null, _itsController.Length);
        if (targets == 0 && text.StartsWith(_thatCreaturesController, StringComparison.Ordinal))
            return (new Drawers.ObjectController(SaysThatCreature: true), null, _thatCreaturesController.Length);
        if (targets == 0 && text.StartsWith(_thatPermanentsController, StringComparison.Ordinal))
            return (new Drawers.ObjectController(SaysThatPermanent: true), null, _thatPermanentsController.Length);
        if (text.StartsWith(_defender, StringComparison.Ordinal)) return (new Drawers.DefendingPlayer(), null, _defender.Length);
        if (text.StartsWith(_self, StringComparison.Ordinal)) return (new Drawers.You(), null, _self.Length);
        return null;
    }

    internal string? Render(Drawers who, IRenderer renderer) => who switch
    {
        Drawers.Target target when renderer.Target(target.Slot) == TargetSpec.Player() => _player,
        Drawers.Target target when renderer.Target(target.Slot) == TargetSpec.Opponent() => _opponent,
        Drawers.Each { Group: DamagedPlayers.Each } => _eachPlayer,
        Drawers.Each => _eachOpponent,
        Drawers.EachOtherPlayer when _eachOther => _eachOtherPlayer,
        Drawers.TriggeringPlayer { Wording: EventPlayerWording.DamageSourceController } => _sourceController,
        Drawers.TriggeringPlayer { Wording: EventPlayerWording.DamageSpellController } => _spellController,
        Drawers.TriggeringPlayer { Wording: EventPlayerWording.TargetingController } => _targetingController,
        Drawers.TriggeringPlayer { Wording: EventPlayerWording.ThatOpponent } => _eventOpponent,
        Drawers.TriggeringPlayer => _eventPlayer,
        Drawers.DefendingPlayer => _defender,
        Drawers.ObjectController controller => controller.SaysThatCreature ? _thatCreaturesController
            : controller.SaysThatPermanent ? _thatPermanentsController : _itsController,
        Drawers.You => _self,
        _ => null,
    };

    internal string Optional(string words) => words.StartsWith(_self, StringComparison.Ordinal) ? words
        : Have + words.Replace(_conjugated, _infinitive, StringComparison.Ordinal);

    internal static TriggerOffer Needs(Drawers? who) => who switch
    {
        Drawers.TriggeringPlayer player => Needs(player.Wording),
        Drawers.DefendingPlayer => TriggerOffer.DefendingPlayer,
        Drawers.ObjectController => TriggerOffer.ObjectController,
        _ => TriggerOffer.None,
    };

    internal static TriggerOffer Needs(EventPlayerWording wording) => wording switch
    {
        EventPlayerWording.DamageSourceController => TriggerOffer.DamageSourceController,
        EventPlayerWording.DamageSpellController => TriggerOffer.DamageSpellController,
        EventPlayerWording.TargetingController => TriggerOffer.TargetingObject,
        EventPlayerWording.ThatOpponent => TriggerOffer.Player | TriggerOffer.NamedOpponent,
        _ => TriggerOffer.Player,
    };
}

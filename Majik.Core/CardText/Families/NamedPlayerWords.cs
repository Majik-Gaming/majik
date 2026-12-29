using System.Collections.Immutable;
using Majik.Core.Definitions;
using Majik.Core.Targeting;

namespace Majik.Core.CardText.Families;

/// <summary>The subject and verb of an instruction that names players. Reading a target leaves its
/// declaration to the caller, once the rest of the instruction has been read (CR 115.1, 603.3d).</summary>
internal sealed class NamedPlayerWords(string verb, string thirdPerson)
{
    private const string Player = "target player ";
    private const string Opponent = "target opponent ";
    private const string EachPlayer = "each player ";
    private const string EachOpponent = "each opponent ";
    private const string EventPlayer = "that player ";
    private const string Defender = "defending player ";
    private const string Have = "have ";

    private readonly string _player = Player + thirdPerson + " ";
    private readonly string _opponent = Opponent + thirdPerson + " ";
    private readonly string _eachPlayer = EachPlayer + thirdPerson + " ";
    private readonly string _eachOpponent = EachOpponent + thirdPerson + " ";
    private readonly string _eventPlayer = EventPlayer + thirdPerson + " ";
    private readonly string _defender = Defender + thirdPerson + " ";
    private readonly string _optionalPlayer = Have + Player + verb + " ";
    private readonly string _optionalOpponent = Have + Opponent + verb + " ";
    private readonly string _optionalEventPlayer = Have + EventPlayer + verb + " ";
    private readonly string _self = verb + " ";
    private readonly string _infinitive = " " + verb + " ";
    private readonly string _conjugated = " " + thirdPerson + " ";

    internal ImmutableArray<string> Prefixes =>
        [_player, _opponent, _eachPlayer, _eachOpponent, _eventPlayer, _defender, _self];

    internal (Drawers Who, TargetSpec? Target, int Offset)? Read(ReadOnlySpan<char> text, int targets)
    {
        if (text.StartsWith(_player, StringComparison.Ordinal)) return (new Drawers.Target(targets), TargetSpec.Player(), _player.Length);
        if (text.StartsWith(_opponent, StringComparison.Ordinal)) return (new Drawers.Target(targets), TargetSpec.Opponent(), _opponent.Length);
        if (text.StartsWith(_optionalPlayer, StringComparison.Ordinal))
            return (new Drawers.Target(targets), TargetSpec.Player(), _optionalPlayer.Length);
        if (text.StartsWith(_optionalOpponent, StringComparison.Ordinal))
            return (new Drawers.Target(targets), TargetSpec.Opponent(), _optionalOpponent.Length);
        if (text.StartsWith(_eachPlayer, StringComparison.Ordinal)) return (new Drawers.Each(DamagedPlayers.Each), null, _eachPlayer.Length);
        if (text.StartsWith(_eachOpponent, StringComparison.Ordinal))
            return (new Drawers.Each(DamagedPlayers.Opponents), null, _eachOpponent.Length);
        if (targets == 0 && text.StartsWith(_eventPlayer, StringComparison.Ordinal))
            return (new Drawers.TriggeringPlayer(), null, _eventPlayer.Length);
        if (targets == 0 && text.StartsWith(_optionalEventPlayer, StringComparison.Ordinal))
            return (new Drawers.TriggeringPlayer(), null, _optionalEventPlayer.Length);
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
        Drawers.TriggeringPlayer => _eventPlayer,
        Drawers.DefendingPlayer => _defender,
        Drawers.You => _self,
        _ => null,
    };

    internal string Optional(string words) => words.StartsWith(_self, StringComparison.Ordinal) ? words
        : Have + words.Replace(_conjugated, _infinitive, StringComparison.Ordinal);

    internal static TriggerOffer Needs(Drawers? who) => who switch
    {
        Drawers.TriggeringPlayer => TriggerOffer.Player,
        Drawers.DefendingPlayer => TriggerOffer.DefendingPlayer,
        _ => TriggerOffer.None,
    };
}

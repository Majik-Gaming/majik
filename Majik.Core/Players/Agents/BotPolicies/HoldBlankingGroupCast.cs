using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Definitions;
using Majik.Core.Game;
using Majik.Core.Layers;
using Majik.Core.Layers.Legacy;
using Majik.Core.Targeting;
using Majik.Core.Zones;

namespace Majik.Core.Players.Agents.BotPolicies;

internal sealed class HoldBlankingGroupCast() : CastHold(295, 295)
{
    internal override bool Holds(ref CastHoldQuestion cast)
    {
        if (cast.Card is not Permanent { Definition: { } definition } source || cast.Self.Game is not { } game) return false;
        var face = definition.AnnouncedFace(source) ?? definition.Faces[0];
        if (face.Abilities is not [AbilityDef.Static { Effect: { Affects: ZoneSelector
            { Zone: ZoneType.Battlefield, Filter: ObjectFilter.HasCardType { Type: CardType.Creature } } group, Parts: var parts } } ability]
            || group != Selector.Permanents(group.Filter)
            || parts is not [LayerPart.Abilities { Change: AbilityChange.RemoveAllAbilities }, LayerPart.PtSet]) return false;

        var capture = LegacyBoard.CaptureForCombat(game);
        var board = capture.Board;
        var current = capture.Compute();
        var controller = cast.Self.Ref;
        var printed = face.Printed.ToCharacteristics().WithAbilities(ability) with { Controller = controller };
        var entrant = new BoardObject(source.Ref, (source.Owner ?? cast.Self).Ref, ZoneType.Battlefield, printed,
            TimestampAuthority.ProspectiveEntry);
        var entryIndex = board.IndexOf(entrant.Ref);
        var next = LayerEngine.Compute(new BoardState(entryIndex < 0 ? board.Objects.Add(entrant) : board.Objects.SetItem(entryIndex, entrant),
            board.Players)
        {
            ActivePlayer = board.ActivePlayer,
            CreatureTypes = board.CreatureTypes,
            TeamsByPlayer = board.TeamsByPlayer,
            HiddenZoneCounts = board.HiddenZoneCounts,
        }, capture.Effects);
        var worth = 0;
        foreach (var index in board.ExistingBattlefield())
        {
            var reference = board.Objects[index].Ref;
            var before = current[reference];
            if (!before.Is(CardType.Creature)) continue;
            var after = next[reference];
            var change = Value(after) - Value(before);
            worth += board.IsOpposingController(controller, before.Controller) ? -change : change;
        }
        return worth <= 0;
    }

    private static int Value(ObjectCharacteristics row) => !row.Is(CardType.Creature) || row.Toughness is <= 0 ? 0
        : Math.Max(0, row.Power ?? 0) + 2 * (row.Toughness ?? 0) + 2 * row.Abilities.Length;
}

using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Definitions;
using Majik.Core.Effects;
using Majik.Core.Game;
using Majik.Core.Layers;
using Majik.Core.Layers.Legacy;
using Majik.Core.Targeting;
using Majik.Core.Zones;

namespace Majik.Core.Players.Agents;

/// <summary>CR 613.6–7. Evaluate a proposed attachment using the public board in layer order.</summary>
internal sealed class StaticTransformPolicy(Permanent source, Player you, ContinuousEffectDef[] effects)
{
    private LegacyCapture? _capture;
    private CharacteristicsView? _current;

    internal static bool Scores(ContinuousEffectDef effect) => effect.Affects is AttachedToSelector
        && effect.Parts.Any(part => part is LayerPart.PtSet or LayerPart.Color
            or LayerPart.Type { Change: TypeChange.CreatureForm }
            or LayerPart.Abilities { Change: AbilityChange.RemoveAllAbilities or AbilityChange.RemoveKeywordAbility }
            || part is LayerPart.Type { Change: TypeChange.AddTypes add }
                && (!add.Supertypes.IsEmpty || add.Types.Contains(CardType.Artifact)
                    || add.Subtypes.Any(CreatureTypes.IsCreatureType)));

    internal bool Compare(Permanent bearer, bool attached, out (int Power, int Toughness, int Skills, bool Dies) change)
    {
        change = default;
        if (you.Game is not { } game || source.Definition?.Faces[0].Printed is not { } printed) return false;
        var capture = _capture ??= LegacyBoard.CaptureForCombat(game);
        var current = _current ??= capture.Compute();
        var board = capture.Board;
        if (!current.TryGet(bearer.Ref, out var actual)) return false;
        var index = board.IndexOf(source.Ref);
        var present = board.Find(source.Ref);
        var projected = (present ?? new BoardObject(source.Ref, (source.Owner ?? you).Ref, ZoneType.Battlefield,
            printed.ToCharacteristics() with { Controller = you.Ref }, TimestampAuthority.ProspectiveEntry)) with
        {
            AttachedTo = attached ? bearer.Ref : null,
            Timestamp = attached ? TimestampAuthority.ProspectiveEntry : source.Timestamp,
        };
        if (attached)
        {
            var existing = projected.Printed.Abilities.Select(ability => ability.Def).OfType<AbilityDef.Static>().ToList();
            var added = effects.Select(effect => new AbilityDef.Static(effect)).Where(effect => !existing.Remove(effect))
                .Cast<AbilityDef>().ToArray();
            projected = projected with { Printed = projected.Printed.WithAbilities(added) };
        }
        var after = LayerEngine.Compute(new BoardState(index < 0 ? board.Objects.Add(projected) : board.Objects.SetItem(index, projected),
            board.Players)
        {
            ActivePlayer = board.ActivePlayer,
            CreatureTypes = board.CreatureTypes,
            TeamsByPlayer = board.TeamsByPlayer,
            HiddenZoneCounts = board.HiddenZoneCounts,
        }, capture.Effects);
        if (!after.TryGet(bearer.Ref, out var next)) return false;

        var beforeLink = attached ? actual : next;
        var afterLink = attached ? next : actual;
        var power = (afterLink.Power ?? 0) - (beforeLink.Power ?? 0);
        var toughness = (afterLink.Toughness ?? 0) - (beforeLink.Toughness ?? 0);
        var skills = Skills(afterLink) - Skills(beforeLink);
        if (skills == 0 && power == 0 && toughness == 0 && (!beforeLink.Subtypes.SetEquals(afterLink.Subtypes) || !beforeLink.Types.SetEquals(afterLink.Types)
                || !beforeLink.Supertypes.SetEquals(afterLink.Supertypes) || !beforeLink.Colors.SetEquals(afterLink.Colors)))
            skills = 1;
        var liveToughness = bearer.GetEffectiveToughness() + (attached ? toughness : -toughness);
        var dies = next.Is(CardType.Creature) && (liveToughness <= 0
            || liveToughness <= bearer.MarkedDamage && !next.HasKeyword("Indestructible"));
        change = (power, toughness, skills, dies);
        return true;
    }

    private static int Skills(ObjectCharacteristics row) => row.Abilities.Count(ability => ability.Def.NameAsKeyword is null) * 2
        + row.Keywords.Distinct(StringComparer.OrdinalIgnoreCase).Count()
        + (row.HasKeyword("Flying") ? 2 : 0) - (row.HasKeyword("Defender") ? 5 : 0);
}

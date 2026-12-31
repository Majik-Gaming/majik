using Majik.Core.Abilities;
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
        // An Aura still in the graveyard is on the board too, with none of its bonuses: judge it as it will be.
        var present = board.Find(source.Ref) is { IsPresentOnBattlefield: true } onBattlefield ? onBattlefield : null;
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
        // A creature can't lose power it doesn't have.
        var power = Math.Max(0, afterLink.Power ?? 0) - Math.Max(0, beforeLink.Power ?? 0);
        var toughness = (afterLink.Toughness ?? 0) - (beforeLink.Toughness ?? 0);
        var skills = Skills(afterLink) - Skills(beforeLink) - 2 * AbilitiesTaken(bearer, attached);
        // More types or colors alone still say something. Others in their place, or beside a loss, are no gift.
        if (skills == 0 && power == 0 && toughness == 0 && !TakesAbilities && Adds(beforeLink, afterLink)) skills = 1;
        var liveToughness = bearer.GetEffectiveToughness() + (attached ? toughness : -toughness);
        var dies = next.Is(CardType.Creature) && (liveToughness <= 0
            || liveToughness <= bearer.MarkedDamage && !next.HasKeyword("Indestructible"));
        change = (power, toughness, skills, dies);
        return true;
    }

    private bool TakesAbilities => effects.Any(effect => effect.Parts.Any(part =>
        part is LayerPart.Abilities { Change: AbilityChange.RemoveAllAbilities }));

    // CR 613.1f. The board rows hold no activated or triggered abilities: ask the creature for the ones the effect takes.
    private int AbilitiesTaken(Permanent bearer, bool attached)
    {
        if (!TakesAbilities) return 0;
        return attached ? bearer.Abilities.Count(ability => ability is not KeywordAbility)
            : bearer.IsFaceDown ? 0 : bearer.PrintedDefinition?.Faces[bearer.UpFaceOrdinal].Abilities.Count(ability => ability is not AbilityDef.Keyword) ?? 0;
    }

    private static bool Adds(ObjectCharacteristics before, ObjectCharacteristics after) =>
        after.Subtypes.IsSupersetOf(before.Subtypes) && after.Types.IsSupersetOf(before.Types)
        && after.Supertypes.IsSupersetOf(before.Supertypes) && after.Colors.IsSupersetOf(before.Colors)
        && after.Subtypes.Count + after.Types.Count + after.Supertypes.Count + after.Colors.Count
            > before.Subtypes.Count + before.Types.Count + before.Supertypes.Count + before.Colors.Count;

    // Flying is worth what gets through with it, and nothing on a creature without power.
    private static int Skills(ObjectCharacteristics row) =>
        row.Keywords.Distinct(StringComparer.OrdinalIgnoreCase).Count()
        + (row.HasKeyword("Flying") ? Math.Clamp(row.Power ?? 0, 0, 2) : 0) - (row.HasKeyword("Defender") ? 5 : 0);
}

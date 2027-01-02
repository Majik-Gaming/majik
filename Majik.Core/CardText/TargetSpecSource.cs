using Majik.Core.CardText.Families;
using Majik.Core.Definitions;
using Majik.Core.Targeting;
using Majik.Core.Zones;

namespace Majik.Core.CardText;

/// <summary>C# source for target specs made of the typed terms supported by definition writers.</summary>
internal static class TargetSpecSource
{
    internal static string? TryWrite(TargetSpec spec) => TryWrite(spec, filters: null);

    /// <param name="spec">The target spec.</param>
    /// <param name="filters">The writer of its filter, for a family that spells more terms than the battlefield ones here.</param>
    internal static string? TryWrite(TargetSpec spec, DefinitionSourceWriter? filters, EffectDef? effect = null, int slot = 0)
    {
        if (spec.HasConflictingExactCount || spec.CountIsX && spec.Filter is not ZoneSelector { Zone: ZoneType.Battlefield or ZoneType.Graveyard })
            return null;
        if (spec == TargetSpec.PlaneswalkerThatPlayerControls) return "TargetSpec.PlaneswalkerThatPlayerControls";
        if (spec == TargetSpec.CreatureThatPlayerControls) return "TargetSpec.CreatureThatPlayerControls";
        if (spec == TargetSpec.UpToOneCreatureDefendingPlayerControls) return "TargetSpec.UpToOneCreatureDefendingPlayerControls";
        if (spec == TargetSpec.LandThatPlayerControls) return "TargetSpec.LandThatPlayerControls";
        if (spec == TargetSpec.CreatureDefendingPlayerControls) return "TargetSpec.CreatureDefendingPlayerControls";
        if (spec == TargetSpec.ArtifactThatPlayerControls) return "TargetSpec.ArtifactThatPlayerControls";
        if (spec == TargetSpec.EnchantmentThatPlayerControls) return "TargetSpec.EnchantmentThatPlayerControls";
        if (spec == TargetSpec.EquipmentThatPlayerControls) return "TargetSpec.EquipmentThatPlayerControls";
        if (spec == TargetSpec.ArtifactThatOpponentControls) return "TargetSpec.ArtifactThatOpponentControls";
        if (spec == TargetSpec.OpposingNonlandPermanentWithinCastManaValue)
            return "TargetSpec.OpposingNonlandPermanentWithinCastManaValue";
        if (spec == TargetSpec.CreaturePermanent) return "TargetSpec.CreaturePermanent";
        if (effect is EffectDef.Tap && spec == TargetSpec.Creature()) return "TargetSpec.Creature()";
        // "target permanent" and "target nonland permanent" have factories of their own.
        if (spec == TargetSpec.Permanent()) return "TargetSpec.Permanent()";
        if (spec == TargetSpec.NonlandPermanent()) return "TargetSpec.NonlandPermanent()";
        if (spec == TargetSpec.AnyTarget()) return "TargetSpec.AnyTarget()";
        if (spec.Filter is DamageTargetExceptSelector(var excluded) && spec == TargetSpec.AnyTargetExcept(excluded))
        {
            filters?.Namespaces.Add("Majik.Core.Cards.Types");
            return $"TargetSpec.AnyTargetExcept(CardSubtype.{excluded})";
        }
        if (spec.Min == 0 && spec.Max > 0 && spec == (TargetSpec.AnyTarget() with { Min = 0, Max = spec.Max }))
            return $"TargetSpec.AnyTarget() with {{ Min = 0, Max = {DefinitionLiterals.Number(spec.Max)} }}";
        if (spec == TargetSpec.AnyNumberOfPlayers) return "TargetSpec.AnyNumberOfPlayers";
        if (spec == TargetSpec.Player()) return "TargetSpec.Player()";
        if (spec == TargetSpec.UpToOnePlayer()) return "TargetSpec.UpToOnePlayer()";
        if (spec.Filter is CombatDamagedPlayerSelector damaged)
            return spec == CombatDamagedPlayerSelector.Target(damaged.PrintedReference)
                ? $"CombatDamagedPlayerSelector.Target({filters?.Self(damaged.PrintedReference) ?? DefinitionLiterals.Literal(damaged.PrintedReference)})" : null;
        if (spec == TargetSpec.Opponent()) return "TargetSpec.Opponent()";
        if (spec == TargetSpec.PlayerOrPlaneswalker()) return "TargetSpec.PlayerOrPlaneswalker()";
        if (spec == TargetSpec.OpponentOrPlaneswalker()) return "TargetSpec.OpponentOrPlaneswalker()";
        if (spec == TargetSpec.CreaturePermanentYouDontControl) return "TargetSpec.CreaturePermanentYouDontControl";
        if (spec == TargetSpec.CreatureOrPlaneswalkerYouDontControl) return "TargetSpec.CreatureOrPlaneswalkerYouDontControl";
        if (spec == TargetSpec.AnyNumberOfCreaturesOrPlaneswalkers)
            return "TargetSpec.AnyNumberOfCreaturesOrPlaneswalkers";
        if (spec.Rules.ControlledByRequest is int controller && spec == TargetSpec.Creature().ControlledByPickOf(controller))
            return $"TargetSpec.Creature().ControlledByPickOf({DefinitionLiterals.Number(controller)})";
        if (spec.Rules.DistinctFromRequest is int first && spec.Max is > 1 and <= 5
            && spec == SeparateTargetDamageRow.OtherDamageTargets(spec.Max, first))
            return $"TargetSpec.Target({DefinitionLiterals.Literal(spec.Description)}, min: 0, max: {DefinitionLiterals.Number(spec.Max)})"
                + $".DistinctFrom({DefinitionLiterals.Number(first)})";
        if (spec == TargetSpec.AnyNumberOfCreaturesOrPlaneswalkersOpponentsControl)
            return "TargetSpec.AnyNumberOfCreaturesOrPlaneswalkersOpponentsControl";
        if (spec == GraveyardTargetPhrase.AnyGraveyardCard) return "GraveyardTargetPhrase.AnyGraveyardCard";
        if (spec == GraveyardTargetPhrase.UpToOnePermanent) return "GraveyardTargetPhrase.UpToOnePermanent";
        if (spec == GraveyardTargetPhrase.UpToOneGraveyardCard) return "GraveyardTargetPhrase.UpToOneGraveyardCard";
        if (spec.Filter is ZoneSelector { Zone: ZoneType.Graveyard } grave && !spec.CountIsX
            && DefinitionTargets.IsLibraryTarget(effect, slot)
            && GraveyardTargetPhrase.PrintForLibrary(spec) == spec.Description
            && (filters is null ? WriteFilter(grave.Filter) : filters.Filter(grave.Filter)) is { } graveFilter)
        {
            filters?.Namespaces.Add("Majik.Core.Zones");
            var graveRules = spec.Rules.NotItsSource ? "new TargetRules(NotItsSource: true)" : "TargetRules.None";
            return "GraveyardTargetPhrase.DescribeForLibrary(new TargetSpec("
                + $"Selector.CardsIn(ZoneType.Graveyard, {graveFilter}), {DefinitionLiterals.Number(spec.Min)}, "
                + $"{DefinitionLiterals.Number(spec.Max)}, {graveRules}))";
        }
        if (spec.Filter is ZoneSelector { IsGraveyard: true } exileZone && !exileZone.IsOwnedGraveyard
            && effect?.ExilesGraveyardTarget(slot) == true
            && GraveyardTargetPhrase.PrintForExile(spec) == spec.Description
            && (filters is null ? WriteFilter(exileZone.Filter) : filters.Filter(exileZone.Filter)) is { } exileFilter)
        {
            filters?.Namespaces.Add("Majik.Core.Zones");
            var scope = exileZone.Graveyard == GraveyardTargetScope.Any ? ""
                : $" {{ Graveyard = GraveyardTargetScope.{exileZone.Graveyard} }}";
            var count = spec.CountIsX ? ".ExactlyX()" : "";
            var exileRules = spec.Rules.NotItsSource ? "new TargetRules(NotItsSource: true)" : "TargetRules.None";
            return $"GraveyardTargetPhrase.DescribeForExile(new TargetSpec(new ZoneSelector(ZoneType.Graveyard, {exileFilter}){scope}, "
                + $"{DefinitionLiterals.Number(spec.Min)}, {DefinitionLiterals.Number(spec.Max)}, {exileRules}){count})";
        }
        if (spec.EachOpponent)
            return spec.OpponentSeat is null && spec is { Min: 0 or 1, Max: 1, MaximumQuantity: null, Filter: ZoneSelector { Zone: ZoneType.Battlefield } }
                && TryWrite(spec with { SeatBinding = null }, filters) is { } basis ? $"{basis}.ForEachOpponent()" : null;
        if (spec.Filter is SpellSelector spells)
            return StackTargetPhrase.Print(spec) == spec.Description && WriteFilter(spells.Filter) is { } words
                ? $"StackTargetPhrase.Describe(new TargetSpec(Selector.Spells({words}), 1, 1, new TargetRules()))" : null;
        if (spec.Filter is StackObjectSelector stackObjects)
            return StackTargetPhrase.Print(spec) == spec.Description
                ? $"StackTargetPhrase.Describe(new TargetSpec(new StackObjectSelector(StackObjectKind.{stackObjects.Kinds}), 1, 1, TargetRules.None))"
                : null;
        if (spec.Filter is SpellOrPermanentSelector alternatives)
            return SpellOrPermanentTargetPhrase.Print(spec) == spec.Description
                && WriteFilter(alternatives.Spell) is { } stack && WriteFilter(alternatives.Permanent) is { } board
                ? $"SpellOrPermanentTargetPhrase.Describe(new TargetSpec(new SpellOrPermanentSelector({stack}, {board}), 1, 1, TargetRules.None))" : null;
        if (spec.Filter is AnnouncedXSelector bounded)
            return WriteAnnouncedX(spec, bounded, filters);
        var live = spec.Filter as GraveyardManaValueSelector;
        if ((live?.Basis ?? spec.Filter) is not ZoneSelector selector
            || spec.Rules.ControlledByRequest is not null
            || (selector.Zone != ZoneType.Battlefield && !selector.IsOwnedGraveyard)
            || (spec.Rules.DistinctFromRequest.HasValue && spec.Rules.NotItsSource)
            || (spec.Rules.NotTheEventObject
                && (spec.Rules.NotItsSource || spec.Rules.DistinctFromRequest.HasValue || selector.IsOwnedGraveyard))
            || (filters is null ? WriteFilter(selector.Filter) : filters.Filter(selector.Filter)) is not { } filter) return null;

        // Generated definitions carry only the typed terms. Their prompt label is derived from those terms.
        try
        {
            if (selector.IsOwnedGraveyard)
            {
                filters?.Namespaces.Add("Majik.Core.Zones");
                if (GraveyardTargetPhrase.Print(spec) != spec.Description) return null;
                var graveyard = $"Selector.CardsIn(ZoneType.Graveyard, {filter})";
                if (live is not null)
                {
                    if (filters is null || live.Maximum.SourceIn(filters) is not { } amount) return null;
                    var inline = live.Inline ? ", Inline: true" : "";
                    graveyard = $"new GraveyardManaValueSelector(new ZoneSelector(ZoneType.Graveyard, {filter}), {amount}{inline})";
                }
                var graveRules = spec.Rules.DistinctFromRequest is { } earlier
                    ? $"new TargetRules(DistinctFromRequest: {DefinitionLiterals.Number(earlier)})"
                    : spec.Rules.NotItsSource ? "new TargetRules(NotItsSource: true)" : "new TargetRules()";
                return $"GraveyardTargetPhrase.Describe(new TargetSpec({graveyard}, {DefinitionLiterals.Number(spec.Min)}, {DefinitionLiterals.Number(spec.Max)}, {graveRules}))";
            }
            if (TargetPhraseFamily.Print(spec) != spec.Description) return null;
        }
        catch (InvalidOperationException)
        {
            return null;
        }

        var min = DefinitionLiterals.Number(spec.Min);
        var max = DefinitionLiterals.Number(spec.Max);
        var rules = spec.Rules.NotItsSource ? "new TargetRules(NotItsSource: true)"
            : spec.Rules.NotTheEventObject ? "new TargetRules(NotTheEventObject: true)" : "new TargetRules()";
        if (spec.Rules.DistinctFromRequest is { } prior)
            rules = $"new TargetRules(DistinctFromRequest: {DefinitionLiterals.Number(prior)})";
        var ceiling = spec.CountIsX ? ".ExactlyX()" : "";
        if (spec.MaximumQuantity is { } quantity)
        {
            if (filters is null || quantity.SourceIn(filters) is not { } amount) return null;
            ceiling = $".UpTo({amount})";
        }
        var describe = spec.Max > 1 && TargetPhraseFamily.TargetWords(spec.Description).EndsWith(" your opponents control", StringComparison.Ordinal)
            ? "DescribeOpponents" : "Describe";
        return $"TargetPhraseFamily.{describe}(new TargetSpec(Selector.Permanents({filter}), {min}, {max}, {rules}){ceiling})";
    }

    private static string? WriteAnnouncedX(TargetSpec spec, AnnouncedXSelector bounded, DefinitionSourceWriter? writer)
    {
        if (bounded is not
            {
                Basis: ZoneSelector { Zone: ZoneType.Battlefield or ZoneType.Graveyard } zone,
                Comparison: var comparison,
            }
            || spec.Rules is not { DistinctFromRequest: null, ControlledByRequest: null, NotTheEventObject: false }
            || (writer is null ? WriteFilter(zone.Filter) : writer.Filter(zone.Filter)) is not { } filter) return null;

        try
        {
            if (TargetPhraseFamily.Print(spec) != spec.Description) return null;
        }
        catch (InvalidOperationException)
        {
            return null;
        }

        if (zone.Zone == ZoneType.Graveyard) writer?.Namespaces.Add("Majik.Core.Zones");
        var basis = zone.Zone == ZoneType.Graveyard
            ? $"Selector.CardsIn(ZoneType.Graveyard, {filter})" : $"Selector.Permanents({filter})";
        var direction = comparison.AtLeast switch { true => "true", false => "false", _ => "null" };
        var selector = comparison is { Measure: XMeasuredBy.ManaValue, Strict: false }
            ? $"{basis}.WithAnnouncedManaValue({(comparison.AtLeast.HasValue ? $"atLeast: {direction}" : "")})"
            : $"new AnnouncedXSelector({basis}, new AnnouncedXComparison(XMeasuredBy.{comparison.Measure}, "
                + $"{direction}, Strict: {(comparison.Strict ? "true" : "false")}))";
        var rules = spec.Rules.NotItsSource ? "new TargetRules(NotItsSource: true)" : "new TargetRules()";
        var min = DefinitionLiterals.Number(spec.Min);
        var max = DefinitionLiterals.Number(spec.Max);
        var describe = zone.Zone == ZoneType.Battlefield && spec.Max > 1
            && spec.Description.EndsWith(" your opponents control" + bounded.Comparison.Wording, StringComparison.Ordinal)
            ? "DescribeOpponents" : "Describe";
        return $"TargetPhraseFamily.{describe}(new TargetSpec({selector}, {min}, {max}, {rules}))";
    }

    /// <summary>The namespaces a written filter's own terms need, besides the ones of every target spec: a writer that takes
    /// a filter from here asks for these too, or the generated file does not compile.</summary>
    internal static IEnumerable<string> NamespacesOf(string source)
    {
        if (source.Contains("ManaColor.", StringComparison.Ordinal)) yield return "Majik.Core.ValueObjects";
        if (source.Contains("CounterType.", StringComparison.Ordinal)) yield return "Majik.Core.Counters";
        if (source.Contains("ZoneType.", StringComparison.Ordinal)) yield return "Majik.Core.Zones";
    }

    internal static string? WriteFilter(ObjectFilter filter) => filter switch
    {
        ObjectFilter.HasCardType { Type: var type } => $"ObjectFilter.Is(CardType.{type})",
        ObjectFilter.IsHistoricObject => "ObjectFilter.Historic",
        ObjectFilter.HasCardSupertype { Supertype: var supertype } => $"ObjectFilter.Is(CardSupertype.{supertype})",
        ObjectFilter.IsAToken => "ObjectFilter.Token",
        ObjectFilter.IsCommander => "new ObjectFilter.IsCommander()",
        ObjectFilter.HasCardSubtype { Subtype: var subtype } => $"ObjectFilter.Is(CardSubtype.{subtype})",
        ObjectFilter.WithKeyword { Keyword: var keyword } => $"ObjectFilter.HasKeyword({DefinitionLiterals.Literal(keyword)})",
        ObjectFilter.Not { A: ObjectFilter.WithKeyword keyword } => $"!{WriteFilter(keyword)}",
        ObjectFilter.Not { A: ObjectFilter.HasCardSubtype subtype } => $"!{WriteFilter(subtype)}",
        ObjectFilter.Not { A: ObjectFilter.IsAToken } => "!ObjectFilter.Token",
        ObjectFilter.NotTheSource => "ObjectFilter.Other",
        ObjectFilter.ControlledByYou => "ObjectFilter.YouControl",
        ObjectFilter.OwnedByTheController => "ObjectFilter.OwnedByYou",
        ObjectFilter.ControlledByAnOpponent => "ObjectFilter.AnOpponentControls",
        ObjectFilter.Not { A: ObjectFilter.ControlledByYou } => "ObjectFilter.OpponentControls",
        ObjectFilter.HasColor { Color: var color } => $"ObjectFilter.Is(ManaColor.{color})",
        ObjectFilter.WithCounters { Kind: null } => "ObjectFilter.HasCounters()",
        ObjectFilter.WithCounters { Kind: var counter } when counter == Counters.CounterType.PlusOnePlusOne =>
            "ObjectFilter.HasCounters(CounterType.PlusOnePlusOne)",
        ObjectFilter.WithCounters { Kind: var counter } when counter == Counters.CounterType.MinusOneMinusOne =>
            "ObjectFilter.HasCounters(CounterType.MinusOneMinusOne)",
        ObjectFilter.WithAttached { Attachment: ObjectFilter.HasCardSubtype { Subtype: Cards.Types.CardSubtype.Aura } } =>
            "ObjectFilter.Enchanted",
        ObjectFilter.IsAttackingNow => "ObjectFilter.Attacking",
        ObjectFilter.IsBlockedNow => "ObjectFilter.Blocked",
        ObjectFilter.IsUnblockedNow => "ObjectFilter.Unblocked",
        ObjectFilter.EnteredThisTurn entry => $"new ObjectFilter.EnteredThisTurn({(entry.SpellsOutBattlefield ? "true" : "false")})",
        ObjectFilter.Blocking => "new ObjectFilter.Blocking()",
        ObjectFilter.HasName n => $"ObjectFilter.Named({DefinitionLiterals.Literal(n.Name)})",
        ObjectFilter.IsTappedNow => "ObjectFilter.Tapped",
        ObjectFilter.IsTransformed => "new ObjectFilter.IsTransformed()",
        ObjectFilter.IsModified => "new ObjectFilter.IsModified()",
        ObjectFilter.IsSuspected => "ObjectFilter.Suspected",
        ObjectFilter.Not(ObjectFilter.IsTappedNow) => "!ObjectFilter.Tapped",
        ObjectFilter.PowerCompared { Value: var value, AtLeast: var atLeast } =>
            $"ObjectFilter.PowerAt{(atLeast ? "Least" : "Most")}({DefinitionLiterals.Number(value)})",
        ObjectFilter.PermanentManaValue { Value: var value, AtLeast: var atLeast } =>
            $"ObjectFilter.PermanentManaValue{(atLeast switch { true => "AtLeast", false => "AtMost", null => "Exactly" })}"
            + $"({DefinitionLiterals.Number(value)})",
        ObjectFilter.SpellManaValue { Value: var value, AtLeast: var atLeast } => (value, atLeast) switch
        {
            (null, null) => "ObjectFilter.SpellManaValueIsX",
            (null, _) => $"ObjectFilter.SpellManaValueAt{(atLeast.Value ? "Least" : "Most")}X",
            ({ } number, _) => $"ObjectFilter.SpellManaValue{(atLeast switch { true => "AtLeast", false => "AtMost", null => "Exactly" })}"
                + $"({DefinitionLiterals.Number(number)})",
        },
        ObjectFilter.ToughnessCompared { Value: var value, AtLeast: var atLeast } =>
            $"ObjectFilter.ToughnessAt{(atLeast ? "Least" : "Most")}({DefinitionLiterals.Number(value)})",
        ObjectFilter.CardManaValue { AtMost: var value } =>
            $"ObjectFilter.CardManaValueAtMost({DefinitionLiterals.Number(value)})",
        ObjectFilter.ColorsCounted { Several: var several } => several ? "ObjectFilter.Multicolored" : "ObjectFilter.Monocolored",
        ObjectFilter.Not { A: ObjectFilter.HasCardType type } => $"!{WriteFilter(type)}",
        ObjectFilter.Not { A: ObjectFilter.HasCardSupertype supertype } => $"!{WriteFilter(supertype)}",
        ObjectFilter.Not { A: ObjectFilter.IsHistoricObject historic } => $"!{WriteFilter(historic)}",
        ObjectFilter.Not { A: ObjectFilter.HasColor color } => $"!{WriteFilter(color)}",
        // "Colorless": none of the five colors (CR 105.2c).
        ObjectFilter.Not { A: var colors } when filter.Equals(Families.TargetPhraseFamily.Colorless) => WriteFilter(colors) is { } any ? $"!{any}" : null,
        ObjectFilter.AnyObject => "ObjectFilter.Any",
        ObjectFilter.And(var left, var right) => Join(left, "&", right),
        ObjectFilter.Or(var left, var right) => Join(left, "|", right),
        _ => null,
    };

    private static string? Join(ObjectFilter left, string op, ObjectFilter right) =>
        WriteFilter(left) is { } a && WriteFilter(right) is { } b ? $"({a} {op} {b})" : null;
}

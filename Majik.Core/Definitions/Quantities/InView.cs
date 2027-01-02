using Majik.Core.CardText;
using Majik.Core.CardText.Families;
using Majik.Core.Effects;
using Majik.Core.Layers;
using Majik.Core.Targeting;
using Majik.Core.Zones;

namespace Majik.Core.Definitions;

public abstract partial record QuantityDef
{
    /// <summary>A quantity from the current characteristics, read as the instruction resolves (CR 608.2h).</summary>
    internal sealed record InView(Quantity Expression) : QuantityDef
    {
        internal bool SpellsOutOffset { get; init; }
        internal bool PrintsAndOr { get; init; }

        internal bool CountsNamedGraveyardCards => NamesInGraveyard(Expression);

        private static bool NamesInGraveyard(Quantity amount) => amount switch
        {
            Quantity.CountOf { Selector: ZoneSelector { Zone: ZoneType.Graveyard,
                Filter: ObjectFilter.HasName or ObjectFilter.And(_, ObjectFilter.HasName) } } => true,
            Quantity.Sum(var first, var second) => NamesInGraveyard(first) || NamesInGraveyard(second),
            _ => false,
        };

        internal override Game.DamageDivisionSpec DivideAtAnnouncement(int targetSlot) => new(0, targetSlot) { AnnouncementAmount = Expression };

        internal override int Evaluate(EffectContext context)
        {
            if (!CountsNamedGraveyardCards) return LiveDefinition.Evaluate(Expression, context.PermanentScope);
            var spell = context.Resolution.ResolvingSpellCopy?.Card
                ?? (context.SourceCard is { Zone: ZoneType.Stack } source ? source : null);
            return LiveDefinition.Evaluate(Expression, context.PermanentScope with
                { CountingSpell = spell is null ? default : Cards.CardNames.Current(spell) });
        }

        internal override int OnEntry(ZoneMoveIntent entry, Cards.Permanent source, Players.Player you) =>
            LiveDefinition.Evaluate(Expression, new LiveScope(source, you, source.ActiveEffects));

        internal override bool CanReadForPlayer => LiveDefinition.NeedsNoSource(Expression);

        internal override int For(Players.Player you) =>
            LiveDefinition.Evaluate(Expression, new LiveScope(null, you, you.Game?.Services.Effects));

        internal override int ForCast(Players.Player you, Cards.Card spell) =>
            LiveDefinition.Evaluate(Expression, new LiveScope(null, you, you.Game?.Services.Effects)
                { ProposedSpell = spell, CountingSpell = CountsNamedGraveyardCards ? Cards.CardNames.Current(spell) : default });

        internal override (Layers.Quantity Expression, int? Each)? AsCounted => (Expression, null);

        internal override string? CountedNoun(bool plural) => CountNoun.Print(Expression, plural, asItResolves: true, andOr: PrintsAndOr);

        internal override string? CountValueWords => Expression switch
        {
            Quantity.GreatestPowerOf { Selector: ZoneSelector selector } greatest =>
                GreatestWords(greatest.Toughness ? SharedQuantityWords.GreatestToughness : SharedQuantityWords.Greatest, selector),
            Quantity.GreatestManaValueOf { Selector: ZoneSelector { Zone: ZoneType.Battlefield } selector } =>
                GreatestWords(CountNoun.GreatestMana, selector),
            var life when life == Quantity.YourLife => CountNoun.LifeTotalWords,
            _ => CountQuantityFamily.PrintOffset(Expression, SpellsOutOffset),
        };

        private static string? GreatestWords(string prefix, ZoneSelector selector) =>
            CountNoun.Print(Quantity.Count(selector), plural: true, asItResolves: true) is { } noun ? prefix + noun : null;

        // Before the cast: the card is still where it is cast from, and is not counted there (CR 601.2a). A count that reads
        // its source is not known yet.
        internal override bool AboveZero(Game.SpellEmptinessProbe probe) =>
            Expression is not Quantity.CountOf { Selector: ZoneSelector zone } || !LiveDefinition.NeedsNoSource(zone.Filter)
            || LiveDefinition.Evaluate(Expression, new LiveScope(null, probe.Caster, null) { ProposedSpell = probe.Spell }) > 0;

        internal override string? SourceIn(DefinitionSourceWriter writer) => Expression switch
        {
            Quantity.GreatestPowerOf { Selector: ZoneSelector zone } greatest =>
                SourceOf(greatest.Toughness ? "GreatestToughness" : "GreatestPower", zone, writer),
            Quantity.GreatestManaValueOf { Selector: ZoneSelector zone } => SourceOf("GreatestManaValue", zone, writer),
            _ => CardText.Families.QuantitySource.Write(Expression, writer) is { } counted
                ? writer.Using("Majik.Core.Layers", $"new QuantityDef.InView({counted})"
                    + ((SpellsOutOffset, PrintsAndOr) switch
                    {
                        (true, true) => " { SpellsOutOffset = true, PrintsAndOr = true }",
                        (true, false) => " { SpellsOutOffset = true }",
                        (false, true) => " { PrintsAndOr = true }",
                        _ => "",
                    })) : null,
        };

        private static string? SourceOf(string method, ZoneSelector zone, DefinitionSourceWriter writer) =>
            zone.Zone == ZoneType.Battlefield && zone == Selector.Permanents(zone.Filter)
            && writer.Filter(zone.Filter) is { } filter
                ? writer.Using("Majik.Core.Layers", $"new QuantityDef.InView(Quantity.{method}(Selector.Permanents({filter})))")
                : null;
    }
}

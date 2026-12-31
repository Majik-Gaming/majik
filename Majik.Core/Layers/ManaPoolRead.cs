using Majik.Core.Targeting;

namespace Majik.Core.Layers;

// Summarize the expression once, when its definition is constructed. Repeated
// operands count each time they occur: a sum can use the same value twice.
internal readonly record struct ManaPoolRead(bool ReadsPool, long Constants)
{
    private static ManaPoolRead Number(long value) => new(false, Math.Abs(value));
    private static ManaPoolRead Upper(int max) => max == int.MaxValue ? default : Number(max);
    public static ManaPoolRead operator +(ManaPoolRead a, ManaPoolRead b) =>
        new(a.ReadsPool || b.ReadsPool, checked(a.Constants + b.Constants));

    internal static ManaPoolRead Of(object? expression) => expression switch
    {
        ContinuousEffectDef d => d.Parts.Aggregate(Of(d.Affects), (sum, p) => sum + Of(p)),
        SourceSelector s => Of(s.Filter),
        AttachedToSelector s => Of(s.Filter),
        ZoneSelector s => Of(s.Filter),
        AnnouncedXSelector s => Of(s.Basis),
        GraveyardManaValueSelector s => Of(s.Basis),
        CastManaValuePermanentSelector s => Of(s.Filter),
        ObjectFilter.UnspentManaBelow f => Of(f.Amount) + Of(f.Relative) + Number(f.Threshold),
        ObjectFilter.DevotionBelow f => Number(f.Threshold),
        ObjectFilter.SourceCounters f => Number(f.Min) + Upper(f.Max),
        ObjectFilter.YouControlOne f => Of(f.Matching),
        ObjectFilter.YouControlSeveral f => Number(f.Count) + Of(f.Matching),
        ObjectFilter.AnyOnTheBattlefield f => Of(f.Matching),
        ObjectFilter.DeclarationBattlefieldCount f => Of(f.Matching),
        ObjectFilter.AnyOpponentWith f => Of(f.Condition),
        ObjectFilter.WithCounters f when f.AtLeast > 1 => Number(f.AtLeast),
        ObjectFilter.ReadAs f => Of(f.Condition),
        ObjectFilter.ReadAsController f => Of(f.Condition),
        ObjectFilter.GraveyardQuantity f => Of(f.Condition.Measure),
        ObjectFilter.WithAttached f => Of(f.Attachment),
        ObjectFilter.AttachedToMatching f => Of(f.Host),
        ObjectFilter.SourceMatches f => Of(f.Condition),
        ObjectFilter.ExiledWithIt f => Of(f.Card),
        ObjectFilter.And f => Of(f.A) + Of(f.B),
        ObjectFilter.Or f => Of(f.A) + Of(f.B),
        ObjectFilter.Not f => Of(f.A),
        LayerPart.PtCda p => Of(p.Formula),
        LayerPart.PtSet p => Of(p.Formula),
        LayerPart.PtModify p => Of(p.Delta),
        LayerPart.Rule p when p.Change is RuleChange.ForbidsAttack rule => Of(rule.When),
        PtFormula p => Of(p.Power) + Of(p.Toughness),
        LayerPart.Abilities p when p.Change is AbilityChange.AddAbilities add =>
            add.Added.Aggregate(default(ManaPoolRead), (sum, a) => sum + Of(a)),
        LayerPart.Copy p => Of(p.Spec),
        CopySpec s => Number(s.Values.Power ?? 0) + Number(s.Values.Toughness ?? 0)
            + Number(s.BackFaceLoyalty ?? 0) + Number(ValueObjects.ManaCost.Parse(s.Values.ManaCost).TotalValue)
            + Number(s.KeywordValues.Sum(k => Math.Abs((long)k.Value)))
            + s.Values.Abilities.Aggregate(default(ManaPoolRead), (sum, a) => sum + Of(a.Def)),
        AbilityDef.Keyword k => Number(k.Value ?? 0),
        AbilityDef.Static s => s.Effect.ManaRead,
        Quantity.Sum q => Of(q.A) + Of(q.B),
        Quantity.Negated q => Of(q.A),
        Quantity.AtLeastZero q => Of(q.A),
        Quantity.Product q => Of(q.A) + Number(q.Times),
        Quantity.BasicLandTypesOf q => Of(q.Selector),
        Quantity.CountOf q => Of(q.Selector),
        Quantity.GreatestPowerOf q => Of(q.Selector),
        Quantity.GreatestManaValueOf q => Of(q.Selector),
        Quantity.TotalManaValueOf q => Of(q.Selector),
        Quantity.CardTypesOf q => Of(q.Selector),
        Quantity.ManaValuesOf q => Of(q.Selector),
        Quantity.DistinctOf q => Of(q.Selector),
        Quantity.Constant q => Number(q.Value),
        Quantity.BandedByCounters q => q.Bands.Aggregate(default(ManaPoolRead),
            (sum, b) => sum + Number(b.Min) + Upper(b.Max) + Number(b.Value)),
        Quantity.OfLastExiled q => Of(q.Card),
        Quantity.UnspentMana => new(true, 0),
        _ => default
    };
}

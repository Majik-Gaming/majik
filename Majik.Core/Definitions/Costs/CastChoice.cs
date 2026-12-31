using Majik.Core.Costs;
using Majik.Core.Events;
using Majik.Core.ValueObjects;

namespace Majik.Core.Definitions;

public abstract partial record CostDef
{
    /// <summary>CR 601.2b,f: choose one required payment in printed order. A mana choice joins the total cost.</summary>
    public sealed record CastChoice(Seq<CostDef> Options) : CostDef
    {
        internal static string? Words(CostDef option) =>
            option is Mana mana ? $"pay {mana.Cost}" : option.RequiredCastWords();

        internal override string? RequiredCastWords() => string.Join(" or ", Options.Select(Words));

        internal override ICost Bind(CostContext context) =>
            throw new NotSupportedException("A cast payment choice belongs to a spell (CR 601.2b).");

        internal override IAdditionalCost AsAdditionalCost() => BindOptions(bus: null, legacy: false);

        internal override IAdditionalCost BindLegacyAdditionalCost(IEventBus? bus) => BindOptions(bus, legacy: true);

        private OneOfAdditionalCost BindOptions(IEventBus? bus, bool legacy)
        {
            var parts = new List<IAdditionalCost>();
            ManaCost? mana = null;
            int? manaIndex = null;
            foreach (var option in Options)
            {
                if (option is Mana paid)
                {
                    mana = ManaCost.Parse(paid.Cost);
                    manaIndex = parts.Count;
                }
                else
                {
                    parts.Add(legacy ? option.BindLegacyAdditionalCost(bus) : option.AsAdditionalCost());
                }
            }
            return new(parts, mana, manaIndex, labels: Options.Select(option => Words(option)!).ToArray());
        }
    }
}

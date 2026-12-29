using Majik.Core.Cards;
using Majik.Core.Tokens;

namespace Majik.Core.Players.Agents.BotPolicies;

/// <summary>CR 701.36, 701.47. Rank the legal selection using only visible creatures.</summary>
internal sealed class CreatureActionChoices(IReadOnlyList<Permanent> options, bool Copy) : IReadOnlyList<ICard>
{
    public int Count => options.Count;
    public ICard this[int index] => options[index];
    public IEnumerator<ICard> GetEnumerator() => options.GetEnumerator();
    System.Collections.IEnumerator System.Collections.IEnumerable.GetEnumerator() => GetEnumerator();

    internal Permanent Best()
    {
        Func<Permanent, int> score = Copy ? CopyValue : ArmyValue;
        return options.MaxBy(score)!;
    }

    internal static int CopyValue(Permanent card)
    {
        var values = TokenFactory.CopiableValuesOf(card);
        return 3 * values.Power + 2 * values.Toughness + (values.Keywords?.Count ?? 0);
    }

    internal static int ArmyValue(Permanent card) =>
        3 * card.GetEffectivePower() + 2 * card.GetEffectiveToughness()
        + (card.HasEffectiveKeyword("Flying") || card.HasEffectiveKeyword("Menace") ? 5 : 0);

    /// <summary>Use the shared hand valuation for the legal cards the conniver can discard.</summary>
    internal sealed class Discards(IReadOnlyList<ICard> eligible) : IReadOnlyList<ICard>
    {
        public int Count => eligible.Count;
        public ICard this[int index] => eligible[index];
        public IEnumerator<ICard> GetEnumerator() => eligible.GetEnumerator();
        System.Collections.IEnumerator System.Collections.IEnumerable.GetEnumerator() => GetEnumerator();

        internal ICard Best(Player chooser) => DiscardCostPolicy.Choose(chooser, eligible);
    }
}

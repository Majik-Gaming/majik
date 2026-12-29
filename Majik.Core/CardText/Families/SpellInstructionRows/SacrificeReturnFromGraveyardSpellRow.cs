using Majik.Core.Cards.Types;
using Majik.Core.Definitions;
using Majik.Core.Targeting;

namespace Majik.Core.CardText.Families.SpellInstructionRows;

/// <summary>Offer a sacrifice as a spell resolves, then return the matching group in one move (CR 118.12, 603.6a).</summary>
internal sealed class SacrificeReturnFromGraveyardSpellRow : SpellInstructionRow
{
    private const string Start = "return all ";
    private const string Other = "other ";
    private const string End = "creature cards from your graveyard to the battlefield";

    internal override string Id => "sacrifice-return-from-graveyard";

    internal override bool Candidate(string paragraph) =>
        paragraph.StartsWith("You may sacrifice ", StringComparison.Ordinal)
        && paragraph.EndsWith(End + ".", StringComparison.Ordinal);

    internal override EffectDef? Read(Phrase words, IGrammar grammar)
    {
        if (!words.Text.StartsWith("you may sacrifice ", StringComparison.Ordinal)
            || MayPayRow.ReadOffer(words, grammar) is not (CostDef.Sacrifice price, var then)
            || ReadGroup(then.Text) is not { } group) return null;
        return new EffectDef.MayPay(price, new EffectDef.ReturnFromGraveyard(group, new ReturnTo.Battlefield()));
    }

    internal override bool Accepts(SpellDef spell) =>
        spell is { Targets.Count: 0, Effect: EffectDef.MayPay
        {
            Form: EffectDef.PaymentForm.IfPaid, Who: null, Otherwise: null,
            Price: CostDef.Sacrifice price,
            Then: EffectDef.ReturnFromGraveyard
            {
                Who: Affected.YourGraveyardCards group,
                To: ReturnTo.Battlefield { Tapped: false },
            },
        } } && MayPayRow.ReadsSacrifice(price) && PrintNoun(group.Filter) is not null;

    internal override string? Render(SpellDef spell)
    {
        var paid = (EffectDef.MayPay)spell.Effect;
        var group = (Affected.YourGraveyardCards)((EffectDef.ReturnFromGraveyard)paid.Then!).Who;
        var then = Start + (group.ExceptSacrificed ? Other : "") + PrintNoun(group.Filter) + End;
        return MayPayRow.RenderOffer(paid.Price, then, Grammar.Engine.Start());
    }

    private static Affected.YourGraveyardCards? ReadGroup(string text)
    {
        if (!text.StartsWith(Start, StringComparison.Ordinal) || !text.EndsWith(End, StringComparison.Ordinal)
            || text.Length < Start.Length + End.Length) return null;
        var noun = text[Start.Length..^End.Length];
        var other = noun.StartsWith(Other, StringComparison.Ordinal);
        if (other) noun = noun[Other.Length..];
        var creature = ObjectFilter.Is(CardType.Creature);
        if (noun.Length == 0) return new(creature, other);
        if (!noun.EndsWith(' ')) return null;
        var types = noun[..^1].Split(" and ", StringSplitOptions.None);
        var first = GraveyardTargetPhrase.ReadCreatureSubtype(types[0]);
        if (first is not { } a) return null;
        return types switch
        {
            [_] => new(creature & ObjectFilter.Is(a), other),
            [_, var second] when GraveyardTargetPhrase.ReadCreatureSubtype(second) is { } b && a != b =>
                new(creature & (ObjectFilter.Is(a) | ObjectFilter.Is(b)), other),
            _ => null,
        };
    }

    private static string? PrintNoun(ObjectFilter filter) => filter switch
    {
        ObjectFilter.HasCardType(CardType.Creature) => "",
        ObjectFilter.And(ObjectFilter.HasCardType(CardType.Creature), ObjectFilter.HasCardSubtype(var a)) => $"{a} ",
        ObjectFilter.And(ObjectFilter.HasCardType(CardType.Creature),
            ObjectFilter.Or(ObjectFilter.HasCardSubtype(var a), ObjectFilter.HasCardSubtype(var b))) => $"{a} and {b} ",
        _ => null,
    };
}

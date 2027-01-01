using System.Text.RegularExpressions;
using Majik.Core.Definitions;
using Majik.Core.Targeting;
using Majik.Core.Tokens;

namespace Majik.Core.CardText.Families;

/// <summary>
/// "Create a Treasure token", "create two tapped Powerstone tokens", "investigate" (CR 111.10, 701.7a, 701.16a): the
/// instruction of any ability that makes predefined tokens for its controller, as one effect a frame reads (an activated
/// ability's, a triggered ability's, a Saga chapter's, a Class level's). The count can be fixed, announced
/// (CR 107.3), counted at resolution (CR 608.2h), or "that many" from one combat hit (CR 120.4b, 510.2). A Role is
/// created attached to a creature and stays with <see cref="PredefinedTokenFamily"/>, which also keeps every whole line it
/// reads today: a line is read whole by one family only, so the triggered frame leaves those lines to it.
/// </summary>
/// <remarks>
/// The sentence is read with its first letter in either case, as each frame hands it over; it is written in lower case, and
/// a frame that starts a sentence capitalises it. The resolution is <see cref="Effects.CreatePredefinedTokenEffect"/>'s, the
/// one that mints a token, so a doubler (CR 614.16), "tapped" and the Clue of an investigation are its own.
/// </remarks>
public sealed class PredefinedTokensEffectFamily : INodeFamily<EffectDef.CreatePredefinedTokens>
{
    private const string Investigate = "investigate";

    /// <summary>The largest number the family reads: "create ten tapped Treasure tokens".</summary>
    private static readonly string[] Numbers = ["a", "two", "three", "four", "five", "six", "seven", "eight", "nine", "ten"];

    private static readonly IReadOnlyList<PredefinedToken> Tokens = [.. PredefinedToken.All.Where(t => !t.IsAura)];

    private static readonly Regex Create = new(
        @"^create (?<n>an?|two|three|four|five|six|seven|eight|nine|ten|that many|X) (?<tapped>tapped )?(?<token>"
        + string.Join("|", Tokens.Select(t => Regex.Escape(t.Name))) + @") (?<noun>tokens?)$",
        RegexOptions.CultureInvariant);

    public string Id => "effect.create-predefined-tokens";

    public NodeKind Kind => NodeKind.Effect;

    public Type NodeType => typeof(EffectDef.CreatePredefinedTokens);

    public FamilyInfo Info { get; } = new()
    {
        Rules = ["CR 111.2", "CR 111.10", "CR 113.7a", "CR 614.16", "CR 701.7a", "CR 701.16a"],
        Item = "Majik-Gaming/majik#6569",
        // Its claims come through PredefinedTokenFamily for the whole lines it reads; a line of another shape is claimed
        // by the family of its frame once that family plays this instruction.
        Form = ProofForm.PerCardGames,
    };

    public EffectDef.CreatePredefinedTokens? Read(Phrase phrase, IGrammar grammar)
    {
        var text = SliceInfo.Lower(phrase.Text);
        var investigations = text switch { Investigate => 1, "investigate twice" => 2, "investigate three times" => 3, _ => 0 };
        if (investigations > 0) return new(QuantityDef.Of(investigations), PredefinedToken.Clue, Investigate: true);
        var slot = TokenBatchCount.Read(ref text, phrase, grammar);
        var batchCount = slot?.Count;
        if (Create.Match(text) is not { Success: true } m) return null;

        var token = PredefinedToken.Named(m.Groups["token"].Value);
        var tapped = m.Groups["tapped"].Success;
        var number = m.Groups["n"].Value;
        if (number == "X")
            return batchCount is not null && m.Groups["noun"].Value == "tokens"
                ? new(batchCount, token, tapped) { CountWording = slot?.Wording, ExplicitYou = slot?.ExplicitYou == true } : null;
        if (number == "that many")
            return m.Groups["noun"].Value == "tokens" && SupportsCombatDamage(token)
                && QuantityDef.TriggeringEventAmount.DamageOf(phrase.EventAmount) is { } eventAmount
                ? new(eventAmount, token, tapped) : null;
        var count = number is "a" or "an" ? 1 : Array.IndexOf(Numbers, number) + 1;
        // The words agree with the number, so a node renders back to the words it was read from.
        if (m.Groups["noun"].Value != (count == 1 ? "token" : "tokens") || count == 1 && number != Article(token, tapped)) return null;
        if (slot is not { } batch) return new(QuantityDef.Of(count), token, tapped);
        return TokenBatchCount.PrintedMultiplier(batch.Count, batch.Wording) == count
            ? new(batch.Count, token, tapped) { CountWording = batch.Wording, ExplicitYou = batch.ExplicitYou } : null;
    }

    public string Render(EffectDef.CreatePredefinedTokens node, IRenderer renderer)
    {
        if (node.Creator is { } target && (!node.HasTargetPlayerCreator || renderer.Target(target.Slot) != TargetSpec.Player()))
            throw new InvalidOperationException($"{Id} requires a matching target player for {node}.");
        if (node.Investigate && node.Count is QuantityDef.Fixed { Value: var investigations })
            return investigations switch
            {
                1 => Investigate,
                2 => "investigate twice",
                3 => "investigate three times",
                _ => throw new InvalidOperationException($"{Id} does not write {node}."),
            };

        if (node.Investigate) throw new InvalidOperationException($"{Id} does not write {node}.");

        if (node.CountWording is { } wording && (node.Creator is not null || !TokenBatchCount.CanWrite(node.Count, wording)))
            throw new InvalidOperationException($"{Id} does not write {node}.");
        var printedCount = TokenBatchCount.PrintedMultiplier(node.Count, node.CountWording) ?? node.Count.Printed;
        var singular = printedCount == 1;
        string number;
        if (node.CountWording == CountedTokenWording.EqualTo)
            number = "";
        else if (node.CountWording is not null && printedCount is >= 1 and <= 10)
            number = (singular ? Article(node.Token, node.Tapped) : Numbers[printedCount.Value - 1]) + " ";
        else if (TokenBatchCount.IsVariableCreation(node))
            number = "X ";
        else if (QuantityDef.TriggeringEventAmount.IsDamage(node.Count) && SupportsCombatDamage(node.Token))
            number = "that many ";
        else if (node.Count is QuantityDef.Fixed { Value: >= 1 and <= 10 } fixedCount)
            number = (singular ? Article(node.Token, node.Tapped) : Numbers[fixedCount.Value - 1]) + " ";
        else
            throw new InvalidOperationException($"{Id} does not write {node}.");
        var verb = node.Creator is not null ? "target player creates" : node.ExplicitYou ? "you create" : "create";
        var batch = $"{verb} {number}{(node.Tapped ? "tapped " : "")}{node.Token.Name} token{(singular ? "" : "s")}";
        return node.CountWording is { } placement ? TokenBatchCount.Write(batch, node.Count, placement, renderer)
            : number == "X " && TokenBatchCount.CountedWords(node.Count) is { } words ? batch + TokenBatchCount.WhereX + words : batch;
    }

    internal static bool SupportsCombatDamage(PredefinedToken token) =>
        token == PredefinedToken.Treasure || token == PredefinedToken.Blood;

    // "a tapped Incubator token", "an Incubator token": the article goes with the word after it.
    private static string Article(PredefinedToken token, bool tapped) => SliceInfo.Article(tapped ? "tapped" : token.Name);
}

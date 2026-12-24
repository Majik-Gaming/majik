using System.Text.RegularExpressions;
using Majik.Core.Definitions;
using Majik.Core.Effects;
using Majik.Core.Targeting;
using Majik.Core.ValueObjects;

namespace Majik.Core.CardText.Families;

/// <summary>"untap up to three lands": nothing is targeted, and the lands are chosen as the effect resolves, whoever
/// controls them (CR 115.10a, 608.2d). Only lands have a game.</summary>
public sealed partial class UntapChosenEffectFamily : INodeFamily<EffectDef.UntapChosen>
{
    [GeneratedRegex(@"^untap up to (?<count>two|three|four|five|six|seven) lands$")]
    private static partial Regex Words();

    // The counts the pool prints go to seven.
    private static readonly string[] Numbers = ["zero", "one", "two", "three", "four", "five", "six", "seven"];

    public string Id => "effect.untap-chosen";

    public NodeKind Kind => NodeKind.Effect;

    public Type NodeType => typeof(EffectDef.UntapChosen);

    public FamilyInfo Info { get; } = new()
    {
        Rules = ["CR 115.10a", "CR 608.2d", "CR 701.26b"],
        Item = "https://github.com/users/bg9m9r/projects/4?pane=issue&itemId=352985043",
        Form = ProofForm.PerCardGames,
    };

    internal static Affected.Each Lands { get; } = new(Selector.Permanents(ObjectFilter.Is(Cards.Types.CardType.Land)));

    public EffectDef.UntapChosen? Read(Phrase phrase, IGrammar grammar) =>
        Words().Match(SliceInfo.Lower(phrase.Text)) is { Success: true } match
            ? new EffectDef.UntapChosen(Lands, Array.IndexOf(Numbers, match.Groups["count"].Value))
            : null;

    public string Render(EffectDef.UntapChosen node, IRenderer renderer) =>
        node.From == Lands && node.Count is >= 2 and <= 7
            ? $"untap up to {Numbers[node.Count]} lands"
            : throw new InvalidOperationException($"No wording for {node}.");
}

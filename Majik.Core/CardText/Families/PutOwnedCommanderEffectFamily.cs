using Majik.Core.Definitions;
using Majik.Core.Zones;

namespace Majik.Core.CardText.Families;

/// <summary>Read the choice and destination of a command-zone move (CR 608.2d, 903.3).
/// The optional battlefield continuation grants haste and returns that object (CR 400.7, 603.7).</summary>
public sealed class PutOwnedCommanderEffectFamily : INodeFamily<EffectDef.PutOwnedCommander>
{
    internal const string CommandZone = "from the command zone";
    internal const string HasteAndReturn = ". It gains haste. Return it to the command zone at the beginning of the next end step";
    private const string May = "you may ";
    private const string Put = "put ";
    private const string Into = " into your ";
    private const string Onto = " onto the ";
    private const string YourCommander = "your commander";
    private const string ACommanderYouOwn = "a commander you own";

    public string Id => "effect.put-owned-commander";
    public NodeKind Kind => NodeKind.Effect;
    public Type NodeType => typeof(EffectDef.PutOwnedCommander);
    public FamilyInfo Info { get; } = new()
    {
        Rules = ["CR 400.7", "CR 603.7", "CR 608.2d", "CR 903.3", "CR 903.9b"],
        Item = "https://github.com/users/bg9m9r/projects/4?pane=issue&itemId=359237572",
        Form = ProofForm.PerCardGames,
    };

    public EffectDef.PutOwnedCommander? Read(Phrase phrase, IGrammar grammar)
    {
        var text = phrase.Text.AsSpan();
        var optional = text.StartsWith(May, StringComparison.Ordinal);
        if (optional) text = text[May.Length..];
        if (!text.StartsWith(Put, StringComparison.Ordinal)) return null;
        text = text[Put.Length..];
        var rider = text.EndsWith(HasteAndReturn, StringComparison.Ordinal);
        if (rider) text = text[..^HasteAndReturn.Length];
        if (text.StartsWith(YourCommander + Into, StringComparison.Ordinal)
            && text.EndsWith(" " + CommandZone, StringComparison.Ordinal))
        {
            var destination = text[(YourCommander.Length + Into.Length)..^(CommandZone.Length + 1)];
            return destination is "hand" && !rider ? new(ZoneType.Hand, optional) : null;
        }

        if (text.StartsWith(ACommanderYouOwn + " " + CommandZone + Onto, StringComparison.Ordinal))
        {
            var destination = text[(ACommanderYouOwn.Length + 1 + CommandZone.Length + Onto.Length)..];
            return destination is "battlefield" ? new(ZoneType.Battlefield, optional, rider) : null;
        }

        return null;
    }

    public string Render(EffectDef.PutOwnedCommander node, IRenderer renderer) =>
        (node.Optional ? May : "") + Put + (node.Destination == ZoneType.Hand
            ? YourCommander + Into + "hand " + CommandZone
            : ACommanderYouOwn + " " + CommandZone + Onto + "battlefield")
        + (node.HasteAndReturn ? HasteAndReturn : "");
}

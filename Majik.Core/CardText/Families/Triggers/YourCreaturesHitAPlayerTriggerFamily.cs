using System.Globalization;
using Majik.Core.Cards.Types;
using Majik.Core.Definitions;
using Majik.Core.Targeting;

namespace Majik.Core.CardText.Families;

/// <summary>"Whenever one or more creatures you control [with power N or greater] deal combat damage to a player"
/// (CR 510.2, 603.2c): once for each player hit at one time.</summary>
public sealed class YourCreaturesHitAPlayerTriggerFamily : INodeFamily<TriggerDef.YourCreaturesHitAPlayer>
{
    private const string Prefix = "Whenever one or more creatures you control";
    private const string Suffix = " deal combat damage to a player";
    private const string PowerPrefix = " with power ";
    private const string PowerSuffix = " or greater";

    private static readonly ObjectFilter Creatures = ObjectFilter.Is(CardType.Creature);

    public string Id => "trigger.your-creatures-hit";

    public NodeKind Kind => NodeKind.Trigger;

    public Type NodeType => typeof(TriggerDef.YourCreaturesHitAPlayer);

    public FamilyInfo Info { get; } = TriggerPhrases.Info("CR 603.1", "CR 603.2c", "CR 510.2");

    public TriggerDef.YourCreaturesHitAPlayer? Read(Phrase phrase, IGrammar grammar)
    {
        var text = phrase.Text;
        if (!text.StartsWith(Prefix, StringComparison.Ordinal) || !text.EndsWith(Suffix, StringComparison.Ordinal)
            || text.Length < Prefix.Length + Suffix.Length) return null;
        var rider = text[Prefix.Length..^Suffix.Length];
        if (rider.Length == 0) return new(Creatures);
        if (!rider.StartsWith(PowerPrefix, StringComparison.Ordinal) || !rider.EndsWith(PowerSuffix, StringComparison.Ordinal)
            || rider.Length <= PowerPrefix.Length + PowerSuffix.Length) return null;
        var number = rider[PowerPrefix.Length..^PowerSuffix.Length];
        return int.TryParse(number, NumberStyles.None, CultureInfo.InvariantCulture, out var power)
            && number == power.ToString(CultureInfo.InvariantCulture)
                ? new(Creatures & ObjectFilter.PowerAtLeast(power))
                : null;
    }

    public string Render(TriggerDef.YourCreaturesHitAPlayer node, IRenderer renderer)
    {
        if (node.Creatures == Creatures) return Prefix + Suffix;
        if (node.Creatures is ObjectFilter.And(var left, ObjectFilter.PowerCompared { AtLeast: true, Value: var power })
            && left == Creatures)
            return string.Create(CultureInfo.InvariantCulture, $"{Prefix}{PowerPrefix}{power}{PowerSuffix}{Suffix}");
        throw new InvalidOperationException($"{Id} does not write {node}.");
    }
}

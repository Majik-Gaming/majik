using Majik.Core.CardText.Families;
using Majik.Core.Definitions;
using Majik.Core.Layers;
using Majik.Core.Targeting;
using Majik.Core.Tokens;
using Majik.Core.Zones;

namespace Majik.Core.CardText;

public sealed partial class ZoneAbilityFamily
{
    private const string DiscardSource = "Discard this card";
    private const string TreasureInstruction = "Create a Treasure token.";

    public override Seq<AbilityDef>? Define(LineReading reading) =>
        TryRender(reading) is { } text
            && (reading.Parameters.EndsWith(";" + DiscardSource, StringComparison.Ordinal) && HandDiscardFrame(text) is { } hand
                ? hand : reading.Rest?.StartsWith(Channel + Separator, StringComparison.Ordinal) == true
                    ? ChannelSearchFrame(text) : GraveyardReturnFrame(text) ?? GraveyardExileFrame(text)) is { } frame
            ? Seq.Of<AbilityDef>(frame)
            : null;

    // CR 113.6, 602.2b: the source must still be in hand when the printed cost is paid.
    // Other zone readings keep their existing proof until their complete frames are supported.
    internal static ActivatedAbilityDef? HandDiscardFrame(string text)
    {
        if (!text.Contains(DiscardSource + ": ", StringComparison.Ordinal)
            || ReadAbility(text) is not { Zone: ZoneType.Hand, Label.Length: 0, Riders.Count: 0 } line
            || line.Cost.Split(", ") is not [var mana, DiscardSource])
            return null;

        var cost = new CostDef.Mana(mana);
        EffectDef? effect = line.Effect == TreasureInstruction
            ? Grammar.Engine.Start().Read<EffectDef.CreatePredefinedTokens>(NodeKind.Effect, new Phrase(line.Effect[..^1]))
            : LookAssignmentsPhrase.Read(new Phrase(line.Effect[..^1]));
        return ActivationCostRows.Accepts(cost) && effect is not null
            ? new ActivatedAbilityDef(Seq.Of<CostDef>(cost, new CostDef.DiscardSelf()), default, effect, TimingDef.AnyTime)
                { ActivatedFrom = ZoneType.Hand }
            : null;
    }

    string? IAbilitySourceWriter.TryPrintAbility(AbilityDef ability)
    {
        if (ability is ActivatedAbilityDef { FlavorWord: Channel } channel) return ChannelSearchText(channel);
        if (ability is ActivatedAbilityDef { ActivatedFrom: ZoneType.Graveyard } graveyard)
            return GraveyardReturnText(graveyard) ?? GraveyardExileText(graveyard);
        if (ability is not ActivatedAbilityDef
            {
                ActivatedFrom: ZoneType.Hand, Costs: [CostDef.Mana mana, CostDef.DiscardSelf],
                Targets.Count: 0, FlavorWord: null, Boast: false, MaxSpeed: false, CostsLess: null, SourceParagraph: null,
            } frame || frame.Timing != TimingDef.AnyTime || !IsMana(mana.Cost) || !ActivationCostRows.Accepts(mana))
            return null;

        var effect = frame.Effect is EffectDef.CreatePredefinedTokens
            {
                Count: QuantityDef.Fixed { Value: 1 }, Tapped: false, Investigate: false, ExplicitYou: false,
            } tokens && tokens.Token == PredefinedToken.Treasure
            ? SliceInfo.Sentence(Grammar.Engine.Start().Render(NodeKind.Effect, tokens))
            : frame.Effect is EffectDef.LookAssignments look ? LookAssignmentsPhrase.Print(look) : null;
        // Only a line the reader takes.
        return effect is not null && $"{mana.Cost}, {DiscardSource}: {effect}." is var line && HandDiscardFrame(line) is not null
            ? line : null;
    }

    AbilitySourceCall? IAbilitySourceWriter.TryWriteAbility(AbilityDef ability, string cardName)
    {
        if (ability is not ActivatedAbilityDef frame || ((IAbilitySourceWriter)this).TryPrintAbility(frame) is null)
            return null;

        var writer = new DefinitionSourceWriter(cardName);
        if (frame.Effect.SourceIn(writer) is not { } effect
            || ActivationRestrictionText.Source(frame.Timing, writer) is not { } timing) return null;
        var costs = frame.Costs.Select(cost => ActivationCostSource.Write(cost, cardName, writer.Namespaces)).ToArray();
        if (costs.Any(cost => cost is null)) return null;
        var flavor = frame.FlavorWord is { } word ? $", {DefinitionLiterals.Literal(word)}" : "";
        writer.Namespaces.Add("Majik.Core.Zones");
        var targets = frame.Targets.Select((spec, slot) => TargetSpecSource.TryWrite(spec, writer, frame.Effect, slot)).ToArray();
        if (targets.Any(target => target is null)) return null;
        if (targets.Length > 0) writer.Namespaces.Add("Majik.Core.Targeting");
        var declared = targets.Length == 0 ? "default" : $"Seq.Of<TargetSpec>({string.Join(", ", targets)})";
        var less = "";
        if (frame.CostsLess is { } reduction)
        {
            if (QuantitySource.Write(reduction.Count, writer) is not { } count) return null;
            less = $", CostsLess = new ActivationCostReduction({DefinitionLiterals.Number(reduction.GenericEach)}, {count})";
        }
        return AbilitySourceCall.Needing(
            $"WithAbility(new ActivatedAbilityDef(Seq.Of<CostDef>({string.Join(", ", costs)}), {declared},\n"
            + $"            {effect}, {timing}{flavor}) {{ ActivatedFrom = ZoneType.{frame.ActivatedFrom}{less} }})",
            [.. writer.Namespaces]);
    }
}

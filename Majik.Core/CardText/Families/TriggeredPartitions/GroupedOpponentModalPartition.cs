using Majik.Core.Cards.Types;
using Majik.Core.Definitions;
using Majik.Core.Layers;
using Majik.Core.Targeting;
using Majik.Core.Zones;

namespace Majik.Core.CardText.Families;

/// <summary>CR 603.2c, 603.3c–d, 700.2. One firing per opposing recipient; each firing uses its own
/// captured recipient and chooses a legal, unused mode on the same source this turn.</summary>
internal sealed class GroupedOpponentModalPartition : TriggeredLinePartition
{
    internal const string Name = "grouped-opponent-modal";
    private const string Choice = ", choose one that hasn't been chosen this turn —";
    private const string DestroyText = "Destroy target artifact that opponent controls.";
    private const string DamageText = "This creature deals 4 damage to each other opponent.";

    private static readonly TriggerDef Trigger = new TriggerDef.YourCreatureSubtypeGroupHitsAPlayer(
        CardSubtype.Dragon, TriggerPlayer.AnOpponent);
    private static readonly EffectDef Exile = new EffectDef.ExileTopForPlay(1) { SaysPlayIt = true };
    private static readonly EffectDef.Modal Modes = new(1, 1, Seq.Of(
        new ModeDef(DestroyText, Seq.Of(TargetSpec.ArtifactThatOpponentControls), new EffectDef.Destroy(new Affected.Target(0))),
        new ModeDef(DamageText, default,
            new EffectDef.DealDamage(DamagedPlayers.OpponentsExceptTriggeringPlayer, QuantityDef.Of(4))
            {
                PrintedSource = "this creature",
            }),
        new ModeDef(EffectDef.Modal.ModeText(Exile), default, Exile)));
    private static readonly string PrintedModes = Choice + string.Concat(Modes.Modes.Select(mode => $" • {mode.Text}"));

    internal override string Id => Name;
    internal override bool RequiresCreature => true;
    internal override IReadOnlyList<string> Wordings => ["an opponent"];

    internal override bool Owns(TriggeredAbilityDef frame) =>
        frame.When is TriggerDef.YourCreatureSubtypeGroupHitsAPlayer { To: TriggerPlayer.AnOpponent };

    internal override bool Accepts(TriggeredAbilityDef frame) => Matches(frame);

    private static bool Matches(TriggeredAbilityDef frame) => frame.When == Trigger && frame.Effect == Modes && frame is
    {
        EachModeOncePerTurn: true, Targets.Count: 0, Word: null, If: null, Optional: false,
        RequiredAnchor: null, FunctionsIn: ZoneType.Battlefield,
    };

    internal static TriggeredAbilityDef? Read(Phrase phrase)
    {
        var cut = phrase.Text.IndexOf(Choice, StringComparison.Ordinal);
        if (cut < 0 || !phrase.Text.AsSpan(cut).SequenceEqual(PrintedModes)) return null;
        if (phrase.Card is { } card && !LineText.IsA(card, "Creature")) return null;
        var session = Grammar.Engine.Start(phrase.Card);
        return session.Read<TriggerDef>(NodeKind.Trigger, new Phrase(phrase.Text[..cut])) == Trigger
            ? new(Trigger, Modes) { EachModeOncePerTurn = true }
            : null;
    }

    internal static string? Render(TriggeredAbilityDef frame, IRenderer renderer) => Matches(frame)
        ? renderer.Render(NodeKind.Trigger, frame.When) + PrintedModes
        : null;
}

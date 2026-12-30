using Majik.Core.Definitions;
using Majik.Core.Targeting;

namespace Majik.Core.CardText.Families;

/// <summary>"exile [up to one] target card from a graveyard", "exile all graveyards", "exile each opponent's graveyard"
/// and "target player exiles a card from their graveyard" (CR 404.2, 608.2b, 608.2d, 701.13a). One reader for the words
/// of a spell, an ability, a mode and a trigger. As a spell they are read as one step of a sequence only: no pool spell is
/// these words alone.</summary>
internal sealed class ExileGraveyardRow : TriggerInstructionRow
{
    internal const string Key = "exile-graveyard";

    private const string Exile = "exile ";
    private const string AllGraveyards = "exile all graveyards";
    private const string OpposingGraveyards = "exile each opponent's graveyard";
    private const string Chooses = " exiles a card from their graveyard";

    internal override string Id => Key;

    internal override InstructionExposure Exposure { get; } = new(typeof(EffectDef.ExileFromGraveyards),
        InstructionHost.Trigger | InstructionHost.Activation,
        [AllGraveyards, OpposingGraveyards, Exile + "target card ", Exile + "up to one target card ",
            "target player" + Chooses, "target opponent" + Chooses], RequiredText: "graveyard");

    internal override InstructionHost JoinedHosts =>
        InstructionHost.Spell | InstructionHost.Trigger | InstructionHost.Activation;

    internal override IReadOnlyList<string> JoinedWords { get; } =
        [AllGraveyards, OpposingGraveyards, Exile + "target card ", Exile + "up to one target card "];

    internal override bool Records(EffectDef effect) => effect is EffectDef.ExileFromGraveyards;

    internal override bool Matches(EffectDef effect) => effect is EffectDef.ExileFromGraveyards;

    internal override bool Joins(EffectDef effect) => true;

    internal override EffectDef? ReadJoined(Phrase phrase, IGrammar grammar) =>
        grammar is Grammar.Session session ? Read(phrase, session) : null;

    internal override bool MayBeOptional(EffectDef effect) =>
        effect is EffectDef.ExileFromGraveyards { What: GraveyardCards.Target };

    internal override bool Takes(EffectDef effect, IReadOnlyList<TargetSpec> targets) =>
        effect is EffectDef.ExileFromGraveyards { What: var what } && what switch
        {
            GraveyardCards.Target => targets is [var card] && IsGraveyardCard(card),
            GraveyardCards.ChosenBy => targets is [var player] && (player == TargetSpec.Player() || player == TargetSpec.Opponent()),
            _ => targets.Count == 0,
        };

    private static bool IsGraveyardCard(TargetSpec spec) =>
        spec == GraveyardTargetPhrase.AnyGraveyardCard || spec == GraveyardTargetPhrase.UpToOneGraveyardCard;

    internal override int? TargetSlot(EffectDef effect) => effect is EffectDef.ExileFromGraveyards { What: var what }
        ? what switch
        {
            GraveyardCards.Target card => card.Slot,
            GraveyardCards.ChosenBy player => player.PlayerSlot,
            _ => null,
        }
        : null;

    internal override EffectDef? Read(Phrase phrase, Grammar.Session session)
    {
        var words = SliceInfo.Lower(phrase.Text);
        if (words == AllGraveyards) return new EffectDef.ExileFromGraveyards(new GraveyardCards.AllOf(DamagedPlayers.Each));
        if (words == OpposingGraveyards)
            return new EffectDef.ExileFromGraveyards(new GraveyardCards.AllOf(DamagedPlayers.Opponents));
        if (words.EndsWith(Chooses, StringComparison.Ordinal))
        {
            var player = words[..^Chooses.Length] switch
            {
                "target player" => TargetSpec.Player(),
                "target opponent" => TargetSpec.Opponent(),
                _ => null,
            };
            return player is null ? null
                : new EffectDef.ExileFromGraveyards(new GraveyardCards.ChosenBy(session.DeclareTarget(player)));
        }

        return words.StartsWith(Exile, StringComparison.Ordinal)
            && GraveyardTargetPhrase.ReadOfAnyGraveyard(words[Exile.Length..]) is { } card
            ? new EffectDef.ExileFromGraveyards(new GraveyardCards.Target(session.DeclareTarget(card)))
            : null;
    }

    internal override string? Render(EffectDef effect, IRenderer renderer) =>
        effect is EffectDef.ExileFromGraveyards { What: var what }
            ? what switch
            {
                GraveyardCards.AllOf { Group: DamagedPlayers.Each } => AllGraveyards,
                GraveyardCards.AllOf => OpposingGraveyards,
                GraveyardCards.ChosenBy chosen => renderer.Target(chosen.PlayerSlot) is { } player
                    ? player == TargetSpec.Opponent() ? "target opponent" + Chooses : "target player" + Chooses : null,
                GraveyardCards.Target card => renderer.Target(card.Slot) is { } spec && IsGraveyardCard(spec)
                    ? Exile + spec.Description : null,
                _ => null,
            }
            : null;
}

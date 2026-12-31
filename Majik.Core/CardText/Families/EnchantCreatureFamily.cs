using Majik.Core.Abilities;
using Majik.Core.CardData;
using Majik.Core.Cards.Types;
using Majik.Core.Definitions;
using Majik.Core.Layers;

namespace Majik.Core.CardText.Families;

/// <summary>CR 303.4, 702.5 and 704.5m. An Aura and the permanent or player its enchant ability allows: a creature and the
/// narrower forms of it, an artifact, a land or a basic land type (CR 205.3i), a player.</summary>
public sealed class EnchantCreatureFamily : WholeLineFamily, IAbilitySourceWriter
{
    public const string FamilyName = "enchant-creature";
    internal const string Keyword = "Enchant creature";

    public EnchantCreatureFamily() : base(FamilyName, "CR 303.4", "CR 702.5", "CR 704.5m") =>
        Info = Info with { Item = "Majik-Gaming/majik#4895" };

    protected override LineReading? ReadLine(string text, CardEntity? card)
    {
        var bare = LineText.Bare(text);
        if (!bare.StartsWith("Enchant ", StringComparison.Ordinal) || !Hosts.ContainsKey(bare[8..]) || card is null || card.Layout is not ("normal" or null)
            || card.Faces.Count != 0 || !LineText.HasOneFace(card)) return null;
        var types = TypeLineParser.Parse(card.TypeLine);
        return types.Types.Contains(CardType.Enchantment) && types.Subtypes.Contains(CardSubtype.Aura)
                ? new LineReading(Name, bare[8..]) : null;
    }

    internal enum Host
    {
        Creature,
        Artifact,
        ArtifactOrCreature,
        RedOrGreenCreature,
        TappedCreature,
        CreatureWithoutFlying,
        CreatureWithPowerThreeOrLess,
        CreatureYouControl,
        CreatureAnOpponentControls,
        CreatureYouDontControl,
        Player,
        Opponent,
        CreatureCardInAGraveyard,
        Land,
        Plains,
        Island,
        Swamp,
        Mountain,
        Forest,
        Permanent,
        NonlandPermanent,
        CreatureOrPlaneswalker,
        ArtifactCreatureOrPlaneswalker,
    }

    private static readonly IReadOnlyDictionary<string, Host> Hosts = new Dictionary<string, Host>(StringComparer.Ordinal)
    {
        ["creature"] = Host.Creature,
        ["permanent"] = Host.Permanent,
        ["nonland permanent"] = Host.NonlandPermanent,
        ["creature or planeswalker"] = Host.CreatureOrPlaneswalker,
        ["creature card in a graveyard"] = Host.CreatureCardInAGraveyard,
        ["artifact"] = Host.Artifact,
        ["artifact or creature"] = Host.ArtifactOrCreature,
        ["artifact, creature, or planeswalker"] = Host.ArtifactCreatureOrPlaneswalker,
        ["red or green creature"] = Host.RedOrGreenCreature,
        ["tapped creature"] = Host.TappedCreature,
        ["creature without flying"] = Host.CreatureWithoutFlying,
        ["creature with power 3 or less"] = Host.CreatureWithPowerThreeOrLess,
        ["creature you control"] = Host.CreatureYouControl,
        ["creature an opponent controls"] = Host.CreatureAnOpponentControls,
        ["creature you don't control"] = Host.CreatureYouDontControl,
        ["player"] = Host.Player,
        ["opponent"] = Host.Opponent,
        ["land"] = Host.Land,
        ["Plains"] = Host.Plains,
        ["Island"] = Host.Island,
        ["Swamp"] = Host.Swamp,
        ["Mountain"] = Host.Mountain,
        ["Forest"] = Host.Forest,
    };

    protected override string? PrintLine(LineReading reading) =>
        reading is { Self: null, Rest: null } && Hosts.ContainsKey(reading.Parameters) ? $"Enchant {reading.Parameters}" : null;

    public override string Cite(LineReading reading) => base.Cite(reading).Replace(",", "%2C", StringComparison.Ordinal);

    protected override LineReading? UnciteCore(string citation, CardEntity? card = null) =>
        base.UnciteCore(citation.Replace("%2C", ",", StringComparison.Ordinal), card);

    public override Seq<AbilityDef>? Define(LineReading reading) =>
        TryRender(reading) is not null ? Seq.Of<AbilityDef>(new EnchantCreatureDef(Hosts[reading.Parameters])) : null;

    AbilitySourceCall? IAbilitySourceWriter.TryWriteAbility(AbilityDef ability, string cardName)
    {
        if (ability is not EnchantCreatureDef frame || !Enum.IsDefined(frame.Allowed)) return null;
        var clause = frame.Allowed == Host.Creature ? "" : $"EnchantCreatureFamily.Host.{frame.Allowed}";
        return AbilitySourceCall.Needing($"WithAbility(new EnchantCreatureFamily.EnchantCreatureDef({clause}))",
            "Majik.Core.CardText.Families");
    }

    internal sealed record EnchantCreatureDef(Host Allowed = Host.Creature) : FrameDef
    {
        internal string Words => $"Enchant {Hosts.Single(pair => pair.Value == Allowed).Key}";

        internal override void Materialize(FrameBuildContext context) =>
            context.AddMarker(new KeywordAbility(Words, context.Card, context.Card.Owner));
    }
}

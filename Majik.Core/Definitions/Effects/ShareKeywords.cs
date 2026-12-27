using Majik.Core.Abilities;
using Majik.Core.CardText;
using Majik.Core.CardText.Families;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Effects;
using Majik.Core.Players;
using Majik.Core.Rules;
using Majik.Core.Targeting;

namespace Majik.Core.Definitions;

public abstract partial record EffectDef
{
    /// <summary>Each recipient gains each listed keyword its donors have as this resolves (CR 608.2h).
    /// The donors' effective abilities and the affected objects are fixed before any grant (CR 611.2c, 613.1f).
    /// The added abilities last until cleanup (CR 514.2).</summary>
    public sealed record ShareKeywords : EffectDef
    {
        public ShareKeywords(Affected donors, Affected recipients, Seq<string> families)
        {
            ArgumentNullException.ThrowIfNull(donors);
            ArgumentNullException.ThrowIfNull(recipients);
            if (families.Count == 0 || families.Any(family => !SupportedFamily(family)))
                throw new ArgumentException("Expected supported unnumbered keyword families.", nameof(families));
            Donors = donors;
            Recipients = recipients;
            Families = families;
        }

        internal static Affected.Each CreatureTeam { get; } =
            new(Selector.Permanents(ObjectFilter.Is(CardType.Creature) & ObjectFilter.YouControl));

        public Affected Donors { get; }
        public Affected Recipients { get; }
        public Seq<string> Families { get; }

        public override RecipientChange? DescribeRecipientChange() =>
            Families.All(GrantKeywords.IsGood)
                ? new(Recipients, true, true) : null;

        internal override BotIntent Intent => BotIntent.Buff | BotIntent.CombatTrick;

        internal override string? SelfWords => Recipients.SelfWords ?? Donors.SelfWords;
        internal override Referent NextReferent => Recipients.AsAntecedent;
        internal override IEnumerable<LinkDef> Links => Donors.Links.Concat(Recipients.Links);

        private QuantityDef? DonorBound => (Donors as Affected.Each)?.ManaValue?.Value;
        private QuantityDef? RecipientBound => (Recipients as Affected.Each)?.ManaValue?.Value;

        internal override bool ReadsAnnouncedX => DonorBound == QuantityDef.AnnouncedX || RecipientBound == QuantityDef.AnnouncedX;

        internal override TriggerOffer EventAmountNeeds =>
            (DonorBound?.EventAmountOffer ?? TriggerOffer.None) | (RecipientBound?.EventAmountOffer ?? TriggerOffer.None);

        internal override string? SourceIn(DefinitionSourceWriter writer) =>
            Donors.SourceIn(writer) is { } donors && Recipients.SourceIn(writer) is { } recipients
                ? $"new EffectDef.ShareKeywords({donors}, {recipients}, Seq.Of("
                    + string.Join(", ", Families.Select(DefinitionLiterals.Literal)) + "))"
                : null;

        internal override ValueTask Resolve(EffectContext context)
        {
            var recipients = Recipients.Resolve(context);
            if (recipients.Count == 0) return ValueTask.CompletedTask;
            var donors = Donors == Recipients ? recipients : Donors.Resolve(context);
            var (keywords, protections) = Capture(donors.Select(candidate => Affecting.Permanent(candidate, Donors)).OfType<Permanent>());
            if (keywords.Count == 0 && protections.Count == 0) return ValueTask.CompletedTask;
            var typedGrants = protections.Select(pair => GrantedAbility.Protection(pair.Key, pair.Value)).ToArray();
            using var change = Affecting.ChangeTogether(recipients);
            foreach (var affected in recipients)
            {
                if (Affecting.Permanent(affected, Recipients) is not { } recipient) continue;
                foreach (var keyword in keywords)
                    GrantKeywords.GrantTo(recipient, keyword);
                foreach (var grant in typedGrants)
                    recipient.ActiveEffects!.Register(AbilityEffects.Gains(recipient, grant), context.Resolution);
            }
            return ValueTask.CompletedTask;
        }

        /// <summary>How many new keyword instances the battlefield group could receive in this position.
        /// Reads public characteristics only and makes no changes to the game.</summary>
        public int PotentialGroupGrants(Player controller)
        {
            if (Donors != CreatureTeam || Recipients != CreatureTeam) return 0;
            var team = controller.Game?.Players
                .SelectMany(player => player.Zones.Battlefield.CardsView)
                .OfType<Permanent>()
                .Where(permanent => permanent.Controller == controller && permanent.IsEffectivelyCreature())
                .ToArray();
            if (team is not { Length: > 1 }) return 0;

            var (keywords, protections) = Capture(team);
            var total = 0;
            foreach (var creature in team)
            {
                var current = creature.ActiveEffects!.EffectiveKeywords(creature);
                total += keywords.Count(keyword => !current.Contains(keyword));
                if (protections.Count > 0)
                {
                    var qualities = Protection.IndividualQualities(creature).Select(pair => pair.Quality).ToHashSet();
                    total += protections.Keys.Count(quality => !qualities.Contains(quality));
                }
            }
            return total;
        }

        private (HashSet<string> Keywords, Dictionary<ProtectionQuality, string> Protections) Capture(IEnumerable<Permanent> donors)
        {
            var requested = new HashSet<string>(Families, StringComparer.OrdinalIgnoreCase);
            var keywords = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var protections = new Dictionary<ProtectionQuality, string>();
            HashSet<string>? qualifiedHexproof = null;
            var sharesLandwalk = requested.Remove("Landwalk");
            var sharesHexproof = requested.Contains(Targetability.Hexproof);
            var sharesProtection = requested.Remove("Protection");

            foreach (var donor in donors)
            {
                foreach (var keyword in donor.ActiveEffects!.EffectiveKeywords(donor))
                {
                    if (requested.Contains(keyword) || sharesLandwalk && Landwalk.Find(keyword) is not null)
                        keywords.Add(keyword);
                    else if (sharesHexproof && Targetability.HexproofQualityText(keyword) is { } text)
                        (qualifiedHexproof ??= new(StringComparer.OrdinalIgnoreCase)).Add(text);
                }

                if (!sharesProtection) continue;
                foreach (var (quality, text) in Protection.IndividualQualities(donor))
                    protections.TryAdd(quality, text);
            }

            // CR 702.11f. Deduplicate individual qualities even if one marker encoded several.
            if (qualifiedHexproof is not null)
            {
                var seen = new HashSet<ProtectionQuality>();
                foreach (var phrase in qualifiedHexproof)
                    foreach (var (quality, text) in ProtectionQuality.IndividualLabels(phrase))
                        foreach (var (individual, label) in ProtectionQuality.IndividualColors(quality, text))
                            if (seen.Add(individual)) keywords.Add(Targetability.QualifiedHexproof(label));
            }

            return (keywords, protections);
        }

        internal static bool SupportedFamily(string family) => family is not null
            && (family.Equals("Protection", StringComparison.OrdinalIgnoreCase)
                || family.Equals("Landwalk", StringComparison.OrdinalIgnoreCase)
                || SupportedMarker(family));

        // Keep parameterised keywords out of a family list whose ordinary members are names without arguments.
        private static bool SupportedMarker(string keyword) =>
            KeywordMarkers.ReadFromMarkerKeywords.Contains(keyword) && GrantedAbility.WorksFromItsMarker(keyword)
            && !keyword.Equals(RiotReplacement.Keyword, StringComparison.OrdinalIgnoreCase);
    }
}

using Majik.Core.Definitions;
using Majik.Core.Layers;

namespace Majik.Core.Tests.Definitions.Cases;

internal sealed class EffectDefBackupCase : RecordCase<EffectDef.Backup>
{
    private static Seq<AbilityDef> Granted(params string[] names) =>
        new(names.Select(name => (AbilityDef)new AbilityDef.Keyword(name)));

    protected override EffectDef.Backup Make() => new(1, Granted("Flying", "Lifelink"));

    internal override IEnumerable<object> Different() =>
    [
        new EffectDef.Backup(2, Granted("Flying", "Lifelink")),
        new EffectDef.Backup(1, Granted("Flying")),
        new EffectDef.Backup(1, Granted("Lifelink", "Flying")),
    ];

    internal override IEnumerable<RefusedDefinition> Refused() =>
    [
        Refuse(() => new EffectDef.Backup(0, Granted("Flying"))),
        Refuse(() => new EffectDef.Backup(1, Granted())),
        Refuse(() => new EffectDef.Backup(1, Granted("Backup"))),
        Refuse(() => new EffectDef.Backup(1, Granted("Ward"))),
        Refuse(() => new EffectDef.Backup(1, Seq.Of<AbilityDef>(new AbilityDef.Keyword("Toxic") { Value = 1 }))),
    ];
}

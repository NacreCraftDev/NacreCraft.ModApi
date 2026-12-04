using NacreCraft.Game.World.Level.Block;
using NacreCraft.Registry;
using NacreCraft.Registry.State;

namespace NacreCraft.ModApi.Content;

//NcBlockSettings builder for a block whose behavior comes from data
//Use a BlockBehaviour subclass instead when a behavior callback needs an override
public sealed class NcBlockSettings
{
    private readonly Dictionary<string, PropertyBase> _properties = new(StringComparer.Ordinal);
    private readonly Dictionary<string, string> _defaults = new(StringComparer.Ordinal);

    //Create a fresh builder
    public static NcBlockSettings Create() => new();

    //Property adds a state property
    public NcBlockSettings Property(PropertyBase property)
    {
        ArgumentNullException.ThrowIfNull(property);
        _properties[property.Name] = property;
        return this;
    }

    //DefaultState sets the default value of one added property
    public NcBlockSettings DefaultState(string property, string value)
    {
        ArgumentException.ThrowIfNullOrEmpty(property);
        ArgumentException.ThrowIfNullOrEmpty(value);
        _defaults[property] = value;
        return this;
    }

    //Strength sets destroy time and explosion resistance
    public NcBlockSettings Strength(float destroyTime, float explosionResistance)
    {
        DestroyTime = destroyTime;
        ExplosionResistance = explosionResistance;
        return this;
    }

    //LightLevel sets light emission, clamped to 0..15
    public NcBlockSettings LightLevel(int level)
    {
        LightLevelValue = Math.Clamp(level, 0, 15);
        return this;
    }

    //RandomTicks enables random ticking
    public NcBlockSettings RandomTicks(bool value = true)
    {
        RandomTicksValue = value;
        return this;
    }

    //NoOcclusion stops the block from occluding light
    public NcBlockSettings NoOcclusion()
    {
        Occludes = false;
        return this;
    }

    //NoCollision stops the block from colliding
    public NcBlockSettings NoCollision()
    {
        Collides = false;
        return this;
    }

    internal float DestroyTime { get; private set; } = 1f;
    internal float ExplosionResistance { get; private set; }
    internal int LightLevelValue { get; private set; }
    internal bool RandomTicksValue { get; private set; }
    internal bool Occludes { get; private set; } = true;
    internal bool Collides { get; private set; } = true;

    internal IDictionary<string, PropertyBase> BuildProperties()
        => new Dictionary<string, PropertyBase>(_properties, StringComparer.Ordinal);

    internal IReadOnlyDictionary<string, string> BuildDefaults()
        => new Dictionary<string, string>(_defaults, StringComparer.Ordinal);
}

//SettingsBlock the BlockBehaviour behind a settings-only registration
internal sealed class SettingsBlock(Identifier id, NcBlockSettings settings) : BlockBehaviour
{
    public override Identifier Id => id;

    public override IDictionary<string, PropertyBase> Properties => settings.BuildProperties();

    public override float DestroySpeed => settings.DestroyTime;

    public override float ExplosionResistance => settings.ExplosionResistance;

    public override int LightEmission => settings.LightLevelValue;

    public override bool RandomTicks => settings.RandomTicksValue;

    public override bool CanOcclude => settings.Occludes;

    public override bool HasCollision => settings.Collides;

    protected override BlockState CreateDefaultState()
    {
        var state = StateDefinition.PossibleStates[0];
        foreach (var (name, value) in settings.BuildDefaults())
        {
            if (StateDefinition.GetProperty(name) is not { } property) continue;
            if (property.GetValueForName(value) is not { } typed) continue;
            state = state.SetValue(property, typed);
        }

        return state;
    }
}

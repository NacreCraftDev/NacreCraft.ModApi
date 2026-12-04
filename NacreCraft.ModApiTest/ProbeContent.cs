using NacreCraft.Game.World.Level.Block;
using NacreCraft.Registry;

namespace NacreCraft.ModApiTest;

//ProbeBlock direct BlockBehaviour subclass, proves the subclass registration path
internal sealed class ProbeBlock : BlockBehaviour
{
    public override Identifier Id => Identifier.Parse("nacrecraft-modapitest:probe_block_direct");

    public override float DestroySpeed => 2f;
}

//ProbeItem plain item, proves the item registration path
internal sealed class ProbeItem : Item
{
    public override Identifier Id => Identifier.Parse("nacrecraft-modapitest:probe_item");
}

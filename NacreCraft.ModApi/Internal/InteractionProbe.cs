using System.Runtime.CompilerServices;
using NacreCraft.Game.Network.Protocol.Game;
using NacreCraft.Game.Server;
using NacreCraft.Game.World.Inventory;
using NacreCraft.ModApi.Wrapper;

namespace NacreCraft.ModApi.Internal;

//InteractionProbe 玩家交互事件探针
//三条挂点都落在三个收包处理方法上 探针先补回原调用再发事件 内核行为不变
//签名里的引用类型一律 object 值类型保留真身 装配期解析不会把待改写的内核提前拉起
public static class InteractionProbe
{
    //OnUseItemOn 玩家对方块发起使用 方块行为、物品 useOn、放置都在这一个处理里
    //事件在内核处理完之后发 结果不回传 想知道成没成要从世界状态看
    [MethodImpl(MethodImplOptions.NoInlining)]
    public static void OnUseItemOn(object self, object packet)
    {
        var listener = (ServerGamePacketListenerImpl)self;
        var useOn = (ServerboundUseItemOnPacket)packet;
        var player = listener.Player;

        listener.HandleUseItemOn(useOn);

        if (player is null)
        {
            return;
        }

        ServerEvents.PlayerUseBlock.Publish(new PlayerUseBlockArgs
        {
            Player = NcPlayer.Get(player),
            Pos = useOn.BlockHit.BlockPos,
            Face = useOn.BlockHit.Direction,
            OffHand = useOn.Hand == InteractionHand.OffHand,
        });
    }

    //OnUseItem 玩家对空气使用物品 空手时内核直接返回 也就没有事件
    //物品名按调用前的物品堆读 用完可能已经被消耗
    [MethodImpl(MethodImplOptions.NoInlining)]
    public static void OnUseItem(object self, object packet)
    {
        var listener = (ServerGamePacketListenerImpl)self;
        var use = (ServerboundUseItemPacket)packet;
        var player = listener.Player;
        var offHand = use.Hand == InteractionHand.OffHand;
        var stack = player is null
            ? null
            : offHand
                ? player.Inventory.GetItem(PlayerInventory.OffhandSlot)
                : player.Inventory.GetSelectedItem();

        listener.HandleUseItem(use);

        if (player is null || stack is null || stack.IsEmpty())
        {
            return;
        }

        ServerEvents.PlayerUseItem.Publish(new PlayerUseItemArgs
        {
            Player = NcPlayer.Get(player),
            ItemId = stack.GetItem().Id.ToString(),
            OffHand = offHand,
        });
    }

    //OnInteract 玩家对实体发起交互 内核目前只播挥臂动画 事件反映客户端的意图
    [MethodImpl(MethodImplOptions.NoInlining)]
    public static void OnInteract(object self, object packet)
    {
        var listener = (ServerGamePacketListenerImpl)self;
        var interact = (ServerboundInteractPacket)packet;
        var player = listener.Player;

        listener.HandleInteract(interact);

        if (player is null)
        {
            return;
        }

        ServerEvents.PlayerInteractEntity.Publish(new PlayerInteractEntityArgs
        {
            Player = NcPlayer.Get(player),
            EntityId = interact.EntityId,
            OffHand = interact.Hand == InteractionHand.OffHand,
            Secondary = interact.UsingSecondaryAction,
        });
    }

    //OnPickItemFromBlock pick key on a block; the kernel may switch the hotbar or hand out a new stack in creative
    //Fired after the original call, so the event describes a completed pick from the client's point of view
    [MethodImpl(MethodImplOptions.NoInlining)]
    public static void OnPickItemFromBlock(object self, object packet)
    {
        var listener = (ServerGamePacketListenerImpl)self;
        var pick = (ServerboundPickItemFromBlockPacket)packet;
        var player = listener.Player;

        listener.HandlePickItemFromBlock(pick);

        if (player is null)
        {
            return;
        }

        ServerEvents.PlayerPickItemFromBlock.Publish(new PlayerPickItemFromBlockArgs
        {
            Player = NcPlayer.Get(player),
            Pos = pick.Pos,
            IncludeData = pick.IncludeData,
        });
    }

    //OnPickItemFromEntity pick key on an entity; the kernel handler is empty today, so this is a pure request event
    [MethodImpl(MethodImplOptions.NoInlining)]
    public static void OnPickItemFromEntity(object self, object packet)
    {
        var listener = (ServerGamePacketListenerImpl)self;
        var pick = (ServerboundPickItemFromEntityPacket)packet;
        var player = listener.Player;

        listener.HandlePickItemFromEntity(pick);

        if (player is null)
        {
            return;
        }

        ServerEvents.PlayerPickItemFromEntity.Publish(new PlayerPickItemFromEntityArgs
        {
            Player = NcPlayer.Get(player),
            EntityId = pick.Id,
            IncludeData = pick.IncludeData,
        });
    }
}

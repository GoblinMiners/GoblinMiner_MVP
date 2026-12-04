using Inventory;
using Mirror;
using UnityEngine;

/// <summary>Called only from owned player Commands. Settings are read from the server's tool.</summary>
public static class MiningServerValidation
{
    public static void TryMine(NetworkBehaviour tool,Transform pivot,Vector3 direction,float reach,
        float radius,float power,float interval,LayerMask layers)
    {
        float cooldown=Mathf.Clamp(interval,0.03f,2f);
        TryMineWith(tool,pivot,direction,reach,radius,power*cooldown,interval,layers,0f);
    }

    /// <summary>
    /// amount: digging strength of this one swing. interval: seconds until this player may swing again.
    /// centreIntoRock: moves the dig centre this part of the radius past the surface along the aim.
    /// </summary>
    public static void TryMineWith(NetworkBehaviour tool,Transform pivot,Vector3 direction,float reach,
        float radius,float amount,float interval,LayerMask layers,float centreIntoRock)
    {
        World world=World.Instance;
        if(!tool.isServer || !tool.enabled || world==null || !world.CanMine || tool.connectionToClient==null ||
            tool.connectionToClient.identity!=tool.netIdentity || !Finite(direction.x)||!Finite(direction.y)||!Finite(direction.z))return;
        if(direction.sqrMagnitude<0.25f || direction.sqrMagnitude>4f)return;
        var health=tool.GetComponent<GobminePlayerHealth>();
        if(health!=null && health.IsDead)return;
        var inventory=tool.GetComponent<PlayerInventory>();
        if(inventory==null || Time.unscaledTime<inventory.NextServerMiningTime)return;
        float cooldown=Mathf.Clamp(interval,0.03f,2f);
        inventory.NextServerMiningTime=Time.unscaledTime+cooldown;
        Vector3 origin=pivot!=null?pivot.position:tool.transform.position+Vector3.up*1.6f;
        if(Vector3.Distance(origin,tool.transform.position)>3f)return;
        RaycastHit hit;
        // Ore bodies use the same mining ray, reach and server-side cooldown as terrain.
        // No client-provided ore ID, quantity, or position is trusted.
        int mask=layers.value | (1<<world.terrainLayer);
        if(!Physics.Raycast(new Ray(origin,direction.normalized),out hit,Mathf.Min(reach,world.maxMineReach),mask,QueryTriggerInteraction.Ignore))return;
        MineableOreChunk ore=hit.collider.GetComponentInParent<MineableOreChunk>();
        if (ore!=null)
        {
            world.ServerMineOre(inventory,ore,Mathf.Min(amount,world.maxMineAmount));
            return;
        }
        if (hit.collider.GetComponentInParent<Chunk>()==null) return;
        radius=Mathf.Min(radius,world.maxMineRadius);
        if(!Finite(radius) || !Finite(amount) || radius<=0f || amount<=0f)return;
        // Centre the hole on the aim line, slightly inside the rock, so it is one round hole
        // straight ahead rather than a dent spread over the surface.
        Vector3 centre=hit.point+direction.normalized*radius*Mathf.Clamp(centreIntoRock,0f,0.9f);
        world.QueuePlayerMining(inventory,centre,radius,Mathf.Min(amount,world.maxMineAmount));
    }
    private static bool Finite(float f)=>!float.IsNaN(f)&&!float.IsInfinity(f);
}

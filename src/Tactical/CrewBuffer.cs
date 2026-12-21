using System;
using Components;
using Components.RawComponents;
using Unity.Entities;
namespace DnoCoop.GameAdapter
{
    public static class CrewBuffer
    {
        // Unity's explicit IEnumerable<T> on DynamicBuffer<T> throws in this game.
        // Preserve the native buffer and snapshot before its owner is retired.
        public static Entity[] Select(DynamicBuffer<GhostCitizenReference> buffer,Func<GhostCitizenReference,Entity> selector)
        {
            var result=new Entity[buffer.Length];
            for(int i=0;i<result.Length;i++)result[i]=selector(buffer[i]);
            return result;
        }
    }
}

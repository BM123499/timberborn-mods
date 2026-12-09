using System.Reflection;
using System.Diagnostics;
using System.Runtime.CompilerServices;
using BeaverCurrents.Core;
using BeaverCurrents.Overlay;
using Timberborn.BlockingSystem;
using Timberborn.MechanicalSystem;
using UnityEngine;

static partial class Checks {
    static void PowerNetwork(){
        // Replay the service's input list and apply the share to real game nodes.
        var input=new[]{100f,100f};
        var mins=new[]{.05f,.05f};
        var nodes = new List<MechanicalNode>();
        var blockers = new List<BlockableObject>();
        for (int i=0;i<2;i++){
            var node=(MechanicalNode)Activator.CreateInstance(typeof(MechanicalNode),All,null,new object[]{null,null},null);
            var block = new BlockableObject();
            blockers.Add(block);
            Set(typeof(MechanicalNode),node,"_blockableObject",block);
            Set(typeof(MechanicalNode),node,"<Actuals>k__BackingField",new MechanicalNodeActuals());
            Set(typeof(MechanicalNode),node,"_nominalPowerOutput",100);
            Set(typeof(MechanicalNode),node,"_mechanicalNodeSpec",new MechanicalNodeSpec{PowerOutput=100});
            nodes.Add(node);
        }
        for (int tick=1;tick<=30;tick++){
            if(tick==11)blockers[1].Block(blockers);
            if(tick==21)blockers[1].Unblock(blockers);
            float share=WheelDemand.Share(100,0,input,mins,false);
            foreach (var n in nodes) {
                n.SetOutputMultiplier(1f);
                n.SetOutputMultiplier(share);
            }
            if(tick==10||tick==20||tick==30)Console.WriteLine($"demand tick {tick}: share {share:F3}, nodes {nodes[0].Actuals.PowerOutput}+{nodes[1].Actuals.PowerOutput} hp");
        }
    }
    delegate void Mark(float x,float y,float z,bool stuck);
    static void Geometry(){
        var type=typeof(WaterFlowOverlay);
        var instance=RuntimeHelpers.GetUninitializedObject(type);
        var verts=new List<Vector3>();var colors=new List<Color32>();var tris=new List<int>();
        Set(type,instance,"_vertices",verts); Set(type,instance,"_colors",colors); Set(type,instance,"_triangles",tris);
        var mark=type.GetMethod("AddStillMark",All)!.CreateDelegate<Mark>(instance);
        for(int y=0;y<256;y++)for(int x=0;x<256;x++)mark(x+.5f,y+.5f,1,true);
        if(verts.Count!=16*256*256 || tris.Count!=48*256*256)
            throw new Exception("still-water ring geometry changed");
        Console.WriteLine($"256x256 rings, actual generated vertices {verts.Count}, indices {tris.Count}, with 1 base quad per cell {verts.Count+4*256*256} vertices, {tris.Count+6*256*256} indices");
    }
}

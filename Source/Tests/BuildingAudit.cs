// Diagnostic only. Compile with the scene fixtures and select BuildingAudit as Main.

class BuildingAudit { public static void Main(){Plugin.CheckBuildingReplay();} }
public partial class Plugin {
    public static void CheckBuildingReplay(){
        AuthoritativeSiteTests();
        var h=new Plugin(true);var g=new Plugin(false);self=h;
        var plain=Make(10,701);
        var obj=plain.GetComponent(h.woType);
        Spawned(obj);h.Pump(g,7);
        Assert(h.ids.Count==1 && g.replicas.Count==1 && g.Lookup(h.NetworkId(obj)),"unmarked box-only structure reaches guest");
        var marked=Make(10,702);
        self=h;var second=marked.GetComponent(h.woType);Spawned(second);h.products.Add(second);h.Pump(g,8);
        Assert(h.ids.Count==2 && g.replicas.Count==2 && g.Lookup(h.NetworkId(second)),"explicitly marked box-only product reaches guest once");
        h.CloseScene();g.CloseScene();
    }
}

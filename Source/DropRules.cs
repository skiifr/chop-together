using System;
public partial class Plugin {
    // Any release inside the window drops, except on the item grid or a slot.
    // Each panel is tested separately so the space between them stays usable.
    static bool InsideWindow(float x,float y,int width,int height){
        return x>=0 && x<width && y>=0 && y<height;
    }
    static bool OnPanel(float x,float y,float left,float right,float bottom,float top){
        return x>=left && x<=right && y>=bottom && y<=top;
    }
    static bool CanRelease(object session,object active,int epoch,int current,object bag,object live,
        int count,int stock,bool offered,bool busy){
        return !offered && !busy && session!=null && ReferenceEquals(session,active) && epoch==current &&
            bag!=null && ReferenceEquals(bag,live) && stock>0 && count==stock;
    }
}

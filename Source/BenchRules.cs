internal static class BenchRules {
    internal static bool Valid(long size,int count){return count>=0 && count<=64 && size==5L+40L*count;}
    // Clear messages keep the original five-byte layout for every peer.
    internal static bool Frame(long size,int job,int count,bool scoped){
        if(count==0)return size==5;
        return job!=0 && Valid(size-(scoped?8:0),count);
    }
    internal static bool AtStation(float distance2){return distance2>=0 && distance2<=144;}
    internal static bool Near(float distance2,float scale2){return AtStation(distance2) && scale2>0 && scale2<=300;}
    // Compare the world origin and all three basis vectors. Never collapse
    // two distinct pieces just because their bounds or centres overlap.
    internal static bool SamePose(float distance2,float x2,float y2,float z2){
        const float epsilon2=.000001f;
        return distance2<=epsilon2 && x2<=epsilon2 && y2<=epsilon2 && z2<=epsilon2;
    }
}

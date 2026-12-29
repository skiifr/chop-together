using System;
class BenchTests {
    static void Check(bool ok,string label){if(!ok)throw new Exception(label);Console.WriteLine("PASS "+label);}
    static void Main(){
        Check(BenchRules.SamePose(0,0,0,0),"same drafting-table frame suppressed");
        Check(BenchRules.SamePose(.00000064f,.00000001f,0,0),"sub-millimetre pose drift suppressed");
        Check(!BenchRules.SamePose(.000009f,0,0,0),"separate board retained");
        Check(!BenchRules.SamePose(0,.03f,0,0) && !BenchRules.SamePose(0,0,.04f,0) && !BenchRules.SamePose(0,0,0,.01f),"rotation and nonuniform scale retained");
        Check(!BenchRules.SamePose(float.NaN,0,0,0),"invalid matrices never treated as same");
        Check(BenchRules.Valid(45,1) && BenchRules.Valid(2565,64),"legacy bench packet sizes unchanged");
        Check(BenchRules.Frame(53,7,1,true) && BenchRules.Frame(2573,7,64,true),"station ID and asset required for scoped previews");
        Check(!BenchRules.Frame(45,7,1,true) && !BenchRules.Frame(53,7,1,false),"preview formats cannot be confused");
        Check(BenchRules.Frame(5,0,0,true) && BenchRules.Frame(5,7,0,false),"clear works with either peer");
        Check(!BenchRules.Frame(53,0,1,true) && !BenchRules.Frame(54,7,1,true) &&
              !BenchRules.Frame(2613,7,65,true),"reject missing recipe, trailing bytes and oversized previews");
        Check(BenchRules.AtStation(144) && !BenchRules.AtStation(144.1f) &&
              !BenchRules.AtStation(float.NaN),"station range excludes invalid coordinates");
    }
}

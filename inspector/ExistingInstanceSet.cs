namespace SwgohInspector;
// Registry aliases can point to one object. Distinct unpreferred instances are ambiguous.
internal sealed class ExistingInstanceSet<T> where T:class
{
 private readonly Dictionary<IntPtr,(T Instance,string Source)> values=new();
 private readonly HashSet<IntPtr> preferred=new();
 internal int Count=>values.Count;
 internal void Add(IntPtr pointer,T instance,string source,bool isPreferred=false)
 {values[pointer]=(instance,source);if(isPreferred)preferred.Add(pointer);}
 private IntPtr? Choice=>preferred.Count==1?preferred.Single():preferred.Count==0&&values.Count==1?values.Keys.Single():null;
 internal T? Selected=>Choice is IntPtr pointer?values[pointer].Instance:null;
 internal string Source=>Choice is IntPtr pointer?values[pointer].Source:"";
}

// Prints methods of named types. Il dll Type[.method] ...
using System; using System.Linq; using Mono.Cecil;
class Il {
  static void Main(string[] a) {
    var m = ModuleDefinition.ReadModule(a[0]);
    foreach (var w in a.Skip(1)) {
      var p = w.Split(':');
      foreach (var t in m.GetTypes().Where(t => t.Name == p[0] || (t.DeclaringType != null && t.DeclaringType.Name == p[0]))) {
        if (p.Length == 1) {
          Console.WriteLine("### " + t.FullName + " : " + t.BaseType);
          foreach (var f in t.Fields) Console.WriteLine("  F " + (f.IsStatic ? "static " : "") + f.FieldType.Name + " " + f.Name);
          foreach (var q in t.Methods) Console.WriteLine("  M " + q.ReturnType.Name + " " + q.Name + "(" + string.Join(", ", q.Parameters.Select(x => x.ParameterType.Name + " " + x.Name).ToArray()) + ")");
        } else foreach (var q in t.Methods.Where(q => p[1] == "*" || q.Name == p[1] || t.Name.Contains("<" + p[1] + ">")).Where(q => q.HasBody)) {
          Console.WriteLine("=== " + t.Name + "." + q.Name + "(" + string.Join(", ", q.Parameters.Select(x => x.ParameterType.Name).ToArray()) + ")");
          foreach (var i in q.Body.Instructions) Console.WriteLine("  " + i.Offset.ToString("x") + " " + i.OpCode + " " + (i.Operand is Mono.Cecil.Cil.Instruction ? ((Mono.Cecil.Cil.Instruction)i.Operand).Offset.ToString("x") : Convert.ToString(i.Operand)));
        }
      }
    }
  }
}

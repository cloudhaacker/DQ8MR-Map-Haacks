// Who calls a member: Call dll substring ...
using System; using System.Linq; using Mono.Cecil;
class Call { static void Main(string[] a) { var m = ModuleDefinition.ReadModule(a[0]);
 foreach (var t in m.GetTypes()) foreach (var q in t.Methods.Where(q => q.HasBody)) foreach (var i in q.Body.Instructions) { var s = Convert.ToString(i.Operand); foreach (var w in a.Skip(1)) if (i.Operand is MemberReference && s.Contains(w)) Console.WriteLine(w + " <- " + t.FullName + "." + q.Name); } } }

using System;using System.Linq;using Mono.Cecil;
class B{static void Main(string[] a){var m=ModuleDefinition.ReadModule(a[0]);foreach(var t in m.GetTypes().Where(t=>t.FullName==a[1]||t.Name==a[1]))foreach(var x in t.Methods.Where(x=>x.Name==a[2]&&x.HasBody)){Console.WriteLine("=== "+x.FullName);foreach(var i in x.Body.Instructions)Console.WriteLine(i.ToString());}}}

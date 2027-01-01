using System; using Mono.Cecil; using System.Linq;
class A { static void Main(string[] a){ var rd=new DefaultAssemblyResolver(); rd.AddSearchDirectory(a[1]); rd.AddSearchDirectory(a[2]);
 var m=ModuleDefinition.ReadModule(a[0],new ReaderParameters{AssemblyResolver=rd}); int n=0;
 foreach(var r in m.GetMemberReferences()){ if(r.DeclaringType==null||r.DeclaringType.Scope.Name.IndexOf("Assembly-CSharp")<0) continue; n++;
  try{ var f=r as FieldReference; if(f!=null){var d=f.Resolve(); if(d==null||!(d.IsPublic)) Console.WriteLine("FIELD "+r.FullName);} 
  var k=r as MethodReference; if(k!=null){var d=k.Resolve(); if(d==null||!(d.IsPublic)) Console.WriteLine("METHOD "+r.FullName);} }catch(Exception e){Console.WriteLine(r.FullName+" "+e.Message);} }
 int miss=0; foreach(var r in m.GetMemberReferences()){ if(r.DeclaringType==null||r.DeclaringType.IsArray) continue; try{ var k=r as MethodReference; var f=r as FieldReference; if((k!=null&&k.Resolve()==null)||(f!=null&&f.Resolve()==null)){miss++;Console.WriteLine("MISSING "+r.FullName);} }catch(Exception e){Console.WriteLine("? "+r.FullName+" "+e.Message);} }
 Console.WriteLine(n+" game members used, "+miss+" missing"); } }

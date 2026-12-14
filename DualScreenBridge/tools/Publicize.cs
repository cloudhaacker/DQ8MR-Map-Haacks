using System;
using Mono.Cecil;

// Publicize.exe <input dll> <output dll>
// Writes a copy of a game DLL with every type and member marked public. The mod is compiled against this copy only so
// that it can implement the toolkit's internal ISubScreen interface; Mono allows that at runtime. The copy is a build
// input, never shipped or committed.
class Publicize
{
    static void Main(string[] a)
    {
        var resolver = new DefaultAssemblyResolver();
        resolver.AddSearchDirectory(System.IO.Path.GetDirectoryName(System.IO.Path.GetFullPath(a[0])));
        var asm = AssemblyDefinition.ReadAssembly(a[0], new ReaderParameters { AssemblyResolver = resolver });
        foreach (TypeDefinition t in asm.MainModule.GetTypes())
        {
            if (t.IsNested) t.IsNestedPublic = true; else t.IsPublic = true;
            foreach (MethodDefinition m in t.Methods) m.IsPublic = true;
            foreach (FieldDefinition f in t.Fields) f.IsPublic = true;
        }
        asm.Write(a[1]);
        Console.WriteLine("publicized " + a[0] + " -> " + a[1]);
    }
}

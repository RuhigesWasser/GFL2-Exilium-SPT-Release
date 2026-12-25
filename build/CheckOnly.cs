// Compile every method body, but prevent the CLR from executing contract builds.
[assembly: System.Runtime.CompilerServices.ReferenceAssembly]
[assembly: System.Reflection.AssemblyMetadata("Purpose", "Compile check only")]

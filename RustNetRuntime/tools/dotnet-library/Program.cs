using DotnetLibrary;

// dotnet-library <framework directory> <known types> <recipe> <output pack> [directory for the DLLs]
if (args.Length < 4)
{
    Console.Error.WriteLine("dotnet-library <framework directory> <known types> <recipe> <output pack> [directory for the DLLs]");
    return 2;
}
var recipe = Recipe.Read(args[2]);
var known = new HashSet<string>(File.ReadLines(args[1]), StringComparer.Ordinal);
var library = new Library(args[0], known, recipe);
library.Mark();
library.Rewrite();
return library.Write(args[3], args.Length > 4 ? args[4] : null);

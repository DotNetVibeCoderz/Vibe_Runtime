using System.Text.RegularExpressions;

namespace DotnetLibrary;

/// <summary>What to take, one line each; see library.txt.</summary>
class Recipe
{
    /// <summary>Assemblies taken as they are, less what the runtime supplies.</summary>
    public readonly List<string> Assemblies = new();
    /// <summary>Types taken out of System.Private.CoreLib, and what they need.</summary>
    public readonly List<Regex> Core = new();
    readonly List<Regex> dropped = new(), never = new();
    /// <summary>Methods whose answer is fixed: "Type::Method" to 0 or 1.</summary>
    public readonly Dictionary<string, int> Constants = new();
    /// <summary>Calls that go elsewhere: in which method, of what, and to which static method.</summary>
    public readonly List<(string In, string Of, string To)> Redirects = new();

    public static Recipe Read(string path)
    {
        var r = new Recipe();
        foreach (string raw in File.ReadLines(path))
        {
            string line = raw.Split('#')[0].Trim();
            if (line.Length == 0) continue;
            string[] w = line.Split(' ', StringSplitOptions.RemoveEmptyEntries);
            switch (w[0])
            {
                case "assembly": r.Assemblies.AddRange(w.Skip(1)); break;
                case "core": r.Core.AddRange(w.Skip(1).Select(Pattern)); break;
                case "drop": r.dropped.AddRange(w.Skip(1).Select(Pattern)); break;
                case "never": r.never.AddRange(w.Skip(1).Select(Pattern)); break;
                case "constant": r.Constants[w[1]] = int.Parse(w[2]); break;
                case "redirect": r.Redirects.Add((w[1], w[2], w[3])); break;
                default: throw new InvalidDataException($"{path}: {line}");
            }
        }
        return r;
    }

    static Regex Pattern(string p) => new("^" + Regex.Escape(p).Replace("\\*", ".*") + "$", RegexOptions.Compiled);

    /// <summary>A public CoreLib type asked for by name.</summary>
    public bool Takes(string type) => Core.Any(p => p.IsMatch(type));
    /// <summary>A type the assembly has that the pack does not take.</summary>
    public bool Drops(string type) => dropped.Any(p => p.IsMatch(type));
    /// <summary>A CoreLib type that is not brought in for another's sake.</summary>
    public bool Never(string type) => never.Any(p => p.IsMatch(type));
}

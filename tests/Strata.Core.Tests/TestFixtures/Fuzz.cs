namespace Strata.Core.Tests.TestFixtures;

/// <summary>
/// Deterministic mutation fuzzing: a fixed seed gives the same inputs on every run and machine
/// (<see cref="Random(int)"/> is stable across .NET versions), and a bounded count keeps the run
/// short. Each mutant is one to four edits of a corpus entry: deletions, insertions of characters
/// and fragments that matter to the grammars here, duplications, splices and truncations.
/// </summary>
internal static class Fuzz
{
    private const string Characters = "{}()[]:;,.#*>+~\"'\\/ \n\t\r\f-_!@$?=<&|^%0123456789aAzZné\u0000😀";

    private static readonly string[] Fragments =
    [
        "(", ")", "[", "]", "{", "}", ":is(", ":not(", ":where(", ":has(", ":has(> ", ":nth-child(",
        "/*", "*/", "\"", "'", "\\", ";", "!important", "@media ", "..", "[?@", "?(", "&&", "||", "!",
        " and ", " or ", "not ", ".StartsWith(", "==", "-2147483648", "99999999999999999999", "1e309",
        "\\31 ", "url(", "inherit", "rgb(", "#", ",", " ", "\n", "$", "@", "*",
    ];

    /// <summary><paramref name="count"/> mutants of <paramref name="corpus"/> entries, from <paramref name="seed"/>.</summary>
    public static IEnumerable<string> Mutants(int seed, IReadOnlyList<string> corpus, int count)
    {
        var rnd = new Random(seed);
        for (var n = 0; n < count; n++)
        {
            var text = corpus[rnd.Next(corpus.Count)];
            var edits = rnd.Next(1, 5);
            for (var e = 0; e < edits; e++)
            {
                text = Mutate(rnd, text, corpus);
            }

            yield return text;
        }
    }

    private static string Mutate(Random rnd, string s, IReadOnlyList<string> corpus)
    {
        var at = s.Length == 0 ? 0 : rnd.Next(s.Length + 1);
        switch (rnd.Next(7))
        {
            case 0 when s.Length > 0: // delete a span
                at = Math.Min(at, s.Length - 1);
                return s.Remove(at, Math.Min(rnd.Next(1, 9), s.Length - at));
            case 1: // insert a character
                return s.Insert(at, Characters[rnd.Next(Characters.Length)].ToString());
            case 2: // insert a fragment
                return s.Insert(at, Fragments[rnd.Next(Fragments.Length)]);
            case 3 when s.Length > 0: // duplicate a span in place
                at = Math.Min(at, s.Length - 1);
                var span = s.Substring(at, Math.Min(rnd.Next(1, 33), s.Length - at));
                return s.Insert(at, span);
            case 4: // splice in part of another entry
                var other = corpus[rnd.Next(corpus.Count)];
                var from = other.Length == 0 ? 0 : rnd.Next(other.Length);
                return s.Insert(at, other.Substring(from, Math.Min(rnd.Next(1, 25), other.Length - from)));
            case 5 when s.Length > 0: // truncate
                return s[..at];
            default: // replace a character
                if (s.Length == 0)
                {
                    return s;
                }

                at = Math.Min(at, s.Length - 1);
                return s.Remove(at, 1).Insert(at, Characters[rnd.Next(Characters.Length)].ToString());
        }
    }

    /// <summary><paramref name="core"/> wrapped in <paramref name="depth"/> copies of
    /// <paramref name="open"/> and <paramref name="close"/>.</summary>
    public static string Nest(string open, string core, string close, int depth)
    {
        var sb = new System.Text.StringBuilder((open.Length + close.Length) * depth + core.Length);
        for (var i = 0; i < depth; i++)
        {
            sb.Append(open);
        }

        sb.Append(core);
        for (var i = 0; i < depth; i++)
        {
            sb.Append(close);
        }

        return sb.ToString();
    }

    /// <summary>An input made printable for a failure message.</summary>
    public static string Show(string input)
    {
        var shown = input.Length > 200 ? input[..200] + "…" : input;
        return System.Text.Json.JsonSerializer.Serialize(shown);
    }

    /// <summary>
    /// Run <paramref name="action"/> on a thread with a 1 MiB stack (Windows' default for a
    /// thread), so a recursion bound too loose for a real thread fails the test instead of
    /// passing on the test runner's larger stack. A stack overflow still ends the process.
    /// </summary>
    public static void OnSmallStack(Action action, int stackBytes = 1024 * 1024)
    {
        Exception? error = null;
        var thread = new Thread(
            () =>
            {
                try
                {
                    action();
                }
                catch (Exception ex)
                {
                    error = ex;
                }
            },
            stackBytes);
        thread.Start();
        thread.Join();
        if (error is not null)
        {
            throw new InvalidOperationException("The action failed on its thread.", error);
        }
    }
}

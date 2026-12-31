using System.IO.Enumeration;
using System.Text;

namespace PaneDock.Core.Services;

/// <summary>
/// Matches file and folder names using Windows Explorer-style wildcards
/// (<c>*</c>, <c>?</c>) alongside plain substring search, space-separated AND
/// terms, <c>|</c> OR branches, and leading <c>!</c> negation.
/// </summary>
public sealed class FileNameQueryMatcher
{
    private readonly record struct Token(string Pattern, bool IsWildcard, bool IsNegated);

    private readonly Token[][]? _branches;

    private FileNameQueryMatcher(Token[][]? branches, bool hasCriteria)
    {
        _branches = branches;
        HasCriteria = hasCriteria;
    }

    public bool HasCriteria { get; }

    public static FileNameQueryMatcher Create(string? query)
    {
        if (string.IsNullOrWhiteSpace(query))
            return new FileNameQueryMatcher(null, hasCriteria: false);

        var trimmed = query.Trim();
        var rawBranches = SplitUnquoted(trimmed, '|');
        var parsedBranches = new List<Token[]>(rawBranches.Count);

        foreach (var rawBranch in rawBranches)
        {
            var rawTokens = SplitUnquotedWhitespace(rawBranch);
            if (rawTokens.Count == 0)
                continue;

            var tokens = new List<Token>(rawTokens.Count);
            foreach (var rawToken in rawTokens)
            {
                var negated = rawToken.StartsWith('!');
                var body = negated ? rawToken[1..] : rawToken;
                var pattern = StripQuotes(body);
                if (pattern.Length == 0)
                    continue;

                var isWildcard = pattern.IndexOfAny(['*', '?']) >= 0;
                tokens.Add(new Token(pattern, isWildcard, negated));
            }

            if (tokens.Count > 0)
                parsedBranches.Add(tokens.ToArray());
        }

        return new FileNameQueryMatcher(parsedBranches.ToArray(), hasCriteria: true);
    }

    public static bool IsMatch(string fileName, string? query) =>
        Create(query).IsMatch(fileName);

    public bool IsMatch(string fileName)
    {
        ArgumentNullException.ThrowIfNull(fileName);
        if (!HasCriteria)
            return true;
        if (_branches is null || _branches.Length == 0)
            return false;

        foreach (var branch in _branches)
        {
            var branchMatched = true;
            foreach (var token in branch)
            {
                var matched = token.IsWildcard
                    ? FileSystemName.MatchesSimpleExpression(token.Pattern, fileName, ignoreCase: true)
                    : fileName.Contains(token.Pattern, StringComparison.OrdinalIgnoreCase);

                if (token.IsNegated)
                    matched = !matched;

                if (!matched)
                {
                    branchMatched = false;
                    break;
                }
            }

            if (branchMatched)
                return true;
        }

        return false;
    }

    private static List<string> SplitUnquoted(string input, char separator)
    {
        var result = new List<string>();
        var current = new StringBuilder();
        var inQuotes = false;

        foreach (var ch in input)
        {
            if (ch == '"')
                inQuotes = !inQuotes;

            if (!inQuotes && ch == separator)
            {
                result.Add(current.ToString());
                current.Clear();
            }
            else
            {
                current.Append(ch);
            }
        }

        result.Add(current.ToString());
        return result;
    }

    private static List<string> SplitUnquotedWhitespace(string input)
    {
        var result = new List<string>();
        var current = new StringBuilder();
        var inQuotes = false;

        foreach (var ch in input)
        {
            if (ch == '"')
            {
                inQuotes = !inQuotes;
                current.Append(ch);
                continue;
            }

            if (!inQuotes && char.IsWhiteSpace(ch))
            {
                if (current.Length > 0)
                {
                    result.Add(current.ToString());
                    current.Clear();
                }
            }
            else
            {
                current.Append(ch);
            }
        }

        if (current.Length > 0)
            result.Add(current.ToString());

        return result;
    }

    private static string StripQuotes(string value)
    {
        if (value.Length >= 2 && value[0] == '"' && value[^1] == '"')
            return value[1..^1];
        return value.Replace("\"", "");
    }
}
